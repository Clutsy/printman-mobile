using AndroidResult = Android.App.Result;
using CheckBox = Avalonia.Controls.CheckBox;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Provider;
using AndroidX.Core.Content;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Printman.Mobile.Core;
using Printman.Mobile.Print;
using ZXing;
using ZXing.Common;
using JFile = Java.IO.File;

namespace Printman.Mobile.UI;

public sealed class ServerEditOverlay : UserControl, ISafeAware, IDisposable
{
    private readonly MainView _shell;
    private readonly AppGraph _graph;
    private readonly string? _editingId;

    private readonly Border _root;
    private readonly TextBlock _titleText;
    private readonly TextField _nameField, _urlField, _pinField;
    private readonly CheckBox _defaultCheck;
    private readonly Border _statusBox;
    private readonly TextBlock _statusText;
    private readonly TapControl _scanButton, _testButton, _saveButton;

    private readonly NsdDiscoveryService? _discovery;
    private readonly StackPanel? _discoverList;
    private readonly TextBlock? _discoverStatus;
    private DispatcherTimer? _discoverTimer;
    private int _discoveredCount;

    private bool _testing;
    private bool _closed;
    private CancellationTokenSource? _testCts;
    private string? _lastTestedKey;
    private ServerTestInfo? _lastTestInfo;

    private sealed record Inputs(string Url, string Pin, string Name);

    public ServerEditOverlay(MainView shell, AppGraph graph, string? editingId, string? initialPairing = null)
    {
        _shell = shell;
        _graph = graph;
        _editingId = editingId;
        var p = AppTheme.P;
        var existing = editingId != null ? graph.Servers.GetById(editingId) : null;

        _titleText = Ui.Text(existing != null ? Loc.T("edit_server_title") : Loc.T("add_server_title"),
            20, p.OnSurface, FontWeight.Bold, wrap: false);
        _titleText.VerticalAlignment = VerticalAlignment.Center;
        var back = Ui.IconButton("chevron_left", Loc.T("cancel"), p.OnSurface, Close);
        back.Margin = new Thickness(4, 0, 4, 0);
        var topGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        topGrid.Children.Add(back);
        Grid.SetColumn(_titleText, 1);
        topGrid.Children.Add(_titleText);
        var topBar = new Border
        {
            Background = p.Surface,
            Height = 56,
            Padding = new Thickness(8, 0, 16, 0),
            Child = topGrid,
        };

        _nameField = new TextField(Loc.T("server_name_optional"), existing?.Name ?? "");
        _urlField = new TextField("http://192.168.1.10:5000", existing?.Url ?? "");
        _pinField = new TextField(Loc.T("server_pin_hint"), existing?.Pin ?? "", maxLength: 8);
        _pinField.TextChanged += value =>
        {
            var clean = new string(value.Where(c => !char.IsWhiteSpace(c)).Take(8).ToArray());
            if (clean != value) _pinField.Text = clean;
        };
        _defaultCheck = new CheckBox
        {
            Content = Loc.T("default_checkbox"),
            Foreground = p.OnSurface,
            FontSize = 14,
            IsChecked = existing != null ? existing.IsDefault : graph.Servers.All().Count == 0,
        };
        _statusBox = Ui.Alert("", p.AlertSuccessBg, p.AlertSuccessFg);
        _statusText = (TextBlock)_statusBox.Child!;
        _statusBox.IsVisible = false;

        _scanButton = Ui.Button(Loc.T("scan_qr"), LaunchQrScan, Ui.ButtonKind.Tonal, "qr", stretch: true);
        _testButton = Ui.Button(Loc.T("test_connection_button"), () => _ = TestClickedAsync(), Ui.ButtonKind.Outlined, "refresh", stretch: true);
        _saveButton = Ui.Button(Loc.T("save_server"), () => _ = SaveClickedAsync(), Ui.ButtonKind.Primary, "check", stretch: true);

        var form = Ui.V(10);
        form.Margin = new Thickness(16, 14, 16, 24);
        form.Children.Add(Ui.Muted(Loc.T("server_edit_subtitle")));
        if (existing == null)
        {
            var discover = Ui.V(8);
            discover.Children.Add(Ui.Section(Loc.T("discover_title")));
            discover.Children.Add(Ui.Muted(Loc.T("discover_hint")));
            _discoverStatus = Ui.Muted(Loc.T("discover_searching"));
            discover.Children.Add(_discoverStatus);
            _discoverList = Ui.V(6);
            discover.Children.Add(_discoverList);
            form.Children.Add(discover);
            form.Children.Add(Ui.Line(p.OutlineSoft));
            _discovery = new NsdDiscoveryService(graph.Context);
            _discovery.ServerFound += OnDiscovered;
            _discovery.Finished += OnDiscoveryFinished;
        }
        form.Children.Add(Ui.Muted(Loc.T("server_name_label")));
        form.Children.Add(_nameField);
        form.Children.Add(Ui.Muted(Loc.T("server_url_label")));
        form.Children.Add(_urlField);
        form.Children.Add(Ui.Muted(Loc.T("server_url_helper")));
        form.Children.Add(Ui.Muted(Loc.T("server_pin_label")));
        form.Children.Add(_pinField);
        form.Children.Add(_scanButton);
        form.Children.Add(_testButton);
        form.Children.Add(_statusBox);
        form.Children.Add(_defaultCheck);
        form.Children.Add(Ui.Alert(Loc.T("cleartext_warning"), p.AlertWarningBg, p.AlertWarningFg));
        form.Children.Add(_saveButton);

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var topWrap = new StackPanel { Children = { topBar, Ui.Line(p.OutlineSoft) } };
        grid.Children.Add(topWrap);
        var scroll = new ScrollViewer
        {
            Content = form,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Grid.SetRow(scroll, 1);
        grid.Children.Add(scroll);

        _root = new Border { Background = p.Background, Child = grid };
        Content = _root;

        if (!string.IsNullOrWhiteSpace(initialPairing)) ApplyScannedText(initialPairing!);
        if (_discovery != null)
        {
            _discovery.Start();
            _discoverTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            _discoverTimer.Tick += (_, _) => StopDiscovery();
            _discoverTimer.Start();
        }
    }

    public void SetSafeArea(Thickness safe)
    {
        _root.Padding = new Thickness(0, safe.Top, 0, safe.Bottom);
    }

    public void Dispose()
    {
        _closed = true;
        try { _testCts?.Cancel(); } catch (Exception) { }
        StopDiscovery();
        if (_discovery != null)
        {
            _discovery.ServerFound -= OnDiscovered;
            _discovery.Finished -= OnDiscoveryFinished;
        }
    }

    // ------------------------------------------------------------------
    // Nearby Printman servers (DNS-SD)
    // ------------------------------------------------------------------

    private void StopDiscovery()
    {
        _discoverTimer?.Stop();
        _discoverTimer = null;
        _discovery?.Stop();
    }

    private void OnDiscovered(DiscoveredPrintmanServer server)
    {
        Dispatcher.UIThread.Post(() => AddDiscovered(server));
    }

    private void OnDiscoveryFinished()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_closed || _discoverStatus == null) return;
            if (_discoveredCount == 0)
            {
                _discoverStatus.Text = Loc.T("discover_empty");
                _discoverStatus.IsVisible = true;
            }
        });
    }

    private void AddDiscovered(DiscoveredPrintmanServer server)
    {
        if (_closed || _discoverList == null) return;
        _discoveredCount++;
        if (_discoverStatus != null) _discoverStatus.IsVisible = false;
        var p = AppTheme.P;
        var content = Ui.V(2);
        content.Children.Add(Ui.Text(server.Name, 14, p.OnSurface, FontWeight.SemiBold));
        content.Children.Add(Ui.Muted(server.Url));
        var row = new TapControl
        {
            Background = p.Surface,
            BorderBrush = p.OutlineSoft,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 10),
            Child = content,
            Tap = () => UseDiscovered(server),
        };
        _discoverList.Children.Add(row);
    }

    private void UseDiscovered(DiscoveredPrintmanServer server)
    {
        if (_closed || _testing) return;
        _urlField.Text = server.Url;
        if (string.IsNullOrWhiteSpace(_nameField.Text))
            _nameField.Text = server.PrinterName ?? HostPart(server.Url);
        _pinField.Text = "";
        ClearStatus();
        _ = TestClickedAsync();
        StopDiscovery();
        _pinField.Focus();
    }

    private void Close()
    {
        if (_closed) return;
        _shell.CloseOverlay(this);
    }

    // ------------------------------------------------------------------
    // QR pairing
    // ------------------------------------------------------------------

    private void LaunchQrScan()
    {
        if (_testing) return;
        try
        {
            var activity = MainActivity.Current;
            if (activity == null)
            {
                ShowStatus(Loc.T("qr_scan_error"), true);
                return;
            }
            var path = QrCaptureProvider.ScanFilePath(activity);
            var file = new JFile(path);
            file.ParentFile?.Mkdirs();
            var uri = FileProvider.GetUriForFile(activity, QrCaptureProvider.Authority, file);
            var intent = new Intent(MediaStore.ActionImageCapture!);
            intent.PutExtra(MediaStore.ExtraOutput, uri);
            intent.AddFlags(ActivityFlags.GrantWriteUriPermission);
            intent.ClipData = Android.Content.ClipData.NewRawUri("output", uri);
            var resolved = activity.PackageManager?.QueryIntentActivities(intent, PackageInfoFlags.MatchDefaultOnly);
            if (resolved != null)
            {
                foreach (var info in resolved)
                {
                    var package = info.ActivityInfo?.PackageName;
                    if (!string.IsNullOrEmpty(package))
                        activity.GrantUriPermission(package, uri, ActivityFlags.GrantWriteUriPermission);
                }
            }
            MainActivity.ActivityResultHandler = OnQrActivityResult;
            activity.StartActivityForResult(intent, MainActivity.RequestCodeQr);
        }
        catch (Exception)
        {
            MainActivity.ActivityResultHandler = null;
            ShowStatus(Loc.T("qr_scan_error"), true);
        }
    }

    private void OnQrActivityResult(int requestCode, AndroidResult resultCode, Intent? data)
    {
        MainActivity.ActivityResultHandler = null;
        if (requestCode != MainActivity.RequestCodeQr) return;
        var activity = MainActivity.Current;
        if (activity == null || resultCode != AndroidResult.Ok)
        {
            if (resultCode == AndroidResult.Ok && data != null) HandleDecoded(DecodeFromIntent(data));
            return;
        }
        var path = QrCaptureProvider.ScanFilePath(activity);
        _ = Task.Run(async () =>
        {
            var decoded = DecodeQrFile(path);
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
            await Dispatcher.UIThread.InvokeAsync(() => HandleDecoded(decoded));
        });
    }

    private static string? DecodeFromIntent(Intent data)
    {
        try
        {
            var clip = data.ClipData;
            if (clip != null && clip.ItemCount > 0)
            {
                var text = clip.GetItemAt(0)?.Text;
                if (!string.IsNullOrWhiteSpace(text)) return text;
            }
            return data.GetStringExtra("SCAN_RESULT");
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void HandleDecoded(string? decoded)
    {
        if (_closed) return;
        if (string.IsNullOrWhiteSpace(decoded))
        {
            ShowStatus(Loc.T("qr_scan_error"), true);
            return;
        }
        ApplyScannedText(decoded!);
    }

    private static string? DecodeQrFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var options = new Android.Graphics.BitmapFactory.Options { InSampleSize = 2 };
            using var bitmap = Android.Graphics.BitmapFactory.DecodeFile(path, options);
            if (bitmap == null) return null;
            var width = bitmap.Width;
            var height = bitmap.Height;
            if (width <= 0 || height <= 0) return null;
            var pixels = new int[width * height];
            bitmap.GetPixels(pixels, 0, width, 0, 0, width, height);
            var luminance = new byte[width * height];
            for (var i = 0; i < pixels.Length; i++)
            {
                var pixel = pixels[i];
                var r = (pixel >> 16) & 0xFF;
                var g = (pixel >> 8) & 0xFF;
                var b = pixel & 0xFF;
                luminance[i] = (byte)((r * 30 + g * 59 + b * 11) / 100);
            }
            var source = new PlanarYUVLuminanceSource(luminance, width, height, 0, 0, width, height, false);
            var reader = new BarcodeReaderGeneric
            {
                Options = new DecodingOptions
                {
                    TryHarder = true,
                    PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE },
                },
            };
            return reader.Decode(source)?.Text;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void ApplyScannedText(string contents)
    {
        var result = PairUrlParser.Parse(contents);
        if (!result.Success || result.Parsed == null)
        {
            var message = result.Error == PairUrlError.InvalidPin
                ? Loc.T("error_pin_format")
                : Loc.T("qr_scan_error");
            ShowStatus(message, true);
            return;
        }
        _urlField.Text = result.Parsed.Url;
        if (!string.IsNullOrWhiteSpace(result.Parsed.Pin)) _pinField.Text = result.Parsed.Pin!;
        if (string.IsNullOrWhiteSpace(_nameField.Text)) _nameField.Text = HostPart(result.Parsed.Url);
        ClearStatus();
    }

    private static string HostPart(string url)
    {
        var scheme = url.IndexOf("://", StringComparison.Ordinal);
        var rest = scheme >= 0 ? url[(scheme + 3)..] : url;
        var slash = rest.IndexOf('/');
        if (slash >= 0) rest = rest[..slash];
        var colon = rest.IndexOf(':');
        if (colon >= 0) rest = rest[..colon];
        return rest;
    }

    // ------------------------------------------------------------------
    // Validation, test and save
    // ------------------------------------------------------------------

    private Inputs? ValidateInputs()
    {
        var rawUrl = _urlField.Text.Trim();
        var result = PairUrlParser.Parse(rawUrl);
        if (!result.Success || result.Parsed == null)
        {
            var message = result.Error == PairUrlError.InvalidPin
                ? Loc.T("error_pin_format")
                : Loc.T("error_invalid_url");
            ShowStatus(message, true);
            return null;
        }
        var typedPin = _pinField.Text.Trim();
        var pin = typedPin.Length > 0 ? typedPin : (result.Parsed.Pin ?? "");
        if (pin.Length > 0 && !PairUrlParser.IsValidPin(pin))
        {
            ShowStatus(Loc.T("error_pin_format"), true);
            return null;
        }
        var name = _nameField.Text.Trim();
        return new Inputs(result.Parsed.Url, pin, name);
    }

    private async Task TestClickedAsync()
    {
        if (_testing) return;
        var inputs = ValidateInputs();
        if (inputs == null) return;
        await RunTestAsync(inputs).ConfigureAwait(true);
    }

    private async Task<(ServerTestInfo? Info, Exception? Error)> RunTestAsync(Inputs inputs)
    {
        _testing = true;
        SetButtonsEnabled(false);
        ShowStatus(Loc.T("server_testing"), false);
        try { _testCts?.Cancel(); } catch (Exception) { }
        var cts = new CancellationTokenSource();
        _testCts = cts;
        ServerTestInfo? info = null;
        Exception? error = null;
        try
        {
            var candidate = new ServerConfig("test", string.IsNullOrWhiteSpace(inputs.Name) ? "Printman" : inputs.Name,
                inputs.Url, inputs.Pin, false, 0);
            info = await Task.Run(async () =>
            {
                using var api = new PrintmanApi(candidate);
                return await api.TestConnectionAsync(cts.Token).ConfigureAwait(false);
            }, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return (null, new OperationCanceledException());
        }
        catch (Exception e)
        {
            error = e;
        }
        if (_closed || cts.IsCancellationRequested) return (info, error);
        _testing = false;
        SetButtonsEnabled(true);
        if (info != null)
        {
            _lastTestedKey = $"{inputs.Url}|{inputs.Pin}";
            _lastTestInfo = info;
            var version = info.Capabilities.ExtendedApi ? info.ServerVersion : "Printman";
            ShowStatus(Loc.T("server_ok", version, info.PrinterCount), false);
        }
        else if (error != null)
        {
            ShowStatus(ErrorMessages.Describe(error), true);
        }
        return (info, error);
    }

    private async Task SaveClickedAsync()
    {
        if (_testing || _closed) return;
        var inputs = ValidateInputs();
        if (inputs == null) return;
        var key = $"{inputs.Url}|{inputs.Pin}";
        if (_lastTestedKey == key && _lastTestInfo != null)
        {
            Persist(inputs);
            return;
        }
        var (info, error) = await RunTestAsync(inputs).ConfigureAwait(true);
        if (_closed) return;
        if (info != null)
        {
            Persist(inputs);
            return;
        }
        if (error is ApiException apiError &&
            (apiError.Kind == ApiError.Unauthorized || apiError.Kind == ApiError.PinRequired || apiError.Kind == ApiError.InvalidPinFormat))
        {
            // Wrong or missing PIN: keep the form open.
            return;
        }
        if (error == null) return;
        var message = ErrorMessages.Describe(error);
        var saveAnyway = await _shell.ShowConfirmAsync(Loc.T("save_anyway_title"),
            Loc.T("save_anyway_message", message), Loc.T("save_server"));
        if (saveAnyway && !_closed) Persist(inputs);
    }

    private void Persist(Inputs inputs)
    {
        var existing = _editingId != null ? _graph.Servers.GetById(_editingId) : null;
        var duplicate = _graph.Servers.FindByUrl(inputs.Url);
        var id = existing?.Id ?? duplicate?.Id ?? _graph.Servers.NewId();
        var host = HostPart(inputs.Url);
        string baseName;
        if (!string.IsNullOrWhiteSpace(inputs.Name)) baseName = inputs.Name;
        else if (existing != null && !string.IsNullOrWhiteSpace(existing.Name)) baseName = existing.Name;
        else if (duplicate != null && !string.IsNullOrWhiteSpace(duplicate.Name)) baseName = duplicate.Name;
        else baseName = string.IsNullOrWhiteSpace(host) ? Loc.T("server_name_optional") : host;
        var isDefault = _defaultCheck.IsChecked == true;
        var server = new ServerConfig(
            id,
            baseName,
            inputs.Url,
            inputs.Pin,
            isDefault,
            existing?.AddedAt ?? duplicate?.AddedAt ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var all = _graph.Servers.All();
        var makeDefault = isDefault || (existing?.IsDefault == true && all.All(s => !(s.IsDefault && s.Id != id)));
        _graph.Servers.Save(server, makeDefault);
        _graph.ClearServerCache(id);
        PrintmanPrintService.RefreshDiscoveryNow();
        _graph.Log.Add("info", $"Server saved: {baseName} ({inputs.Url})", null, id, "app");
        if (_editingId != null && _editingId != id)
        {
            _graph.Servers.Delete(_editingId);
            _graph.ClearServerCache(_editingId);
        }
        if (makeDefault) _graph.Events.SelectServer(id);
        _closed = true;
        _shell.CloseOverlay(this);
        _shell.NotifyServersChanged();
        _shell.Toast(Loc.T("saved_server"));
    }

    private void SetButtonsEnabled(bool enabled)
    {
        _testButton.SetEnabled(enabled);
        _saveButton.SetEnabled(enabled);
        _scanButton.SetEnabled(enabled);
    }

    private void ShowStatus(string message, bool isError)
    {
        var p = AppTheme.P;
        _statusBox.Background = isError ? p.AlertErrorBg : p.AlertSuccessBg;
        _statusText.Foreground = isError ? p.AlertErrorFg : p.AlertSuccessFg;
        _statusText.Text = message;
        _statusBox.IsVisible = true;
    }

    private void ClearStatus()
    {
        _statusBox.IsVisible = false;
        _statusText.Text = "";
    }
}
