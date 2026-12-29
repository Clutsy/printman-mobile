using Application = Avalonia.Application;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Printman.Mobile.Core;

namespace Printman.Mobile.UI;

public enum TabKind { Print, Queue, Activity, Settings }

public interface ISafeAware
{
    void SetSafeArea(Thickness safe);
}

public interface ITabHost
{
    void OnShown();
    void OnHidden();
}

public sealed class MainView : UserControl
{
    public static MainView? Current { get; private set; }

    private readonly AppGraph _graph;
    private readonly Grid _root = new();
    private readonly Grid _mainGrid = new();
    private readonly Panel _overlayHost = new();
    private readonly Border _toast;
    private readonly TextBlock _toastText;
    private DispatcherTimer? _toastTimer;
    private readonly List<OverlayEntry> _overlays = new();
    private Thickness _safe;
    private Border? _topBar;
    private Border? _bottomNav;
    private Grid? _tabHost;
    private PrintTab? _printTab;
    private QueueTab? _queueTab;
    private ActivityTab? _activityTab;
    private SettingsTab? _settingsTab;
    private TabKind _currentTab = TabKind.Print;
    private bool _hooked;

    private sealed class OverlayEntry
    {
        public Control View = null!;
        public Border? Dim;
        public Action? OnClosed;
        public Action? OnBack;
    }

    public MainView()
    {
        _graph = PrintmanAndroidApp.Graph;
        Current = this;
        AppTheme.SetMode(_graph.Settings.ThemeMode);
        _root.Background = AppTheme.P.Background;

        _toastText = new TextBlock
        {
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = AppTheme.P.Surface,
        };
        _toast = new Border
        {
            Background = AppTheme.P.OnSurface,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10),
            Margin = new Thickness(16, 0, 16, 84),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            MaxWidth = 560,
            IsVisible = false,
            Child = _toastText,
            IsHitTestVisible = false,
        };

        _root.Children.Add(_mainGrid);
        _root.Children.Add(_overlayHost);
        _root.Children.Add(_toast);
        Content = _root;

        AttachedToVisualTree += OnAttached;
        DetachedFromVisualTree += OnDetached;
        BuildShell();
    }

    private PrintTab PrintTab => _printTab ??= new PrintTab(this, _graph);
    private QueueTab QueueTab => _queueTab ??= new QueueTab(this, _graph);
    private ActivityTab ActivityTab => _activityTab ??= new ActivityTab(this, _graph);
    private SettingsTab SettingsTab => _settingsTab ??= new SettingsTab(this, _graph);

    public Thickness SafeArea => _safe;

    private Control CurrentTabView() => _currentTab switch
    {
        TabKind.Queue => QueueTab,
        TabKind.Activity => ActivityTab,
        TabKind.Settings => SettingsTab,
        _ => PrintTab,
    };

    private Control TabView(TabKind tab) => tab switch
    {
        TabKind.Queue => QueueTab,
        TabKind.Activity => ActivityTab,
        TabKind.Settings => SettingsTab,
        _ => PrintTab,
    };

    private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (!_hooked)
        {
            _hooked = true;
            if (Application.Current != null)
                Application.Current.ActualThemeVariantChanged += OnThemeVariantChanged;
        }
        var top = TopLevel.GetTopLevel(this);
        var insets = top?.InsetsManager;
        if (insets != null)
        {
            insets.SafeAreaChanged += OnSafeAreaChanged;
            _safe = insets.SafeAreaPadding;
        }
        ApplyInsets();
        if (_graph.OpenPrintServiceSettingsRequested)
        {
            _graph.OpenPrintServiceSettingsRequested = false;
            OpenPrintServiceSettings();
        }
        OpenPendingPairing();
    }

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (Application.Current != null)
            Application.Current.ActualThemeVariantChanged -= OnThemeVariantChanged;
        var insets = TopLevel.GetTopLevel(this)?.InsetsManager;
        if (insets != null) insets.SafeAreaChanged -= OnSafeAreaChanged;
        _hooked = false;
        _queueTab?.OnHidden();
        _printTab?.CancelNetworkWork();
    }

    private void OnThemeVariantChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(RebuildAppearance);
    }

    private void OnSafeAreaChanged(object? sender, SafeAreaChangedArgs e)
    {
        _safe = e.SafeAreaPadding;
        Dispatcher.UIThread.Post(ApplyInsets);
    }

    private void ApplyInsets()
    {
        if (_topBar != null)
        {
            _topBar.Padding = new Thickness(16, _safe.Top, 16, 0);
            _topBar.Height = 56 + _safe.Top;
        }
        if (_bottomNav != null) _bottomNav.Padding = new Thickness(0, 4, 0, _safe.Bottom + 4);
        _toast.Margin = new Thickness(16, 0, 16, _safe.Bottom + 84);
        foreach (var entry in _overlays)
        {
            if (entry.View is ISafeAware aware) aware.SetSafeArea(_safe);
            else if (entry.Dim != null) entry.Dim.Padding = _safe;
        }
        _printTab?.UpdateBottomInset(_safe.Bottom);
    }

    private void RebuildAppearance()
    {
        _root.Background = AppTheme.P.Background;
        _toast.Background = AppTheme.P.OnSurface;
        _toastText.Foreground = AppTheme.P.Surface;
        _printTab?.Rebuild();
        _queueTab?.Rebuild();
        _activityTab?.Rebuild();
        _settingsTab?.Rebuild();
        BuildShell();
    }

    public void RebuildAll() => RebuildAppearance();

    private void BuildShell()
    {
        var p = AppTheme.P;
        // Create only the tab that is visible now; the other tabs are built on first use.
        var current = TabView(_currentTab);

        _mainGrid.RowDefinitions = new RowDefinitions("Auto,*,Auto");
        _mainGrid.Children.Clear();

        var topRow = Ui.H(10);
        topRow.VerticalAlignment = VerticalAlignment.Center;
        topRow.Children.Add(Ui.Image(Ui.Logo.Value, 30, 30));
        topRow.Children.Add(Ui.Text(Loc.T("app_name"), 19, p.OnSurface, FontWeight.Bold));
        _topBar = new Border
        {
            Background = p.Surface,
            Padding = new Thickness(16, _safe.Top, 16, 0),
            Height = 56 + _safe.Top,
            Child = topRow,
        };
        var topWrap = new StackPanel { Children = { _topBar, Ui.Line(p.OutlineSoft) } };
        Grid.SetRow(topWrap, 0);
        _mainGrid.Children.Add(topWrap);

        if (_tabHost == null) _tabHost = new Grid();
        else _tabHost.Children.Clear();
        foreach (var tab in new Control?[] { _printTab, _queueTab, _activityTab, _settingsTab })
        {
            if (tab == null) continue;
            tab.IsVisible = ReferenceEquals(tab, current);
            _tabHost.Children.Add(tab);
        }
        Grid.SetRow(_tabHost, 1);
        _mainGrid.Children.Add(_tabHost);

        var navGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*") };
        var items = new (TabKind Kind, string Icon, string Label)[]
        {
            (TabKind.Print, "print", Loc.T("nav_print")),
            (TabKind.Queue, "queue", Loc.T("nav_queue")),
            (TabKind.Activity, "activity", Loc.T("nav_activity")),
            (TabKind.Settings, "settings", Loc.T("nav_settings")),
        };
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var selected = item.Kind == _currentTab;
            var tint = selected ? p.BrandPrimary : p.OnSurfaceVariant;
            var content = Ui.V(2);
            content.HorizontalAlignment = HorizontalAlignment.Center;
            content.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(Ui.Icon(item.Icon, 24, tint));
            content.Children.Add(new TextBlock
            {
                Text = item.Label,
                FontSize = 11,
                FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = tint,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            var cell = new TapControl
            {
                MinHeight = 56,
                Child = content,
                Tap = () => SwitchTab(item.Kind),
                Padding = new Thickness(4, 6),
            };
            AutomationProperties.SetName(cell, item.Label);
            Grid.SetColumn(cell, i);
            navGrid.Children.Add(cell);
        }
        _bottomNav = new Border
        {
            Background = p.Surface,
            Padding = new Thickness(0, 4, 0, _safe.Bottom + 4),
            Child = navGrid,
        };
        var navWrap = new StackPanel { Children = { Ui.Line(p.OutlineSoft), _bottomNav } };
        Grid.SetRow(navWrap, 2);
        _mainGrid.Children.Add(navWrap);

        foreach (var tab in new ITabHost?[] { _printTab, _queueTab, _activityTab, _settingsTab })
        {
            if (tab == null) continue;
            if (ReferenceEquals(tab, current)) tab.OnShown();
            else tab.OnHidden();
        }
    }

    public void SwitchTab(TabKind tab)
    {
        if (_currentTab == tab) return;
        ((ITabHost)CurrentTabView()).OnHidden();
        _currentTab = tab;
        BuildShell();
    }

    public void HandleNewShare()
    {
        SwitchTab(TabKind.Print);
        _ = PrintTab.ConsumePendingSharesAsync();
    }

    public bool HandleBack()
    {
        if (_overlays.Count > 0)
        {
            var top = _overlays[^1];
            if (top.OnBack != null) top.OnBack();
            else CloseOverlay(top.View);
            return true;
        }
        if (_currentTab != TabKind.Print)
        {
            SwitchTab(TabKind.Print);
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------------
    // Overlays and dialogs
    // ------------------------------------------------------------------

    public void PushOverlay(Control view, Action? onClosed = null)
    {
        var entry = new OverlayEntry { View = view, OnClosed = onClosed };
        _overlays.Add(entry);
        _overlayHost.Children.Add(view);
        if (view is ISafeAware aware) aware.SetSafeArea(_safe);
        if (view is PrintServiceSettingsOverlay serviceOverlay) _ = serviceOverlay.ReloadAsync();
    }

    public void CloseOverlay(Control view)
    {
        var entry = _overlays.FirstOrDefault(x => ReferenceEquals(x.View, view));
        if (entry == null) return;
        _overlays.Remove(entry);
        _overlayHost.Children.Remove(entry.View);
        if (entry.View is IDisposable disposable)
        {
            try { disposable.Dispose(); } catch (Exception) { }
        }
        entry.OnClosed?.Invoke();
    }

    public void OpenServerEdit(string? serverId, string? pairingText = null)
    {
        var overlay = new ServerEditOverlay(this, _graph, serverId, pairingText);
        PushOverlay(overlay);
    }

    public void OpenPendingPairing()
    {
        var pairing = _graph.ConsumePendingPairing();
        if (!string.IsNullOrWhiteSpace(pairing)) OpenServerEdit(null, pairing);
    }

    public void OpenPrintServiceSettings()
    {
        if (_overlays.Any(o => o.View is PrintServiceSettingsOverlay)) return;
        var overlay = new PrintServiceSettingsOverlay(this, _graph);
        PushOverlay(overlay, onClosed: () => _graph.OpenPrintServiceSettingsRequested = false);
    }

    public void NotifyServersChanged()
    {
        _printTab?.OnExternalServerChange();
        _queueTab?.OnExternalServerChange();
        _activityTab?.OnExternalServerChange();
        _settingsTab?.OnExternalServerChange();
        foreach (var entry in _overlays.ToList())
        {
            if (entry.View is PrintServiceSettingsOverlay serviceOverlay) _ = serviceOverlay.ReloadAsync();
        }
    }

    public async Task<int> ShowChoiceAsync(string? title, IReadOnlyList<string> options, int selectedIndex = -1)
    {
        return await ShowModalAsync<int>(finish =>
        {
            var p = AppTheme.P;
            var stack = Ui.V(4);
            if (!string.IsNullOrEmpty(title))
            {
                stack.Children.Add(Ui.Section(title!));
                stack.Children.Add(new Border { Height = 6 });
            }
            for (var i = 0; i < options.Count; i++)
            {
                var index = i;
                var selected = i == selectedIndex;
                var row = new TapControl
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 12),
                    Background = selected ? p.BrandContainer : Brushes.Transparent,
                    Child = Ui.Text(options[i], 15, selected ? p.BrandOnContainer : p.OnSurface,
                        selected ? FontWeight.SemiBold : FontWeight.Normal),
                    Tap = () => finish(index),
                };
                stack.Children.Add(row);
            }
            stack.Children.Add(new Border { Height = 6 });
            var cancel = Ui.Button(Loc.T("cancel"), () => finish(-1), Ui.ButtonKind.Text);
            cancel.HorizontalAlignment = HorizontalAlignment.Right;
            stack.Children.Add(cancel);
            stack.MinWidth = 260;
            return Ui.Card(stack, 14);
        }, -1);
    }

    public static Task<int> ShowChooserAsync(IReadOnlyList<string> options, int selectedIndex = -1)
    {
        return Current?.ShowChoiceAsync(null, options, selectedIndex) ?? Task.FromResult(-1);
    }

    public async Task<bool> ShowConfirmAsync(string title, string message, string positive,
        string? negative = null, bool destructive = false)
    {
        return await ShowModalAsync<bool>(finish =>
        {
            var p = AppTheme.P;
            var stack = Ui.V(10);
            stack.Children.Add(Ui.Section(title));
            stack.Children.Add(Ui.Body(message));
            var buttons = Ui.H(8);
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Children.Add(Ui.Button(negative ?? Loc.T("cancel"), () => finish(false), Ui.ButtonKind.Text));
            buttons.Children.Add(Ui.Button(positive, () => finish(true), Ui.ButtonKind.Primary));
            stack.Children.Add(buttons);
            stack.MinWidth = 260;
            return Ui.Card(stack, 18);
        }, false);
    }

    private async Task<T> ShowModalAsync<T>(Func<Action<T>, Control> build, T cancelValue, bool dismissible = true)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dim = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#99000000")),
            Padding = _safe,
        };
        var entry = new OverlayEntry { View = dim, Dim = dim };
        void Finish(T value)
        {
            if (tcs.Task.IsCompleted) return;
            _overlays.Remove(entry);
            _overlayHost.Children.Remove(dim);
            tcs.TrySetResult(value);
        }
        var card = build(Finish);
        card.PointerPressed += (_, e) => e.Handled = true;
        var center = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 520,
            Child = card,
        };
        dim.Child = center;
        dim.PointerPressed += (_, e) =>
        {
            if (dismissible && ReferenceEquals(e.Source, dim))
            {
                e.Handled = true;
                Finish(cancelValue);
            }
        };
        entry.OnBack = () => Finish(cancelValue);
        _overlays.Add(entry);
        _overlayHost.Children.Add(dim);
        return await tcs.Task;
    }

    public void Toast(string message)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Toast(message));
            return;
        }
        _toastText.Text = message;
        _toast.IsVisible = true;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3500) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            _toast.IsVisible = false;
        };
        _toastTimer.Start();
    }
}
