using CheckBox = Avalonia.Controls.CheckBox;
using ProgressBar = Avalonia.Controls.ProgressBar;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Printman.Mobile.Core;

namespace Printman.Mobile.UI;

public sealed class PrintTab : UserControl, ITabHost
{
    private readonly MainView _shell;
    private readonly AppGraph _graph;

    // Persistent state (kept across UI rebuilds for theme/language changes).
    private List<ServerConfig> _servers = new();
    private ServerConfig? _activeServer;
    private PrintmanApi? _activeApi;
    private string? _loadedServerKey;
    private Capabilities _capabilities = Capabilities.Legacy();
    private List<Printer> _printers = new();
    private bool _forceMonochrome;
    private string? _currentPrinterName;
    private string _userColorChoice = "default";
    private string _color = "default";
    private bool _colorLocked;
    private string _pagesMode = "all";
    private string _pagesValueText = "";
    private string? _paperValue;
    private string _orientation = "auto";
    private string _duplex = "default";
    private string _copiesText = "1";
    private bool _remember;
    private bool _suppressOptionEvents;
    private string _statusValue = "";
    private bool _statusError;

    private readonly List<StagedFile> _stagedFiles = new();
    private readonly Dictionary<string, CancellationTokenSource> _stageCts = new();
    private readonly Dictionary<string, HashSet<string>> _queuedNamesByPrinter = new();
    private long _lastQueueRefreshAt;

    private bool _serverLoaded;
    private bool _uploading;
    private bool _batchActive;
    private bool _cancelRequested;
    private int _loadGeneration;
    private string? _lastBatchId;
    private string? _lastBatchPrinter;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _batchCts;

    // Controls, recreated by Rebuild().
    private TextBlock? _statusText, _filesCountText, _filesEmptyText, _filesPreparingText, _previewHint,
        _uploadLimitText, _duplicateWarningText, _uploadProgressText, _forceMonoNoteText, _batchMessage;
    private Border? _serverCard, _noServerCard, _duplicateWarningBox, _forceMonoNoteBox, _batchCard;
    private StackPanel? _printContent, _uploadProgressContainer;
    private TapControl? _dropZone, _printRefreshButton, _resetButton, _printButton, _cancelBatchButton;
    private Selector<string>? _serverSelector, _printerSelector, _orientationSelector, _pagesModeSelector,
        _duplexSelector, _colorSelector;
    private Selector<string?>? _paperSelector;
    private BadgeView? _printerBadge;
    private StackPanel? _stagedContainer, _printerChipsContainer;
    private ScrollViewer? _printerChipsScroll;
    private TextField? _copiesField, _pagesValueField;
    private CheckBox? _rememberCheck;
    private ProgressBar? _uploadProgressBar, _batchProgressBar;

    public PrintTab(MainView shell, AppGraph graph)
    {
        _shell = shell;
        _graph = graph;
        _remember = graph.Settings.RememberSettings;
        Rebuild();
    }

    public void OnShown()
    {
        ReloadServers();
        MaybeRefreshQueueNames();
        _ = ConsumePendingSharesAsync();
    }

    public void OnHidden()
    {
    }

    public void OnExternalServerChange()
    {
        ReloadServers();
    }

    public void UpdateBottomInset(double bottom)
    {
    }

    public void CancelNetworkWork()
    {
        try { _loadCts?.Cancel(); } catch (Exception) { }
        try { _batchCts?.Cancel(); } catch (Exception) { }
    }

    // ------------------------------------------------------------------
    // UI construction
    // ------------------------------------------------------------------

    public void Rebuild()
    {
        var p = AppTheme.P;
        _statusText = _filesCountText = _filesEmptyText = _filesPreparingText = _previewHint = null;
        _uploadLimitText = _duplicateWarningText = _uploadProgressText = _forceMonoNoteText = _batchMessage = null;
        _serverCard = _noServerCard = _duplicateWarningBox = _forceMonoNoteBox = _batchCard = null;
        _printContent = null;
        _uploadProgressContainer = null;
        _dropZone = _printRefreshButton = _resetButton = _printButton = _cancelBatchButton = null;
        _serverSelector = _printerSelector = _orientationSelector = _pagesModeSelector = _duplexSelector = _colorSelector = null;
        _paperSelector = null;
        _printerBadge = null;
        _stagedContainer = _printerChipsContainer = null;
        _printerChipsScroll = null;
        _copiesField = _pagesValueField = null;
        _rememberCheck = null;
        _uploadProgressBar = _batchProgressBar = null;

        var content = Ui.V(14);
        content.Margin = new Thickness(16, 14, 16, 24);

        // Hero
        var heroText = Ui.V(4);
        heroText.Children.Add(Ui.Text(Loc.T("title_print"), 24, p.HeroTextPrimary, FontWeight.Bold));
        _statusText = Ui.Text("", 13, p.HeroTextSecondary, FontWeight.SemiBold);
        heroText.Children.Add(_statusText);
        var heroGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        heroGrid.Children.Add(heroText);
        var art = Ui.Image(Ui.HomePrinter.Value, 112, 86);
        Grid.SetColumn(art, 1);
        heroGrid.Children.Add(art);
        content.Children.Add(Ui.Hero(heroGrid));

        // Server card
        var serverStack = Ui.V(8);
        serverStack.Children.Add(Ui.Muted(Loc.T("server_label")));
        _serverSelector = new Selector<string>();
        _serverSelector.SelectionChanged += id => { if (id != null) OnServerSelected(id); };
        _printRefreshButton = Ui.IconButton("refresh", Loc.T("refresh_printers"), p.BrandPrimary, RefreshPrintersClicked);
        _printRefreshButton.Margin = new Thickness(8, 0, 0, 0);
        var serverRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        serverRow.Children.Add(_serverSelector);
        Grid.SetColumn(_printRefreshButton, 1);
        serverRow.Children.Add(_printRefreshButton);
        serverStack.Children.Add(serverRow);
        serverStack.Children.Add(Ui.Button(Loc.T("add_server"), () => _shell.OpenServerEdit(null), Ui.ButtonKind.Tonal, "add", stretch: true));
        _serverCard = Ui.Card(serverStack);
        content.Children.Add(_serverCard);

        // No-server card
        var noServer = Ui.V(10);
        noServer.Children.Add(Ui.Icon("server", 48, p.BrandPrimary));
        noServer.Children.Add(Ui.Section(Loc.T("no_server_title"), centered: true));
        noServer.Children.Add(Ui.Muted(Loc.T("no_server_body"), centered: true));
        noServer.Children.Add(Ui.Button(Loc.T("add_server"), () => _shell.OpenServerEdit(null), Ui.ButtonKind.Primary, "add", stretch: true));
        _noServerCard = Ui.Card(noServer, 20);
        content.Children.Add(_noServerCard);

        // Printable content
        var print = Ui.V(14);
        _printContent = print;

        // Files card
        var filesStack = Ui.V(10);
        var filesHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        filesHeader.Children.Add(Ui.Section(Loc.T("files_title")));
        _filesCountText = Ui.Muted("");
        Grid.SetColumn(_filesCountText, 1);
        filesHeader.Children.Add(_filesCountText);
        filesStack.Children.Add(filesHeader);

        var dropInner = Ui.V(4);
        dropInner.HorizontalAlignment = HorizontalAlignment.Center;
        dropInner.Children.Add(Ui.Icon("add", 30, p.BrandPrimary));
        dropInner.Children.Add(Ui.Text(Loc.T("choose_files_title"), 15, p.OnSurface, FontWeight.SemiBold, align: TextAlignment.Center));
        dropInner.Children.Add(Ui.Muted(Loc.T("choose_files_hint"), centered: true));
        _dropZone = new TapControl
        {
            BorderBrush = p.Outline,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 16),
            Child = dropInner,
            Tap = () => _ = ShowFileSourceAsync(),
        };
        AutomationProperties.SetName(_dropZone, Loc.T("choose_files_title"));
        filesStack.Children.Add(_dropZone);

        _filesEmptyText = Ui.Muted(Loc.T("files_empty"), centered: true);
        filesStack.Children.Add(_filesEmptyText);
        _stagedContainer = Ui.V(6);
        filesStack.Children.Add(_stagedContainer);
        _previewHint = Ui.Muted(Loc.T("files_preview_hint"), centered: true);
        filesStack.Children.Add(_previewHint);
        _filesPreparingText = Ui.Muted(Loc.T("processing_files"));
        _filesPreparingText.IsVisible = false;
        filesStack.Children.Add(_filesPreparingText);
        _uploadLimitText = Ui.Muted("");
        filesStack.Children.Add(_uploadLimitText);
        _duplicateWarningBox = Ui.Alert("", p.AlertWarningBg, p.AlertWarningFg);
        _duplicateWarningText = (TextBlock)_duplicateWarningBox.Child!;
        filesStack.Children.Add(_duplicateWarningBox);

        _uploadProgressContainer = Ui.V(4);
        _uploadProgressText = Ui.Muted("");
        _uploadProgressContainer.Children.Add(_uploadProgressText);
        _uploadProgressBar = new ProgressBar
        {
            Minimum = 0, Maximum = 100, Value = 0, Height = 10, MinWidth = 100,
            Foreground = p.BrandPrimary, Background = p.SurfaceVariant,
        };
        _uploadProgressContainer.Children.Add(_uploadProgressBar);
        filesStack.Children.Add(_uploadProgressContainer);
        print.Children.Add(Ui.Card(filesStack));

        // Options card
        var options = Ui.V(10);
        options.Children.Add(Ui.Section(Loc.T("options_title")));

        options.Children.Add(Ui.Muted(Loc.T("printer_label")));
        _printerSelector = new Selector<string>();
        _printerSelector.SelectionChanged += name => { if (name != null) OnPrinterSelected(name); };
        _printerBadge = new BadgeView { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var printerHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        printerHeader.Children.Add(_printerSelector);
        Grid.SetColumn(_printerBadge, 1);
        printerHeader.Children.Add(_printerBadge);
        options.Children.Add(printerHeader);
        _printerChipsContainer = Ui.H(6);
        _printerChipsScroll = new ScrollViewer
        {
            Content = _printerChipsContainer,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        options.Children.Add(_printerChipsScroll);

        options.Children.Add(Ui.Muted(Loc.T("paper_label")));
        _paperSelector = new Selector<string?>();
        _paperSelector.SelectionChanged += value => { _paperValue = value; };
        options.Children.Add(_paperSelector);

        var twoCol = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        var copiesCol = Ui.V(6);
        copiesCol.Children.Add(Ui.Muted(Loc.T("copies_label")));
        var copiesRow = Ui.H(6);
        var minus = StepButton("−", () => ChangeCopies(-1));
        _copiesField = new TextField("1", _copiesText, center: true);
        _copiesField.TextChanged += value => { _copiesText = value; _copiesField.SetInvalid(false); };
        _copiesField.HorizontalAlignment = HorizontalAlignment.Stretch;
        var plus = StepButton("+", () => ChangeCopies(1));
        copiesRow.Children.Add(minus);
        copiesRow.Children.Add(_copiesField);
        copiesRow.Children.Add(plus);
        copiesCol.Children.Add(copiesRow);
        twoCol.Children.Add(copiesCol);
        var orientCol = Ui.V(6);
        orientCol.Margin = new Thickness(10, 0, 0, 0);
        orientCol.Children.Add(Ui.Muted(Loc.T("orientation_label")));
        _orientationSelector = new Selector<string>();
        _orientationSelector.SelectionChanged += value => { _orientation = value ?? "auto"; };
        orientCol.Children.Add(_orientationSelector);
        Grid.SetColumn(orientCol, 1);
        twoCol.Children.Add(orientCol);
        options.Children.Add(twoCol);

        options.Children.Add(Ui.Muted(Loc.T("pages_label")));
        _pagesModeSelector = new Selector<string>();
        _pagesModeSelector.SelectionChanged += value =>
        {
            _pagesMode = value ?? "all";
            if (_pagesMode is not ("range" or "single")) _pagesValueText = "";
            if (_pagesValueField != null && _pagesMode is not ("range" or "single")) _pagesValueField.Text = "";
            UpdatePagesInputVisibility();
        };
        options.Children.Add(_pagesModeSelector);
        _pagesValueField = new TextField(Loc.T("pages_range_hint"), _pagesValueText);
        _pagesValueField.TextChanged += value => { _pagesValueText = value; _pagesValueField.SetInvalid(false); };
        options.Children.Add(_pagesValueField);

        options.Children.Add(Ui.Muted(Loc.T("duplex_label")));
        _duplexSelector = new Selector<string>();
        _duplexSelector.SelectionChanged += value => { _duplex = value ?? "default"; };
        options.Children.Add(_duplexSelector);

        options.Children.Add(Ui.Muted(Loc.T("color_label")));
        _colorSelector = new Selector<string>();
        _colorSelector.SelectionChanged += value =>
        {
            _color = value ?? "default";
            _userColorChoice = _color;
        };
        options.Children.Add(_colorSelector);
        _forceMonoNoteBox = Ui.Alert("", p.AlertInfoBg, p.AlertInfoFg);
        _forceMonoNoteText = (TextBlock)_forceMonoNoteBox.Child!;
        options.Children.Add(_forceMonoNoteBox);

        _rememberCheck = new CheckBox
        {
            Content = Loc.T("remember_settings"),
            Foreground = p.OnSurface,
            FontSize = 14,
            IsChecked = _remember,
        };
        _rememberCheck.IsCheckedChanged += (_, _) =>
        {
            if (_suppressOptionEvents) return;
            _remember = _rememberCheck.IsChecked == true;
            _graph.Settings.RememberSettings = _remember;
            if (_remember) SaveCurrentOptionsIfRemembered();
        };
        options.Children.Add(_rememberCheck);

        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        _resetButton = Ui.Button(Loc.T("reset_button"), ResetOptions, Ui.ButtonKind.Outlined, stretch: true);
        actions.Children.Add(_resetButton);
        _printButton = Ui.Button(Loc.T("print_button"), () => _ = StartPrintAsync(), Ui.ButtonKind.Primary, "print", stretch: true);
        _printButton.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(_printButton, 1);
        actions.Children.Add(_printButton);
        options.Children.Add(actions);
        print.Children.Add(Ui.Card(options));

        // Batch card
        var batch = Ui.V(8);
        batch.Children.Add(Ui.Section(Loc.T("batch_progress")));
        _batchMessage = Ui.Body("");
        batch.Children.Add(_batchMessage);
        _batchProgressBar = new ProgressBar
        {
            IsIndeterminate = true, Height = 10, MinWidth = 100,
            Foreground = p.BrandPrimary, Background = p.SurfaceVariant,
        };
        batch.Children.Add(_batchProgressBar);
        _cancelBatchButton = Ui.Button(Loc.T("cancel_print"), () => _ = CancelActiveBatchAsync(), Ui.ButtonKind.Text, "cancel");
        _cancelBatchButton.HorizontalAlignment = HorizontalAlignment.Right;
        batch.Children.Add(_cancelBatchButton);
        _batchCard = Ui.Card(batch);
        print.Children.Add(_batchCard);

        content.Children.Add(print);

        // Credits
        var credits = Ui.H(2);
        credits.HorizontalAlignment = HorizontalAlignment.Center;
        credits.Children.Add(Ui.Link(Loc.T("credit_mobile"), () =>
            AndroidHelpers.OpenUrl(_graph.Context, "https://github.com/Clutsy/printman-mobile")));
        credits.Children.Add(Ui.Muted("·"));
        credits.Children.Add(Ui.Link(Loc.T("credit_upstream"), () =>
            AndroidHelpers.OpenUrl(_graph.Context, "https://github.com/EslaMx7/printman")));
        content.Children.Add(credits);

        Content = new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        RefreshFromState();
    }

    private static TapControl StepButton(string text, Action tap)
    {
        var p = AppTheme.P;
        return new TapControl
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(10),
            BorderBrush = p.Outline,
            BorderThickness = new Thickness(1),
            Background = p.Surface,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 20,
                Foreground = p.OnSurface,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            Tap = tap,
        };
    }

    private void RefreshFromState()
    {
        _serverSelector?.SetItems(_servers.Select(s => (Value: (string?)s.Id, Label: ServerLabel(s))).ToList(), _activeServer?.Id);
        _printerSelector?.SetItems(_printers.Select(pr => (Value: (string?)pr.Name,
            Label: pr.Name + (pr.IsDefault ? Loc.T("default_printer_suffix") : ""))).ToList(), _currentPrinterName);

        var paperItems = new List<(string? Value, string Label)> { (null, Loc.T("paper_default")) };
        var printer = CurrentPrinter();
        if (printer != null)
        {
            foreach (var paper in printer.PaperSizes) paperItems.Add((paper.Name, paper.Name));
        }
        if (!paperItems.Any(x => x.Value == _paperValue)) _paperValue = null;
        _paperSelector?.SetItems(paperItems, _paperValue);

        _orientationSelector?.SetItems(new List<(string? Value, string Label)>
        {
            ("auto", Loc.T("orientation_auto")),
            ("portrait", Loc.T("orientation_portrait")),
            ("landscape", Loc.T("orientation_landscape")),
        }, _orientation);
        _pagesModeSelector?.SetItems(new List<(string? Value, string Label)>
        {
            ("all", Loc.T("pages_mode_all")),
            ("even", Loc.T("pages_mode_even")),
            ("odd", Loc.T("pages_mode_odd")),
            ("range", Loc.T("pages_mode_range")),
            ("single", Loc.T("pages_mode_single")),
        }, _pagesMode);
        _duplexSelector?.SetItems(new List<(string? Value, string Label)>
        {
            ("default", Loc.T("duplex_default")),
            ("simplex", Loc.T("duplex_simplex")),
            ("vertical", Loc.T("duplex_vertical")),
            ("horizontal", Loc.T("duplex_horizontal")),
        }, _duplex);
        _colorSelector?.SetItems(new List<(string? Value, string Label)>
        {
            ("default", Loc.T("color_default")),
            ("color", Loc.T("color_color")),
            ("mono", Loc.T("color_mono")),
        }, _color);

        if (_copiesField != null)
        {
            _copiesField.Text = _copiesText;
            _copiesField.SetInvalid(false);
        }
        if (_pagesValueField != null)
        {
            _pagesValueField.Text = _pagesValueText;
            _pagesValueField.SetInvalid(false);
        }
        if (_rememberCheck != null)
        {
            _suppressOptionEvents = true;
            _rememberCheck.IsChecked = _remember;
            _suppressOptionEvents = false;
        }
        if (_statusText != null)
        {
            _statusText.Text = _statusValue;
            _statusText.Foreground = _statusError ? AppTheme.P.HeroTextError : AppTheme.P.HeroTextSecondary;
        }
        if (_uploadLimitText != null)
        {
            _uploadLimitText.Text = _serverLoaded
                ? Loc.T("max_upload_hint", ErrorMessages.FormatBytes(_capabilities.MaxUploadBytes))
                : "";
        }
        UpdatePagesInputVisibility();
        ApplyColorConstraint();
        RenderPrinterBadge();
        RenderPrinterChips(CurrentPrinter());
        RenderStagedFiles();
        RestoreBatchUi();
        UpdateUiState();
    }

    private static string ServerLabel(ServerConfig server)
    {
        if (!string.IsNullOrWhiteSpace(server.Name)) return server.Name;
        return Uri.TryCreate(server.Url, UriKind.Absolute, out var uri) ? uri.Host : server.Url;
    }

    private Printer? CurrentPrinter() => _printers.FirstOrDefault(pr => pr.Name == _currentPrinterName);

    // ------------------------------------------------------------------
    // Options state
    // ------------------------------------------------------------------

    private void SetStatus(string text, bool error)
    {
        _statusValue = text;
        _statusError = error;
        if (_statusText == null) return;
        _statusText.Text = text;
        _statusText.Foreground = error ? AppTheme.P.HeroTextError : AppTheme.P.HeroTextSecondary;
    }

    private void UpdatePagesInputVisibility()
    {
        var needsValue = _pagesMode is "range" or "single";
        if (_pagesValueField == null) return;
        _pagesValueField.IsVisible = needsValue;
        if (needsValue)
            _pagesValueField.Input.Watermark = Loc.T(_pagesMode == "single" ? "pages_single_hint" : "pages_range_hint");
        _pagesValueField.SetInvalid(false);
    }

    private void ApplyPagesExpression(string expression)
    {
        var trimmed = string.IsNullOrWhiteSpace(expression) ? "all" : expression.Trim();
        _pagesMode = PageSelection.ModeFor(trimmed);
        _pagesModeSelector?.SetSelected(_pagesMode);
        _pagesValueText = _pagesMode is "range" or "single" ? trimmed : "";
        if (_pagesValueField != null)
        {
            _pagesValueField.Text = _pagesValueText;
            _pagesValueField.SetInvalid(false);
        }
        UpdatePagesInputVisibility();
    }

    private string PagesExpressionForSave() => _pagesMode switch
    {
        "even" => "even",
        "odd" => "odd",
        "range" or "single" => string.IsNullOrWhiteSpace(_pagesValueText) ? "all" : _pagesValueText.Trim(),
        _ => "all",
    };

    private string PagesForFile(StagedFile file) => _pagesMode switch
    {
        "even" => PageSelection.EvenOdd(file.PageCount, true),
        "odd" => PageSelection.EvenOdd(file.PageCount, false),
        "range" or "single" => string.IsNullOrWhiteSpace(_pagesValueText) ? "all" : _pagesValueText.Trim(),
        _ => "all",
    };

    private void OnPrinterSelected(string name)
    {
        var previous = _currentPrinterName;
        if (previous == name) return;
        if (previous != null && _activeServer != null) SaveCurrentOptionsFor(_activeServer.Id, previous);
        ApplyPrinterSelection(name, true);
        UpdateDuplicateWarning();
    }

    private void ApplyPrinterSelection(string name, bool loadSaved)
    {
        var printer = _printers.FirstOrDefault(pr => pr.Name == name);
        if (printer == null) return;
        _currentPrinterName = name;

        var paperItems = new List<(string? Value, string Label)> { (null, Loc.T("paper_default")) };
        foreach (var paper in printer.PaperSizes) paperItems.Add((paper.Name, paper.Name));
        if (!paperItems.Any(x => x.Value == _paperValue)) _paperValue = null;
        _paperSelector?.SetItems(paperItems, _paperValue);

        RenderPrinterBadge();
        RenderPrinterChips(printer);

        if (loadSaved && _remember)
        {
            var saved = _activeServer != null ? _graph.Settings.LoadOptions(_activeServer.Id, name) : null;
            if (saved != null)
            {
                ApplyOptions(saved);
                return;
            }
        }
        if (loadSaved)
        {
            ApplyOptions(new SavedPrintOptions(Remember: _graph.Settings.RememberSettings));
        }
        else
        {
            ApplyColorConstraint();
        }
    }

    private void RenderPrinterBadge()
    {
        if (_printerBadge == null) return;
        var printer = CurrentPrinter();
        if (printer == null)
        {
            _printerBadge.IsVisible = false;
            return;
        }
        if (printer.IsOffline)
        {
            _printerBadge.Set(Loc.T("printer_offline"), AppTheme.P.StatusError);
        }
        else if (string.IsNullOrWhiteSpace(printer.Status) ||
                 printer.Status.Equals("Ready", StringComparison.OrdinalIgnoreCase) ||
                 printer.Status.Equals("Idle", StringComparison.OrdinalIgnoreCase))
        {
            _printerBadge.Set(Loc.T("status_ready"), AppTheme.P.StatusSuccess);
        }
        else
        {
            _printerBadge.Set(printer.Status, AppTheme.P.StatusWarning);
        }
    }

    private void RenderPrinterChips(Printer? printer)
    {
        if (_printerChipsContainer == null || _printerChipsScroll == null) return;
        _printerChipsContainer.Children.Clear();
        if (printer == null)
        {
            _printerChipsScroll.IsVisible = false;
            return;
        }
        var p = AppTheme.P;
        var chips = new List<string>
        {
            Loc.T(printer.SupportsColor ? "chip_color" : "chip_mono_only"),
            Loc.T(printer.CanDuplex ? "chip_duplex" : "chip_duplex_none"),
        };
        if (printer.PaperSizes.Count > 0) chips.Add(Loc.T("chip_papers_count", printer.PaperSizes.Count));
        foreach (var text in chips)
        {
            _printerChipsContainer.Children.Add(new Border
            {
                Background = p.SurfaceVariant,
                CornerRadius = new CornerRadius(100),
                Padding = new Thickness(10, 5),
                Child = Ui.Muted(text),
            });
        }
        _printerChipsScroll.IsVisible = true;
    }

    private void ApplyOptions(SavedPrintOptions options)
    {
        _suppressOptionEvents = true;
        _copiesText = Math.Clamp(options.Copies, 1, 99).ToString(CultureInfo.InvariantCulture);
        if (_copiesField != null)
        {
            _copiesField.Text = _copiesText;
            _copiesField.SetInvalid(false);
        }
        ApplyPagesExpression(options.Pages);
        _paperValue = options.Paper;
        if (_paperSelector != null && !_paperSelector.ContainsValue(_paperValue)) _paperValue = null;
        _paperSelector?.SetSelected(_paperValue);
        _orientation = options.Orientation is "auto" or "portrait" or "landscape" ? options.Orientation : "auto";
        _orientationSelector?.SetSelected(_orientation);
        _duplex = options.Duplex is "default" or "simplex" or "vertical" or "horizontal" ? options.Duplex : "default";
        _duplexSelector?.SetSelected(_duplex);
        _userColorChoice = options.Color is "default" or "color" or "mono" ? options.Color : "default";
        _remember = options.Remember;
        if (_rememberCheck != null) _rememberCheck.IsChecked = _remember;
        _suppressOptionEvents = false;
        ApplyColorConstraint();
    }

    private void ApplyColorConstraint()
    {
        var printer = CurrentPrinter();
        var noColor = printer != null && !printer.SupportsColor;
        _colorLocked = _forceMonochrome || noColor;
        _colorSelector?.SetEnabled(!_colorLocked);
        if (_colorLocked)
        {
            _color = "mono";
            _colorSelector?.SetSelected("mono");
            if (_forceMonoNoteBox != null && _forceMonoNoteText != null)
            {
                _forceMonoNoteText.Text = Loc.T(_forceMonochrome ? "force_mono_note" : "printer_no_color_note");
                _forceMonoNoteBox.IsVisible = true;
            }
        }
        else
        {
            if (_forceMonoNoteBox != null) _forceMonoNoteBox.IsVisible = false;
            _color = _userColorChoice is "default" or "color" or "mono" ? _userColorChoice : "default";
            _colorSelector?.SetSelected(_color);
        }
        var canDuplex = printer?.CanDuplex == true;
        _duplexSelector?.SetEnabled(canDuplex);
        if (!canDuplex)
        {
            _duplex = "default";
            _duplexSelector?.SetSelected("default");
        }
        else if (_duplex is not ("default" or "simplex" or "vertical" or "horizontal"))
        {
            _duplex = "default";
            _duplexSelector?.SetSelected("default");
        }
    }

    private void ResetOptions()
    {
        var server = _activeServer;
        var printer = _currentPrinterName;
        if (server != null && printer != null) _graph.Settings.ClearOptions(server.Id, printer);
        _userColorChoice = "default";
        ApplyOptions(new SavedPrintOptions(Remember: _remember));
        _shell.Toast(Loc.T("settings_reset"));
    }

    private SavedPrintOptions CollectOptions()
    {
        var copies = int.TryParse(_copiesText, out var c) ? Math.Clamp(c, 1, 99) : 1;
        var color = CurrentPrinter()?.SupportsColor == true && _userColorChoice is "default" or "color" or "mono"
            ? _userColorChoice
            : "default";
        return new SavedPrintOptions(copies, PagesExpressionForSave(), _paperValue, _orientation, _duplex, color, _remember);
    }

    private void SaveCurrentOptionsFor(string serverId, string? printerName)
    {
        if (printerName == null || !_remember) return;
        if (_activeServer?.Id == serverId) _graph.Settings.SaveOptions(serverId, printerName, CollectOptions());
    }

    private void SaveCurrentOptionsIfRemembered()
    {
        var server = _activeServer;
        var printer = _currentPrinterName;
        if (server == null || printer == null) return;
        SaveCurrentOptionsFor(server.Id, printer);
    }

    private void ChangeCopies(int delta)
    {
        var current = int.TryParse(_copiesText, out var c) ? c : 1;
        var next = Math.Clamp(current + delta, 1, 99);
        _copiesText = next.ToString(CultureInfo.InvariantCulture);
        if (_copiesField != null)
        {
            _copiesField.Text = _copiesText;
            _copiesField.SetInvalid(false);
        }
    }

    // ------------------------------------------------------------------
    // Servers and printers
    // ------------------------------------------------------------------

    private void RefreshPrintersClicked()
    {
        if (_uploading || _batchActive) return;
        var server = _activeServer;
        if (server == null)
        {
            ReloadServers();
            return;
        }
        LoadServer(server);
    }

    private void ReloadServers()
    {
        var fresh = _graph.Servers.All();
        _servers = fresh;
        if (fresh.Count == 0)
        {
            _activeServer = null;
            _activeApi = null;
            _serverLoaded = false;
            _loadedServerKey = null;
            _printers = new List<Printer>();
            _currentPrinterName = null;
            _loadCts?.Cancel();
            _loadGeneration++;
            SetStatus("", false);
            _serverSelector?.SetItems(new List<(string? Value, string Label)>(), null);
            _printerSelector?.SetItems(new List<(string? Value, string Label)>(), null);
            _paperSelector?.SetItems(new List<(string? Value, string Label)> { (null, Loc.T("paper_default")) }, null);
            if (_printerBadge != null) _printerBadge.IsVisible = false;
            RenderPrinterChips(null);
            if (_uploadLimitText != null) _uploadLimitText.Text = "";
            ApplyColorConstraint();
            UpdateUiState();
            return;
        }

        var previousId = _activeServer?.Id;
        var desiredId = previousId != null && fresh.Any(s => s.Id == previousId)
            ? previousId
            : (_graph.Servers.DefaultServer()?.Id ?? fresh[0].Id);
        var items = fresh.Select(s => (Value: (string?)s.Id, Label: ServerLabel(s))).ToList();
        _serverSelector?.SetItems(items, desiredId);
        OnServerSelected(desiredId);
    }

    private void OnServerSelected(string id)
    {
        var server = _servers.FirstOrDefault(s => s.Id == id);
        if (server == null) return;
        var key = $"{server.Id}|{server.Url}|{server.Pin}";
        if (key == _loadedServerKey && _serverLoaded)
        {
            _activeServer = server;
            return;
        }
        var previous = _activeServer;
        if (previous != null && previous.Id != server.Id) SaveCurrentOptionsFor(previous.Id, _currentPrinterName);
        LoadServer(server);
    }

    private void LoadServer(ServerConfig server)
    {
        var gen = ++_loadGeneration;
        _activeServer = server;
        _activeApi = _graph.ApiFor(server);
        _serverLoaded = false;
        _loadedServerKey = $"{server.Id}|{server.Url}|{server.Pin}";
        _capabilities = Capabilities.Legacy();
        _printers = new List<Printer>();
        _currentPrinterName = null;
        _forceMonochrome = false;
        try { _batchCts?.Cancel(); } catch (Exception) { }
        _batchActive = false;
        _cancelRequested = false;
        HideBatchCard();
        _queuedNamesByPrinter.Clear();
        SetStatus(Loc.T("server_status_connecting"), false);
        UpdateUiState();

        try { _loadCts?.Cancel(); } catch (Exception) { }
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var api = _activeApi!;
        _ = Task.Run(async () =>
        {
            try
            {
                var monoTask = api.GetForceMonochromeAsync(cts.Token);
                var capsTask = api.GetCapabilitiesAsync(cts.Token);
                var printersTask = api.GetPrintersAsync(cts.Token);
                await Task.WhenAll(monoTask, capsTask, printersTask).ConfigureAwait(false);
                var mono = monoTask.Result;
                var caps = capsTask.Result ?? Capabilities.Legacy();
                var list = printersTask.Result;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (gen != _loadGeneration) return;
                    _graph.Capabilities[server.Id] = caps;
                    _graph.Printers[server.Id] = list;
                    _capabilities = caps;
                    _printers = list;
                    _forceMonochrome = mono;
                    _serverLoaded = true;
                    SetStatus(Loc.T("server_status_ready", string.IsNullOrWhiteSpace(server.Name) ? server.Url : server.Name), false);
                    if (_uploadLimitText != null)
                        _uploadLimitText.Text = Loc.T("max_upload_hint", ErrorMessages.FormatBytes(caps.MaxUploadBytes));
                    BindPrinters();
                    RevalidateStagedSizes();
                    RefreshQueueNames(api, gen);
                    UpdateUiState();
                    _graph.Events.SelectServer(server.Id);
                });
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (gen != _loadGeneration) return;
                    _serverLoaded = false;
                    _loadedServerKey = null;
                    _printers = new List<Printer>();
                    _currentPrinterName = null;
                    SetStatus(ErrorMessages.Describe(e), true);
                    _printerSelector?.SetItems(new List<(string? Value, string Label)>(), null);
                    _paperSelector?.SetItems(new List<(string? Value, string Label)> { (null, Loc.T("paper_default")) }, null);
                    if (_printerBadge != null) _printerBadge.IsVisible = false;
                    RenderPrinterChips(null);
                    if (_uploadLimitText != null) _uploadLimitText.Text = "";
                    ApplyColorConstraint();
                    UpdateUiState();
                });
            }
        });
    }

    private void BindPrinters()
    {
        var items = _printers.Select(pr => (Value: (string?)pr.Name,
            Label: pr.Name + (pr.IsDefault ? Loc.T("default_printer_suffix") : ""))).ToList();
        var previous = _currentPrinterName != null && _printers.Any(pr => pr.Name == _currentPrinterName) ? _currentPrinterName : null;
        var selected = previous ?? _printers.FirstOrDefault(pr => pr.IsDefault)?.Name ?? _printers.FirstOrDefault()?.Name;
        _printerSelector?.SetItems(items, selected);
        if (selected == null)
        {
            _currentPrinterName = null;
            if (_printerBadge != null) _printerBadge.IsVisible = false;
            RenderPrinterChips(null);
            _paperSelector?.SetItems(new List<(string? Value, string Label)> { (null, Loc.T("paper_default")) }, null);
            UpdateUiState();
            return;
        }
        _currentPrinterName = selected;
        ApplyPrinterSelection(selected, true);
        UpdateDuplicateWarning();
    }

    // ------------------------------------------------------------------
    // Files
    // ------------------------------------------------------------------

    private async Task ShowFileSourceAsync()
    {
        if (_uploading || _batchActive) return;
        var options = new[] { Loc.T("source_gallery"), Loc.T("source_files"), Loc.T("source_pdf") };
        var choice = await _shell.ShowChoiceAsync(Loc.T("choose_source_title"), options);
        if (choice == 0) await PickFilesAsync("image/*");
        else if (choice == 1) await PickFilesAsync("*/*");
        else if (choice == 2) await PickFilesAsync("application/pdf");
    }

    private async Task PickFilesAsync(string mime)
    {
        var top = TopLevel.GetTopLevel(_shell);
        if (top == null) return;
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple = true,
                FileTypeFilter = new[] { new FilePickerFileType(mime) { MimeTypes = new[] { mime } } },
            });
            foreach (var file in files) AddStorageFile(file);
            UpdateUiState();
        }
        catch (Exception)
        {
            _shell.Toast(Loc.T("file_copy_failed"));
        }
    }

    private void AddStorageFile(IStorageFile file)
    {
        var name = file.Name;
        var placeholder = new StagedFile { OriginalName = name, PreparedName = name };
        _stagedFiles.Add(placeholder);
        RenderStagedFiles();
        var caps = _activeServer != null && _serverLoaded ? _graph.CapabilitiesFor(_activeServer.Id) : _capabilities;
        var cts = new CancellationTokenSource();
        _stageCts[placeholder.Id] = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                var result = await _graph.FileStager.StageFileAsync(placeholder, name, null,
                    async () => (await file.OpenReadAsync().ConfigureAwait(false))!, null, caps, cts.Token).ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_stagedFiles.Contains(result))
                    {
                        RenderStagedFiles();
                        UpdateUiState();
                    }
                    else
                    {
                        _graph.FileStager.Cleanup(result);
                    }
                });
            }
            catch (OperationCanceledException)
            {
                _graph.FileStager.Cleanup(placeholder);
            }
            catch (Exception)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (!_stagedFiles.Contains(placeholder)) return;
                    placeholder.Status = StageStatus.Error;
                    placeholder.Error = StageError.CopyFailed;
                    RenderStagedFiles();
                    UpdateUiState();
                });
            }
            finally
            {
                await Dispatcher.UIThread.InvokeAsync(() => _stageCts.Remove(placeholder.Id));
            }
        });
    }

    private (StagedFile File, Task Job) AddSingleUri(Android.Net.Uri uri, string? mimeType)
    {
        var placeholder = _graph.FileStager.CreatePlaceholderForUri(uri);
        _stagedFiles.Add(placeholder);
        RenderStagedFiles();
        var resolvedMime = mimeType;
        try
        {
            if (resolvedMime == null) resolvedMime = _graph.Context.ContentResolver?.GetType(uri);
        }
        catch (Exception)
        {
        }
        var caps = _activeServer != null && _serverLoaded ? _graph.CapabilitiesFor(_activeServer.Id) : _capabilities;
        var cts = new CancellationTokenSource();
        _stageCts[placeholder.Id] = cts;
        var job = Task.Run(async () =>
        {
            try
            {
                var result = await _graph.FileStager.StageUriAsync(placeholder, uri, resolvedMime, caps, cts.Token).ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_stagedFiles.Contains(result))
                    {
                        RenderStagedFiles();
                        UpdateUiState();
                    }
                    else
                    {
                        _graph.FileStager.Cleanup(result);
                    }
                });
            }
            catch (OperationCanceledException)
            {
                _graph.FileStager.Cleanup(placeholder);
            }
            catch (Exception)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (!_stagedFiles.Contains(placeholder)) return;
                    placeholder.Status = StageStatus.Error;
                    placeholder.Error = StageError.CopyFailed;
                    RenderStagedFiles();
                    UpdateUiState();
                });
            }
            finally
            {
                await Dispatcher.UIThread.InvokeAsync(() => _stageCts.Remove(placeholder.Id));
            }
        });
        return (placeholder, job);
    }

    public async Task ConsumePendingSharesAsync()
    {
        var (inputs, sharedText) = _graph.TakeShares();
        if (inputs.Count == 0 && sharedText == null) return;
        var jobs = new List<Task>();
        if (!string.IsNullOrEmpty(sharedText))
        {
            var text = sharedText!;
            var placeholder = _graph.FileStager.CreatePlaceholderForText();
            _stagedFiles.Add(placeholder);
            RenderStagedFiles();
            var cts = new CancellationTokenSource();
            _stageCts[placeholder.Id] = cts;
            jobs.Add(Task.Run(async () =>
            {
                try
                {
                    var result = await _graph.FileStager.StageTextAsync(placeholder, text, cts.Token).ConfigureAwait(false);
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (_stagedFiles.Contains(result))
                        {
                            RenderStagedFiles();
                            UpdateUiState();
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    _graph.FileStager.Cleanup(placeholder);
                }
                finally
                {
                    await Dispatcher.UIThread.InvokeAsync(() => _stageCts.Remove(placeholder.Id));
                }
            }));
        }
        foreach (var input in inputs) jobs.Add(AddSingleUri(input.Uri, input.MimeType).Job);
        UpdateUiState();
        if (jobs.Count == 0) return;
        try { await Task.WhenAll(jobs); } catch (Exception) { }
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var failed = _stagedFiles.Where(f => f.Status == StageStatus.Error).ToList();
            var hasReady = _stagedFiles.Any(f => f.Status is StageStatus.Ready or StageStatus.Preparing);
            if (failed.Count > 0 && !hasReady)
            {
                var office = failed.All(f => f.Error == StageError.Office);
                _shell.Toast(Loc.T(office ? "share_unsupported_office" : "share_unsupported_generic"));
            }
            RenderStagedFiles();
            UpdateUiState();
        });
    }

    private void RemoveStaged(StagedFile file)
    {
        if (_stageCts.Remove(file.Id, out var cts))
        {
            try { cts.Cancel(); } catch (Exception) { }
        }
        _stagedFiles.Remove(file);
        _graph.FileStager.Cleanup(file);
        RenderStagedFiles();
        UpdateUiState();
    }

    private void RenderStagedFiles()
    {
        if (_stagedContainer == null) return;
        var p = AppTheme.P;
        _stagedContainer.Children.Clear();
        foreach (var file in _stagedFiles.ToList())
        {
            string meta;
            IBrush iconTint;
            IBrush metaColor;
            switch (file.Status)
            {
                case StageStatus.Preparing:
                    meta = Loc.T("file_preparing");
                    iconTint = p.BrandPrimary;
                    metaColor = p.OnSurfaceVariant;
                    break;
                case StageStatus.Ready:
                    meta = $"{ErrorMessages.FormatBytes(file.SizeBytes)} · {PagesLabel(file.PageCount)} · {Loc.T("file_ready")}";
                    iconTint = p.StatusSuccess;
                    metaColor = p.OnSurfaceVariant;
                    break;
                default:
                    meta = ErrorMessageFor(file);
                    iconTint = p.StatusError;
                    metaColor = p.StatusError;
                    break;
            }
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
            var icon = Ui.Icon("print", 24, iconTint);
            icon.Margin = new Thickness(0, 0, 8, 0);
            grid.Children.Add(icon);
            var texts = Ui.V(2);
            texts.Children.Add(Ui.Text(file.OriginalName, 14, p.OnSurface, FontWeight.SemiBold, wrap: false));
            texts.Children.Add(Ui.Text(meta, 12, metaColor));
            Grid.SetColumn(texts, 1);
            grid.Children.Add(texts);
            var canPreview = file.Status == StageStatus.Ready && file.IsReady;
            if (canPreview)
            {
                var preview = Ui.IconButton("preview", Loc.T("preview_action"), p.BrandPrimary,
                    () => PreviewOverlay.Show(_shell, _graph, file));
                Grid.SetColumn(preview, 2);
                grid.Children.Add(preview);
            }
            var remove = Ui.IconButton("close", Loc.T("file_remove"), p.StatusError, () => RemoveStaged(file));
            Grid.SetColumn(remove, 3);
            grid.Children.Add(remove);
            var row = new Border
            {
                Background = p.SurfaceVariant,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 6, 2, 6),
                Child = grid,
            };
            if (canPreview)
            {
                var tap = new TapControl
                {
                    CornerRadius = new CornerRadius(12),
                    Child = row,
                    Tap = () => PreviewOverlay.Show(_shell, _graph, file),
                };
                _stagedContainer.Children.Add(tap);
            }
            else
            {
                _stagedContainer.Children.Add(row);
            }
        }
        if (_previewHint != null) _previewHint.IsVisible = _stagedFiles.Any(f => f.Status == StageStatus.Ready);
    }

    private string PagesLabel(int count)
    {
        if (count <= 0) return "";
        return count == 1 ? Loc.T("file_page_one") : Loc.T("file_pages", count);
    }

    private static string ErrorMessageFor(StagedFile file) => file.Error switch
    {
        StageError.Office => Loc.T("share_unsupported_office"),
        StageError.TooLarge => Loc.T("file_too_large", ErrorMessages.FormatBytes(file.ErrorLimitBytes)),
        StageError.Empty => Loc.T("file_empty_error"),
        StageError.CopyFailed => Loc.T("file_copy_failed"),
        _ => Loc.T("share_unsupported_generic"),
    };

    private List<StagedFile> ReadyFiles() =>
        _stagedFiles.Where(f => f.Status == StageStatus.Ready && f.LocalPath != null && File.Exists(f.LocalPath)).ToList();

    private void RevalidateStagedSizes()
    {
        var maxBytes = _capabilities.MaxUploadBytes;
        var changed = false;
        foreach (var file in _stagedFiles)
        {
            if (file.Status == StageStatus.Ready && file.SizeBytes > maxBytes)
            {
                file.Status = StageStatus.Error;
                file.Error = StageError.TooLarge;
                file.ErrorLimitBytes = maxBytes;
                changed = true;
            }
        }
        if (changed) RenderStagedFiles();
    }

    private void UpdateDuplicateWarning()
    {
        if (_duplicateWarningBox == null || _duplicateWarningText == null) return;
        var ready = _stagedFiles.Where(f => f.Status == StageStatus.Ready).ToList();
        var inQueue = false;
        if (_currentPrinterName != null &&
            _queuedNamesByPrinter.TryGetValue(_currentPrinterName.ToLowerInvariant(), out var names))
        {
            inQueue = ready.Any(f => names.Contains(f.PreparedName.ToLowerInvariant()) || names.Contains(f.OriginalName.ToLowerInvariant()));
        }
        var inFiles = ready.GroupBy(f => f.PreparedName.ToLowerInvariant()).Any(g => g.Count() > 1);
        if (inQueue)
        {
            _duplicateWarningText.Text = Loc.T("duplicate_warning");
            _duplicateWarningBox.IsVisible = true;
        }
        else if (inFiles)
        {
            _duplicateWarningText.Text = Loc.T("duplicate_in_files");
            _duplicateWarningBox.IsVisible = true;
        }
        else
        {
            _duplicateWarningBox.IsVisible = false;
        }
    }

    private void MaybeRefreshQueueNames()
    {
        var api = _activeApi;
        if (api == null || !_serverLoaded) return;
        if (Environment.TickCount64 - _lastQueueRefreshAt < 60_000) return;
        RefreshQueueNames(api, _loadGeneration);
    }

    private void RefreshQueueNames(PrintmanApi api, int gen)
    {
        _lastQueueRefreshAt = Environment.TickCount64;
        var caps = _capabilities;
        var printerNames = _printers.Select(pr => pr.Name).ToList();
        _ = Task.Run(async () =>
        {
            try
            {
                var queues = await api.GetAllQueuesAsync(caps.Feature("allQueues"), printerNames).ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (gen != _loadGeneration) return;
                    _queuedNamesByPrinter.Clear();
                    foreach (var queue in queues)
                    {
                        var printerName = queue.Printer ?? queue.Jobs.FirstOrDefault()?.PrinterName;
                        if (string.IsNullOrWhiteSpace(printerName)) continue;
                        _queuedNamesByPrinter[printerName!.ToLowerInvariant()] =
                            new HashSet<string>(queue.Jobs.Select(j => j.DocumentName.ToLowerInvariant()));
                    }
                    UpdateDuplicateWarning();
                });
            }
            catch (Exception)
            {
                // Duplicate warning is best effort; ignore queue fetch failures here.
            }
        });
    }

    // ------------------------------------------------------------------
    // Printing
    // ------------------------------------------------------------------

    private async Task StartPrintAsync()
    {
        if (_uploading || _batchActive) return;
        var server = _activeServer;
        var api = _activeApi;
        if (server == null || api == null) return;
        if (!_serverLoaded)
        {
            _shell.Toast(Loc.T("server_unreachable_short"));
            return;
        }
        var printerName = _currentPrinterName;
        if (printerName == null)
        {
            _shell.Toast(Loc.T("select_printer_first"));
            return;
        }
        if (_stagedFiles.Any(f => f.Status == StageStatus.Preparing))
        {
            _shell.Toast(Loc.T("processing_files"));
            return;
        }
        var readyFiles = ReadyFiles();
        if (readyFiles.Count == 0)
        {
            _shell.Toast(Loc.T("choose_files_first"));
            return;
        }

        if (!int.TryParse(_copiesText, out var copies) || copies < 1 || copies > 99)
        {
            _copiesField?.SetInvalid(true);
            _shell.Toast(Loc.T("copies_invalid"));
            return;
        }
        var pagesValue = _pagesValueText.Trim();
        if (_pagesMode is "range" or "single")
        {
            if (pagesValue.Length == 0)
            {
                _pagesValueField?.SetInvalid(true);
                _shell.Toast(Loc.T("pages_value_required"));
                return;
            }
            if (_pagesMode == "single" && !pagesValue.All(char.IsDigit))
            {
                _pagesValueField?.SetInvalid(true);
                _shell.Toast(Loc.T("pages_single_invalid"));
                return;
            }
            if (!PageRangeValidator.IsValid(pagesValue))
            {
                _pagesValueField?.SetInvalid(true);
                _shell.Toast(Loc.T("pages_invalid"));
                return;
            }
        }
        if (_pagesMode is "even" or "odd")
        {
            if (readyFiles.Any(f => f.PageCount <= 0))
            {
                _shell.Toast(Loc.T("pages_unknown_count"));
                return;
            }
            if (readyFiles.Any(f => PageSelection.EvenOdd(f.PageCount, _pagesMode == "even").Length == 0))
            {
                _shell.Toast(Loc.T("pages_none_match"));
                return;
            }
        }
        _pagesValueField?.SetInvalid(false);
        _copiesField?.SetInvalid(false);

        RevalidateStagedSizes();
        if (_stagedFiles.Any(f => f.Status == StageStatus.Error && f.Error == StageError.TooLarge))
        {
            _shell.Toast(Loc.T("file_too_large", ErrorMessages.FormatBytes(_capabilities.MaxUploadBytes)));
            UpdateUiState();
            return;
        }
        readyFiles = ReadyFiles();
        if (readyFiles.Count == 0)
        {
            _shell.Toast(Loc.T("choose_files_first"));
            return;
        }

        if (_remember)
        {
            _graph.Settings.RememberSettings = true;
            SaveCurrentOptionsFor(server.Id, printerName);
        }
        var paper = _paperValue;
        var orientation = _orientation;
        var duplex = _duplex;
        string color;
        if (!_colorLocked)
        {
            color = _color is "default" or "color" or "mono" ? _color : "default";
            _userColorChoice = color;
        }
        else
        {
            color = "mono";
        }

        var caps = _capabilities;
        var filesToPrint = readyFiles.ToList();
        _uploading = true;
        _cancelRequested = false;
        HideBatchCard();
        if (_uploadProgressBar != null) _uploadProgressBar.Value = 0;
        if (_uploadProgressText != null) _uploadProgressText.Text = Loc.T("upload_wait");
        UpdateUiState();

        try
        {
            var uploaded = new List<UploadResponse>();
            for (var index = 0; index < filesToPrint.Count; index++)
            {
                var file = filesToPrint[index];
                var local = file.LocalPath ?? throw new InvalidOperationException("Missing file");
                var fileNumber = index + 1;
                var response = await Task.Run(() => api.UploadFileAsync(local, file.PreparedName, caps.MaxUploadBytes,
                    (sent, total) =>
                    {
                        var percent = total > 0 ? (int)Math.Clamp(sent * 100 / total, 0, 100) : 0;
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (!_uploading || _uploadProgressBar == null || _uploadProgressText == null) return;
                            _uploadProgressBar.Value = percent;
                            _uploadProgressText.Text = Loc.T("upload_progress", fileNumber, filesToPrint.Count, percent);
                        });
                    })).ConfigureAwait(true);
                uploaded.Add(response);
            }

            var items = new List<PrintRequestItem>();
            for (var i = 0; i < uploaded.Count; i++)
            {
                items.Add(new PrintRequestItem(uploaded[i].FileId, PagesForFile(filesToPrint[i]), copies, paper, orientation, duplex, color));
            }
            var requestId = Guid.NewGuid().ToString();
            var submission = await SubmitWithOptionalRetryAsync(api, printerName, items, requestId, caps).ConfigureAwait(true);
            _uploading = false;
            if (_uploadProgressContainer != null) _uploadProgressContainer.IsVisible = false;
            _graph.Log.Add("queued", $"Sent {filesToPrint.Count} file(s) to '{printerName}'.", printerName, server.Id, "app");
            HandleSubmission(submission, printerName, api, server);
        }
        catch (Exception e)
        {
            _uploading = false;
            if (_uploadProgressContainer != null) _uploadProgressContainer.IsVisible = false;
            var message = ErrorMessages.Describe(e);
            _shell.Toast(message);
            _graph.Log.Add("error", "Print request failed: " + message, printerName, server.Id, "app");
            UpdateUiState();
        }
    }

    private static async Task<PrintSubmissionResponse> SubmitWithOptionalRetryAsync(PrintmanApi api, string printerName,
        List<PrintRequestItem> items, string requestId, Capabilities caps)
    {
        try
        {
            return await api.SubmitPrintAsync(printerName, items, requestId).ConfigureAwait(false);
        }
        catch (ApiException e) when (caps.Feature("requestIdempotency") && (e.Kind == ApiError.Unreachable || e.Kind == ApiError.Timeout))
        {
            await Task.Delay(700).ConfigureAwait(false);
            return await api.SubmitPrintAsync(printerName, items, requestId).ConfigureAwait(false);
        }
    }

    private void HandleSubmission(PrintSubmissionResponse submission, string printerName, PrintmanApi api, ServerConfig server)
    {
        UpdateUiState();
        RefreshQueueNames(api, _loadGeneration);
        if (string.IsNullOrWhiteSpace(submission.BatchId))
        {
            var message = Loc.T("legacy_queued");
            _batchActive = false;
            _lastBatchId = null;
            _lastBatchPrinter = null;
            _cancelRequested = false;
            if (_batchCard != null) _batchCard.IsVisible = true;
            if (_cancelBatchButton != null) _cancelBatchButton.IsVisible = false;
            if (_batchProgressBar != null)
            {
                _batchProgressBar.IsIndeterminate = false;
                _batchProgressBar.Value = 100;
            }
            if (_batchMessage != null)
            {
                _batchMessage.Text = message;
                _batchMessage.Foreground = AppTheme.P.StatusSuccess;
            }
            _shell.Toast(message);
            ClearStagedAfterSuccess();
            UpdateUiState();
            return;
        }
        FollowBatch(submission.BatchId!, printerName, api, server);
    }

    private void FollowBatch(string batchId, string printerName, PrintmanApi api, ServerConfig server)
    {
        _batchActive = true;
        _cancelRequested = false;
        _lastBatchId = batchId;
        _lastBatchPrinter = printerName;
        if (_batchCard != null) _batchCard.IsVisible = true;
        if (_batchProgressBar != null) _batchProgressBar.IsIndeterminate = true;
        if (_batchMessage != null)
        {
            _batchMessage.Foreground = AppTheme.P.OnSurface;
            _batchMessage.Text = Loc.T("print_starting");
        }
        if (_cancelBatchButton != null)
        {
            _cancelBatchButton.IsVisible = true;
            _cancelBatchButton.SetEnabled(true);
        }
        UpdateUiState();

        try { _batchCts?.Cancel(); } catch (Exception) { }
        var cts = new CancellationTokenSource();
        _batchCts = cts;
        _ = RunBatchAsync(batchId, printerName, api, server, cts.Token);
    }

    private async Task RunBatchAsync(string batchId, string printerName, PrintmanApi api, ServerConfig server, CancellationToken ct)
    {
        var consecutiveErrors = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                BatchStatus? status;
                try
                {
                    status = await Task.Run(() => api.GetBatchStatusAsync(batchId, ct), ct).ConfigureAwait(true);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    consecutiveErrors++;
                    if (consecutiveErrors >= 5) throw;
                    await Task.Delay(900 * consecutiveErrors, ct).ConfigureAwait(true);
                    continue;
                }
                consecutiveErrors = 0;
                if (ct.IsCancellationRequested) return;
                if (status == null)
                {
                    OnBatchTerminal("failed", Loc.T("print_failed"), printerName, server, api, batchId);
                    return;
                }
                if (status.IsTerminal)
                {
                    var errorSuffix = string.IsNullOrWhiteSpace(status.Message) ? "" : $" ({status.Message})";
                    switch (status.State)
                    {
                        case "completed":
                            OnBatchTerminal("completed", Loc.T("print_success"), printerName, server, api, batchId);
                            break;
                        case "canceled":
                            OnBatchTerminal("canceled", Loc.T("print_canceled"), printerName, server, api, batchId);
                            break;
                        default:
                            OnBatchTerminal("failed", Loc.T("print_failed") + errorSuffix, printerName, server, api, batchId);
                            break;
                    }
                    return;
                }
                UpdateBatchUi(status);
                await Task.Delay(1200, ct).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            OnBatchTerminal("failed", Loc.T("print_failed") + ": " + ErrorMessages.Describe(e), printerName, server, api, batchId);
        }
    }

    private void UpdateBatchUi(BatchStatus status)
    {
        if (_batchMessage == null) return;
        var stateText = status.State switch
        {
            "pending" => Loc.T("batch_state_pending"),
            "processing" => Loc.T("batch_state_processing"),
            _ => status.Message ?? status.State,
        };
        var suffix = !string.IsNullOrWhiteSpace(status.Message) && !stateText.Contains(status.Message!) ? $"\n{status.Message}" : "";
        _batchMessage.Text = _cancelRequested ? Loc.T("batch_canceling") : stateText + suffix;
        if (_batchProgressBar != null) _batchProgressBar.IsIndeterminate = true;
    }

    private void OnBatchTerminal(string state, string message, string printerName, ServerConfig server, PrintmanApi api, string batchId)
    {
        _batchActive = false;
        _cancelRequested = false;
        if (_batchCard != null) _batchCard.IsVisible = true;
        if (_cancelBatchButton != null) _cancelBatchButton.IsVisible = false;
        if (_batchProgressBar != null) _batchProgressBar.IsIndeterminate = false;
        var p = AppTheme.P;
        switch (state)
        {
            case "completed":
                if (_batchProgressBar != null) _batchProgressBar.Value = 100;
                if (_batchMessage != null)
                {
                    _batchMessage.Foreground = p.StatusSuccess;
                    _batchMessage.Text = message;
                }
                _graph.Log.Add("completed", $"Print job completed on '{printerName}'.", printerName, server.Id, "app");
                _shell.Toast(message);
                ClearStagedAfterSuccess();
                break;
            case "canceled":
                if (_batchProgressBar != null) _batchProgressBar.Value = 0;
                if (_batchMessage != null)
                {
                    _batchMessage.Foreground = p.StatusWarning;
                    _batchMessage.Text = message;
                }
                _graph.Log.Add("canceled", $"Print job canceled on '{printerName}'.", printerName, server.Id, "app");
                _shell.Toast(message);
                break;
            default:
                if (_batchProgressBar != null) _batchProgressBar.Value = 0;
                if (_batchMessage != null)
                {
                    _batchMessage.Foreground = p.StatusError;
                    _batchMessage.Text = message;
                }
                _graph.Log.Add("error", message, printerName, server.Id, "app");
                _shell.Toast(message);
                break;
        }
        UpdateUiState();
        RefreshQueueNames(api, _loadGeneration);
    }

    private void ClearStagedAfterSuccess()
    {
        foreach (var file in _stagedFiles)
        {
            if (_stageCts.Remove(file.Id, out var cts))
            {
                try { cts.Cancel(); } catch (Exception) { }
            }
            _graph.FileStager.Cleanup(file);
        }
        _stagedFiles.Clear();
        RenderStagedFiles();
    }

    private async Task CancelActiveBatchAsync()
    {
        var batchId = _lastBatchId;
        var printerName = _lastBatchPrinter;
        var api = _activeApi;
        if (batchId == null || printerName == null || api == null) return;
        if (!_batchActive || _cancelRequested) return;
        _cancelRequested = true;
        _cancelBatchButton?.SetEnabled(false);
        if (_batchMessage != null) _batchMessage.Text = Loc.T("batch_canceling");
        try
        {
            await Task.Run(() => api.CancelJobAsync(printerName, batchId)).ConfigureAwait(true);
            _shell.Toast(Loc.T("job_canceled"));
            _graph.Log.Add("cancel_requested", $"Cancellation requested for '{printerName}'.", printerName, _activeServer?.Id, "app");
        }
        catch (Exception)
        {
            _cancelRequested = false;
            _cancelBatchButton?.SetEnabled(true);
            _shell.Toast(Loc.T("job_cancel_failed"));
        }
    }

    private void HideBatchCard()
    {
        if (_batchCard != null) _batchCard.IsVisible = false;
        if (_cancelBatchButton != null) _cancelBatchButton.IsVisible = false;
        if (_batchProgressBar != null) _batchProgressBar.IsIndeterminate = true;
        _lastBatchId = null;
        _lastBatchPrinter = null;
        _cancelRequested = false;
    }

    private void RestoreBatchUi()
    {
        if (_batchActive)
        {
            if (_batchCard != null) _batchCard.IsVisible = true;
            if (_batchProgressBar != null) _batchProgressBar.IsIndeterminate = true;
            if (_batchMessage != null)
            {
                _batchMessage.Foreground = AppTheme.P.OnSurface;
                _batchMessage.Text = _cancelRequested ? Loc.T("batch_canceling") : Loc.T("print_starting");
            }
            if (_cancelBatchButton != null)
            {
                _cancelBatchButton.IsVisible = true;
                _cancelBatchButton.SetEnabled(!_cancelRequested);
            }
        }
        else
        {
            if (_batchCard != null) _batchCard.IsVisible = false;
            if (_cancelBatchButton != null) _cancelBatchButton.IsVisible = false;
            if (_batchProgressBar != null) _batchProgressBar.IsIndeterminate = true;
        }
    }

    private void UpdateUiState()
    {
        if (_serverCard == null) return;
        var noServers = _servers.Count == 0;
        _serverCard.IsVisible = !noServers;
        if (_noServerCard != null) _noServerCard.IsVisible = noServers;
        if (_printContent != null) _printContent.IsVisible = !noServers;
        _printRefreshButton?.SetEnabled(!_uploading && !_batchActive);
        if (_filesCountText != null) _filesCountText.Text = Loc.FilesCount(_stagedFiles.Count);
        if (_filesEmptyText != null) _filesEmptyText.IsVisible = _stagedFiles.Count == 0;
        if (_filesPreparingText != null)
            _filesPreparingText.IsVisible = _stagedFiles.Any(f => f.Status == StageStatus.Preparing);
        _dropZone?.SetEnabled(!_uploading && !_batchActive);
        _resetButton?.SetEnabled(!_uploading);
        _printButton?.SetEnabled(!_uploading && !_batchActive && _serverLoaded && _printers.Count > 0 &&
            _stagedFiles.Any(f => f.Status == StageStatus.Ready) &&
            !_stagedFiles.Any(f => f.Status == StageStatus.Preparing));
        if (_uploadProgressContainer != null) _uploadProgressContainer.IsVisible = _uploading;
        UpdateDuplicateWarning();
    }
}
