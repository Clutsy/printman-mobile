using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Printman.Mobile.Core;
using Printman.Mobile.Print;

namespace Printman.Mobile.UI;

public sealed class SettingsTab : UserControl, ITabHost
{
    private const string AppVersion = "1.3.0";
    private readonly MainView _shell;
    private readonly AppGraph _graph;

    private StackPanel? _serversContainer;
    private TextBlock? _printServiceStatusText, _diagnosticsServerText, _diagnosticsResultText;
    private TapControl? _testConnectionButton;
    private Selector<string>? _themeSelector, _languageSelector;
    private bool _testing;
    private string _diagnosticsResult = "";
    private bool _diagnosticsResultError;

    public SettingsTab(MainView shell, AppGraph graph)
    {
        _shell = shell;
        _graph = graph;
        Rebuild();
    }

    public void OnShown()
    {
        RefreshServers();
        UpdatePrintServiceStatus();
        RefreshDiagnosticsInfo();
    }

    public void OnHidden()
    {
    }

    public void OnExternalServerChange()
    {
        RefreshServers();
        UpdatePrintServiceStatus();
        RefreshDiagnosticsInfo();
    }

    public void Rebuild()
    {
        var p = AppTheme.P;
        _serversContainer = null;
        _printServiceStatusText = _diagnosticsServerText = _diagnosticsResultText = null;
        _testConnectionButton = null;
        _themeSelector = _languageSelector = null;

        var content = Ui.V(14);
        content.Margin = new Thickness(16, 14, 16, 24);
        content.Children.Add(Ui.Title(Loc.T("settings_title")));

        // Servers
        var serversStack = Ui.V(8);
        serversStack.Children.Add(Ui.Section(Loc.T("section_servers")));
        _serversContainer = Ui.V(8);
        serversStack.Children.Add(_serversContainer);
        serversStack.Children.Add(Ui.Button(Loc.T("add_server"), () => _shell.OpenServerEdit(null), Ui.ButtonKind.Tonal, "add", stretch: true));
        content.Children.Add(Ui.Card(serversStack));

        // Print service
        var serviceStack = Ui.V(8);
        serviceStack.Children.Add(Ui.Section(Loc.T("section_print_service")));
        _printServiceStatusText = Ui.Body("");
        serviceStack.Children.Add(_printServiceStatusText);
        serviceStack.Children.Add(Ui.Muted(Loc.T("print_service_info")));
        serviceStack.Children.Add(Ui.Button(Loc.T("open_android_print_settings"), OpenAndroidPrintSettings, Ui.ButtonKind.Tonal, "print", stretch: true));
        content.Children.Add(Ui.Card(serviceStack));

        // Appearance
        var appearance = Ui.V(8);
        appearance.Children.Add(Ui.Section(Loc.T("section_appearance")));
        appearance.Children.Add(Ui.Muted(Loc.T("theme_label")));
        _themeSelector = new Selector<string>();
        _themeSelector.SetItems(new List<(string? Value, string Label)>
        {
            ("system", Loc.T("theme_system")),
            ("light", Loc.T("theme_light")),
            ("dark", Loc.T("theme_dark")),
        }, _graph.Settings.ThemeMode);
        _themeSelector.SelectionChanged += mode =>
        {
            if (mode == null || mode == _graph.Settings.ThemeMode) return;
            _graph.Settings.ThemeMode = mode;
            AppTheme.SetMode(mode);
        };
        appearance.Children.Add(_themeSelector);
        appearance.Children.Add(Ui.Muted(Loc.T("language_label")));
        _languageSelector = new Selector<string>();
        _languageSelector.SetItems(new List<(string? Value, string Label)>
        {
            ("system", Loc.T("language_system")),
            ("en", Loc.T("language_english")),
            ("it", Loc.T("language_italian")),
            ("es", Loc.T("language_spanish")),
            ("fr", Loc.T("language_french")),
            ("de", Loc.T("language_german")),
            ("pt", Loc.T("language_portuguese")),
        }, _graph.Settings.LanguageTag);
        _languageSelector.SelectionChanged += tag =>
        {
            if (tag == null || tag == _graph.Settings.LanguageTag) return;
            _graph.Settings.LanguageTag = tag;
            Loc.Apply(tag);
            _shell.RebuildAll();
        };
        appearance.Children.Add(_languageSelector);
        content.Children.Add(Ui.Card(appearance));

        // Diagnostics
        var diagnostics = Ui.V(8);
        diagnostics.Children.Add(Ui.Section(Loc.T("section_diagnostics")));
        diagnostics.Children.Add(Ui.Muted(Loc.T("diagnostics_current_server")));
        _diagnosticsServerText = Ui.Body("");
        diagnostics.Children.Add(_diagnosticsServerText);
        _testConnectionButton = Ui.Button(Loc.T("test_connection_button"), () => _ = RunDiagnosticsAsync(), Ui.ButtonKind.Tonal, "refresh", stretch: true);
        diagnostics.Children.Add(_testConnectionButton);
        _diagnosticsResultText = Ui.Text(_diagnosticsResult, 12, _diagnosticsResultError ? p.StatusError : p.OnSurface);
        diagnostics.Children.Add(_diagnosticsResultText);
        content.Children.Add(Ui.Card(diagnostics));

        // About
        var about = Ui.V(8);
        about.Children.Add(Ui.Section(Loc.T("section_about")));
        about.Children.Add(Ui.Text(Loc.T("about_version", AppVersion), 13, p.OnSurface, FontWeight.SemiBold));
        about.Children.Add(Ui.Body(Loc.T("about_description")));
        about.Children.Add(Ui.Muted(Loc.T("license_label")));
        about.Children.Add(Ui.Muted(Loc.T("license_text")));
        about.Children.Add(Ui.Alert(Loc.T("cleartext_warning"), p.AlertWarningBg, p.AlertWarningFg));
        content.Children.Add(Ui.Card(about));

        // Credits
        var credits = Ui.V(4);
        credits.Children.Add(Ui.Section(Loc.T("section_credits")));
        credits.Children.Add(Ui.Link(Loc.T("credit_mobile"), () =>
            AndroidHelpers.OpenUrl(_graph.Context, "https://github.com/Clutsy/printman-mobile")));
        credits.Children.Add(Ui.Link(Loc.T("credit_upstream"), () =>
            AndroidHelpers.OpenUrl(_graph.Context, "https://github.com/EslaMx7/printman")));
        content.Children.Add(Ui.Card(credits));

        Content = new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        RefreshServers();
        UpdatePrintServiceStatus();
        RefreshDiagnosticsInfo();
    }

    private static string ServerLabel(ServerConfig server) =>
        string.IsNullOrWhiteSpace(server.Name) ? server.Url : server.Name;

    private void RefreshServers()
    {
        if (_serversContainer == null) return;
        var p = AppTheme.P;
        _serversContainer.Children.Clear();
        var servers = _graph.Servers.All();
        if (servers.Count == 0)
        {
            var empty = Ui.Muted(Loc.T("servers_empty"));
            empty.Margin = new Thickness(0, 4);
            _serversContainer.Children.Add(empty);
            return;
        }
        foreach (var server in servers)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };

            var radioDot = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                BorderBrush = server.IsDefault ? p.BrandPrimary : p.Outline,
                BorderThickness = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Border
                {
                    Width = 10,
                    Height = 10,
                    CornerRadius = new CornerRadius(5),
                    Background = p.BrandPrimary,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsVisible = server.IsDefault,
                },
            };
            var radioTap = new TapControl
            {
                Width = 36,
                MinHeight = 44,
                CornerRadius = new CornerRadius(18),
                Child = radioDot,
                Tap = () => SetDefault(server),
            };
            AutomationProperties.SetName(radioTap, Loc.T("default_checkbox"));
            grid.Children.Add(radioTap);

            var nameRow = Ui.H(6);
            nameRow.Children.Add(Ui.Text(ServerLabel(server), 15, p.OnSurface, FontWeight.SemiBold, wrap: false));
            if (server.IsDefault)
            {
                var suffix = Loc.T("default_printer_suffix").Trim();
                if (suffix.Length > 0)
                {
                    var badge = new BadgeView();
                    badge.Set(suffix, p.BrandContainer, p.BrandOnContainer);
                    badge.VerticalAlignment = VerticalAlignment.Center;
                    nameRow.Children.Add(badge);
                }
            }
            var nameStack = Ui.V(2);
            nameStack.Children.Add(nameRow);
            nameStack.Children.Add(Ui.Text(server.Url, 12, p.OnSurfaceVariant, wrap: false));
            nameStack.VerticalAlignment = VerticalAlignment.Center;
            var nameTap = new TapControl
            {
                Child = nameStack,
                Margin = new Thickness(4, 0, 4, 0),
                Padding = new Thickness(2, 6),
                Tap = () => SetDefault(server),
            };
            Grid.SetColumn(nameTap, 1);
            grid.Children.Add(nameTap);

            var edit = Ui.IconButton("edit", Loc.T("edit_server_title"), p.BrandPrimary, () => _shell.OpenServerEdit(server.Id));
            Grid.SetColumn(edit, 2);
            grid.Children.Add(edit);
            var delete = Ui.IconButton("delete", Loc.T("delete_server"), p.StatusError, () => _ = ConfirmDeleteAsync(server));
            Grid.SetColumn(delete, 3);
            grid.Children.Add(delete);

            _serversContainer.Children.Add(new Border
            {
                Background = p.SurfaceVariant,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(4, 4, 2, 4),
                Child = grid,
            });
        }
    }

    private void SetDefault(ServerConfig server)
    {
        if (server.IsDefault) return;
        _graph.Servers.SetDefault(server.Id);
        _graph.Events.SelectServer(server.Id);
        RefreshServers();
        RefreshDiagnosticsInfo();
    }

    private async Task ConfirmDeleteAsync(ServerConfig server)
    {
        var label = ServerLabel(server);
        var ok = await _shell.ShowConfirmAsync(Loc.T("delete_server"),
            Loc.T("delete_server_confirm", label), Loc.T("delete"), destructive: true);
        if (!ok) return;
        _graph.Servers.Delete(server.Id);
        _graph.ClearServerCache(server.Id);
        _graph.Log.Add("info", $"Server removed: {label}", null, server.Id, "app");
        var nextDefault = _graph.Servers.DefaultServer();
        _graph.Events.SelectServer(nextDefault?.Id);
        PrintmanPrintService.RefreshDiscoveryNow();
        _shell.NotifyServersChanged();
    }

    private bool IsPrintServiceEnabled()
    {
        try
        {
            var value = Android.Provider.Settings.Secure.GetString(_graph.Context.ContentResolver, "enabled_print_services");
            return value != null && value.Contains("PrintmanPrintService");
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void UpdatePrintServiceStatus()
    {
        if (_printServiceStatusText == null) return;
        var enabled = IsPrintServiceEnabled();
        var label = Loc.T(enabled ? "service_enabled_yes" : "service_enabled_no");
        _printServiceStatusText.Text = Loc.T("print_service_status", label);
    }

    private void OpenAndroidPrintSettings()
    {
        try
        {
            var intent = new Android.Content.Intent(Android.Provider.Settings.ActionPrintSettings);
            intent.AddFlags(Android.Content.ActivityFlags.NewTask);
            _graph.Context.StartActivity(intent);
        }
        catch (Android.Content.ActivityNotFoundException)
        {
            try
            {
                var intent = new Android.Content.Intent(Android.Provider.Settings.ActionSettings);
                intent.AddFlags(Android.Content.ActivityFlags.NewTask);
                _graph.Context.StartActivity(intent);
            }
            catch (Exception)
            {
                _shell.Toast(Loc.T("error_generic", "settings"));
            }
        }
    }

    private void RefreshDiagnosticsInfo()
    {
        if (_diagnosticsServerText == null) return;
        var server = _graph.Servers.DefaultServer();
        if (server == null)
        {
            _diagnosticsServerText.Text = Loc.T("diagnostics_none");
            _testConnectionButton?.SetEnabled(false);
            _diagnosticsResult = "";
            _diagnosticsResultError = false;
            if (_diagnosticsResultText != null) _diagnosticsResultText.Text = "";
            return;
        }
        _diagnosticsServerText.Text = ServerLabel(server) + "\n" + Loc.T("diagnostics_url", server.Url);
        _testConnectionButton?.SetEnabled(!_testing);
    }

    private async Task RunDiagnosticsAsync()
    {
        if (_testing) return;
        var server = _graph.Servers.DefaultServer();
        if (server == null) return;
        var api = _graph.ApiFor(server);
        _testing = true;
        _testConnectionButton?.SetEnabled(false);
        _diagnosticsResult = Loc.T("diagnostics_testing");
        _diagnosticsResultError = false;
        if (_diagnosticsResultText != null)
        {
            _diagnosticsResultText.Text = _diagnosticsResult;
            _diagnosticsResultText.Foreground = AppTheme.P.OnSurfaceVariant;
        }
        try
        {
            var info = await Task.Run(() => api.TestConnectionAsync()).ConfigureAwait(true);
            _graph.Capabilities[server.Id] = info.Capabilities;
            var platformPart = !string.IsNullOrWhiteSpace(info.Platform) && info.Platform != "unknown"
                ? $" · {info.Platform}"
                : "";
            var versionPart = $"{ServerLabel(server)} ({info.ServerVersion}{platformPart})";
            _diagnosticsResult = Loc.T("diagnostics_ok", versionPart) + "\n" +
                                 Loc.T("diagnostics_url", server.Url) + "\n" +
                                 Loc.T("diagnostics_printers", info.PrinterCount) + "\n" +
                                 Loc.T("diagnostics_capabilities",
                                     Loc.T(info.Capabilities.ExtendedApi ? "diagnostics_yes" : "diagnostics_no"));
            _diagnosticsResultError = false;
        }
        catch (Exception e)
        {
            _diagnosticsResult = ErrorMessages.Describe(e);
            _diagnosticsResultError = true;
        }
        finally
        {
            _testing = false;
        }
        if (_diagnosticsResultText != null)
        {
            _diagnosticsResultText.Text = _diagnosticsResult;
            _diagnosticsResultText.Foreground = _diagnosticsResultError ? AppTheme.P.StatusError : AppTheme.P.OnSurface;
        }
        _testConnectionButton?.SetEnabled(true);
    }
}
