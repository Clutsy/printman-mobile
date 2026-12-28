using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Shapes;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Threading;
using Printman.Core.Models;
using Printman.Desktop.Localization;
using Printman.Desktop.Resources;
using Printman.Desktop.Services;
using Printman.Desktop.Themes;
using Printman.Services;

namespace Printman.Desktop.Views;

/// <summary>
/// The settings controls of the main window: the two print lanes (native printing and browser printing)
/// and the General card. Every control binds to the one <see cref="SettingsService"/>.
/// </summary>
public partial class MainWindow
{
    private const int MinPort = 1;
    private const int MaxPort = 65535;

    private bool _isLoadingSettings;
    private bool _hasServerAffectingChange;
    private bool _printersListBuilt;
    private string _printerRowsKey = "";
    private readonly List<PrinterRow> _printerRows = [];

    /// <summary>One row of the printer list: a checkbox, a status tag, and the IPP address while sharing.</summary>
    private sealed class PrinterRow
    {
        public required string Name { get; init; }
        public required bool IsDefault { get; init; }
        public required CheckBox Box { get; init; }
        public required TextBlock Tag { get; init; }
        public required Ellipse Dot { get; init; }
        public required SelectableTextBlock Address { get; init; }
        public required Button Copy { get; init; }
        public required Path CopyIcon { get; init; }
        public string CopyText { get; set; } = "";
    }

    private void InitializeSettingsSection()
    {
        _settingsService.Changed += OnSettingsChanged;
        LoadSettingsIntoControls();
        UpdateLaunchAtLoginAvailability();
        RebuildPrintersList();
        UpdateRestartBar();
    }

    private void OnSettingsChanged(object? source) =>
        Dispatcher.UIThread.Post(() => ReloadSettingsFromExternal(source));

    /// <summary>
    /// Reloads controls after an external settings change. A change this window made is skipped so
    /// keyboard focus survives. An external change clears the pending restart flag and hides the bar.
    /// </summary>
    internal void ReloadSettingsFromExternal(object? source = null)
    {
        if (ReferenceEquals(source, this))
        {
            UpdateLaneVisuals();
            return;
        }

        LoadSettingsIntoControls();
        RebuildPrintersList();
        _hasServerAffectingChange = false;
        UpdateRestartBar();
    }

    private void LoadSettingsIntoControls()
    {
        var settings = _settingsService.Current;
        _isLoadingSettings = true;
        try
        {
            EnableSharingCheckBox.IsChecked = settings.Sharing.Enabled;
            EnableWebUiCheckBox.IsChecked = settings.WebUi.Enabled;
            WebPortTextBox.Text = (settings.WebUi.Port > 0 ? settings.WebUi.Port : ServerDefaults.WebPort).ToString();
            RequirePinCheckBox.IsChecked = settings.WebUi.RequirePin;
            CustomPinTextBox.Text = settings.WebUi.Pin ?? "";
            StartMinimizedCheckBox.IsChecked = settings.General.StartMinimized;
            LaunchAtLoginCheckBox.IsChecked = settings.General.LaunchAtLogin;
            MinimizeToTrayCheckBox.IsChecked = settings.General.MinimizeToTray;
            AutoStartCheckBox.IsChecked = settings.General.AutoStartServer;
            ForceMonochromeCheckBox.IsChecked = settings.Printing.ForceMonochrome;
            UpdateControlEnabledStates();
        }
        finally
        {
            _isLoadingSettings = false;
        }
        UpdatePortValidation();
        UpdatePinValidation();
        UpdateLaneVisuals();
    }

    /// <summary>One switch per lane. A lane that is off greys out and disables everything in it.</summary>
    private void UpdateControlEnabledStates()
    {
        bool nativeOn = EnableSharingCheckBox.IsChecked == true;
        NativeBody.IsEnabled = nativeOn;
        NativeBody.Opacity = nativeOn ? 1.0 : 0.5;

        bool webOn = EnableWebUiCheckBox.IsChecked == true;
        WebBody.IsEnabled = webOn;
        WebBody.Opacity = webOn ? 1.0 : 0.5;
        CustomPinTextBox.IsEnabled = webOn && RequirePinCheckBox.IsChecked == true;
    }

    private void SaveControlsToSettings()
    {
        _settingsService.Update(s =>
        {
            s.General.StartMinimized = StartMinimizedCheckBox.IsChecked == true;
            s.General.AutoStartServer = AutoStartCheckBox.IsChecked == true;
            s.General.MinimizeToTray = MinimizeToTrayCheckBox.IsChecked == true;
            s.Printing.ForceMonochrome = ForceMonochromeCheckBox.IsChecked == true;
            s.Sharing.Enabled = EnableSharingCheckBox.IsChecked == true;
            s.WebUi.Enabled = EnableWebUiCheckBox.IsChecked == true;
            s.WebUi.RequirePin = RequirePinCheckBox.IsChecked == true;
        }, this);
    }

    /// <summary>
    /// The macOS guard: a bundle on a mounted disk image or in an App Translocation folder moves when
    /// the volume unmounts, so it cannot own a login entry. Windows and Linux always allow the checkbox.
    /// </summary>
    private void UpdateLaunchAtLoginAvailability()
    {
        bool supported;
        try
        {
            supported = _loginItem.IsSupportedLocation(_loginItem.CurrentTarget);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"LoginItem: {ex.Message}");
            supported = true;
        }

        LaunchAtLoginCheckBox.IsEnabled = supported;
        LaunchAtLoginHintText.IsVisible = !supported;
    }

    /// <summary>
    /// Writes the OS entry first and the setting second. A failed write reverts the checkbox, shows
    /// the inline error, and logs the OS message, so the saved setting never claims an entry that
    /// does not exist.
    /// </summary>
    private void OnLaunchAtLoginToggled(object? sender, RoutedEventArgs e)
    {
        if (_isLoadingSettings)
        {
            return;
        }

        bool wanted = LaunchAtLoginCheckBox.IsChecked == true;
        try
        {
            if (wanted)
            {
                _loginItem.Enable(_loginItem.CurrentTarget);
            }
            else
            {
                _loginItem.Disable();
            }
        }
        catch (Exception ex)
        {
            RevertLaunchAtLogin(wanted);
            LaunchAtLoginErrorText.IsVisible = true;
            AppendActivityLine(Loc.Format(nameof(Strings.Activity_LaunchAtLoginFailed), ex.Message));
            return;
        }

        LaunchAtLoginErrorText.IsVisible = false;
        _settingsService.Update(s => s.General.LaunchAtLogin = wanted, this);
    }

    /// <summary>Puts the checkbox back where it was without entering the OS write path again.</summary>
    private void RevertLaunchAtLogin(bool wanted)
    {
        _isLoadingSettings = true;
        try
        {
            LaunchAtLoginCheckBox.IsChecked = !wanted;
        }
        finally
        {
            _isLoadingSettings = false;
        }
    }

    /// <summary>Header chips and the Start button follow the two lane switches and the server state.</summary>
    private void UpdateLaneVisuals()
    {
        if (_serverManager is null)
        {
            return;
        }

        var settings = _settingsService.Current;
        var state = CurrentState;
        var info = _activeRuntimeInfo;

        ApplyChip(NativeChip, NativeChipText, ThemeKeys.LaneNativeAccent, ThemeKeys.LaneNativeTint,
            live: info?.SharingEnabled == true && settings.Sharing.Enabled,
            ready: settings.Sharing.Enabled,
            Strings.Chip_NativeLive, Strings.Chip_NativeReady, Strings.Chip_NativeOff);
        ApplyChip(WebChip, WebChipText, ThemeKeys.LaneWebAccent, ThemeKeys.LaneWebTint,
            live: info?.WebUiEnabled == true && settings.WebUi.Enabled,
            ready: settings.WebUi.Enabled,
            Strings.Chip_WebLive, Strings.Chip_WebReady, Strings.Chip_WebOff);

        UpdateStatusHeader(state, info);
        UpdateWebLanePlaceholder();
    }

    private void ApplyChip(Border chip, TextBlock text, string accentKey, string tintKey, bool live, bool ready,
        string liveText, string readyText, string offText)
    {
        text.Text = live ? liveText : ready ? readyText : offText;
        chip.BorderThickness = new Thickness(1);
        if (live)
        {
            chip.Bind(Border.BackgroundProperty, this.GetResourceObservable(tintKey));
            chip.Bind(Border.BorderBrushProperty, this.GetResourceObservable(tintKey));
            text.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(accentKey));
        }
        else
        {
            chip.Background = null;
            chip.Bind(Border.BorderBrushProperty, this.GetResourceObservable(ThemeKeys.CardBorder));
            text.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(ThemeKeys.TextMuted));
        }
        AutomationProperties.SetName(chip, text.Text);
    }

    /// <summary>True when at least one lane is on, so Start Sharing has something to start.</summary>
    private bool AnyLaneOn
    {
        get
        {
            var s = _settingsService.Current;
            return s.Sharing.Enabled || s.WebUi.Enabled;
        }
    }

    /// <summary>A 16 pixel outline icon from <c>Themes/Icons.axaml</c>. It takes its color from the button around it.</summary>
    private Path NewIcon(string geometryKey)
    {
        var icon = new Path { Classes = { "icon" } };
        icon.Bind(Path.DataProperty, this.GetResourceObservable(geometryKey));
        return icon;
    }

    /// <summary>Shows a check mark in place of an icon for a moment, as copy feedback.</summary>
    private async Task FlashCheckAsync(Path icon)
    {
        var original = icon.Data;
        if (this.TryFindResource("IconCheck", ActualThemeVariant, out var check) && check is Geometry geometry)
        {
            icon.Data = geometry;
            await Task.Delay(1200);
            if (ReferenceEquals(icon.Data, geometry))
            {
                icon.Data = original;
            }
        }
    }

    // ---- Printer list (the one list for the native lane) ----

    private void RebuildPrintersList()
    {
        var printers = _serverManager.InstalledPrinters;
        var names = printers.Select(p => p.Name).ToList();

        // The old "Share all printers" flag is retired. Turn it into an explicit selection once.
        if (_settingsService.MigrateShareAll(names))
        {
            return; // The Changed event reloads this list.
        }

        var key = string.Join("\n", names) + "|" + string.Join("\n", printers.Where(p => p.IsDefault).Select(p => p.Name));
        if (_printersListBuilt && key == _printerRowsKey)
        {
            UpdatePrinterRowStates();
            return;
        }

        _printersListBuilt = true;
        _printerRowsKey = key;
        _printerRows.Clear();
        PrintersListPanel.Children.Clear();

        if (printers.Count == 0)
        {
            var emptyText = new TextBlock
            {
                Text = Strings.Printers_None,
                FontSize = 12,
                Margin = new Thickness(12, 10),
                TextWrapping = TextWrapping.Wrap
            };
            emptyText.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(ThemeKeys.TextMuted));
            PrintersListPanel.Children.Add(emptyText);
            UpdatePrinterSummary();
            return;
        }

        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        bool first = true;
        foreach (var printer in printers)
        {
            var name = printer.Name;
            var cb = new CheckBox { Content = name, Tag = name, FontSize = 15, FontWeight = FontWeight.SemiBold };
            AutomationProperties.SetAutomationId(cb, UniqueId(AutomationIds.SettingsPrinter(name), usedIds));
            AutomationProperties.SetName(cb, Loc.Format(nameof(Strings.A11y_SharePrinter), name));
            cb.IsCheckedChanged += (_, _) => OnPrinterCheckChanged(cb);

            var tag = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            tag.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(ThemeKeys.TextMuted));
            var dot = new Ellipse { Width = 8, Height = 8, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
            dot.Bind(Shape.FillProperty, this.GetResourceObservable(ThemeKeys.StatusSuccess));
            // Same fixed column in every row keeps the status tags aligned.
            var tagPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            tagPanel.Children.Add(dot);
            tagPanel.Children.Add(tag);

            var address = new SelectableTextBlock
            {
                FontFamily = new FontFamily("Consolas,Menlo,monospace"),
                FontSize = 13,
                FlowDirection = FlowDirection.LeftToRight,
                VerticalAlignment = VerticalAlignment.Center
            };
            address.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(ThemeKeys.TextMuted));

            var copyIcon = NewIcon("IconCopy");
            var copy = new Button { Classes = { "iconButton" }, Content = copyIcon, Margin = new Thickness(2, -6, 0, -6), IsVisible = false };
            ToolTip.SetTip(copy, Strings.Action_CopyUrl);
            var cardId = UniqueId(AutomationIds.Slug(name), usedIds);
            AutomationProperties.SetAutomationId(address, AutomationIds.SharedPrinterUrl(cardId));
            AutomationProperties.SetName(address, Loc.Format(nameof(Strings.A11y_AddressOf), name));
            AutomationProperties.SetAutomationId(copy, AutomationIds.SharedPrinterCopy(cardId));
            AutomationProperties.SetName(copy, Loc.Format(nameof(Strings.A11y_CopyAddressFor), name));

            var row = new PrinterRow
            {
                Name = name,
                IsDefault = printer.IsDefault,
                Box = cb,
                Tag = tag,
                Dot = dot,
                Address = address,
                Copy = copy,
                CopyIcon = copyIcon
            };
            copy.Click += async (_, _) => await CopyWithFeedbackAsync(copy, row.CopyText);

            var grid = new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,150"),
                RowDefinitions = RowDefinitions.Parse("Auto,Auto"),
                ColumnSpacing = 10
            };
            var printerIcon = new Border
            {
                Child = NewIcon("IconPrinter"),
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(10),
                VerticalAlignment = VerticalAlignment.Center
            };
            printerIcon.Bind(Border.BackgroundProperty, this.GetResourceObservable(ThemeKeys.HomeWash));
            Grid.SetRowSpan(printerIcon, 2);
            grid.Children.Add(printerIcon);
            Grid.SetColumn(cb, 1);
            Grid.SetColumn(tagPanel, 2);
            grid.Children.Add(cb);
            grid.Children.Add(tagPanel);
            var addressLine = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
            address.TextWrapping = TextWrapping.Wrap;
            Grid.SetColumn(copy, 1);
            addressLine.Children.Add(address);
            addressLine.Children.Add(copy);
            Grid.SetColumn(addressLine, 1);
            Grid.SetRow(addressLine, 1);
            grid.Children.Add(addressLine);

            var border = new Border
            {
                Padding = new Thickness(14, 10),
                BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0),
                Child = grid
            };
            border.Bind(Border.BorderBrushProperty, this.GetResourceObservable(ThemeKeys.CardBorder));
            first = false;

            _printerRows.Add(row);
            PrintersListPanel.Children.Add(border);
        }

        UpdatePrinterRowStates();
    }

    /// <summary>The names that are ticked. An empty selection means the system default printer, like the server.</summary>
    private HashSet<string> EffectiveSelection()
    {
        var selected = new HashSet<string>(_settingsService.Current.Sharing.SelectedPrinters, StringComparer.OrdinalIgnoreCase);
        if (selected.Count == 0 && _serverManager.InstalledPrinters.FirstOrDefault(p => p.IsDefault) is { } def)
        {
            selected.Add(def.Name);
        }
        return selected;
    }

    /// <summary>Refreshes check states, tags, and IPP addresses without rebuilding rows, so focus stays put.</summary>
    private void UpdatePrinterRowStates()
    {
        var selected = EffectiveSelection();
        var settings = _settingsService.Current;
        var info = _activeRuntimeInfo;
        int hostIndex = IppHostSelectorPanel.IsVisible && IppHostSelector.SelectedIndex >= 0 ? IppHostSelector.SelectedIndex : 0;

        _isLoadingSettings = true;
        try
        {
            foreach (var row in _printerRows)
            {
                bool ticked = selected.Contains(row.Name);
                row.Box.IsChecked = ticked;

                var shared = info is { SharingEnabled: true }
                    ? info.SharedPrinters.FirstOrDefault(sp => string.Equals(sp.SystemName, row.Name, StringComparison.OrdinalIgnoreCase))
                    : null;

                bool live = ticked && settings.Sharing.Enabled && shared is not null;
                row.Dot.IsVisible = live;
                if (!ticked || !settings.Sharing.Enabled)
                {
                    row.Tag.Text = Strings.Printer_TagNotShared;
                }
                else
                {
                    row.Tag.Text = live ? Strings.Printer_TagShared : Strings.Printer_TagWillShare;
                }

                if (ticked && shared is not null && info is not null)
                {
                    var url = shared.IppUrls.Count > 0
                        ? shared.IppUrls[Math.Clamp(hostIndex, 0, shared.IppUrls.Count - 1)]
                        : $"ipp://localhost:{info.IppPort}/{shared.ResourcePath}";
                    row.Address.Text = url;
                    row.Address.IsVisible = true;
                    row.Copy.IsVisible = true;
                    row.CopyText = url;
                    ToolTip.SetTip(row.Address, url);
                }
                else
                {
                    row.Copy.IsVisible = false;
                    row.CopyText = "";
                    bool showDefault = row.IsDefault;
                    row.Address.Text = showDefault ? Strings.Printer_DefaultNote : "";
                    row.Address.IsVisible = showDefault;
                    row.Address.FontFamily = new FontFamily("Consolas,Menlo,monospace");
                    ToolTip.SetTip(row.Address, null);
                }
            }
        }
        finally
        {
            _isLoadingSettings = false;
        }

        UpdatePrinterSummary();
    }

    private void UpdatePrinterSummary()
    {
        var total = _serverManager.InstalledPrinters.Count;
        var selected = EffectiveSelection();
        int shared = _serverManager.InstalledPrinters.Count(p => selected.Contains(p.Name));
        PrinterSummaryText.Text = total == 0
            ? ""
            : Loc.Format(nameof(Strings.Printer_Summary), shared, Loc.Plural("Shared_Count", total));
    }

    /// <summary>Fills the host dropdown of the printer list. More than one network address shows the dropdown.</summary>
    private void UpdateIppHostSelector(ServerRuntimeInfo? info)
    {
        _isLoadingSettings = true;
        try
        {
            var hostLabels = info is { SharingEnabled: true } && info.SharedPrinters.Count > 0
                ? ExtractIppHostLabels(info)
                : [];
            if (hostLabels.Count > 1)
            {
                IppHostSelectorPanel.IsVisible = true;
                int prevIndex = IppHostSelector.SelectedIndex;
                IppHostSelector.ItemsSource = hostLabels;
                IppHostSelector.SelectedIndex = prevIndex >= 0 && prevIndex < hostLabels.Count ? prevIndex : 0;
            }
            else
            {
                IppHostSelectorPanel.IsVisible = false;
                IppHostSelector.ItemsSource = null;
            }
        }
        finally
        {
            _isLoadingSettings = false;
        }
    }

    private void OnPrinterCheckChanged(CheckBox cb)
    {
        if (_isLoadingSettings) return;

        var selected = _printerRows
            .Where(r => r.Box.IsChecked == true)
            .Select(r => r.Name)
            .ToList();

        _settingsService.Update(s => s.Sharing.SelectedPrinters = selected, this);
        UpdatePrinterRowStates();
        MarkServerAffectingChange(cb);
    }

    private void UpdateRestartBar()
    {
        RestartBar.IsVisible = _hasServerAffectingChange && _serverManager.State == DesktopServerState.Running;
    }

    private void MarkServerAffectingChange(object? sender)
    {
        if (ReferenceEquals(sender, AutoStartCheckBox) || ReferenceEquals(sender, StartMinimizedCheckBox) || ReferenceEquals(sender, MinimizeToTrayCheckBox))
        {
            return; // Auto-start, start minimized, and minimize to tray are not server-affecting changes.
        }

        if (ReferenceEquals(sender, ForceMonochromeCheckBox) && !_settingsService.Current.Sharing.Enabled)
        {
            return; // The policy is read per job. Only the DNS-SD TXT record, built when sharing starts, needs a restart.
        }

        if (_serverManager.State == DesktopServerState.Running)
        {
            _hasServerAffectingChange = true;
            UpdateRestartBar();
        }
    }

    private void OnSettingChanged(object? sender, RoutedEventArgs e)
    {
        if (_isLoadingSettings) return;
        UpdateControlEnabledStates();
        SaveControlsToSettings();
        UpdatePortValidation();
        UpdatePinValidation();
        UpdatePrinterRowStates();
        UpdateLaneVisuals();
        MarkServerAffectingChange(sender);
    }

    private void OnPortTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_isLoadingSettings) return;
        UpdatePortValidation();
    }

    private void OnPinTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_isLoadingSettings) return;
        UpdatePinValidation();
    }

    private void OnPortLostFocus(object? sender, RoutedEventArgs e)
    {
        if (!_isLoadingSettings) CommitPort();
    }

    private void OnPinLostFocus(object? sender, RoutedEventArgs e)
    {
        if (!_isLoadingSettings) CommitPin();
    }

    private void OnTextKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _isLoadingSettings) return;
        if (ReferenceEquals(sender, WebPortTextBox))
        {
            CommitPort();
        }
        else if (ReferenceEquals(sender, CustomPinTextBox))
        {
            CommitPin();
        }
    }

    private bool TryParsePort(out int port) =>
        int.TryParse(WebPortTextBox.Text?.Trim(), out port) && port is >= MinPort and <= MaxPort;

    private void UpdatePortValidation() =>
        PortValidationText.IsVisible = !TryParsePort(out _);

    private bool CommitPort()
    {
        if (!TryParsePort(out int port))
        {
            UpdatePortValidation();
            return false;
        }

        PortValidationText.IsVisible = false;
        if (port == _settingsService.Current.WebUi.Port)
        {
            return true; // Same value, so no second save (for example LostFocus after CommitPendingText).
        }

        _settingsService.Update(s => s.WebUi.Port = port, this);
        MarkServerAffectingChange(WebPortTextBox);
        return true;
    }

    private string? NormalizePinText() =>
        string.IsNullOrWhiteSpace(CustomPinTextBox.Text) ? null : CustomPinTextBox.Text.Trim();

    private bool TryValidatePinText([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? notice)
    {
        notice = null;
        if (RequirePinCheckBox.IsChecked != true)
        {
            return true;
        }

        var raw = NormalizePinText();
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

    private void UpdatePinValidation() =>
        ValidationNoticeText.IsVisible = !TryValidatePinText(out _);

    private bool CommitPin()
    {
        if (!TryValidatePinText(out _))
        {
            UpdatePinValidation();
            return false;
        }

        ValidationNoticeText.IsVisible = false;
        var pin = NormalizePinText();
        if (pin == _settingsService.Current.WebUi.Pin)
        {
            return true; // Same value, so no second save.
        }

        _settingsService.Update(s => s.WebUi.Pin = pin, this);
        MarkServerAffectingChange(CustomPinTextBox);
        return true;
    }

    /// <summary>
    /// Saves a valid port or PIN that the user typed but never committed with Enter or a focus
    /// change. The window calls this before it hides, so a value typed just before is not lost.
    /// </summary>
    internal void CommitPendingText()
    {
        if (_serverManager is null)
        {
            return; // The designer constructor has no live settings to commit to.
        }

        var current = _settingsService.Current;
        if (WebPortTextBox.IsEnabled && TryParsePort(out int port) && port != current.WebUi.Port)
        {
            CommitPort();
        }

        if (CustomPinTextBox.IsEnabled && TryValidatePinText(out _) && NormalizePinText() != current.WebUi.Pin)
        {
            CommitPin();
        }
    }

    private async void OnRefreshPrintersClick(object? sender, RoutedEventArgs e)
    {
        RefreshPrintersButton.IsEnabled = false;
        try
        {
            await _serverManager.RefreshEnvironmentAsync();
        }
        finally
        {
            RefreshPrintersButton.IsEnabled = true;
        }
    }

    private async void OnApplyRestartClick(object? sender, RoutedEventArgs e)
    {
        ApplyRestartButton.IsEnabled = false;
        SaveControlsToSettings();

        bool portOk = CommitPort();
        bool pinOk = CommitPin();
        if (!portOk || !pinOk)
        {
            ShowPage(ConnectButton);
            (portOk ? CustomPinTextBox : WebPortTextBox).Focus();
            ApplyRestartButton.IsEnabled = true;
            return;
        }

        _hasServerAffectingChange = false;
        UpdateRestartBar();
        try
        {
            await _serverManager.RestartAsync(_settingsService.Current);
        }
        finally
        {
            ApplyRestartButton.IsEnabled = true;
        }
    }
}
