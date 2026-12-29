using System.Collections.Concurrent;
using Android.Content;

namespace Printman.Mobile.Core;

public sealed record SharedInput(Android.Net.Uri Uri, string? MimeType);

public sealed class AppGraph
{
    public Context Context { get; }
    public ServerRepository Servers { get; }
    public SettingsRepository Settings { get; }
    public ActivityLogRepository Log { get; }
    public FileStager FileStager { get; }
    public PrintServiceStore PrintServiceStore { get; }
    public EventStreamManager Events { get; }
    public ConcurrentDictionary<string, Capabilities> Capabilities { get; } = new();
    public ConcurrentDictionary<string, List<Printer>> Printers { get; } = new();

    private readonly object _apiLock = new();
    private readonly Dictionary<string, PrintmanApi> _apiCache = new();
    private readonly object _shareLock = new();
    private readonly List<SharedInput> _pendingShareUris = new();
    private string? _pendingShareText;
    private string? _pendingPairing;

    public bool OpenPrintServiceSettingsRequested { get; set; }

    public AppGraph(Context context)
    {
        Context = context.ApplicationContext ?? context;
        Servers = new ServerRepository(Context);
        Settings = new SettingsRepository(Context);
        Log = new ActivityLogRepository(Context);
        FileStager = new FileStager(Context);
        PrintServiceStore = new PrintServiceStore(Context);
        Events = new EventStreamManager(this);
    }

    public PrintmanApi ApiFor(ServerConfig server)
    {
        lock (_apiLock)
        {
            if (_apiCache.TryGetValue(server.Id, out var existing))
            {
                existing.UpdateConfig(server);
                return existing;
            }
            var api = new PrintmanApi(server);
            _apiCache[server.Id] = api;
            return api;
        }
    }

    public PrintmanApi? ApiForId(string? serverId)
    {
        if (string.IsNullOrWhiteSpace(serverId)) return null;
        var server = Servers.GetById(serverId);
        return server == null ? null : ApiFor(server);
    }

    public Capabilities CapabilitiesFor(string serverId) =>
        Capabilities.TryGetValue(serverId, out var caps) ? caps : Core.Capabilities.Legacy();

    public void ClearServerCache(string serverId)
    {
        Capabilities.TryRemove(serverId, out _);
        Printers.TryRemove(serverId, out _);
        lock (_apiLock)
        {
            if (_apiCache.Remove(serverId, out var api)) api.Dispose();
        }
    }

    public void AddShare(Android.Net.Uri uri, string? mimeType)
    {
        lock (_shareLock) _pendingShareUris.Add(new SharedInput(uri, mimeType));
    }

    public void AddShareText(string text)
    {
        lock (_shareLock) _pendingShareText = text;
    }

    public void SetPendingPairing(string raw)
    {
        lock (_shareLock) _pendingPairing = raw;
    }

    public string? ConsumePendingPairing()
    {
        lock (_shareLock)
        {
            var value = _pendingPairing;
            _pendingPairing = null;
            return value;
        }
    }

    public (List<SharedInput> Inputs, string? Text) TakeShares()
    {
        lock (_shareLock)
        {
            var copy = _pendingShareUris.ToList();
            _pendingShareUris.Clear();
            var text = _pendingShareText;
            _pendingShareText = null;
            return (copy, text);
        }
    }
}

public sealed class EventStreamManager
{
    private readonly AppGraph _graph;
    private readonly object _lock = new();
    private readonly Dictionary<string, long> _recent = new();
    private readonly object _recentLock = new();
    private string? _desiredServerId;
    private bool _active;
    private CancellationTokenSource? _cts;
    private string? _streamingServerId;
    private int _generation;
    private volatile bool _connected;
    private string? _serverId;

    public event Action? Changed;
    public event Action<string, PrintEvent>? ServerEvent;

    public bool Connected => _connected;
    public string? ServerId => _serverId;

    public EventStreamManager(AppGraph graph)
    {
        _graph = graph;
    }

    public void SelectServer(string? id)
    {
        lock (_lock)
        {
            _desiredServerId = id;
            if (_active && (_streamingServerId != id || _cts == null)) StartLocked();
        }
    }

    public void SetActive(bool activeNow)
    {
        lock (_lock)
        {
            _active = activeNow;
            if (activeNow)
            {
                if (_streamingServerId != _desiredServerId || _cts == null) StartLocked();
            }
            else
            {
                StopLocked();
            }
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _active = false;
            StopLocked();
        }
    }

    private void StopLocked()
    {
        _generation++;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _streamingServerId = null;
        _connected = false;
        Changed?.Invoke();
    }

    private void StartLocked()
    {
        _generation++;
        var gen = _generation;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _connected = false;
        var id = _desiredServerId;
        _serverId = id;
        _streamingServerId = id;
        Changed?.Invoke();
        if (id == null) return;
        var api = _graph.ApiForId(id);
        if (api == null) return;

        var cts = new CancellationTokenSource();
        _cts = cts;
        _ = Task.Run(async () =>
        {
            var client = new SseClient(api);
            await client.StreamAsync(
                connected =>
                {
                    lock (_lock)
                    {
                        if (gen != _generation) return;
                        _connected = connected;
                    }
                    Changed?.Invoke();
                },
                ev =>
                {
                    lock (_lock)
                    {
                        if (gen != _generation || !_active) return;
                    }
                    HandleEvent(id, ev);
                },
                cts.Token).ConfigureAwait(false);
        });
    }

    private void HandleEvent(string serverId, PrintEvent ev)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_recentLock)
        {
            if (!string.IsNullOrWhiteSpace(ev.Id))
            {
                if (_recent.TryGetValue(ev.Id!, out var seen) && now - seen < 60_000) return;
                _recent[ev.Id!] = now;
            }
            if (_recent.Count > 100)
            {
                foreach (var key in _recent.Where(kv => now - kv.Value > 60_000).Select(kv => kv.Key).ToList())
                    _recent.Remove(key);
            }
        }
        _graph.Log.Add(ev.Type, ev.Message, ev.Printer, serverId, "server");
        ServerEvent?.Invoke(serverId, ev);
    }
}
