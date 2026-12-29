using System.Collections.Concurrent;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Runtime;
using Printman.Mobile.Core;
using PrintAttributes = Android.Print.PrintAttributes;
using PrintJobInfo = Android.Print.PrintJobInfo;
using PrintableJob = Android.PrintServices.PrintJob;
using PrinterCapabilitiesInfo = Android.Print.PrinterCapabilitiesInfo;
using PrinterId = Android.Print.PrinterId;
using PrinterInfo = Android.Print.PrinterInfo;
using DiscoverySession = Android.PrintServices.PrinterDiscoverySession;
using PageRange = Android.Print.PageRange;
using SystemClock = Android.OS.SystemClock;
using Android.Print;
using OperationCanceledException = System.OperationCanceledException;

namespace Printman.Mobile.Print;

/// <summary>
/// Android PrintService: publishes every printer of every saved Printman server in the system
/// print dialog. Source apps hand over a print-ready PDF, which is uploaded and printed by the server.
/// </summary>
[Service(
    Name = "com.eslamx7.printman.mobile.print.PrintmanPrintService",
    Exported = true,
    Label = "@string/print_service_name",
    Permission = "android.permission.BIND_PRINT_SERVICE")]
[IntentFilter(new[] { "android.printservice.PrintService" })]
[MetaData("android.printservice", Resource = "@xml/print_service")]
public class PrintmanPrintService : Android.PrintServices.PrintService
{
    private const string Tag = "PrintmanPrintService";
    private const string Sep = "\u001F";

    private AppGraph _graph = null!;
    private PrintServiceStore _store = null!;
    private string _cacheDir = "";
    private readonly ConcurrentDictionary<string, TrackedJob> _tracked = new();
    private readonly ConcurrentDictionary<string, PrintableJob> _printJobRefs = new();
    private readonly List<Discovery> _sessions = new();
    private readonly object _sessionsLock = new();
    private readonly object _refreshLock = new();

    private static volatile PrintmanPrintService? _instance;

    private sealed class TrackedJob
    {
        public string PrintJobId { get; }
        public string ServerId { get; }
        public string PrinterName { get; }
        public string ClientRequestId { get; }
        public string FileName { get; }
        public volatile string? BatchId;
        public volatile bool CancelRequested;
        public CancellationTokenSource? Cts;
        public string? TempDir;

        public TrackedJob(string printJobId, string serverId, string printerName, string clientRequestId, string fileName)
        {
            PrintJobId = printJobId;
            ServerId = serverId;
            PrinterName = printerName;
            ClientRequestId = clientRequestId;
            FileName = fileName;
        }
    }

    private sealed record CapturedOptions(
        List<(int Start, int End)>? Pages,
        string? MediaId,
        int WidthMils,
        int HeightMils,
        int ColorMode,
        int DuplexMode,
        int Copies);

    public override void OnCreate()
    {
        base.OnCreate();
        _instance = this;
        _graph = PrintmanAndroidApp.Graph;
        _store = _graph.PrintServiceStore;
        _cacheDir = CacheDir!.AbsolutePath;
    }

    public override void OnDestroy()
    {
        if (ReferenceEquals(_instance, this)) _instance = null;
        lock (_sessionsLock) _sessions.Clear();
        foreach (var tracked in _tracked.Values)
        {
            try { tracked.Cts?.Cancel(); } catch (Exception) { }
        }
        base.OnDestroy();
    }

    protected override void OnConnected()
    {
        ResumePersistedJobs();
        RefreshAllSessions();
    }

    protected override void OnDisconnected()
    {
        // Keep active job tasks running; the system reconnects while jobs are active.
    }

    public static void RefreshDiscoveryNow()
    {
        _instance?.RefreshAllSessions();
    }

    private void RefreshAllSessions()
    {
        List<Discovery> copy;
        lock (_sessionsLock) copy = _sessions.ToList();
        if (copy.Count == 0) return;
        foreach (var session in copy)
        {
            try { session.RequestRefresh(false); }
            catch (Exception) { }
        }
    }

    // ------------------------------------------------------------------
    // Printer discovery
    // ------------------------------------------------------------------

    protected override DiscoverySession OnCreatePrinterDiscoverySession()
    {
        var session = new Discovery(this);
        lock (_sessionsLock) _sessions.Add(session);
        return session;
    }

    private void RemoveSession(Discovery session)
    {
        lock (_sessionsLock) _sessions.Remove(session);
    }

    private sealed class Discovery : DiscoverySession
    {
        private readonly PrintmanPrintService _service;
        private CancellationTokenSource? _discoveryCts;
        private long _lastRefreshAt;
        private readonly Dictionary<string, PrinterInfo> _added = new();
        private readonly object _sync = new();

        public Discovery(PrintmanPrintService service)
        {
            _service = service;
        }

        public override void OnStartPrinterDiscovery(IList<PrinterId>? priorityList)
        {
            RequestRefresh(true);
        }

        public override void OnStopPrinterDiscovery()
        {
            CancelDiscovery();
        }

        public override void OnValidatePrinters(IList<PrinterId>? printerIds)
        {
            RequestRefresh(false, 500, 2000);
        }

        public override void OnStartPrinterStateTracking(PrinterId? printerId)
        {
            RequestRefresh(false, 500, 2000);
        }

        public override void OnStopPrinterStateTracking(PrinterId? printerId)
        {
        }

        public override void OnDestroy()
        {
            CancelDiscovery();
            _service.RemoveSession(this);
        }

        private void CancelDiscovery()
        {
            try
            {
                _discoveryCts?.Cancel();
                _discoveryCts?.Dispose();
            }
            catch (Exception) { }
            _discoveryCts = null;
        }

        public void RequestRefresh(bool includeCachedFirst, int debounceMs = 0, int minIntervalMs = 0)
        {
            if (IsDestroyed) return;
            if (minIntervalMs > 0 && SystemClock.ElapsedRealtime() - _lastRefreshAt < minIntervalMs) return;
            CancelDiscovery();
            var cts = new CancellationTokenSource();
            _discoveryCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (debounceMs > 0) await Task.Delay(debounceMs, cts.Token).ConfigureAwait(false);
                    await RefreshInternalAsync(includeCachedFirst, cts.Token).ConfigureAwait(false);
                    _lastRefreshAt = SystemClock.ElapsedRealtime();
                }
                catch (OperationCanceledException) { }
                catch (Exception e)
                {
                    Android.Util.Log.Error(Tag, "Printer discovery failed: " + e);
                }
            });
        }

        private void SafeAdd(IList<PrinterInfo> infos)
        {
            if (infos.Count == 0 || IsDestroyed) return;
            try
            {
                AddPrinters(infos);
                Android.Util.Log.Debug(Tag, $"addPrinters: {infos.Count} printers");
            }
            catch (Exception e)
            {
                Android.Util.Log.Error(Tag, "addPrinters failed: " + e);
            }
        }

        private void SafeRemove(IList<PrinterId> ids)
        {
            if (ids.Count == 0 || IsDestroyed) return;
            try { RemovePrinters(ids); }
            catch (Exception e) { Android.Util.Log.Error(Tag, "removePrinters failed: " + e); }
        }

        private async Task RefreshInternalAsync(bool includeCachedFirst, CancellationToken ct)
        {
            if (IsDestroyed) return;
            var servers = _service._graph.Servers.All();
            if (servers.Count == 0)
            {
                List<PrinterId> stale;
                lock (_sync)
                {
                    stale = _added.Values.Select(p => p.Id).ToList();
                    _added.Clear();
                }
                SafeRemove(stale);
                return;
            }

            if (includeCachedFirst)
            {
                lock (_sync)
                {
                    if (_added.Count == 0)
                    {
                        var cachedList = new List<PrinterInfo>();
                        foreach (var server in servers)
                        {
                            foreach (var printer in _service._store.LoadPrinters(server.Id))
                            {
                                var info = _service.BuildPrinterInfo(server, printer, fromCache: true);
                                if (info == null) continue;
                                cachedList.Add(info);
                                _added[info.Id.LocalId!] = info;
                            }
                        }
                        SafeAdd(cachedList);
                    }
                }
            }

            var liveRaw = new ConcurrentDictionary<string, List<Printer>>();
            var reachable = new ConcurrentDictionary<string, bool>();
            var tasks = servers.Select(server => Task.Run(async () =>
            {
                try
                {
                    var api = _service._graph.ApiFor(server);
                    var caps = await api.GetCapabilitiesAsync(ct).ConfigureAwait(false);
                    if (caps != null) _service._graph.Capabilities[server.Id] = caps;
                    var printers = await api.GetPrintersAsync(ct).ConfigureAwait(false);
                    _service._graph.Printers[server.Id] = printers;
                    _service._store.SavePrinters(server.Id, printers);
                    liveRaw[server.Id] = printers;
                    reachable[server.Id] = true;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception e)
                {
                    Android.Util.Log.Warn(Tag, $"Server {server.Url} discovery failed: {e.GetType().Name}: {e.Message}");
                }
            }, ct)).ToList();
            await Task.WhenAll(tasks).ConfigureAwait(false);
            if (ct.IsCancellationRequested || IsDestroyed) return;

            var finalList = new Dictionary<string, PrinterInfo>();
            foreach (var server in servers)
            {
                if (reachable.ContainsKey(server.Id) && liveRaw.TryGetValue(server.Id, out var live))
                {
                    foreach (var printer in live)
                    {
                        var info = _service.BuildPrinterInfo(server, printer, fromCache: false);
                        if (info != null) finalList[info.Id.LocalId!] = info;
                    }
                }
                else
                {
                    foreach (var printer in _service._store.LoadPrinters(server.Id))
                    {
                        var info = _service.BuildPrinterInfo(server, printer, fromCache: true);
                        if (info != null) finalList[info.Id.LocalId!] = info;
                    }
                }
            }

            List<PrinterId> toRemove;
            lock (_sync)
            {
                var staleKeys = _added.Keys.Where(k => !finalList.ContainsKey(k)).ToList();
                toRemove = staleKeys.Select(k => _added[k].Id).ToList();
                foreach (var key in staleKeys) _added.Remove(key);
                foreach (var pair in finalList) _added[pair.Key] = pair.Value;
            }
            SafeRemove(toRemove);
            SafeAdd(finalList.Values.ToList());
            Android.Util.Log.Debug(Tag, $"Discovery result: servers={servers.Count}, printers={finalList.Count}, reachable={reachable.Count}");
        }
    }

    private static string LocalId(string serverId, string printerName) => serverId + Sep + printerName;

    private PrinterInfo? BuildPrinterInfo(ServerConfig server, Printer printer, bool fromCache)
    {
        try
        {
            var printerId = GeneratePrinterId(LocalId(server.Id, printer.Name));
            var status = fromCache || printer.IsOffline ? PrinterStatus.Unavailable : PrinterStatus.Idle;
            var serverName = string.IsNullOrWhiteSpace(server.Name) ? server.Url : server.Name;
            var description = serverName;
            if (!string.IsNullOrWhiteSpace(printer.Status)) description += " · " + printer.Status;
            if (fromCache) description += " · " + Loc.T("print_service_cached");

            var builder = new PrinterInfo.Builder(printerId, printer.Name, status)
                .SetDescription(description)
                .SetCapabilities(BuildCapabilities(printerId, printer));
            try { builder.SetIconResourceId(Resource.Drawable.ic_print); } catch (Exception) { }
            try
            {
                var flags = PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable;
                var intent = new Intent(this, typeof(MainActivity));
                builder.SetInfoIntent(PendingIntent.GetActivity(this, 0, intent, flags));
            }
            catch (Exception) { }
            return builder.Build();
        }
        catch (Exception e)
        {
            Android.Util.Log.Error(Tag, $"Printer build failed: {printer.Name}: {e}");
            return null;
        }
    }

    private PrinterCapabilitiesInfo BuildCapabilities(PrinterId printerId, Printer printer)
    {
        var builder = new PrinterCapabilitiesInfo.Builder(printerId);
        var papers = printer.PaperSizes.Count > 0
            ? printer.PaperSizes.ToList()
            : new List<PaperSize> { new("A4", 210.0, 297.0) };
        var defaultIndex = papers.FindIndex(p => p.Name.Equals("A4", StringComparison.OrdinalIgnoreCase));
        if (defaultIndex < 0) defaultIndex = 0;
        var usedIds = new HashSet<string>();
        for (var index = 0; index < papers.Count; index++)
        {
            var paper = papers[index];
            var baseId = (!string.IsNullOrWhiteSpace(paper.Keyword) ? paper.Keyword! : paper.Name).Trim();
            if (baseId.Length == 0) baseId = "paper";
            var mediaId = baseId;
            var suffix = 1;
            while (!usedIds.Add(mediaId))
            {
                mediaId = $"{baseId}_{suffix}";
                suffix++;
            }
            var widthMm = double.IsFinite(paper.WidthMm) && paper.WidthMm > 0 ? paper.WidthMm : 210.0;
            var heightMm = double.IsFinite(paper.HeightMm) && paper.HeightMm > 0 ? paper.HeightMm : 297.0;
            var widthMils = Math.Clamp((int)Math.Round(widthMm / 25.4 * 1000.0), 100, 30000);
            var heightMils = Math.Clamp((int)Math.Round(heightMm / 25.4 * 1000.0), 100, 30000);
            var media = new PrintAttributes.MediaSize(mediaId,
                string.IsNullOrWhiteSpace(paper.Name) ? mediaId : paper.Name, widthMils, heightMils);
            builder.AddMediaSize(media, index == defaultIndex);
        }
        builder.SetMinMargins(new PrintAttributes.Margins(0, 0, 0, 0));
        builder.AddResolution(new PrintAttributes.Resolution("300dpi", "300 dpi", 300, 300), true);
        if (printer.SupportsColor)
        {
            builder.SetColorModes((int)PrintColorMode.Color | (int)PrintColorMode.Monochrome,
                (int)PrintColorMode.Color);
        }
        else
        {
            builder.SetColorModes((int)PrintColorMode.Monochrome, (int)PrintColorMode.Monochrome);
        }
        if (printer.CanDuplex)
        {
            builder.SetDuplexModes(DuplexMode.None | DuplexMode.LongEdge | DuplexMode.ShortEdge, DuplexMode.None);
        }
        else
        {
            builder.SetDuplexModes(DuplexMode.None, DuplexMode.None);
        }
        return builder.Build();
    }

    // ------------------------------------------------------------------
    // Print jobs
    // ------------------------------------------------------------------

    private CapturedOptions? CaptureOptions(PrintJobInfo? info)
    {
        if (info == null) return null;
        List<(int Start, int End)>? pages = null;
        try
        {
            var list = info.GetPages();
            if (list != null) pages = list.Select(p => (p.Start, p.End)).ToList();
        }
        catch (Exception) { }
        var attrs = info.Attributes;
        var media = attrs?.GetMediaSize();
        return new CapturedOptions(
            pages,
            media?.Id,
            media?.WidthMils ?? 0,
            media?.HeightMils ?? 0,
            (int)(attrs?.ColorMode ?? PrintColorMode.Color),
            (int)(attrs?.DuplexMode ?? DuplexMode.None),
            Math.Clamp(info.Copies, 1, 99));
    }

    protected override void OnPrintJobQueued(PrintableJob printJob)
    {
        var id = printJob.Id?.ToString();
        if (string.IsNullOrEmpty(id)) return;
        var info = printJob.Info;
        if (info == null)
        {
            try { printJob.Fail(Loc.T("print_failed")); } catch (Exception) { }
            return;
        }
        var local = info.PrinterId?.LocalId;
        if (string.IsNullOrEmpty(local))
        {
            try { printJob.Fail(Loc.T("print_failed")); } catch (Exception) { }
            return;
        }
        var sep = local.IndexOf(Sep, StringComparison.Ordinal);
        var serverId = sep >= 0 ? local[..sep] : "";
        var printerName = sep >= 0 ? local[(sep + 1)..] : "";
        if (serverId.Length == 0 || printerName.Length == 0)
        {
            try { printJob.Fail(Loc.T("print_failed")); } catch (Exception) { }
            return;
        }
        var server = _graph.Servers.GetById(serverId);
        if (server == null)
        {
            try { printJob.Fail("Server not configured"); } catch (Exception) { }
            return;
        }
        if (_tracked.ContainsKey(id)) return;

        _printJobRefs[id] = printJob;
        try { if (printJob.IsQueued) printJob.Start(); } catch (Exception) { }

        var persisted = _store.GetJob(id);
        var fileName = persisted?.FileName ?? PrintServiceMapper.SafeUploadName(info.Label ?? "document");
        var requestId = persisted?.ClientRequestId ?? $"printjob-{serverId}-{id}";
        var tracked = new TrackedJob(id, serverId, printerName, requestId, fileName);
        _tracked[id] = tracked;
        _store.PutJob(new PersistedPrintJob
        {
            PrintJobId = id,
            ServerId = serverId,
            PrinterName = printerName,
            ClientRequestId = requestId,
            BatchId = null,
            FileName = fileName,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        });

        var existingBatch = !string.IsNullOrWhiteSpace(persisted?.BatchId) ? persisted!.BatchId : null;
        if (existingBatch != null)
        {
            tracked.BatchId = existingBatch;
            var api = _graph.ApiFor(server);
            var cts = new CancellationTokenSource();
            tracked.Cts = cts;
            _ = Task.Run(() => FollowBatchLoopAsync(id, server, printerName, existingBatch, api, cts.Token));
            return;
        }

        ParcelFileDescriptor? pfd = null;
        try { pfd = printJob.Document?.Data; } catch (Exception) { }
        if (pfd == null)
        {
            FailTracked(id, Loc.T("share_unsupported_generic"));
            return;
        }
        LaunchProcessing(CaptureOptions(info), tracked, server, pfd);
    }

    protected override void OnRequestCancelPrintJob(PrintableJob printJob)
    {
        var id = printJob.Id?.ToString();
        if (string.IsNullOrEmpty(id)) return;
        _tracked.TryRemove(id, out var tracked);
        var persisted = _store.GetJob(id);
        _printJobRefs.TryRemove(id, out _);
        _store.RemoveJob(id);

        if (tracked != null)
        {
            tracked.CancelRequested = true;
            try { tracked.Cts?.Cancel(); } catch (Exception) { }
            CleanupTemp(tracked.TempDir);
            tracked.TempDir = null;
            var batchId = tracked.BatchId;
            if (!string.IsNullOrWhiteSpace(batchId))
            {
                var server = _graph.Servers.GetById(tracked.ServerId);
                if (server != null)
                {
                    var api = _graph.ApiFor(server);
                    var printerName = tracked.PrinterName;
                    var serverId = server.Id;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await api.CancelJobAsync(printerName, batchId!).ConfigureAwait(false);
                            _graph.Log.Add("cancel_requested",
                                $"Cancellation requested from Android print dialog for '{printerName}'.",
                                printerName, serverId, "printservice");
                        }
                        catch (Exception) { }
                    });
                }
            }
        }
        else if (persisted != null && !string.IsNullOrWhiteSpace(persisted.BatchId))
        {
            var server = _graph.Servers.GetById(persisted.ServerId);
            if (server != null)
            {
                var api = _graph.ApiFor(server);
                var printerName = persisted.PrinterName;
                var batchId = persisted.BatchId!;
                _ = Task.Run(async () =>
                {
                    try { await api.CancelJobAsync(printerName, batchId).ConfigureAwait(false); }
                    catch (Exception) { }
                });
            }
        }
        try { printJob.Cancel(); } catch (Exception) { }
    }

    private void LaunchProcessing(CapturedOptions? options, TrackedJob tracked, ServerConfig server,
        ParcelFileDescriptor pfd)
    {
        var id = tracked.PrintJobId;
        var cts = new CancellationTokenSource();
        tracked.Cts = cts;
        _ = Task.Run(async () =>
        {
            var closed = false;
            var dir = Path.Combine(_cacheDir, "printservice", id);
            tracked.TempDir = dir;
            try
            {
                Directory.CreateDirectory(dir);
                var pdfPath = Path.Combine(dir, "document.pdf");
                using (var input = new ParcelFileDescriptor.AutoCloseInputStream(pfd))
                using (var output = new Java.IO.FileOutputStream(pdfPath))
                {
                    var buffer = new byte[32 * 1024];
                    int read;
                    while ((read = input.Read(buffer)) > 0)
                    {
                        output.Write(buffer, 0, read);
                    }
                }
                closed = true;
                if (new FileInfo(pdfPath).Length == 0) throw new IOException("Empty print document");
                if (tracked.CancelRequested) return;

                var api = _graph.ApiFor(server);
                var caps = await api.GetCapabilitiesAsync(cts.Token).ConfigureAwait(false) ?? Capabilities.Legacy();
                if (new FileInfo(pdfPath).Length > caps.MaxUploadBytes)
                {
                    FailTracked(id, Loc.T("file_too_large", ErrorMessages.FormatBytes(caps.MaxUploadBytes)));
                    return;
                }

                var printer = _graph.Printers.TryGetValue(server.Id, out var cachedPrinters)
                    ? cachedPrinters.FirstOrDefault(p => p.Name == tracked.PrinterName)
                    : null;
                if (printer == null)
                {
                    try
                    {
                        var list = await api.GetPrintersAsync(cts.Token).ConfigureAwait(false);
                        _graph.Printers[server.Id] = list;
                        printer = list.FirstOrDefault(p => p.Name == tracked.PrinterName);
                    }
                    catch (Exception) { }
                }

                var pageString = PrintServiceMapper.PageRangeString(options?.Pages);
                var paperName = PrintServiceMapper.MatchPaperName(printer, options?.MediaId,
                    options?.WidthMils ?? 0, options?.HeightMils ?? 0);
                string? color = null;
                string? duplex = null;
                if (options != null)
                {
                    color = PrintServiceMapper.ColorString(options.ColorMode,
                        (int)PrintColorMode.Color, (int)PrintColorMode.Monochrome);
                    duplex = PrintServiceMapper.DuplexString(options.DuplexMode,
                        (int)DuplexMode.None, (int)DuplexMode.LongEdge, (int)DuplexMode.ShortEdge);
                }
                var copies = Math.Clamp(options?.Copies ?? 1, 1, 99);

                var upload = await api.UploadFileAsync(pdfPath, tracked.FileName, caps.MaxUploadBytes,
                    null, cts.Token).ConfigureAwait(false);
                if (tracked.CancelRequested) return;
                var requestItem = new PrintRequestItem(upload.FileId, pageString, copies, paperName,
                    null, duplex, color);
                var submission = await SubmitWithRetryAsync(api, tracked.PrinterName, requestItem,
                    tracked.ClientRequestId, caps, cts.Token).ConfigureAwait(false);
                if (tracked.CancelRequested)
                {
                    if (!string.IsNullOrWhiteSpace(submission.BatchId))
                    {
                        try { await api.CancelJobAsync(tracked.PrinterName, submission.BatchId!, cts.Token).ConfigureAwait(false); }
                        catch (Exception) { }
                    }
                    return;
                }
                _graph.Log.Add("queued",
                    $"Print service sent '{tracked.FileName}' to '{tracked.PrinterName}'.",
                    tracked.PrinterName, server.Id, "printservice");
                var batchId = submission.BatchId;
                if (string.IsNullOrWhiteSpace(batchId))
                {
                    CompleteLegacyTracked(id);
                    return;
                }
                tracked.BatchId = batchId;
                _store.PutJob(new PersistedPrintJob
                {
                    PrintJobId = tracked.PrintJobId,
                    ServerId = tracked.ServerId,
                    PrinterName = tracked.PrinterName,
                    ClientRequestId = tracked.ClientRequestId,
                    BatchId = batchId,
                    FileName = tracked.FileName,
                    CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                });
                await FollowBatchLoopAsync(id, server, tracked.PrinterName, batchId, api, cts.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (!closed) { try { pfd.Close(); } catch (Exception) { } }
                if (!tracked.CancelRequested) CleanupTracked(id);
            }
            catch (Exception e)
            {
                if (!closed) { try { pfd.Close(); } catch (Exception) { } }
                if (!tracked.CancelRequested)
                {
                    Android.Util.Log.Error(Tag, "Print job processing failed: " + e);
                    FailTracked(id, Loc.T("print_failed") + ": " + ErrorMessages.Describe(e));
                }
            }
        });
    }

    private static async Task<PrintSubmissionResponse> SubmitWithRetryAsync(PrintmanApi api, string printerName,
        PrintRequestItem item, string requestId, Capabilities caps, CancellationToken ct)
    {
        try
        {
            return await api.SubmitPrintAsync(printerName, new[] { item }, requestId, ct).ConfigureAwait(false);
        }
        catch (ApiException e) when (caps.Feature("requestIdempotency") &&
                                     e.Kind is ApiError.Unreachable or ApiError.Timeout)
        {
            await Task.Delay(800, ct).ConfigureAwait(false);
            return await api.SubmitPrintAsync(printerName, new[] { item }, requestId, ct).ConfigureAwait(false);
        }
    }

    private async Task FollowBatchLoopAsync(string id, ServerConfig server, string printerName, string batchId,
        PrintmanApi api, CancellationToken ct)
    {
        var consecutiveErrors = 0;
        while (!ct.IsCancellationRequested)
        {
            if (!_tracked.TryGetValue(id, out var tracked) || tracked.CancelRequested) return;
            BatchStatus? status;
            try
            {
                status = await api.GetBatchStatusAsync(batchId, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                consecutiveErrors++;
                if (consecutiveErrors >= 5)
                {
                    FailTracked(id, Loc.T("print_failed") + ": " + ErrorMessages.Describe(e));
                    return;
                }
                try { await Task.Delay(1000 * consecutiveErrors, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                continue;
            }
            consecutiveErrors = 0;
            if (status == null)
            {
                FailTracked(id, Loc.T("print_failed"));
                return;
            }
            switch (status.State)
            {
                case "completed":
                    CompleteTracked(id);
                    _graph.Log.Add("completed", $"Print job completed on '{printerName}'.", printerName,
                        server.Id, "printservice");
                    return;
                case "failed":
                    FailTracked(id, Loc.T("print_failed") +
                                     (string.IsNullOrWhiteSpace(status.Message) ? "" : ": " + status.Message));
                    return;
                case "canceled":
                    CancelTracked(id);
                    return;
            }
            try { await Task.Delay(1200, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    private void CompleteLegacyTracked(string id)
    {
        if (_printJobRefs.TryGetValue(id, out var job))
        {
            AndroidHelpers.RunOnMain(() =>
            {
                try { if (!job.IsCompleted && !job.IsCancelled && !job.IsFailed) job.Complete(); }
                catch (Exception) { }
            });
        }
        CleanupTracked(id);
    }

    private void CompleteTracked(string id)
    {
        if (_printJobRefs.TryGetValue(id, out var job))
        {
            AndroidHelpers.RunOnMain(() =>
            {
                try { if (!job.IsCompleted && !job.IsCancelled && !job.IsFailed) job.Complete(); }
                catch (Exception) { }
            });
        }
        CleanupTracked(id);
    }

    private void FailTracked(string id, string message)
    {
        if (_printJobRefs.TryGetValue(id, out var job))
        {
            AndroidHelpers.RunOnMain(() =>
            {
                try { if (!job.IsCompleted && !job.IsCancelled && !job.IsFailed) job.Fail(message); }
                catch (Exception) { }
            });
        }
        var persisted = _store.GetJob(id);
        if (persisted != null)
            _graph.Log.Add("error", message, persisted.PrinterName, persisted.ServerId, "printservice");
        CleanupTracked(id);
    }

    private void CancelTracked(string id)
    {
        if (_printJobRefs.TryGetValue(id, out var job))
        {
            AndroidHelpers.RunOnMain(() =>
            {
                try { if (!job.IsCancelled && !job.IsCompleted) job.Cancel(); }
                catch (Exception) { }
            });
        }
        CleanupTracked(id);
    }

    private void CleanupTracked(string id)
    {
        _tracked.TryRemove(id, out var tracked);
        _printJobRefs.TryRemove(id, out _);
        _store.RemoveJob(id);
        CleanupTemp(tracked?.TempDir);
        if (tracked != null) tracked.TempDir = null;
    }

    private static void CleanupTemp(string? dir)
    {
        try
        {
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        catch (Exception) { }
    }

    // ------------------------------------------------------------------
    // Resume after process death
    // ------------------------------------------------------------------

    private void ResumePersistedJobs()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.N) return;
        IList<PrintableJob>? active;
        try { active = ActivePrintJobs; }
        catch (Exception) { return; }
        if (active == null) return;

        var activeIds = new HashSet<string>();
        foreach (var job in active)
        {
            var jobId = job.Id?.ToString();
            if (!string.IsNullOrEmpty(jobId)) activeIds.Add(jobId!);
        }
        foreach (var persisted in _store.LoadJobs())
        {
            if (!activeIds.Contains(persisted.PrintJobId)) _store.RemoveJob(persisted.PrintJobId);
        }

        foreach (var printJob in active)
        {
            var id = printJob.Id?.ToString();
            if (string.IsNullOrEmpty(id) || _tracked.ContainsKey(id!)) continue;
            _printJobRefs[id!] = printJob;
            try { if (printJob.IsQueued) printJob.Start(); } catch (Exception) { }
            var info = printJob.Info;
            if (info == null) continue;
            var local = info.PrinterId?.LocalId;
            if (string.IsNullOrEmpty(local)) continue;
            var sep = local.IndexOf(Sep, StringComparison.Ordinal);
            var serverId = sep >= 0 ? local[..sep] : "";
            var printerName = sep >= 0 ? local[(sep + 1)..] : "";
            var server = _graph.Servers.GetById(serverId);
            if (server == null) continue;
            var persisted = _store.GetJob(id!);
            var fileName = persisted?.FileName ?? PrintServiceMapper.SafeUploadName(info.Label ?? "document");
            var requestId = persisted?.ClientRequestId ?? $"printjob-{serverId}-{id}";
            var tracked = new TrackedJob(id!, serverId, printerName, requestId, fileName);
            _tracked[id!] = tracked;

            var batchId = !string.IsNullOrWhiteSpace(persisted?.BatchId) ? persisted!.BatchId : null;
            if (batchId != null)
            {
                tracked.BatchId = batchId;
                var api = _graph.ApiFor(server);
                var cts = new CancellationTokenSource();
                tracked.Cts = cts;
                _ = Task.Run(() => FollowBatchLoopAsync(id!, server, printerName, batchId, api, cts.Token));
            }
            else
            {
                _store.PutJob(new PersistedPrintJob
                {
                    PrintJobId = id!,
                    ServerId = serverId,
                    PrinterName = printerName,
                    ClientRequestId = requestId,
                    BatchId = null,
                    FileName = fileName,
                    CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                });
                ParcelFileDescriptor? pfd = null;
                try { pfd = printJob.Document?.Data; } catch (Exception) { }
                if (pfd == null) FailTracked(id!, Loc.T("print_failed"));
                else LaunchProcessing(CaptureOptions(info), tracked, server, pfd);
            }
        }
    }
}
