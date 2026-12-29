using System.Text;
using System.Text.Json;

namespace Printman.Mobile.Core;

/// <summary>Opens GET /api/events and keeps it alive with automatic reconnection.</summary>
public sealed class SseClient
{
    private readonly PrintmanApi _api;

    public SseClient(PrintmanApi api)
    {
        _api = api;
    }

    public async Task StreamAsync(Action<bool> onConnected, Action<PrintEvent> onEvent, CancellationToken ct)
    {
        long backoffMs = 1500;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var request = await _api.CreateSseRequestAsync(ct).ConfigureAwait(false);
                    using var response = await PrintmanApi.SendSseAsync(request, ct).ConfigureAwait(false);
                    var code = (int)response.StatusCode;
                    if (code == 401)
                    {
                        _api.InvalidateSession();
                        await Task.Delay(1000, ct).ConfigureAwait(false);
                    }
                    else if (!response.IsSuccessStatusCode)
                    {
                        onConnected(false);
                        await Task.Delay((int)backoffMs, ct).ConfigureAwait(false);
                        backoffMs = Math.Min(backoffMs * 2, 15000);
                    }
                    else
                    {
                        backoffMs = 1500;
                        onConnected(true);
                        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                        using var reader = new StreamReader(stream, Encoding.UTF8);
                        while (!ct.IsCancellationRequested)
                        {
                            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                            if (line == null) break;
                            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                            var payload = line[5..].Trim();
                            if (payload.Length == 0) continue;
                            try
                            {
                                using var doc = JsonDocument.Parse(payload);
                                onEvent(JsonParsers.ParsePrintEvent(doc.RootElement));
                            }
                            catch (Exception)
                            {
                                // Ignore malformed lines; keep the stream open.
                            }
                        }
                        onConnected(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (ApiException e)
                {
                    onConnected(false);
                    if (e.Kind is ApiError.Unauthorized or ApiError.PinRequired)
                    {
                        await Task.Delay(5000, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        await Task.Delay((int)backoffMs, ct).ConfigureAwait(false);
                        backoffMs = Math.Min(backoffMs * 2, 15000);
                    }
                }
                catch (Exception)
                {
                    onConnected(false);
                    await Task.Delay((int)backoffMs, ct).ConfigureAwait(false);
                    backoffMs = Math.Min(backoffMs * 2, 15000);
                }

                if (!ct.IsCancellationRequested)
                    await Task.Delay(1200, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        onConnected(false);
    }
}
