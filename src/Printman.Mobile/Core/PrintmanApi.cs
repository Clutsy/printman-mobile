using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Printman.Mobile.Core;

public sealed class PrintmanApi : IDisposable
{
    private static readonly HttpClient DefaultClient = CreateClient(TimeSpan.FromSeconds(30));
    private static readonly HttpClient UploadClient = CreateClient(TimeSpan.FromMinutes(3));
    private static readonly HttpClient SseClient = CreateClient(Timeout.InfiniteTimeSpan);

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(6),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        return new HttpClient(handler) { Timeout = timeout };
    }

    private volatile ServerConfig _server;
    private volatile string? _token;
    private volatile bool _sessionValid;
    private readonly SemaphoreSlim _sessionLock = new(1, 1);

    public PrintmanApi(ServerConfig server)
    {
        _server = server;
    }

    public ServerConfig Server => _server;
    private string Pin => _server.Pin;
    public HttpClient HttpClient => DefaultClient;

    public void UpdateConfig(ServerConfig newServer)
    {
        lock (_sessionLock)
        {
            if (_server.Url != newServer.Url || _server.Pin != newServer.Pin)
            {
                _token = null;
                _sessionValid = false;
            }
            _server = newServer;
        }
    }

    public void InvalidateSession()
    {
        _token = null;
        _sessionValid = false;
    }

    public void Dispose() => _sessionLock.Dispose();

    // ------------------------------------------------------------------
    // Public API
    // ------------------------------------------------------------------

    public async Task<(bool Required, bool Authenticated)> AuthStatusAsync(CancellationToken ct = default)
    {
        var text = await RequestTextAsync(HttpMethod.Get, "/api/auth/status", null, null,
            authenticated: false, sendCredentials: true, allow404: false, retryOn401: false, ct: ct)
            .ConfigureAwait(false) ?? throw ApiException.Incompatible();
        using var doc = ParseDocument(text);
        return JsonParsers.ParseAuthStatus(doc.RootElement);
    }

    public async Task<ServerTestInfo> TestConnectionAsync(CancellationToken ct = default)
    {
        var (required, _) = await AuthStatusAsync(ct).ConfigureAwait(false);
        if (required)
        {
            if (string.IsNullOrWhiteSpace(Pin)) throw ApiException.PinRequired();
            _token = await VerifyPinInternalAsync(Pin, ct).ConfigureAwait(false);
        }
        _sessionValid = true;
        var capsText = await RequestTextAsync(HttpMethod.Get, "/api/capabilities", null, null,
            allow404: true, ct: ct).ConfigureAwait(false);
        var capabilities = string.IsNullOrWhiteSpace(capsText)
            ? Capabilities.Legacy(50, required)
            : ParseCapabilities(capsText);
        var printersText = await RequestTextAsync(HttpMethod.Get, "/api/printers", null, null,
            ct: ct).ConfigureAwait(false) ?? "[]";
        List<Printer> printers;
        using (var doc = ParseDocument(printersText))
        {
            printers = JsonParsers.ParsePrinters(doc.RootElement);
        }
        return new ServerTestInfo(
            ServerVersion: capabilities.ExtendedApi ? capabilities.ServerVersion : "legacy",
            Platform: capabilities.Platform,
            PrinterCount: printers.Count,
            Capabilities: capabilities with { AuthRequired = required },
            AuthRequired: required);
    }

    public async Task<Capabilities?> GetCapabilitiesAsync(CancellationToken ct = default)
    {
        await EnsureSessionAsync(ct).ConfigureAwait(false);
        var text = await RequestTextAsync(HttpMethod.Get, "/api/capabilities", null, null,
            allow404: true, ct: ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text)) return null;
        return ParseCapabilities(text);
    }

    public async Task<bool> GetForceMonochromeAsync(CancellationToken ct = default)
    {
        await EnsureSessionAsync(ct).ConfigureAwait(false);
        var text = await RequestTextAsync(HttpMethod.Get, "/api/settings", null, null, ct: ct)
            .ConfigureAwait(false) ?? throw ApiException.WebUiOff();
        using var doc = ParseDocument(text);
        return JsonParsers.ParseForceMonochrome(doc.RootElement);
    }

    public async Task<List<Printer>> GetPrintersAsync(CancellationToken ct = default)
    {
        await EnsureSessionAsync(ct).ConfigureAwait(false);
        var text = await RequestTextAsync(HttpMethod.Get, "/api/printers", null, null, ct: ct)
            .ConfigureAwait(false) ?? throw ApiException.WebUiOff();
        using var doc = ParseDocument(text);
        return JsonParsers.ParsePrinters(doc.RootElement);
    }

    public async Task<QueueSnapshot> GetQueueAsync(string? printer, CancellationToken ct = default)
    {
        await EnsureSessionAsync(ct).ConfigureAwait(false);
        var url = BuildUrl("/api/queue", string.IsNullOrWhiteSpace(printer)
            ? null
            : new Dictionary<string, string> { ["printer"] = printer });
        var text = await RequestTextAsync(HttpMethod.Get, url: url, ct: ct)
            .ConfigureAwait(false) ?? throw ApiException.WebUiOff();
        using var doc = ParseDocument(text);
        return JsonParsers.ParseQueue(doc.RootElement);
    }

    public async Task<List<QueueSnapshot>> GetAllQueuesAsync(bool useAllQueuesEndpoint,
        IEnumerable<string>? knownPrinters = null, CancellationToken ct = default,
        Action<QueueSnapshot>? onQueue = null)
    {
        await EnsureSessionAsync(ct).ConfigureAwait(false);
        if (useAllQueuesEndpoint)
        {
            var url = BuildUrl("/api/queues");
            var text = await RequestTextAsync(HttpMethod.Get, url: url, allow404: true, ct: ct)
                .ConfigureAwait(false);
            if (text != null)
            {
                using var doc = ParseDocument(text);
                return JsonParsers.ParseQueues(doc.RootElement);
            }
        }
        var names = knownPrinters?.ToList() ?? (await GetPrintersAsync(ct).ConfigureAwait(false)).Select(p => p.Name).ToList();
        // Legacy servers (Printman 2.6.0) have no /api/queues: fetch each printer queue in parallel.
        if (onQueue != null && names.Count > 0)
        {
            // The caller lists the default printer first; wait for it before starting the rest
            // so the main queue is shown first even when the server answers slowly.
            var first = await GetQueueAsync(names[0], ct).ConfigureAwait(false);
            onQueue(first);
            if (names.Count == 1) return new List<QueueSnapshot> { first };
            var restTasks = names.Skip(1).Select(async name =>
            {
                var snapshot = await GetQueueAsync(name, ct).ConfigureAwait(false);
                onQueue(snapshot);
                return snapshot;
            }).ToList();
            var rest = await Task.WhenAll(restTasks).ConfigureAwait(false);
            var ordered = new List<QueueSnapshot>(rest.Length + 1) { first };
            ordered.AddRange(rest);
            return ordered;
        }
        var tasks = names.Select(async name =>
        {
            var snapshot = await GetQueueAsync(name, ct).ConfigureAwait(false);
            onQueue?.Invoke(snapshot);
            return snapshot;
        }).ToList();
        var snapshots = await Task.WhenAll(tasks).ConfigureAwait(false);
        return snapshots.ToList();
    }

    public async Task<UploadResponse> UploadFileAsync(string filePath, string uploadName, long maxBytes,
        Action<long, long>? onProgress = null, CancellationToken ct = default)
    {
        await EnsureSessionAsync(ct).ConfigureAwait(false);
        var length = new FileInfo(filePath).Length;
        if (length > maxBytes) throw ApiException.PayloadTooLarge(maxBytes);
        var url = BuildUrl("/api/upload");
        for (var attempt = 0; ; attempt++)
        {
            using var multipart = new MultipartFormDataContent();
            var part = new ProgressContent(filePath, onProgress);
            multipart.Add(part, "file", uploadName);
            try
            {
                var text = await RequestTextAsync(HttpMethod.Post, url: url, body: multipart,
                    allow404: false, retryOn401: false, overrideClient: UploadClient, ct: ct)
                    .ConfigureAwait(false) ?? throw ApiException.WebUiOff();
                using var doc = ParseDocument(text);
                return JsonParsers.ParseUpload(doc.RootElement);
            }
            catch (ApiException e) when (e.Kind == ApiError.Unauthorized && !e.WrongPin && attempt == 0 && !string.IsNullOrWhiteSpace(Pin))
            {
                InvalidateSession();
                await EnsureSessionAsync(ct).ConfigureAwait(false);
            }
        }
    }

    public async Task<PrintSubmissionResponse> SubmitPrintAsync(string printerName,
        IReadOnlyList<PrintRequestItem> items, string clientRequestId, CancellationToken ct = default)
    {
        await EnsureSessionAsync(ct).ConfigureAwait(false);
        var root = new JsonObject
        {
            ["printer"] = printerName,
            ["clientRequestId"] = clientRequestId,
        };
        var array = new JsonArray();
        foreach (var item in items)
        {
            var o = new JsonObject { ["fileId"] = item.FileId };
            if (!string.IsNullOrWhiteSpace(item.Pages)) o["pages"] = item.Pages;
            o["copies"] = Math.Clamp(item.Copies, 1, 99);
            if (!string.IsNullOrWhiteSpace(item.PaperSize)) o["paperSize"] = item.PaperSize;
            if (!string.IsNullOrWhiteSpace(item.Orientation) && item.Orientation != "auto") o["orientation"] = item.Orientation;
            if (!string.IsNullOrWhiteSpace(item.Duplex) && item.Duplex != "default") o["duplex"] = item.Duplex;
            if (!string.IsNullOrWhiteSpace(item.Color) && item.Color != "default") o["color"] = item.Color;
            array.Add(o);
        }
        root["items"] = array;
        using var body = new StringContent(root.ToJsonString(), Encoding.UTF8, "application/json");
        var url = BuildUrl("/api/print");
        var text = await RequestTextAsync(HttpMethod.Post, url: url, body: body, ct: ct)
            .ConfigureAwait(false) ?? throw ApiException.WebUiOff();
        using var doc = ParseDocument(text);
        return JsonParsers.ParsePrintResponse(doc.RootElement);
    }

    public async Task<BatchStatus?> GetBatchStatusAsync(string batchId, CancellationToken ct = default)
    {
        await EnsureSessionAsync(ct).ConfigureAwait(false);
        var url = BuildUrl("/api/batches/" + Uri.EscapeDataString(batchId));
        var text = await RequestTextAsync(HttpMethod.Get, url: url, allow404: true, ct: ct)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text)) return null;
        using var doc = ParseDocument(text);
        return JsonParsers.ParseBatchStatus(doc.RootElement);
    }

    public async Task CancelJobAsync(string printerName, string jobId, CancellationToken ct = default)
    {
        await EnsureSessionAsync(ct).ConfigureAwait(false);
        var payload = new JsonObject { ["printer"] = printerName, ["jobId"] = jobId }.ToJsonString();
        using var body = new StringContent(payload, Encoding.UTF8, "application/json");
        var text = await RequestTextAsync(HttpMethod.Post, url: BuildUrl("/api/queue/cancel"), body: body, ct: ct)
            .ConfigureAwait(false) ?? throw ApiException.WebUiOff();
        using var doc = ParseDocument(text);
        var obj = doc.RootElement;
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty("success", out _) &&
            !JsonParsers.OptBoolAny(obj, "success"))
        {
            throw ApiException.Http(400,
                JsonParsers.OptStringAny(obj, "error") ?? JsonParsers.OptStringAny(obj, "message"));
        }
    }

    public async Task<int> PurgeQueueAsync(string printerName, CancellationToken ct = default)
    {
        await EnsureSessionAsync(ct).ConfigureAwait(false);
        var payload = new JsonObject { ["printer"] = printerName }.ToJsonString();
        using var body = new StringContent(payload, Encoding.UTF8, "application/json");
        var text = await RequestTextAsync(HttpMethod.Post, url: BuildUrl("/api/queue/purge"), body: body, ct: ct)
            .ConfigureAwait(false) ?? throw ApiException.WebUiOff();
        using var doc = ParseDocument(text);
        return JsonParsers.OptIntAny(doc.RootElement, "purged");
    }

    public async Task<HttpRequestMessage> CreateSseRequestAsync(CancellationToken ct = default)
    {
        await EnsureSessionAsync(ct).ConfigureAwait(false);
        return BuildRequest(HttpMethod.Get, BuildUrl("/api/events"), null, sendCredentials: true);
    }

    internal static Task<HttpResponseMessage> SendSseAsync(HttpRequestMessage request, CancellationToken ct) =>
        SseClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

    // ------------------------------------------------------------------
    // Networking internals
    // ------------------------------------------------------------------

    private async Task EnsureSessionAsync(CancellationToken ct)
    {
        if (_sessionValid) return;
        await _sessionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_sessionValid) return;
            var (required, _) = await AuthStatusAsync(ct).ConfigureAwait(false);
            if (required)
            {
                if (string.IsNullOrWhiteSpace(Pin)) throw ApiException.PinRequired();
                _token = await VerifyPinInternalAsync(Pin, ct).ConfigureAwait(false);
            }
            _sessionValid = true;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    private async Task<string> VerifyPinInternalAsync(string pinValue, CancellationToken ct)
    {
        if (!PairUrlParser.IsValidPin(pinValue)) throw ApiException.InvalidPinFormat();
        var payload = new JsonObject { ["pin"] = pinValue }.ToJsonString();
        using var body = new StringContent(payload, Encoding.UTF8, "application/json");
        string text;
        try
        {
            text = await RequestTextAsync(HttpMethod.Post, url: BuildUrl("/api/auth/verify"), body: body,
                authenticated: false, sendCredentials: false, allow404: false, retryOn401: false, ct: ct)
                .ConfigureAwait(false) ?? "";
        }
        catch (ApiException e) when (e.Kind == ApiError.Unauthorized)
        {
            throw ApiException.Unauthorized(wrongPin: true);
        }
        catch (ApiException e) when (e.Kind == ApiError.Http && e.Code is 400 or 401 or 403)
        {
            throw ApiException.Unauthorized(wrongPin: true);
        }
        (bool Success, string Token) parsed;
        try
        {
            using var doc = ParseDocument(text);
            parsed = JsonParsers.ParseVerify(doc.RootElement);
        }
        catch (Exception)
        {
            throw ApiException.Incompatible();
        }
        if (!parsed.Success) throw ApiException.Unauthorized(wrongPin: true);
        return parsed.Token;
    }

    private Task<string?> RequestTextAsync(HttpMethod method, string? path = null, string? url = null,
        HttpContent? body = null, bool authenticated = true, bool sendCredentials = true, bool allow404 = false,
        bool retryOn401 = true, HttpClient? overrideClient = null, CancellationToken ct = default)
        => ExecuteAsync(method, path, url, body, authenticated, sendCredentials, allow404, retryOn401,
            overrideClient, ct, isRetry: false);

    private async Task<string?> ExecuteAsync(HttpMethod method, string? path, string? url, HttpContent? body,
        bool authenticated, bool sendCredentials, bool allow404, bool retryOn401, HttpClient? overrideClient,
        CancellationToken ct, bool isRetry)
    {
        if (authenticated) await EnsureSessionAsync(ct).ConfigureAwait(false);
        var target = url ?? BuildUrl(path ?? "/");
        using var request = BuildRequest(method, target, body, authenticated && sendCredentials);

        HttpResponseMessage response;
        try
        {
            response = await (overrideClient ?? DefaultClient)
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw ApiException.Timeout();
        }
        catch (HttpRequestException e)
        {
            throw ApiException.Unreachable(e);
        }
        catch (IOException e)
        {
            throw ApiException.Unreachable(e);
        }

        using (response)
        {
            var code = (int)response.StatusCode;
            if (code == 401)
            {
                if (authenticated && retryOn401 && !isRetry && !string.IsNullOrWhiteSpace(Pin))
                {
                    InvalidateSession();
                    await EnsureSessionAsync(ct).ConfigureAwait(false);
                    return await ExecuteAsync(method, path, url, body, authenticated, sendCredentials,
                        allow404, retryOn401, overrideClient, ct, isRetry: true).ConfigureAwait(false);
                }
                throw string.IsNullOrWhiteSpace(Pin) ? ApiException.PinRequired() : ApiException.Unauthorized();
            }

            string raw;
            try
            {
                raw = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw ApiException.Timeout();
            }
            catch (HttpRequestException e)
            {
                throw ApiException.Unreachable(e);
            }
            catch (IOException e)
            {
                throw ApiException.Unreachable(e);
            }

            if (code == 404)
            {
                if (allow404) return null;
                throw ApiException.WebUiOff();
            }
            if (code == 413) throw ApiException.PayloadTooLarge(0);
            if (code < 200 || code > 299) throw ApiException.Http(code, ExtractErrorMessage(raw));
            if (raw.TrimStart().StartsWith('<')) throw ApiException.Incompatible();
            return raw;
        }
    }

    private HttpRequestMessage BuildRequest(HttpMethod method, string url, HttpContent? body, bool sendCredentials)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("X-Requested-With", "Printman");
        if (sendCredentials)
        {
            var token = _token;
            if (!string.IsNullOrWhiteSpace(token))
                request.Headers.TryAddWithoutValidation("X-Printer-Auth", token);
            else if (!string.IsNullOrWhiteSpace(Pin))
                request.Headers.TryAddWithoutValidation("X-Printer-Pin", Pin);
        }
        if (method == HttpMethod.Get || method == HttpMethod.Delete)
        {
            // no body
        }
        else if (method == HttpMethod.Post || method == HttpMethod.Put)
        {
            request.Content = body ?? new ByteArrayContent(Array.Empty<byte>());
        }
        else if (body != null)
        {
            request.Content = body;
        }
        return request;
    }

    private string BuildUrl(string path, IDictionary<string, string>? query = null)
    {
        var baseUrl = _server.Url.TrimEnd('/');
        var raw = path.StartsWith('/') ? baseUrl + path : baseUrl + "/" + path;
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw ApiException.Incompatible();
        }
        if (query == null || query.Count == 0) return raw;
        var sb = new StringBuilder(raw);
        var first = true;
        foreach (var (key, value) in query)
        {
            sb.Append(first ? '?' : '&');
            first = false;
            sb.Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(value));
        }
        return sb.ToString();
    }

    private static string? ExtractErrorMessage(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0 || !trimmed.StartsWith('{')) return null;
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement;
            return JsonParsers.OptStringAny(root, "error")
                ?? JsonParsers.OptStringAny(root, "message")
                ?? JsonParsers.OptStringAny(root, "detail")
                ?? JsonParsers.OptStringAny(root, "title");
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static JsonDocument ParseDocument(string text)
    {
        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            throw ApiException.Incompatible();
        }
    }

    private Capabilities ParseCapabilities(string text)
    {
        using var doc = ParseDocument(text);
        return JsonParsers.ParseCapabilities(doc.RootElement);
    }

    private sealed class ProgressContent : HttpContent
    {
        private readonly string _path;
        private readonly Action<long, long>? _onProgress;

        public ProgressContent(string path, Action<long, long>? onProgress)
        {
            _path = path;
            _onProgress = onProgress;
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read,
                16 * 1024, useAsync: true);
            var total = file.Length;
            var buffer = new byte[16 * 1024];
            long written = 0;
            long lastReported = -1;
            int read;
            while ((read = await file.ReadAsync(buffer.AsMemory(0, buffer.Length))) > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, read));
                written += read;
                var percent = total > 0 ? written * 100 / total : 0;
                if (percent != lastReported)
                {
                    lastReported = percent;
                    _onProgress?.Invoke(written, total);
                }
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = new FileInfo(_path).Length;
            return true;
        }
    }
}
