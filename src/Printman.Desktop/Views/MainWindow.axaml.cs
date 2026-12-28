using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Printman.Core.Models;
using Printman.Desktop.Localization;
using Printman.Desktop.Resources;
using Printman.Desktop.Services;
using Printman.Desktop.Themes;
using Printman.Services;

namespace Printman.Desktop.Views;

public partial class MainWindow : Window
{
    private readonly DesktopServerManager _serverManager;
    private readonly WebUiPresenter _webUiPresenter;
    private readonly SettingsService _settingsService;
    private readonly ILoginItemService _loginItem;
    private readonly UpdateChecker _updateChecker;

    private bool _isQuitting;
    private string? _alertCopyCommand;
    private string? _activeWebUrl;
    private ServerRuntimeInfo? _activeRuntimeInfo;
    private bool _previewRunning;

    private DesktopServerState CurrentState => _previewRunning ? DesktopServerState.Running : _serverManager.State;
    private AboutWindow? _aboutWindow;
    /// <summary>The open About window, if any. Tests read it.</summary>
    internal AboutWindow? OpenAboutWindow => _aboutWindow;

    public MainWindow()
    {
        InitializeComponent();
        Loc.FollowFlowDirection(this);
        _serverManager = null!;
        _webUiPresenter = null!;
        _settingsService = new SettingsService(new Settings());
        _loginItem = LoginItemServiceFactory.CreateForCurrentOs();
        _updateChecker = new UpdateChecker();
    }

    public MainWindow(
        DesktopServerManager serverManager,
        WebUiPresenter webUiPresenter,
        SettingsService settingsService,
        UpdateChecker? updateChecker = null,
        ILoginItemService? loginItem = null)
    {
        InitializeComponent();
        Loc.FollowFlowDirection(this);
        _serverManager = serverManager;
        _webUiPresenter = webUiPresenter;
        _settingsService = settingsService;
        _updateChecker = updateChecker ?? new UpdateChecker();
        _loginItem = loginItem ?? LoginItemServiceFactory.CreateForCurrentOs();

        _serverManager.StateChanged += () => Dispatcher.UIThread.Post(RefreshView);
        _serverManager.EventReceived += evt => Dispatcher.UIThread.Post(() => AppendActivityEvent(evt));
        _updateChecker.Completed += OnUpdateCheckCompleted;

        Loc.CultureChanged += OnCultureChanged;
        Closed += (_, _) => Loc.CultureChanged -= OnCultureChanged;

        ApplyFooterUpdateState(_updateChecker.LastResult);
        ShowPage(HomeButton);
        InitializeFirewallRefresh();
        InitializeSettingsSection();
        RefreshView();
    }

    private void OnNavigate(object? sender, RoutedEventArgs e)
    {
        if (sender is Button button)
        {
            ShowPage(button);
        }
    }

    // Keep each page mounted. Switching pages must not reload uncommitted settings or the activity log.
    private void ShowPage(Button destination)
    {
        HomeHero.IsVisible = PrinterPage.IsVisible = destination == HomeButton;
        WebConnectionPanel.IsVisible = destination == ConnectButton;
        ActivityPage.IsVisible = destination == ActivityButton;
        SettingsPage.IsVisible = destination == SettingsButton;
        HomeButton.Classes.Set("current", PrinterPage.IsVisible);
        ActivityButton.Classes.Set("current", ActivityPage.IsVisible);
        SettingsButton.Classes.Set("current", SettingsPage.IsVisible);
        RootScroller.Offset = default;
        if (WebConnectionPanel.IsVisible)
        {
            EnableWebUiCheckBox.Focus();
        }
        else if (ActivityPage.IsVisible)
        {
            ScrollActivityToEnd();
        }
    }

    public void MarkQuitting() => _isQuitting = true;

    /// <summary>
    /// Called when the user closes the window while "Minimize to the system tray" is off.
    /// The app wires it to its normal quit path, which stops the server and exits.
    /// </summary>
    public Action? QuitRequested { get; set; }

    /// <summary>
    /// Shows, restores, and activates the window from the tray, the Dock, or a second launch.
    /// </summary>
    public void ShowFromTray()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    public void ShowNotice(string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            AlertBanner.IsVisible = true;
            ApplyAlertStyle(ThemeKeys.AlertInfoBackground, ThemeKeys.AlertInfoBorder, ThemeKeys.AlertInfoForeground);
            AlertTitleText.Text = Strings.Alert_NoticeTitle;
            AlertBodyText.Text = message;
            AlertCopyButton.IsVisible = false;
            AlertRetryButton.IsVisible = false;
        });
    }

    /// <summary>
    /// Shows <paramref name="info"/> as a running server without starting one (tests and screenshots).
    /// A real state change from the server manager replaces the preview.
    /// </summary>
    public void PreviewConnectionInfo(ServerRuntimeInfo info)
    {
        _previewRunning = true;
        UpdateAlertBanner(DesktopServerState.Running, info);
        _activeRuntimeInfo = info;
        UpdateConnectionPanels(DesktopServerState.Running, info);
        UpdateFooterStatus(DesktopServerState.Running, info);
        UpdateLaneVisuals();
    }

    public void ShowAboutWindow(bool checkForUpdates = false)
    {
        if (_aboutWindow != null)
        {
            _aboutWindow.Activate();
            return;
        }

        var about = new AboutWindow(_webUiPresenter, _updateChecker, checkForUpdates);
        about.Closed += (_, _) => _aboutWindow = null;
        _aboutWindow = about;

        if (IsVisible)
        {
            about.Show(this);
        }
        else
        {
            about.Show();
        }
    }

    private bool _sizeFitted;

    /// <summary>Clamps the default size to the screen working area once, then centers the window.</summary>
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (_sizeFitted)
        {
            return;
        }
        _sizeFitted = true;

        var screen = Screens?.ScreenFromWindow(this) ?? Screens?.Primary;
        if (screen is null || screen.Scaling <= 0)
        {
            return;
        }

        var work = screen.WorkingArea;
        var scale = screen.Scaling;
        var fit = WindowSizing.Fit(
            Width, Height, MinWidth, MinHeight,
            work.X / scale, work.Y / scale, work.Width / scale, work.Height / scale);
        MinWidth = fit.MinWidth;
        MinHeight = fit.MinHeight;
        Width = fit.Width;
        Height = fit.Height;
        Position = new PixelPoint((int)Math.Round(fit.X * scale), (int)Math.Round(fit.Y * scale));
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        CommitPendingText();

        if (!_isQuitting)
        {
            // Close keeps Printman in the tray (the default). With "Minimize to the system tray" off,
            // close exits the app. A window without a quit handler (tests) just closes.
            if (_settingsService.Current.General.MinimizeToTray)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            if (QuitRequested is not null)
            {
                e.Cancel = true;
                QuitRequested();
                return;
            }
        }

        _updateChecker.Completed -= OnUpdateCheckCompleted;
        _aboutWindow?.Close();
        base.OnClosing(e);
    }

    /// <summary>Re-renders every string that code sets (XAML text follows the culture through bindings).</summary>
    private void OnCultureChanged() =>
        Dispatcher.UIThread.Post(() =>
        {
            ApplyFooterUpdateState(_updateChecker.LastResult);
            RefreshView();
        });

    private void OnUpdateCheckCompleted(UpdateCheckResult result) =>
        Dispatcher.UIThread.Post(() => ApplyFooterUpdateState(result));

    private void ApplyFooterUpdateState(UpdateCheckResult? result)
    {
        if (result?.Status == UpdateCheckStatus.UpdateAvailable &&
            !string.IsNullOrEmpty(result.LatestVersion))
        {
            var updateLabel = Loc.Format(nameof(Strings.Footer_UpdateAvailable), result.LatestVersion);
            FooterUpdateButton.Content = updateLabel;
            AutomationProperties.SetName(FooterUpdateButton, updateLabel);
            FooterUpdateButton.IsVisible = true;
        }
        else
        {
            FooterUpdateButton.IsVisible = false;
        }
    }

    private bool TryValidatePin([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? notice)
    {
        notice = null;
        var web = _settingsService.Current.WebUi;
        if (!web.RequirePin)
        {
            return true;
        }

        var raw = web.Pin;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true; // auto-generated 6-digit PIN
        }

        if (raw.Length is >= 4 and <= 8)
        {
            return true;
        }

        notice = Strings.Alert_CustomPinInvalid;
        return false;
    }

    private void RefreshView()
    {
        _previewRunning = false;
        var state = _serverManager.State;
        var info = _serverManager.RuntimeInfo;

        _activeRuntimeInfo = state == DesktopServerState.Running ? info : null;

        UpdateAlertBanner(state, info);
        UpdateConnectionPanels(state, info);
        UpdateFooterStatus(state, info);

        if (state != DesktopServerState.Running)
        {
            _hasServerAffectingChange = false;
        }
        RebuildPrintersList();
        UpdateRestartBar();
        UpdateLaneVisuals();
    }

    private void UpdateFooterStatus(DesktopServerState state, ServerRuntimeInfo? info)
    {
        switch (state)
        {
            case DesktopServerState.Running:
                if (info != null)
                {
                    var parts = new List<string>();
                    if (info.SharingEnabled)
                    {
                        parts.Add(Loc.Plural("Footer_Sharing", info.SharedPrinters.Count));
                        parts.Add(Loc.Format(nameof(Strings.Footer_Ipp), info.IppPort));
                    }
                    if (info.WebUiEnabled)
                    {
                        parts.Add(Loc.Format(nameof(Strings.Footer_WebUi), info.WebPort));
                    }
                    var summary = parts.Count > 0 ? string.Join(Strings.List_Separator, parts) : Strings.Footer_Active;
                    FooterStatusText.Text = Loc.Format(nameof(Strings.Footer_Running), summary);
                }
                else
                {
                    FooterStatusText.Text = Strings.Footer_RunningBare;
                }
                break;

            case DesktopServerState.Starting:
                FooterStatusText.Text = Strings.Starting_Services;
                break;

            case DesktopServerState.CupsUnavailable:
                FooterStatusText.Text = Strings.Footer_CupsUnavailable;
                break;

            case DesktopServerState.Error:
                FooterStatusText.Text = Strings.Footer_Error;
                break;

            default:
                FooterStatusText.Text = Strings.Footer_Stopped;
                break;
        }
    }

    private void UpdateStatusHeader(DesktopServerState state, ServerRuntimeInfo? info)
    {
        HomeHeadline.Text = state switch
        {
            DesktopServerState.Running when info?.SharingEnabled == true => Loc.Plural("Home_Printer", info.SharedPrinters.Count),
            DesktopServerState.Running => Strings.Home_Web,
            DesktopServerState.Starting => Strings.Status_Starting,
            DesktopServerState.Error => Strings.Status_Error,
            DesktopServerState.CupsUnavailable => Strings.Status_CupsUnavailable,
            _ => AnyLaneOn ? Strings.Home_Ready : Strings.Status_Stopped
        };
        PrimaryActionButton.Classes.Set("accent", state != DesktopServerState.Running);
        ConnectButton.Classes.Set("primary", state == DesktopServerState.Running && info?.WebUiEnabled == true);

        switch (state)
        {
            case DesktopServerState.Running:
                ApplyStatusBadge(ThemeKeys.StatusSuccess, ThemeKeys.StatusSuccessForeground);
                StatusBadgeText.Text = Strings.Status_Running;
                SetPrimaryAction(Strings.Action_StopSharing);
                PrimaryActionButton.IsEnabled = true;
                SubtitleText.Text = info != null
                    ? BuildRunningSubtitle(info)
                    : Strings.Subtitle_RunningFallback;
                break;

            case DesktopServerState.Starting:
                ApplyStatusBadge(ThemeKeys.StatusWarning, ThemeKeys.StatusWarningForeground);
                StatusBadgeText.Text = Strings.Status_Starting;
                SetPrimaryAction(Strings.Status_Starting);
                PrimaryActionButton.IsEnabled = false;
                SubtitleText.Text = Strings.Starting_Services;
                break;

            case DesktopServerState.CupsUnavailable:
                ApplyStatusBadge(ThemeKeys.StatusError, ThemeKeys.StatusErrorForeground);
                StatusBadgeText.Text = Strings.Status_CupsUnavailable;
                SetPrimaryAction(Strings.Action_RetryStart);
                PrimaryActionButton.IsEnabled = true;
                SubtitleText.Text = Strings.Subtitle_CupsUnavailable;
                break;

            case DesktopServerState.Error:
                ApplyStatusBadge(ThemeKeys.StatusError, ThemeKeys.StatusErrorForeground);
                StatusBadgeText.Text = Strings.Status_Error;
                SetPrimaryAction(Strings.Action_StartSharing);
                PrimaryActionButton.IsEnabled = AnyLaneOn;
                SubtitleText.Text = AnyLaneOn ? Strings.Subtitle_Error : Strings.Subtitle_NoLane;
                break;

            default:
                ApplyStatusBadge(ThemeKeys.StatusNeutral, ThemeKeys.StatusNeutralForeground);
                StatusBadgeText.Text = Strings.Status_Stopped;
                SetPrimaryAction(Strings.Action_StartSharing);
                PrimaryActionButton.IsEnabled = AnyLaneOn;
                SubtitleText.Text = AnyLaneOn ? Strings.Subtitle_Stopped : Strings.Subtitle_NoLane;
                break;
        }

        OpenWebUiButton.IsEnabled = state == DesktopServerState.Running &&
                                    info?.WebUiEnabled == true &&
                                    !string.IsNullOrEmpty(info.LocalUrl);
    }

    /// <summary>Binds the status badge to theme resources so it follows Light and Dark changes.</summary>
    private void ApplyStatusBadge(string backgroundKey, string foregroundKey)
    {
        StatusBadge.Bind(Border.BackgroundProperty, this.GetResourceObservable(backgroundKey));
        StatusBadgeText.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(foregroundKey));
    }

    /// <summary>Binds the alert banner and its texts to theme resources.</summary>
    private void ApplyAlertStyle(string backgroundKey, string borderKey, string foregroundKey)
    {
        AlertBanner.Bind(Border.BackgroundProperty, this.GetResourceObservable(backgroundKey));
        AlertBanner.Bind(Border.BorderBrushProperty, this.GetResourceObservable(borderKey));
        AlertTitleText.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(foregroundKey));
        AlertBodyText.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(foregroundKey));
    }

    private void SetPrimaryAction(string text)
    {
        PrimaryActionButton.Content = text;
        AutomationProperties.SetName(PrimaryActionButton, text);
    }

    private static string BuildRunningSubtitle(ServerRuntimeInfo info)
    {
        var parts = new List<string>();
        if (info.SharingEnabled)
        {
            parts.Add(Loc.Format(nameof(Strings.Subtitle_Sharing), info.IppPort));
        }
        if (info.WebUiEnabled)
        {
            parts.Add(Loc.Format(nameof(Strings.Subtitle_WebUi), info.WebPort));
        }
        return string.Join(Strings.List_Separator, parts);
    }

    private void UpdateAlertBanner(DesktopServerState state, ServerRuntimeInfo? info)
    {
        _alertCopyCommand = null;
        UpdateFirewallBanner(state == DesktopServerState.Running ? info : null);

        if (state == DesktopServerState.CupsUnavailable && _serverManager.CupsDiagnosticLines.Count > 0)
        {
            AlertBanner.IsVisible = true;
            ApplyAlertStyle(ThemeKeys.AlertErrorBackground, ThemeKeys.AlertErrorBorder, ThemeKeys.AlertErrorForeground);
            AlertTitleText.Text = Strings.Alert_CupsTitle;
            AlertBodyText.Text = string.Join(Environment.NewLine, _serverManager.CupsDiagnosticLines.Where(l => !string.IsNullOrWhiteSpace(l)));

            var cmdLine = _serverManager.CupsDiagnosticLines.FirstOrDefault(l => l.TrimStart().StartsWith("sudo ", StringComparison.Ordinal));
            if (cmdLine != null)
            {
                _alertCopyCommand = cmdLine.Trim();
                AlertCopyButton.IsVisible = true;
            }
            else
            {
                AlertCopyButton.IsVisible = false;
            }
            AlertRetryButton.IsVisible = true;
            return;
        }

        if (state == DesktopServerState.Error && !string.IsNullOrWhiteSpace(_serverManager.ErrorMessage))
        {
            AlertBanner.IsVisible = true;
            ApplyAlertStyle(ThemeKeys.AlertErrorBackground, ThemeKeys.AlertErrorBorder, ThemeKeys.AlertErrorForeground);
            AlertTitleText.Text = Strings.Alert_StartupErrorTitle;
            AlertBodyText.Text = _serverManager.ErrorMessage;
            AlertCopyButton.IsVisible = false;
            AlertRetryButton.IsVisible = true;
            return;
        }

        // Startup appends firewall hints to the CLI diagnostics. Only show unrelated notes here.
        if (state == DesktopServerState.Running && info != null && info.Warnings.Count > info.Firewall.Hints.Count)
        {
            AlertBanner.IsVisible = true;
            ApplyAlertStyle(ThemeKeys.AlertWarningBackground, ThemeKeys.AlertWarningBorder, ThemeKeys.AlertWarningForeground);
            AlertTitleText.Text = Strings.Alert_NetworkTitle;
            AlertBodyText.Text = string.Join(Environment.NewLine, info.Warnings.Take(info.Warnings.Count - info.Firewall.Hints.Count));
            AlertCopyButton.IsVisible = false;
            AlertRetryButton.IsVisible = false;
            return;
        }

        AlertBanner.IsVisible = false;
    }

    /// <summary>Returns <paramref name="id"/>, or the id with a numeric suffix when it was already used.</summary>
    private static string UniqueId(string id, HashSet<string> used)
    {
        var candidate = id;
        for (int n = 2; !used.Add(candidate); n++)
        {
            candidate = $"{id}-{n}";
        }
        return candidate;
    }

    private void UpdateConnectionPanels(DesktopServerState state, ServerRuntimeInfo? info)
    {
        bool running = state == DesktopServerState.Running && info != null;
        _activeRuntimeInfo = running ? info : null;

        UpdateIppHostSelector(_activeRuntimeInfo);
        UpdatePrinterRowStates();

        if (!running || !info!.WebUiEnabled)
        {
            ShowWebLanePlaceholder();
            return;
        }

        // Browser lane: QR code, address, and PIN
        var urls = info.LanUrls.Count > 0
            ? info.LanUrls
            : (info.LocalUrl != null ? [info.LocalUrl] : Array.Empty<string>());

        _isLoadingSettings = true;
        try
        {
            if (urls.Count > 1)
            {
                LanUrlSelector.IsVisible = true;
                SingleLanUrlBorder.IsVisible = false;
                LanUrlSelector.ItemsSource = urls;
                LanUrlSelector.SelectedIndex = 0;
                _activeWebUrl = urls[0];
            }
            else if (urls.Count == 1)
            {
                LanUrlSelector.IsVisible = false;
                LanUrlSelector.ItemsSource = null;
                SingleLanUrlBorder.IsVisible = true;
                SingleLanUrlText.Text = urls[0];
                _activeWebUrl = urls[0];
            }
            else
            {
                LanUrlSelector.IsVisible = false;
                SingleLanUrlBorder.IsVisible = false;
                _activeWebUrl = null;
            }

            LanQrCode.Value = _activeWebUrl;
        }
        finally
        {
            _isLoadingSettings = false;
        }

        QrFrame.Opacity = _activeWebUrl != null ? 1.0 : 0.3;
        CopyLanUrlButton.IsEnabled = _activeWebUrl != null;
        OpenLanUrlButton.IsEnabled = _activeWebUrl != null;
        PinDisplayBadge.IsVisible = true;
        if (info.RequireAuth && !string.IsNullOrEmpty(info.Pin))
        {
            PinLockIcon.IsVisible = true;
            PinOpenIcon.IsVisible = false;
            PinLabelText.Text = Strings.Pin_Label;
            PinDisplayText.Text = info.Pin;
            PinDisplayText.IsVisible = true;
            CopyPinButton.IsVisible = true;
        }
        else
        {
            PinLockIcon.IsVisible = false;
            PinOpenIcon.IsVisible = true;
            PinLabelText.Text = Strings.Pin_OpenAccess;
            PinDisplayText.Text = string.Empty;
            PinDisplayText.IsVisible = false;
            CopyPinButton.IsVisible = false;
        }
    }

    /// <summary>Browser lane without a live address: no QR code, no PIN badge, and a short hint.</summary>
    private void ShowWebLanePlaceholder()
    {
        _isLoadingSettings = true;
        try
        {
            LanUrlSelector.IsVisible = false;
            LanUrlSelector.ItemsSource = null;
            LanQrCode.Value = null;
        }
        finally
        {
            _isLoadingSettings = false;
        }

        QrFrame.Opacity = 0.3;

        _activeWebUrl = null;
        SingleLanUrlBorder.IsVisible = true;
        UpdateWebLanePlaceholder();
        CopyLanUrlButton.IsEnabled = false;
        OpenLanUrlButton.IsEnabled = false;
        PinDisplayBadge.IsVisible = false;
        CopyPinButton.IsVisible = false;
    }

    private void UpdateWebLanePlaceholder()
    {
        if (_activeWebUrl != null)
        {
            return;
        }
        SingleLanUrlText.Text = _settingsService.Current.WebUi.Enabled ? Strings.Web_NotRunning : Strings.Web_LaneOff;
    }

    private static List<string> ExtractIppHostLabels(ServerRuntimeInfo info)
    {
        var firstUrls = info.SharedPrinters.FirstOrDefault()?.IppUrls;
        if (firstUrls == null || firstUrls.Count == 0)
        {
            return [];
        }

        var labels = new List<string>(firstUrls.Count);
        foreach (var rawUrl in firstUrls)
        {
            if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Authority))
            {
                bool isMdns = uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
                labels.Add(isMdns && info.MdnsActive ? Loc.Format(nameof(Strings.Shared_HostMdns), uri.Authority) : uri.Authority);
            }
            else
            {
                labels.Add(rawUrl);
            }
        }
        return labels;
    }

    private async Task CopyWithFeedbackAsync(Button button, string text)
    {
        await CopyTextAsync(text);
        if (button.Content is Avalonia.Controls.Shapes.Path icon)
        {
            await FlashCheckAsync(icon);
        }
    }

    private void AppendActivityEvent(PrintEvent evt) =>
        AppendActivityLine($"[{evt.Timestamp.ToLocalTime():HH:mm:ss}] {evt.Message}");

    /// <summary>Adds one line to the Live Activity band and keeps the log to the last 40 lines.</summary>
    private void AppendActivityLine(string message)
    {
        ActivityEmptyText.IsVisible = false;
        var line = new SelectableTextBlock
        {
            Text = message,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap
        };
        ActivityLogPanel.Children.Add(line);
        while (ActivityLogPanel.Children.Count > 40)
        {
            ActivityLogPanel.Children.RemoveAt(0);
        }
        if (ActivityPage.IsVisible)
        {
            ScrollActivityToEnd();
        }
        UpdateActivityActions();
    }

    private void ScrollActivityToEnd()
    {
        // Wait for layout to include the newly visible page or appended line.
        Dispatcher.UIThread.Post(ActivityScrollViewer.ScrollToEnd, DispatcherPriority.Loaded);
    }

    private void UpdateActivityActions()
    {
        var hasLines = ActivityLogPanel.Children.Count > 0;
        ActivityCopyButton.IsEnabled = hasLines;
        ActivityClearButton.IsEnabled = hasLines;
        ActivityEmptyText.IsVisible = !hasLines;
    }

    private async void OnActivityCopyClick(object? sender, RoutedEventArgs e)
    {
        var lines = ActivityLogPanel.Children
            .OfType<SelectableTextBlock>()
            .Select(block => block.Text ?? string.Empty)
            .ToList();
        if (lines.Count == 0)
        {
            return;
        }

        await CopyWithFeedbackAsync(ActivityCopyButton, string.Join(Environment.NewLine, lines));
    }

    private void OnActivityClearClick(object? sender, RoutedEventArgs e)
    {
        ActivityLogPanel.Children.Clear();
        UpdateActivityActions();
    }

    private async void OnPrimaryActionClick(object? sender, RoutedEventArgs e)
    {
        PrimaryActionButton.IsEnabled = false;

        if (_serverManager.State != DesktopServerState.Running && !TryValidatePin(out var pinNotice))
        {
            ShowPage(ConnectButton);
            ShowNotice(pinNotice);
            PrimaryActionButton.IsEnabled = true;
            return;
        }

        if (_serverManager.State == DesktopServerState.Running)
        {
            await _serverManager.StopAsync();
        }
        else
        {
            await _serverManager.StartAsync(_settingsService.Current);
        }
    }

    private void OnOpenWebUiClick(object? sender, RoutedEventArgs e)
    {
        var url = _serverManager.RuntimeInfo?.LocalUrl;
        if (string.IsNullOrEmpty(url)) return;

        if (!_webUiPresenter.Open(url))
        {
            ShowNotice(Loc.Format(nameof(Strings.Alert_OpenBrowserFailed), url));
        }
    }

    private void OnLanUrlSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingSettings) return;
        if (LanUrlSelector.SelectedItem is string url)
        {
            _activeWebUrl = url;
            LanQrCode.Value = url;
        }
    }

    private void OnIppHostSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingSettings || _activeRuntimeInfo == null) return;
        UpdatePrinterRowStates();
    }

    private async void OnCopyLanUrlClick(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_activeWebUrl))
        {
            await CopyWithFeedbackAsync(CopyLanUrlButton, _activeWebUrl);
        }
    }

    private void OnOpenLanUrlClick(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_activeWebUrl)) return;

        if (!_webUiPresenter.Open(_activeWebUrl))
        {
            ShowNotice(Loc.Format(nameof(Strings.Alert_OpenBrowserFailed), _activeWebUrl));
        }
    }

    private async void OnCopyPinClick(object? sender, RoutedEventArgs e)
    {
        var pin = (_activeRuntimeInfo ?? _serverManager.RuntimeInfo)?.Pin;
        if (!string.IsNullOrEmpty(pin))
        {
            await CopyWithFeedbackAsync(CopyPinButton, pin);
        }
    }

    private async void OnAlertCopyClick(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_alertCopyCommand))
        {
            await CopyTextAsync(_alertCopyCommand);
        }
    }

    private async void OnAlertRetryClick(object? sender, RoutedEventArgs e)
    {
        if (_serverManager.State == DesktopServerState.CupsUnavailable)
        {
            await _serverManager.RefreshEnvironmentAsync();
        }
        else
        {
            if (!TryValidatePin(out var pinNotice))
            {
                ShowPage(ConnectButton);
                ShowNotice(pinNotice);
                return;
            }
            await _serverManager.StartAsync(_settingsService.Current);
        }
    }

    private void OnFooterUpdateClick(object? sender, RoutedEventArgs e)
    {
        var url = _updateChecker.LastResult?.DownloadUrl
            ?? _updateChecker.LastResult?.ReleaseUrl
            ?? AppMetadata.ReleasesUrl;
        _webUiPresenter.Open(url);
    }

    private void OnFooterDomainClick(object? sender, RoutedEventArgs e) =>
        _webUiPresenter.Open(AppMetadata.WebsiteUrl);

    private void OnAboutClick(object? sender, RoutedEventArgs e) =>
        ShowAboutWindow();

    private async Task CopyTextAsync(string text)
    {
        if (Clipboard != null)
        {
            await Clipboard.SetTextAsync(text);
        }
    }
}
