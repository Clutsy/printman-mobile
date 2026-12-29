using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Printman.Mobile.Core;

namespace Printman.Mobile.UI;

public sealed class QueueTab : UserControl, ITabHost
{
    private readonly MainView _shell;
    private readonly AppGraph _graph;

    private List<ServerConfig> _servers = new();
    private ServerConfig? _activeServer;
    private PrintmanApi? _activeApi;
    private IReadOnlyList<QueueSnapshot> _lastQueues = Array.Empty<QueueSnapshot>();
    private bool _queuesLoaded;
    private bool _refreshing;
    private bool _visible;
    private int _generation;
    private CancellationTokenSource? _pollCts;
    private CancellationTokenSource? _debounceCts;

    private Selector<string>? _serverSelector;
    private Grid? _serverRow;
    private Border? _emptyCard;
    private TextBlock? _emptyTitle, _emptyHint, _liveText;
    private StackPanel? _listContainer;

    public QueueTab(MainView shell, AppGraph graph)
    {
        _shell = shell;
        _graph = graph;
        _graph.Events.Changed += HandleEventsChanged;
        _graph.Events.ServerEvent += HandleServerEvent;
        Rebuild();
    }

    public void OnShown()
    {
        _visible = true;
        ReloadServers();
        _ = RefreshAsync(false);
        StartPolling();
    }

    public void OnHidden()
    {
        _visible = false;
        StopPolling();
        CancelDebounce();
    }

    public void OnExternalServerChange()
    {
        if (_visible) ReloadServers();
    }

    private void HandleEventsChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            UpdateLiveText();
            if (_visible && _graph.Events.Connected && _graph.Events.ServerId == _activeServer?.Id)
                _ = RefreshAsync(false);
        });
    }

    private void HandleServerEvent(string serverId, PrintEvent ev)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_visible && serverId == _activeServer?.Id) ScheduleRefresh();
        });
    }

    // ------------------------------------------------------------------
    // UI
    // ------------------------------------------------------------------

    public void Rebuild()
    {
        var p = AppTheme.P;
        _serverSelector = null;
        _serverRow = null;
        _emptyCard = null;
        _emptyTitle = _emptyHint = _liveText = null;
        _listContainer = null;

        var content = Ui.V(12);
        content.Margin = new Thickness(16, 14, 16, 24);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(Ui.Title(Loc.T("queue_title")));
        _liveText = Ui.Muted("");
        _liveText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_liveText, 1);
        header.Children.Add(_liveText);
        content.Children.Add(header);

        _serverSelector = new Selector<string>();
        _serverSelector.SelectionChanged += id => { if (id != null) OnServerSelected(id); };
        var refreshButton = Ui.IconButton("refresh", Loc.T("refresh"), p.BrandPrimary, () => _ = RefreshAsync(true));
        refreshButton.Margin = new Thickness(8, 0, 0, 0);
        _serverRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        _serverRow.Children.Add(_serverSelector);
        Grid.SetColumn(refreshButton, 1);
        _serverRow.Children.Add(refreshButton);
        content.Children.Add(_serverRow);

        var emptyStack = Ui.V(8);
        emptyStack.Children.Add(Ui.Icon("queue", 48, p.BrandPrimary));
        _emptyTitle = Ui.Section("", centered: true);
        emptyStack.Children.Add(_emptyTitle);
        _emptyHint = Ui.Muted("", centered: true);
        emptyStack.Children.Add(_emptyHint);
        _emptyCard = Ui.Card(emptyStack, 20);
        content.Children.Add(_emptyCard);

        _listContainer = Ui.V(12);
        content.Children.Add(_listContainer);

        Content = new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        RefreshFromState();
    }

    private void RefreshFromState()
    {
        if (_serverRow != null) _serverRow.IsVisible = _servers.Count > 0;
        _serverSelector?.SetItems(_servers.Select(s => (Value: (string?)s.Id, Label: ServerLabel(s))).ToList(), _activeServer?.Id);
        if (_servers.Count == 0)
        {
            ShowEmpty(Loc.T("no_server_queue"), Loc.T("queue_empty_hint"));
        }
        else if (_queuesLoaded)
        {
            RenderQueues(_lastQueues);
        }
        else
        {
            ShowEmpty(Loc.T("loading"), Loc.T("queue_empty_hint"));
        }
        UpdateLiveText();
    }

    private static string ServerLabel(ServerConfig server)
    {
        if (!string.IsNullOrWhiteSpace(server.Name)) return server.Name;
        return Uri.TryCreate(server.Url, UriKind.Absolute, out var uri) ? uri.Host : server.Url;
    }

    private void ShowEmpty(string title, string hint)
    {
        if (_listContainer != null) _listContainer.Children.Clear();
        if (_emptyCard != null) _emptyCard.IsVisible = true;
        if (_emptyTitle != null) _emptyTitle.Text = title;
        if (_emptyHint != null) _emptyHint.Text = hint;
    }

    private void ReloadServers()
    {
        var fresh = _graph.Servers.All();
        _servers = fresh;
        if (fresh.Count == 0)
        {
            _activeServer = null;
            _activeApi = null;
            _generation++;
            _refreshing = false;
            _queuesLoaded = false;
            _lastQueues = Array.Empty<QueueSnapshot>();
            if (_serverRow != null) _serverRow.IsVisible = false;
            _serverSelector?.SetItems(new List<(string? Value, string Label)>(), null);
            ShowEmpty(Loc.T("no_server_queue"), Loc.T("queue_empty_hint"));
            UpdateLiveText();
            return;
        }
        if (_serverRow != null) _serverRow.IsVisible = true;
        var previousId = _activeServer?.Id;
        var desiredId = previousId != null && fresh.Any(s => s.Id == previousId)
            ? previousId
            : (_graph.Servers.DefaultServer()?.Id ?? fresh[0].Id);
        _serverSelector?.SetItems(fresh.Select(s => (Value: (string?)s.Id, Label: ServerLabel(s))).ToList(), desiredId);
        OnServerSelected(desiredId);
    }

    private void OnServerSelected(string id)
    {
        var server = _servers.FirstOrDefault(s => s.Id == id);
        if (server == null) return;
        if (_activeServer?.Id == server.Id && _activeApi != null)
        {
            _activeServer = server;
            _graph.Events.SelectServer(server.Id);
            return;
        }
        _generation++;
        _refreshing = false;
        _queuesLoaded = false;
        _lastQueues = Array.Empty<QueueSnapshot>();
        ShowEmpty(Loc.T("loading"), Loc.T("queue_empty_hint"));
        _activeServer = server;
        _activeApi = _graph.ApiFor(server);
        _graph.Events.SelectServer(server.Id);
        UpdateLiveText();
        _ = RefreshAsync(false);
    }

    private void StartPolling()
    {
        StopPolling();
        var cts = new CancellationTokenSource();
        _pollCts = cts;
        _ = PollLoopAsync(cts.Token);
    }

    private void StopPolling()
    {
        try { _pollCts?.Cancel(); } catch (Exception) { }
        _pollCts = null;
    }

    private void CancelDebounce()
    {
        try { _debounceCts?.Cancel(); } catch (Exception) { }
        _debounceCts = null;
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(8000, ct).ConfigureAwait(true);
                var server = _activeServer;
                if (server == null) continue;
                // Live server events (SSE) already refresh the queue. Poll only as a fallback.
                var live = _graph.Events.Connected && _graph.Events.ServerId == server.Id;
                if (!live) await RefreshAsync(false).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ScheduleRefresh()
    {
        if (!_visible) return;
        CancelDebounce();
        var cts = new CancellationTokenSource();
        _debounceCts = cts;
        _ = DebouncedRefreshAsync(cts.Token);
    }

    private async Task DebouncedRefreshAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(500, ct).ConfigureAwait(true);
            if (_visible && !ct.IsCancellationRequested) await RefreshAsync(false).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void UpdateLiveText()
    {
        if (_liveText == null) return;
        var server = _activeServer;
        if (server == null)
        {
            _liveText.Text = "";
            return;
        }
        var live = _graph.Events.Connected && _graph.Events.ServerId == server.Id;
        _liveText.Foreground = AppTheme.P.OnSurfaceVariant;
        _liveText.Text = Loc.T(live ? "live_connected" : "live_polling");
    }

    private async Task RefreshAsync(bool showError)
    {
        var server = _activeServer;
        var api = _activeApi;
        if (server == null || api == null || _refreshing) return;
        _refreshing = true;
        var gen = _generation;
        try
        {
            var useAllQueues = _graph.CapabilitiesFor(server.Id).Feature("allQueues");
            var cachedPrinters = _graph.Printers.TryGetValue(server.Id, out var cached) ? cached : null;
            var partial = new List<QueueSnapshot>();
            var partialLock = new object();
            var queues = await Task.Run(async () =>
            {
                IReadOnlyList<string>? known = cachedPrinters
                    ?.OrderByDescending(pr => pr.IsDefault)
                    .Select(pr => pr.Name)
                    .ToList();
                if (!useAllQueues && (known == null || known.Count == 0))
                {
                    var fetched = await api.GetPrintersAsync().ConfigureAwait(false);
                    _graph.Printers[server.Id] = fetched;
                    known = fetched.OrderByDescending(pr => pr.IsDefault).Select(pr => pr.Name).ToList();
                }
                // Render each queue as soon as it arrives on legacy servers, where every
                // printer status can take a few seconds.
                return await api.GetAllQueuesAsync(useAllQueues, known, default, snapshot =>
                {
                    lock (partialLock) partial.Add(snapshot);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (gen != _generation) return;
                        List<QueueSnapshot> current;
                        lock (partialLock) current = partial.ToList();
                        RenderQueues(current);
                    });
                }).ConfigureAwait(false);
            }).ConfigureAwait(true);
            if (gen != _generation) return;
            RenderQueues(queues);
            if (_liveText != null) _liveText.Foreground = AppTheme.P.OnSurfaceVariant;
            UpdateLiveText();
        }
        catch (Exception e)
        {
            if (gen == _generation && showError && _liveText != null)
            {
                _liveText.Foreground = AppTheme.P.StatusError;
                _liveText.Text = Loc.T("refresh_failed", ErrorMessages.Describe(e));
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private static (string Key, IBrush Color) FriendlyPrinterStatus(PrinterStatusKind kind) => kind switch
    {
        PrinterStatusKind.Ready => ("status_ready", AppTheme.P.StatusSuccess),
        PrinterStatusKind.Offline => ("status_offline", AppTheme.P.StatusError),
        PrinterStatusKind.Error => ("status_error", AppTheme.P.StatusError),
        PrinterStatusKind.PaperJam => ("status_paper_jam", AppTheme.P.StatusWarning),
        PrinterStatusKind.OutOfPaper => ("status_out_of_paper", AppTheme.P.StatusWarning),
        PrinterStatusKind.Paused => ("status_paused", AppTheme.P.StatusWarning),
        PrinterStatusKind.Busy => ("status_busy", AppTheme.P.StatusWarning),
        PrinterStatusKind.DoorOpen => ("status_door_open", AppTheme.P.StatusWarning),
        _ => ("status_ready", AppTheme.P.StatusSuccess),
    };

    private static (string Key, IBrush Color) FriendlyJobStatus(JobStatusKind kind) => kind switch
    {
        JobStatusKind.Completed => ("job_status_completed", AppTheme.P.StatusSuccess),
        JobStatusKind.Error => ("job_status_error", AppTheme.P.StatusError),
        JobStatusKind.PaperJam => ("job_status_paper_jam", AppTheme.P.StatusError),
        JobStatusKind.PaperOut => ("job_status_paper_out", AppTheme.P.StatusError),
        JobStatusKind.Offline => ("job_status_offline", AppTheme.P.StatusError),
        JobStatusKind.Printing => ("job_status_printing", AppTheme.P.BrandPrimary),
        JobStatusKind.Spooling => ("job_status_spooling", AppTheme.P.BrandPrimary),
        JobStatusKind.Paused => ("job_status_paused", AppTheme.P.StatusWarning),
        JobStatusKind.Queued => ("job_status_queued", AppTheme.P.StatusNeutral),
        JobStatusKind.Deleting => ("job_status_deleting", AppTheme.P.StatusNeutral),
        _ => ("job_status_unknown", AppTheme.P.StatusNeutral),
    };

    private void RenderQueues(IReadOnlyList<QueueSnapshot> queues)
    {
        if (_listContainer == null) return;
        _lastQueues = queues;
        _queuesLoaded = true;
        _listContainer.Children.Clear();
        if (queues.Count == 0)
        {
            ShowEmpty(Loc.T("no_printers_queue"), "");
            return;
        }
        if (_emptyCard != null) _emptyCard.IsVisible = false;
        var p = AppTheme.P;
        foreach (var queue in queues)
        {
            var printerName = queue.Printer ?? queue.Jobs.FirstOrDefault()?.PrinterName ?? "Printer";
            var stack = Ui.V(10);
            var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var titleStack = Ui.V(2);
            titleStack.Children.Add(Ui.Text(printerName, 15, p.OnSurface, FontWeight.Bold, wrap: false));
            var detailText = Ui.Muted("");
            titleStack.Children.Add(detailText);
            head.Children.Add(titleStack);
            var badge = new BadgeView { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(badge, 1);
            head.Children.Add(badge);
            if (queue.Status != null)
            {
                var (labelKey, color) = FriendlyPrinterStatus(queue.Status.Kind);
                var label = Loc.T(labelKey);
                badge.Set(label, color);
                var detail = !string.IsNullOrWhiteSpace(queue.Status.StatusText) &&
                             !queue.Status.StatusText.Equals(label, StringComparison.OrdinalIgnoreCase)
                    ? queue.Status.StatusText
                    : "";
                detailText.Text = detail;
                detailText.IsVisible = detail.Length > 0;
            }
            else
            {
                badge.IsVisible = false;
                detailText.IsVisible = false;
            }
            stack.Children.Add(head);

            if (queue.Jobs.Count == 0)
            {
                stack.Children.Add(Ui.Muted(Loc.T("queue_empty")));
            }
            else
            {
                foreach (var job in queue.Jobs)
                {
                    var jobStack = Ui.V(6);
                    var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                    top.Children.Add(Ui.Text(job.DocumentName, 14, p.OnSurface, FontWeight.SemiBold, wrap: false));
                    if (job.CanCancel)
                    {
                        var cancelButton = Ui.IconButton("cancel", Loc.T("cancel"), p.StatusError,
                            () => _ = CancelJobAsync(printerName, job.CancelTarget));
                        Grid.SetColumn(cancelButton, 1);
                        top.Children.Add(cancelButton);
                    }
                    jobStack.Children.Add(top);
                    var badges = Ui.H(6);
                    var (jobKey, jobColor) = FriendlyJobStatus(job.StatusKind);
                    var jobBadge = new BadgeView();
                    jobBadge.Set(Loc.T(jobKey), jobColor);
                    badges.Children.Add(jobBadge);
                    var sourceBadge = new BadgeView();
                    sourceBadge.Set(Loc.T(job.IsPipeline ? "pipeline_badge" : "spooler_badge"),
                        job.IsPipeline ? p.BrandPrimary : p.LaneWeb);
                    badges.Children.Add(sourceBadge);
                    jobStack.Children.Add(badges);
                    var pagesText = job.TotalPages > 0
                        ? Loc.T("pages_progress", job.PagesPrinted, job.TotalPages)
                        : job.PagesPrinted > 0
                            ? Loc.T("pages_progress_unknown", job.PagesPrinted)
                            : job.StatusDescription;
                    jobStack.Children.Add(Ui.Muted(pagesText));
                    stack.Children.Add(Ui.RowBox(jobStack));
                }
            }

            var purge = Ui.Button(Loc.T("purge_queue"), () => _ = ConfirmPurgeAsync(printerName),
                Ui.ButtonKind.Outlined, "delete", enabled: queue.Jobs.Count > 0);
            purge.HorizontalAlignment = HorizontalAlignment.Right;
            stack.Children.Add(purge);
            _listContainer.Children.Add(Ui.Card(stack));
        }
    }

    private async Task CancelJobAsync(string printerName, string cancelTarget)
    {
        var api = _activeApi;
        var server = _activeServer;
        if (api == null || server == null) return;
        try
        {
            await Task.Run(() => api.CancelJobAsync(printerName, cancelTarget)).ConfigureAwait(true);
            _shell.Toast(Loc.T("job_canceled"));
            _graph.Log.Add("cancel_requested", $"Cancellation requested for job {cancelTarget}.", printerName, server.Id, "app");
            await RefreshAsync(false).ConfigureAwait(true);
        }
        catch (Exception e)
        {
            _shell.Toast(Loc.T("job_cancel_failed"));
            _graph.Log.Add("error", "Cancel failed: " + ErrorMessages.Describe(e), printerName, server.Id, "app");
        }
    }

    private async Task ConfirmPurgeAsync(string printerName)
    {
        var ok = await _shell.ShowConfirmAsync(Loc.T("purge_confirm_title"),
            Loc.T("purge_confirm_message", printerName), Loc.T("purge_queue"));
        if (ok) await PurgeQueueAsync(printerName).ConfigureAwait(true);
    }

    private async Task PurgeQueueAsync(string printerName)
    {
        var api = _activeApi;
        var server = _activeServer;
        if (api == null || server == null) return;
        try
        {
            await Task.Run(() => api.PurgeQueueAsync(printerName)).ConfigureAwait(true);
            _shell.Toast(Loc.T("purge_success"));
            _graph.Log.Add("purged", $"Queue purged for '{printerName}'.", printerName, server.Id, "app");
            await RefreshAsync(false).ConfigureAwait(true);
        }
        catch (Exception e)
        {
            _shell.Toast(ErrorMessages.Describe(e));
        }
    }
}
