using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Printman.Mobile.Core;

namespace Printman.Mobile.UI;

public sealed class ActivityTab : UserControl, ITabHost
{
    private readonly MainView _shell;
    private readonly AppGraph _graph;

    private List<ServerConfig> _servers = new();
    private string? _activeServerId;
    private bool _visible;

    private Selector<string>? _serverSelector;
    private Grid? _serverRow;
    private TextBlock? _liveText, _emptyHint;
    private Border? _emptyCard;
    private StackPanel? _listContainer;

    public ActivityTab(MainView shell, AppGraph graph)
    {
        _shell = shell;
        _graph = graph;
        _graph.Log.Updated += HandleLogUpdated;
        _graph.Events.Changed += HandleEventsChanged;
        Rebuild();
    }

    public void OnShown()
    {
        _visible = true;
        ReloadServers();
        ReloadLogs();
    }

    public void OnHidden()
    {
        _visible = false;
    }

    public void OnExternalServerChange()
    {
        if (!_visible) return;
        ReloadServers();
        ReloadLogs();
    }

    private void HandleLogUpdated()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_visible) ReloadLogs();
            else RefreshEmpty();
        });
    }

    private void HandleEventsChanged()
    {
        Dispatcher.UIThread.Post(UpdateLiveText);
    }

    // ------------------------------------------------------------------
    // UI
    // ------------------------------------------------------------------

    public void Rebuild()
    {
        var p = AppTheme.P;
        _serverSelector = null;
        _serverRow = null;
        _liveText = _emptyHint = null;
        _emptyCard = null;
        _listContainer = null;

        var content = Ui.V(12);
        content.Margin = new Thickness(16, 14, 16, 24);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(Ui.Title(Loc.T("activity_title")));
        _liveText = Ui.Muted("");
        _liveText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_liveText, 1);
        header.Children.Add(_liveText);
        content.Children.Add(header);

        _serverSelector = new Selector<string>();
        _serverSelector.SelectionChanged += id =>
        {
            if (id == null) return;
            _activeServerId = id;
            _graph.Events.SelectServer(id);
            UpdateLiveText();
        };
        _serverRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*") };
        _serverRow.Children.Add(_serverSelector);
        content.Children.Add(_serverRow);

        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        var copyButton = Ui.Button(Loc.T("copy_log"), CopyLog, Ui.ButtonKind.Tonal, "copy", stretch: true);
        actions.Children.Add(copyButton);
        var clearButton = Ui.Button(Loc.T("clear_log"), () => _ = ConfirmClearAsync(), Ui.ButtonKind.Outlined, "delete", stretch: true);
        clearButton.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(clearButton, 1);
        actions.Children.Add(clearButton);
        content.Children.Add(actions);

        var emptyStack = Ui.V(8);
        emptyStack.Children.Add(Ui.Icon("activity", 48, p.BrandPrimary));
        emptyStack.Children.Add(Ui.Section(Loc.T("activity_empty"), centered: true));
        _emptyHint = Ui.Muted(Loc.T("activity_empty_hint"), centered: true);
        emptyStack.Children.Add(_emptyHint);
        _emptyCard = Ui.Card(emptyStack, 20);
        content.Children.Add(_emptyCard);

        _listContainer = Ui.V(8);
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
        _serverSelector?.SetItems(_servers.Select(s => (Value: (string?)s.Id, Label: ServerLabel(s))).ToList(), _activeServerId ?? "");
        UpdateLiveText();
        ReloadLogs();
    }

    private static string ServerLabel(ServerConfig server)
    {
        if (!string.IsNullOrWhiteSpace(server.Name)) return server.Name;
        return Uri.TryCreate(server.Url, UriKind.Absolute, out var uri) ? uri.Host : server.Url;
    }

    private void ReloadServers()
    {
        _servers = _graph.Servers.All();
        if (_servers.Count == 0)
        {
            _activeServerId = null;
            if (_serverRow != null) _serverRow.IsVisible = false;
            _serverSelector?.SetItems(new List<(string? Value, string Label)>(), "");
            _graph.Events.SelectServer(null);
            UpdateLiveText();
            return;
        }
        if (_serverRow != null) _serverRow.IsVisible = true;
        var previous = _activeServerId != null && _servers.Any(s => s.Id == _activeServerId) ? _activeServerId : null;
        var desired = previous ?? _graph.Servers.DefaultServer()?.Id ?? _servers[0].Id;
        _serverSelector?.SetItems(_servers.Select(s => (Value: (string?)s.Id, Label: ServerLabel(s))).ToList(), desired);
        _activeServerId = desired;
        _graph.Events.SelectServer(desired);
        UpdateLiveText();
    }

    private void UpdateLiveText()
    {
        if (_liveText == null) return;
        if (_servers.Count == 0)
        {
            _liveText.Text = Loc.T("no_server_activity");
            return;
        }
        var live = _graph.Events.Connected && _graph.Events.ServerId == _activeServerId;
        _liveText.Text = Loc.T(live ? "live_connected" : "live_polling");
    }

    private void RefreshEmpty()
    {
        if (_emptyHint != null)
            _emptyHint.Text = Loc.T(_servers.Count == 0 ? "no_server_activity" : "activity_empty_hint");
    }

    private void ReloadLogs()
    {
        if (_listContainer == null) return;
        var entries = _graph.Log.Snapshot();
        _listContainer.Children.Clear();
        RefreshEmpty();
        if (entries.Count == 0)
        {
            if (_emptyCard != null) _emptyCard.IsVisible = true;
            return;
        }
        if (_emptyCard != null) _emptyCard.IsVisible = false;
        var p = AppTheme.P;
        foreach (var entry in entries)
        {
            var color = entry.Type.ToLowerInvariant() switch
            {
                "completed" or "purged" => p.StatusSuccess,
                "error" => p.StatusError,
                "canceled" or "cancel_requested" or "warning" => p.StatusWarning,
                "queued" or "progress" or "queue_updated" => p.BrandPrimary,
                _ => p.StatusNeutral,
            };
            var time = DateTimeOffset.FromUnixTimeMilliseconds(entry.Timestamp).ToLocalTime()
                .ToString("dd/MM HH:mm:ss", CultureInfo.InvariantCulture);
            var printerPart = string.IsNullOrWhiteSpace(entry.Printer) ? "" : $" · {entry.Printer}";
            var sourcePart = entry.Source == "server" ? " · server" : "";
            var rowGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var dot = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(5),
                Background = color,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 5, 10, 0),
            };
            rowGrid.Children.Add(dot);
            var texts = Ui.V(2);
            texts.Children.Add(Ui.Body(entry.Message));
            texts.Children.Add(Ui.Muted($"{time}{printerPart} · {entry.Type}{sourcePart}"));
            Grid.SetColumn(texts, 1);
            rowGrid.Children.Add(texts);
            _listContainer.Children.Add(Ui.RowBox(rowGrid));
        }
    }

    private void CopyLog()
    {
        var entries = _graph.Log.Snapshot();
        if (entries.Count == 0)
        {
            _shell.Toast(Loc.T("activity_empty"));
            return;
        }
        try
        {
            var clipboard = _graph.Context.GetSystemService(Android.Content.Context.ClipboardService) as Android.Content.ClipboardManager;
            if (clipboard != null)
                clipboard.PrimaryClip = Android.Content.ClipData.NewPlainText("Printman activity log", _graph.Log.FormatAllForCopy(entries));
            _shell.Toast(Loc.T("copied"));
        }
        catch (Exception)
        {
            _shell.Toast(Loc.T("error_generic", "clipboard"));
        }
    }

    private async Task ConfirmClearAsync()
    {
        var ok = await _shell.ShowConfirmAsync(Loc.T("clear_confirm_title"), Loc.T("clear_confirm_message"), Loc.T("clear"));
        if (!ok) return;
        _graph.Log.Clear();
        ReloadLogs();
        _shell.Toast(Loc.T("log_cleared"));
    }
}
