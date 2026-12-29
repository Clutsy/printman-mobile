using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Printman.Mobile.Core;
using Printman.Mobile.Print;

namespace Printman.Mobile.UI;

public sealed class PrintServiceSettingsOverlay : UserControl, ISafeAware, IDisposable
{
    private sealed record ServerPrinters(ServerConfig Server, List<Printer>? Printers, Exception? Error);

    private readonly MainView _shell;
    private readonly AppGraph _graph;
    private readonly Border _root;
    private readonly TextBlock _statusText;
    private readonly StackPanel _contentContainer;
    private readonly TapControl _refreshButton;
    private CancellationTokenSource? _loadCts;
    private bool _closed;

    public PrintServiceSettingsOverlay(MainView shell, AppGraph graph)
    {
        _shell = shell;
        _graph = graph;
        var p = AppTheme.P;

        var title = Ui.Text(Loc.T("print_service_service_title"), 20, p.OnSurface, FontWeight.Bold, wrap: false);
        title.VerticalAlignment = VerticalAlignment.Center;
        var back = Ui.IconButton("chevron_left", Loc.T("cancel"), p.OnSurface, () => _shell.CloseOverlay(this));
        back.Margin = new Thickness(4, 0, 4, 0);
        var topGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        topGrid.Children.Add(back);
        Grid.SetColumn(title, 1);
        topGrid.Children.Add(title);
        var topBar = new Border { Background = p.Surface, Height = 56, Padding = new Thickness(8, 0, 16, 0), Child = topGrid };

        var content = Ui.V(10);
        content.Margin = new Thickness(16, 14, 16, 24);
        content.Children.Add(Ui.Muted(Loc.T("print_service_settings_info")));

        var openApp = Ui.Button(Loc.T("open_app"), () =>
        {
            _shell.CloseOverlay(this);
            _shell.SwitchTab(TabKind.Print);
        }, Ui.ButtonKind.Primary, "print", stretch: true);
        content.Children.Add(openApp);
        var addServer = Ui.Button(Loc.T("print_service_add_server"), () => _shell.OpenServerEdit(null),
            Ui.ButtonKind.Tonal, "add", stretch: true);
        content.Children.Add(addServer);
        _refreshButton = Ui.Button(Loc.T("print_service_refresh"), () =>
        {
            PrintmanPrintService.RefreshDiscoveryNow();
            _ = RefreshAsync(true);
        }, Ui.ButtonKind.Outlined, "refresh", stretch: true);
        content.Children.Add(_refreshButton);
        _statusText = Ui.Muted("");
        content.Children.Add(_statusText);
        content.Children.Add(Ui.Section(Loc.T("print_service_printers_title")));
        content.Children.Add(Ui.Muted(Loc.T("print_service_discovery_hint")));
        _contentContainer = Ui.V(8);
        content.Children.Add(_contentContainer);

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var topWrap = new StackPanel { Children = { topBar, Ui.Line(p.OutlineSoft) } };
        grid.Children.Add(topWrap);
        var scroll = new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Grid.SetRow(scroll, 1);
        grid.Children.Add(scroll);

        _root = new Border { Background = p.Background, Child = grid };
        Content = _root;
    }

    public void SetSafeArea(Thickness safe)
    {
        _root.Padding = new Thickness(0, safe.Top, 0, safe.Bottom);
    }

    public void Dispose()
    {
        _closed = true;
        try { _loadCts?.Cancel(); } catch (Exception) { }
    }

    public async Task ReloadAsync()
    {
        if (_closed) return;
        PrintmanPrintService.RefreshDiscoveryNow();
        await RefreshAsync(false).ConfigureAwait(true);
    }

    private async Task RefreshAsync(bool showStatus)
    {
        if (_closed) return;
        try { _loadCts?.Cancel(); } catch (Exception) { }
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var servers = _graph.Servers.All();
        if (showStatus)
        {
            _refreshButton.SetEnabled(false);
            if (_statusText != null)
            {
                _statusText.Foreground = AppTheme.P.OnSurfaceVariant;
                _statusText.Text = Loc.T("print_service_refreshing");
            }
        }
        try
        {
            var results = new List<ServerPrinters>();
            if (servers.Count > 0)
            {
                var tasks = servers.Select(server => Task.Run(async () =>
                {
                    var api = _graph.ApiFor(server);
                    try
                    {
                        var printers = await api.GetPrintersAsync(cts.Token).ConfigureAwait(false);
                        return new ServerPrinters(server, printers, null);
                    }
                    catch (OperationCanceledException) when (cts.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception e)
                    {
                        return new ServerPrinters(server, null, e);
                    }
                }, cts.Token)).ToList();
                var all = await Task.WhenAll(tasks).ConfigureAwait(true);
                results.AddRange(all);
            }
            if (_closed || cts.IsCancellationRequested) return;
            Render(results);
            if (showStatus && _statusText != null)
            {
                var allReachable = results.All(r => r.Printers != null);
                _statusText.Foreground = allReachable ? AppTheme.P.StatusSuccess : AppTheme.P.StatusError;
                _statusText.Text = Loc.T(allReachable ? "print_service_refresh_done" : "server_unreachable_short");
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (showStatus && _statusText != null && !_closed)
            {
                _statusText.Foreground = AppTheme.P.StatusError;
                _statusText.Text = ErrorMessages.Describe(e);
            }
        }
        finally
        {
            if (!_closed && ReferenceEquals(_loadCts, cts)) _refreshButton.SetEnabled(true);
        }
    }

    private void Render(List<ServerPrinters> results)
    {
        var p = AppTheme.P;
        _contentContainer.Children.Clear();
        if (results.Count == 0)
        {
            var empty = Ui.Muted(Loc.T("print_service_no_servers"));
            empty.Margin = new Thickness(0, 4);
            _contentContainer.Children.Add(empty);
            return;
        }
        var totalPrinters = 0;
        foreach (var item in results)
        {
            var server = item.Server;
            var serverLabel = string.IsNullOrWhiteSpace(server.Name) ? server.Url : server.Name;
            var reachable = item.Printers != null;
            var cached = reachable ? new List<Printer>() : _graph.PrintServiceStore.LoadPrinters(server.Id);
            var printers = item.Printers ?? cached;

            var header = Ui.Section(serverLabel);
            header.Margin = new Thickness(0, 12, 0, 0);
            _contentContainer.Children.Add(header);
            _contentContainer.Children.Add(Ui.Muted(server.Url));

            if (printers.Count == 0)
            {
                var message = Ui.Muted(reachable ? Loc.T("print_service_no_printers") : Loc.T("server_unreachable_short"));
                message.Margin = new Thickness(0, 6, 0, 0);
                _contentContainer.Children.Add(message);
                continue;
            }
            totalPrinters += printers.Count;
            foreach (var printer in printers)
            {
                var status = reachable
                    ? (string.IsNullOrWhiteSpace(printer.Status) ? Loc.T("status_ready") : printer.Status)
                    : Loc.T("server_unreachable_short");
                var detail = status + " · " + serverLabel +
                             (!reachable ? " · " + Loc.T("print_service_cached") : "") +
                             " · " + Loc.T(printer.SupportsColor ? "chip_color" : "chip_mono_only");
                var stack = Ui.V(2);
                stack.Children.Add(Ui.Text(printer.Name + (printer.IsDefault ? Loc.T("default_printer_suffix") : ""),
                    14, p.OnSurface, FontWeight.SemiBold));
                stack.Children.Add(Ui.Muted(detail));
                _contentContainer.Children.Add(Ui.RowBox(stack));
            }
        }
        if (totalPrinters == 0)
        {
            var empty = Ui.Muted(Loc.T("print_service_no_servers"));
            empty.Margin = new Thickness(0, 8, 0, 0);
            _contentContainer.Children.Add(empty);
        }
    }
}
