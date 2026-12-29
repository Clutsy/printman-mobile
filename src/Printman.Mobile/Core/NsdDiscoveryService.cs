using System.Text;
using Android.Content;
using Android.Net.Nsd;

namespace Printman.Mobile.Core;

/// <summary>
/// Finds nearby Printman servers with Android network service discovery (mDNS / DNS-SD).
/// Printman Desktop and the Printman server advertise their shared printers as _ipp._tcp
/// with a Printman "ty" and an "adminurl" that points to the web API.
/// </summary>
public sealed class NsdDiscoveryService
{
    private readonly Context _context;
    private readonly object _lock = new();
    private readonly Queue<NsdServiceInfo> _pending = new();
    private readonly HashSet<string> _seenServices = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seenUrls = new(StringComparer.OrdinalIgnoreCase);
    private NsdManager? _manager;
    private DiscoveryListener? _discoveryListener;
    private ResolveListener? _resolveListener;
    private bool _started;
    private bool _stopped;
    private bool _resolving;
    private int _resolveBudget = 24;

    public event Action<DiscoveredPrintmanServer>? ServerFound;
    public event Action? Finished;

    public NsdDiscoveryService(Context context)
    {
        _context = context.ApplicationContext ?? context;
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_started || _stopped) return;
            _started = true;
        }
        try
        {
            _manager = _context.GetSystemService(Context.NsdService) as NsdManager
                       ?? throw new InvalidOperationException("Network service discovery is not available.");
            _discoveryListener = new DiscoveryListener(this);
            _resolveListener = new ResolveListener(this);
            _manager.DiscoverServices(PrintmanNsdParser.IppServiceType, NsdProtocol.DnsSd, _discoveryListener);
        }
        catch (Exception)
        {
            lock (_lock)
            {
                _started = false;
                _stopped = true;
            }
            Finished?.Invoke();
        }
    }

    public void Stop()
    {
        NsdManager? manager;
        DiscoveryListener? discovery;
        lock (_lock)
        {
            if (_stopped) return;
            _stopped = true;
            _pending.Clear();
            manager = _manager;
            discovery = _discoveryListener;
            _manager = null;
            _discoveryListener = null;
            _resolveListener = null;
        }
        if (manager != null && discovery != null)
        {
            try { manager.StopServiceDiscovery(discovery); } catch (Exception) { }
        }
        Finished?.Invoke();
    }

    public void Dispose() => Stop();

    internal void HandleServiceFound(NsdServiceInfo? info)
    {
        if (info == null) return;
        lock (_lock)
        {
            if (_stopped) return;
            var name = info.ServiceName ?? "";
            if (name.Length == 0 || !_seenServices.Add(name)) return;
            if (_resolveBudget <= 0 || _pending.Count >= 64) return;
            _pending.Enqueue(info);
        }
        Pump();
    }

    internal void HandleDiscoveryFailed()
    {
        lock (_lock)
        {
            if (_stopped) return;
            _started = false;
            _stopped = true;
            _pending.Clear();
        }
        Finished?.Invoke();
    }

    internal void HandleResolveFailed()
    {
        lock (_lock)
        {
            _resolving = false;
            if (_stopped) return;
        }
        Pump();
    }

    internal void HandleServiceResolved(NsdServiceInfo? info)
    {
        DiscoveredPrintmanServer? server = null;
        if (info != null)
        {
            try
            {
                var txt = ReadTxt(info);
                var host = info.Host?.HostAddress;
                server = PrintmanNsdParser.FromTxt(txt, host, info.ServiceName);
            }
            catch (Exception)
            {
                server = null;
            }
        }

        var isNew = false;
        lock (_lock)
        {
            _resolving = false;
            if (_stopped) return;
            if (server != null) isNew = _seenUrls.Add(server.Url);
        }
        if (isNew && server != null)
        {
            try { ServerFound?.Invoke(server); } catch (Exception) { }
        }
        Pump();
    }

    private void Pump()
    {
        while (true)
        {
            NsdServiceInfo next;
            NsdManager? manager;
            ResolveListener? listener;
            lock (_lock)
            {
                if (_stopped || _resolving || _pending.Count == 0) return;
                if (_resolveBudget <= 0)
                {
                    _pending.Clear();
                    return;
                }
                manager = _manager;
                listener = _resolveListener;
                if (manager == null || listener == null) return;
                _resolveBudget--;
                next = _pending.Dequeue();
                _resolving = true;
            }
            try
            {
                manager.ResolveService(next, listener);
                return;
            }
            catch (Exception)
            {
                lock (_lock)
                {
                    _resolving = false;
                    if (_stopped) return;
                }
            }
        }
    }

    private static Dictionary<string, string> ReadTxt(NsdServiceInfo info)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var attributes = info.Attributes;
        if (attributes == null) return result;
        foreach (var pair in attributes)
        {
            var value = "";
            try
            {
                if (pair.Value != null) value = Encoding.UTF8.GetString(pair.Value);
            }
            catch (Exception)
            {
                value = "";
            }
            result[pair.Key] = value;
        }
        return result;
    }

    private sealed class DiscoveryListener : Java.Lang.Object, NsdManager.IDiscoveryListener
    {
        private readonly NsdDiscoveryService _owner;

        public DiscoveryListener(NsdDiscoveryService owner) => _owner = owner;

        public void OnDiscoveryStarted(string? regType) { }

        public void OnDiscoveryStopped(string? regType) { }

        public void OnServiceFound(NsdServiceInfo? serviceInfo) => _owner.HandleServiceFound(serviceInfo);

        public void OnServiceLost(NsdServiceInfo? serviceInfo) { }

        public void OnStartDiscoveryFailed(string? serviceType, NsdFailure errorCode) => _owner.HandleDiscoveryFailed();

        public void OnStopDiscoveryFailed(string? serviceType, NsdFailure errorCode) { }
    }

    private sealed class ResolveListener : Java.Lang.Object, NsdManager.IResolveListener
    {
        private readonly NsdDiscoveryService _owner;

        public ResolveListener(NsdDiscoveryService owner) => _owner = owner;

        public void OnResolveFailed(NsdServiceInfo? serviceInfo, NsdFailure errorCode) => _owner.HandleResolveFailed();

        public void OnServiceResolved(NsdServiceInfo? serviceInfo) => _owner.HandleServiceResolved(serviceInfo);

        public void OnResolutionStopped(NsdServiceInfo? serviceInfo) { }
    }
}
