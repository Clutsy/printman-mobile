using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using Printman.Core.Models;
using Printman.Desktop.Localization;
using Printman.Desktop.Resources;
using Printman.Desktop.Services;
using Printman.Desktop.Views;
using Printman.Services;

namespace Printman.Desktop;

public partial class App : Avalonia.Application
{
    private readonly WebUiPresenter _webUiPresenter = new();
    private readonly UpdateChecker _updateChecker = new();
    private SettingsService _settingsService = new(new Settings());
    private ILoginItemService _loginItemService = null!;
    private DesktopServerManager _serverManager = null!;
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private MainWindow? _mainWindow;
    private TrayIcon? _trayIcon;
    private readonly NativeMenu _trayMenu = new();
    private bool _isQuitting;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _settingsService = new SettingsService(SettingsStore.Load());

            // The OS login entry wins over the saved setting on every launch. An enabled entry that
            // points at an older path is rewritten here, before the window reads the settings.
            _loginItemService = LoginItemServiceFactory.CreateForCurrentOs();
            LoginItemSync.Apply(_loginItemService, _settingsService);

            _serverManager = new DesktopServerManager(_settingsService);
            _settingsService.Changed += _ => Dispatcher.UIThread.Post(UpdateTrayMenu);

            _mainWindow = new MainWindow(_serverManager, _webUiPresenter, _settingsService, _updateChecker, _loginItemService);
            _mainWindow.QuitRequested = () => _ = RequestQuitAsync();

            // Avalonia shows desktop.MainWindow on its own, so a hidden start must not assign it.
            var startupOptions = StartupOptions.Parse(desktop.Args);
            StartupVisibility.AttachMainWindow(desktop, _mainWindow, startupOptions, _settingsService.Current);

            SetupTrayIcon();
            _serverManager.StateChanged += () => Dispatcher.UIThread.Post(UpdateTrayMenu);

            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
            {
                activatable.Activated += (_, _) => Dispatcher.UIThread.Post(ShowMainWindow);
            }

            // Fire and forget. On Linux the tray host check runs off the UI thread and must not
            // delay the server start below.
            _ = StartupVisibility.ApplyAsync(
                _mainWindow,
                startupOptions,
                _settingsService,
                DBusTrayHostDetector.CreateForCurrentOs());

            // A second launch signals the running instance to show its window.
            SecondInstanceHandler.Attach(Program.SecondInstance, _mainWindow);

            Loc.CultureChanged += () => Dispatcher.UIThread.Post(UpdateTrayMenu);

            _ = InitializeServerAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task InitializeServerAsync()
    {
        await ServerStartup.InitializeAsync(
            _settingsService,
            current => _serverManager.StartAsync(current),
            () => _serverManager.RefreshEnvironmentAsync());

        _ = CheckForUpdatesQuietlyAsync();
    }

    private async Task CheckForUpdatesQuietlyAsync()
    {
        try
        {
            var result = await _updateChecker.CheckForUpdatesAsync();
            if (result.Status == UpdateCheckStatus.UpdateAvailable)
            {
                Dispatcher.UIThread.Post(UpdateTrayMenu);
            }
        }
        catch
        {
            // Startup update checks must never disrupt the tray app.
        }
    }

    private void SetupTrayIcon()
    {
        using var iconStream = AssetLoader.Open(new Uri("avares://printman-desktop/Assets/tray-icon.png"));
        _trayIcon = new TrayIcon
        {
            Icon = new WindowIcon(iconStream),
            ToolTipText = Strings.Tray_ToolTipReady,
            Menu = _trayMenu,
            IsVisible = true
        };
        _trayIcon.Clicked += (_, _) => ShowMainWindow();

        UpdateTrayMenu();
        TrayIcon.SetIcons(this, [_trayIcon]);
    }

    private void UpdateTrayMenu()
    {
        if (_trayIcon == null)
        {
            return;
        }

        var state = _serverManager.State;
        var info = _serverManager.RuntimeInfo;
        var printers = _serverManager.InstalledPrinters;

        _trayIcon.ToolTipText = Loc.Format(nameof(Strings.Tray_ToolTip), FormatStatus(state, info));

        PopulateTrayMenu(_trayMenu, state, info, printers);
    }

    public void PopulateTrayMenu(
        NativeMenu menu,
        DesktopServerState state,
        ServerRuntimeInfo? info,
        IReadOnlyList<PrinterInfo> printers)
    {
        string statusText = Loc.Format(nameof(Strings.Tray_StatusFormat), FormatStatus(state, info));

        menu.Items.Clear();

        var statusItem = TrayMenuIds.Create(AutomationIds.TrayStatus, statusText);
        statusItem.IsEnabled = false;
        menu.Items.Add(statusItem);

        var openWindowItem = TrayMenuIds.Create(AutomationIds.TrayOpen, Strings.Tray_Open);
        openWindowItem.Click += (_, _) => ShowMainWindow();
        menu.Items.Add(openWindowItem);

        menu.Items.Add(new NativeMenuItemSeparator());

        if (state == DesktopServerState.Running)
        {
            var stopItem = TrayMenuIds.Create(AutomationIds.TrayStopSharing, Strings.Action_StopSharing);
            stopItem.Click += async (_, _) => await _serverManager.StopAsync();
            menu.Items.Add(stopItem);
        }
        else if (state != DesktopServerState.Starting)
        {
            var startItem = TrayMenuIds.Create(AutomationIds.TrayStartSharing, Strings.Action_StartSharing);
            startItem.Click += async (_, _) => await _serverManager.StartAsync(_settingsService.Current);
            menu.Items.Add(startItem);
        }

        // Printers submenu
        var printersMenuItem = TrayMenuIds.Create(AutomationIds.TrayPrinters, Strings.Tray_Printers);
        var printersSubMenu = new NativeMenu();
        if (printers.Count == 0)
        {
            var noPrinters = TrayMenuIds.Create(AutomationIds.TrayNoPrinters, Strings.Tray_NoPrinters);
            noPrinters.IsEnabled = false;
            printersSubMenu.Items.Add(noPrinters);
        }
        else
        {
            var selectedSet = GetEffectiveSelectedPrinters(printers);
            var usedTrayIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var printer in printers)
            {
                var printerName = printer.Name;
                var label = printer.IsDefault ? Loc.Format(nameof(Strings.Printer_Default), printerName) : printerName;
                var item = TrayMenuIds.Create(UniqueTrayId(AutomationIds.TrayPrinter(printerName), usedTrayIds), label);
                item.ToggleType = MenuItemToggleType.CheckBox;
                item.IsChecked = selectedSet.Contains(printerName);
                item.Click += async (_, _) => await TogglePrinterFromTrayAsync(printerName, printers);
                printersSubMenu.Items.Add(item);
            }
        }
        printersSubMenu.Items.Add(new NativeMenuItemSeparator());
        var refreshItem = TrayMenuIds.Create(AutomationIds.TrayRefreshPrinters, Strings.Tray_RefreshPrinters);
        refreshItem.Click += async (_, _) => await _serverManager.RefreshEnvironmentAsync();
        printersSubMenu.Items.Add(refreshItem);
        printersMenuItem.Menu = printersSubMenu;
        menu.Items.Add(printersMenuItem);

        // Web UI actions when running
        if (state == DesktopServerState.Running && info?.WebUiEnabled == true && info.LocalUrl != null)
        {
            menu.Items.Add(new NativeMenuItemSeparator());

            var openWebUiItem = TrayMenuIds.Create(AutomationIds.TrayOpenWebUi, Strings.Action_OpenWebUi);
            openWebUiItem.Click += (_, _) => _webUiPresenter.Open(info.LocalUrl);
            menu.Items.Add(openWebUiItem);

            var primaryLanUrl = info.LanUrls.FirstOrDefault() ?? info.LocalUrl;
            var copyUrlItem = TrayMenuIds.Create(AutomationIds.TrayCopyUrl, Strings.Tray_CopyNetworkUrl);
            copyUrlItem.Click += async (_, _) => await CopyToClipboardAsync(primaryLanUrl);
            menu.Items.Add(copyUrlItem);

            if (info.RequireAuth && !string.IsNullOrEmpty(info.Pin))
            {
                var copyPinItem = TrayMenuIds.Create(AutomationIds.TrayCopyPin, Strings.Action_CopyPin);
                copyPinItem.Click += async (_, _) => await CopyToClipboardAsync(info.Pin);
                menu.Items.Add(copyPinItem);
            }
        }

        menu.Items.Add(new NativeMenuItemSeparator());

        var updateLabel = _updateChecker.LastResult?.Status == UpdateCheckStatus.UpdateAvailable &&
                          !string.IsNullOrEmpty(_updateChecker.LastResult.LatestVersion)
            ? Loc.Format(nameof(Strings.Tray_UpdateAvailable), _updateChecker.LastResult.LatestVersion)
            : Strings.Action_CheckUpdates;
        var checkUpdatesItem = TrayMenuIds.Create(AutomationIds.TrayCheckUpdates, updateLabel);
        checkUpdatesItem.Click += (_, _) => OpenAboutDialog(checkForUpdates: true);
        menu.Items.Add(checkUpdatesItem);

        var aboutItem = TrayMenuIds.Create(AutomationIds.TrayAbout, Strings.Tray_About);
        aboutItem.Click += (_, _) => OpenAboutDialog();
        menu.Items.Add(aboutItem);

        var quitItem = TrayMenuIds.Create(AutomationIds.TrayQuit, Strings.Tray_Quit);
        quitItem.Click += async (_, _) => await RequestQuitAsync();
        menu.Items.Add(quitItem);
    }

    private static string UniqueTrayId(string id, HashSet<string> used)
    {
        var candidate = id;
        for (int n = 2; !used.Add(candidate); n++)
        {
            candidate = $"{id}-{n}";
        }
        return candidate;
    }

    /// <summary>Short status text without the "Status:" label, used by the tray tooltip and status item.</summary>
    private static string FormatStatus(DesktopServerState state, ServerRuntimeInfo? info) =>
        state switch
        {
            DesktopServerState.Starting => Strings.Tray_Starting,
            DesktopServerState.Running when info != null => BuildRunningSummary(info),
            DesktopServerState.CupsUnavailable => Strings.Tray_CupsNotRunning,
            DesktopServerState.Error => Strings.Tray_Error,
            _ => Strings.Tray_Stopped
        };

    private void OpenAboutDialog(bool checkForUpdates = false)
    {
        if (_mainWindow != null)
        {
            _mainWindow.ShowAboutWindow(checkForUpdates);
            return;
        }

        var about = new AboutWindow(_webUiPresenter, _updateChecker, checkForUpdates);
        about.Show();
    }

    private async Task TogglePrinterFromTrayAsync(string printerName, IReadOnlyList<PrinterInfo> printers)
    {
        var current = GetEffectiveSelectedPrinters(printers);
        if (!current.Remove(printerName))
        {
            current.Add(printerName);
        }

        _settingsService.Update(s => s.Sharing.SelectedPrinters = current.ToList());

        if (_serverManager.State == DesktopServerState.Running)
        {
            await _serverManager.RestartAsync(_settingsService.Current);
        }
        else
        {
            UpdateTrayMenu();
        }
    }

    private HashSet<string> GetEffectiveSelectedPrinters(IReadOnlyList<PrinterInfo> printers)
    {
        var set = new HashSet<string>(_settingsService.Current.Sharing.SelectedPrinters, StringComparer.OrdinalIgnoreCase);
        if (set.Count == 0 && printers.FirstOrDefault(p => p.IsDefault) is { } def)
        {
            set.Add(def.Name);
        }
        return set;
    }

    private void ShowMainWindow()
    {
        if (_mainWindow == null)
        {
            return;
        }

        _mainWindow.ShowFromTray();
    }

    private async Task CopyToClipboardAsync(string text)
    {
        if (_mainWindow?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    private static string BuildRunningSummary(ServerRuntimeInfo info)
    {
        var parts = new List<string>();
        if (info.SharingEnabled)
        {
            int count = info.SharedPrinters.Count;
            parts.Add(Loc.Plural("Tray_Shared", count));
        }
        if (info.WebUiEnabled)
        {
            parts.Add(Loc.Format(nameof(Strings.Tray_Web), info.WebPort));
        }
        return parts.Count > 0 ? string.Join(Strings.List_Separator, parts) : Strings.Tray_Running;
    }

    private async Task RequestQuitAsync()
    {
        if (_isQuitting)
        {
            return;
        }
        _isQuitting = true;

        _mainWindow?.MarkQuitting();
        _updateChecker.Dispose();

        try
        {
            await _serverManager.DisposeAsync();
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Shutdown error: {ex}");
        }

        if (_trayIcon != null)
        {
            _trayIcon.IsVisible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _desktop?.Shutdown(0);
    }
}
