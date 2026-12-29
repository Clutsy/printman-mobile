using ProgressBar = Avalonia.Controls.ProgressBar;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Printman.Mobile.Core;

namespace Printman.Mobile.UI;

public sealed class PreviewOverlay : UserControl, ISafeAware, IDisposable
{
    private enum Kind { Pdf, Image, Text, Message }

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { "png", "jpg", "jpeg", "gif", "bmp", "tif", "tiff" };
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
        { "txt", "log", "csv", "json", "md", "xml", "ini", "yaml", "yml", "sql", "cmd", "ps1" };

    private readonly MainView _shell;
    private readonly StagedFile _file;
    private readonly Border _root;
    private readonly Grid _canvas;
    private readonly Border _imageHost;
    private readonly Image _image;
    private readonly Border _messageBox;
    private readonly ProgressBar _loading;
    private readonly TextBlock _messageText, _pageText, _zoomHint, _textBlock;
    private readonly ScrollViewer _textScroll;
    private readonly Grid _navRow;
    private readonly TapControl _prevButton, _nextButton;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly Dictionary<int, Point> _pointers = new();

    private CancellationTokenSource? _cts;
    private Avalonia.Media.Imaging.Bitmap? _bitmap;
    private Kind _kind = Kind.Message;
    private int _pageIndex;
    private int _pageCount = 1;
    private double _zoom = 1;
    private double _pinchStartDist;
    private double _pinchStartZoom = 1;
    private bool _disposed;

    public static void Show(MainView shell, Core.AppGraph graph, StagedFile file)
    {
        try
        {
            shell.PushOverlay(new PreviewOverlay(shell, file));
        }
        catch (Exception)
        {
            shell.Toast(Loc.T("preview_error"));
        }
    }

    private PreviewOverlay(MainView shell, StagedFile file)
    {
        _shell = shell;
        _file = file;
        var p = AppTheme.P;

        var title = Ui.Text(file.OriginalName, 16, p.OnSurface, FontWeight.Bold, wrap: false);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(16, 0, 8, 0);
        var close = Ui.IconButton("close", Loc.T("preview_close"), p.OnSurface, () => _shell.CloseOverlay(this));
        var topGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        topGrid.Children.Add(title);
        Grid.SetColumn(close, 1);
        topGrid.Children.Add(close);
        var topBar = new Border { Background = p.Surface, Padding = new Thickness(0, 6, 8, 6), Child = topGrid };

        _canvas = new Grid { ClipToBounds = true };

        _image = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _imageHost = new Border
        {
            Child = _image,
            IsVisible = false,
            RenderTransform = _scale,
            RenderTransformOrigin = RelativePoint.Center,
            Padding = new Thickness(8),
        };
        _canvas.Children.Add(_imageHost);

        _textBlock = Ui.Text("", 13, p.OnSurface);
        _textBlock.TextWrapping = TextWrapping.Wrap;
        _textScroll = new ScrollViewer
        {
            IsVisible = false,
            Padding = new Thickness(16),
            Content = _textBlock,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        _canvas.Children.Add(_textScroll);

        var messageStack = Ui.V(10);
        messageStack.HorizontalAlignment = HorizontalAlignment.Center;
        messageStack.VerticalAlignment = VerticalAlignment.Center;
        messageStack.Margin = new Thickness(24);
        _loading = new ProgressBar
        {
            IsIndeterminate = true,
            Width = 160,
            Height = 8,
            Foreground = p.BrandPrimary,
            Background = p.SurfaceVariant,
        };
        messageStack.Children.Add(_loading);
        _messageText = Ui.Body("", p.OnSurfaceVariant);
        _messageText.TextAlignment = TextAlignment.Center;
        _messageText.HorizontalAlignment = HorizontalAlignment.Center;
        messageStack.Children.Add(_messageText);
        _messageBox = new Border
        {
            IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = messageStack,
        };
        _canvas.Children.Add(_messageBox);

        _canvas.PointerPressed += OnCanvasPressed;
        _canvas.PointerMoved += OnCanvasMoved;
        _canvas.PointerReleased += OnCanvasReleased;
        _canvas.PointerCaptureLost += OnCanvasCaptureLost;
        _canvas.PointerWheelChanged += OnCanvasWheel;

        _zoomHint = Ui.Muted(Loc.T("preview_zoom_hint"), centered: true);
        _zoomHint.IsVisible = false;
        _zoomHint.Margin = new Thickness(0, 0, 0, 6);

        _prevButton = Ui.IconButton("chevron_left", Loc.T("preview_prev_page"), p.OnSurface, () => GoToPage(_pageIndex - 1));
        _nextButton = Ui.IconButton("chevron_right", Loc.T("preview_next_page"), p.OnSurface, () => GoToPage(_pageIndex + 1));
        _pageText = Ui.Muted("");
        _pageText.HorizontalAlignment = HorizontalAlignment.Center;
        _pageText.VerticalAlignment = VerticalAlignment.Center;
        _navRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            IsVisible = false,
            Margin = new Thickness(12, 0, 12, 6),
            Children = { _prevButton, _pageText, _nextButton },
        };
        Grid.SetColumn(_pageText, 1);
        Grid.SetColumn(_nextButton, 2);

        var bottomStack = new StackPanel { Children = { _zoomHint, _navRow } };
        var bottomWrap = new StackPanel { Children = { Ui.Line(p.OutlineSoft), bottomStack }, Background = p.Surface };

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        grid.Children.Add(new StackPanel { Children = { topBar, Ui.Line(p.OutlineSoft) } });
        Grid.SetRow(_canvas, 1);
        grid.Children.Add(_canvas);
        Grid.SetRow(bottomWrap, 2);
        grid.Children.Add(bottomWrap);

        _root = new Border { Background = p.Background, Child = grid };
        Content = _root;

        _ = LoadInitialAsync();
    }

    public void SetSafeArea(Thickness safe)
    {
        _root.Padding = new Thickness(0, safe.Top, 0, safe.Bottom);
    }

    public void Dispose()
    {
        _disposed = true;
        try { _cts?.Cancel(); } catch (Exception) { }
        ClearBitmap();
    }

    // ------------------------------------------------------------------
    // Loading
    // ------------------------------------------------------------------

    private CancellationTokenSource NewCts()
    {
        try { _cts?.Cancel(); } catch (Exception) { }
        _cts = new CancellationTokenSource();
        return _cts;
    }

    private async Task LoadInitialAsync()
    {
        var local = _file.LocalPath;
        if (_file.Status != StageStatus.Ready || string.IsNullOrEmpty(local) || !File.Exists(local))
        {
            ShowMessage(Loc.T("preview_unavailable"));
            return;
        }
        var name = string.IsNullOrWhiteSpace(_file.PreparedName) ? _file.OriginalName : _file.PreparedName;
        var dot = name.LastIndexOf('.');
        var ext = dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..].ToLowerInvariant() : "";

        if (ext == "pdf")
        {
            _kind = Kind.Pdf;
            ShowLoading();
            var cts = NewCts();
            try
            {
                var (bmp, count) = await Task.Run(() => LoadPdfPage(local, 0)).ConfigureAwait(true);
                if (_disposed || cts.IsCancellationRequested)
                {
                    bmp?.Dispose();
                    return;
                }
                if (bmp == null)
                {
                    ShowMessage(Loc.T("preview_error"));
                    return;
                }
                _pageCount = Math.Max(1, count);
                _pageIndex = 0;
                ShowBitmap(bmp);
                UpdatePageUi();
            }
            catch (Exception)
            {
                if (!_disposed) ShowMessage(Loc.T("preview_error"));
            }
        }
        else if (ImageExtensions.Contains(ext))
        {
            _kind = Kind.Image;
            ShowLoading();
            var cts = NewCts();
            try
            {
                var bmp = await Task.Run(() => DecodeImage(local)).ConfigureAwait(true);
                if (_disposed || cts.IsCancellationRequested)
                {
                    bmp?.Dispose();
                    return;
                }
                if (bmp == null)
                {
                    ShowMessage(Loc.T("preview_unavailable"));
                    return;
                }
                ShowBitmap(bmp);
                _navRow.IsVisible = false;
            }
            catch (Exception)
            {
                if (!_disposed) ShowMessage(Loc.T("preview_error"));
            }
        }
        else if (TextExtensions.Contains(ext))
        {
            _kind = Kind.Text;
            ShowLoading();
            var cts = NewCts();
            try
            {
                var text = await Task.Run(() => ReadTextPreview(local)).ConfigureAwait(true);
                if (_disposed || cts.IsCancellationRequested) return;
                if (string.IsNullOrWhiteSpace(text))
                {
                    ShowMessage(Loc.T("preview_unavailable"));
                    return;
                }
                _messageBox.IsVisible = false;
                _imageHost.IsVisible = false;
                _textScroll.IsVisible = true;
                _textBlock.Text = text;
                _navRow.IsVisible = false;
                _zoomHint.IsVisible = false;
            }
            catch (Exception)
            {
                if (!_disposed) ShowMessage(Loc.T("preview_error"));
            }
        }
        else
        {
            _kind = Kind.Message;
            var info = Loc.T("preview_unavailable") + "\n\n" + _file.OriginalName;
            if (_file.SizeBytes > 0) info += " · " + ErrorMessages.FormatBytes(_file.SizeBytes);
            if (_file.PageCount > 0) info += " · " + Loc.T("file_pages", _file.PageCount);
            ShowMessage(info);
        }
    }

    private async void GoToPage(int target)
    {
        if (_kind != Kind.Pdf || target < 0 || target >= _pageCount) return;
        var local = _file.LocalPath;
        if (string.IsNullOrEmpty(local)) return;
        ResetZoom();
        var cts = NewCts();
        try
        {
            var (bmp, count) = await Task.Run(() => LoadPdfPage(local, target)).ConfigureAwait(true);
            if (_disposed || cts.IsCancellationRequested)
            {
                bmp?.Dispose();
                return;
            }
            if (bmp == null)
            {
                ShowMessage(Loc.T("preview_error"));
                return;
            }
            _pageIndex = target;
            _pageCount = Math.Max(1, count);
            ShowBitmap(bmp);
            UpdatePageUi();
        }
        catch (Exception)
        {
            if (!_disposed) ShowMessage(Loc.T("preview_error"));
        }
    }

    private void ShowLoading()
    {
        ResetZoom();
        ClearBitmap();
        _zoomHint.IsVisible = false;
        _messageBox.IsVisible = true;
        _loading.IsVisible = true;
        _messageText.Text = Loc.T("preview_loading");
        _imageHost.IsVisible = false;
        _textScroll.IsVisible = false;
        _navRow.IsVisible = false;
    }

    private void ShowMessage(string message)
    {
        ResetZoom();
        _zoomHint.IsVisible = false;
        ClearBitmap();
        _messageBox.IsVisible = true;
        _loading.IsVisible = false;
        _messageText.Text = message;
        _imageHost.IsVisible = false;
        _textScroll.IsVisible = false;
        _navRow.IsVisible = false;
    }

    private void ShowBitmap(Avalonia.Media.Imaging.Bitmap bitmap)
    {
        ResetZoom();
        ClearBitmap();
        _bitmap = bitmap;
        _image.Source = bitmap;
        _messageBox.IsVisible = false;
        _textScroll.IsVisible = false;
        _imageHost.IsVisible = true;
        _zoomHint.IsVisible = true;
    }

    private void ClearBitmap()
    {
        _image.Source = null;
        try { _bitmap?.Dispose(); } catch (Exception) { }
        _bitmap = null;
    }

    private void ResetZoom()
    {
        _zoom = 1;
        _scale.ScaleX = 1;
        _scale.ScaleY = 1;
    }

    private void UpdatePageUi()
    {
        _navRow.IsVisible = _pageCount > 1;
        _pageText.Text = Loc.T("preview_page_of", _pageIndex + 1, _pageCount);
        _prevButton.SetEnabled(_pageIndex > 0);
        _nextButton.SetEnabled(_pageIndex < _pageCount - 1);
    }

    // ------------------------------------------------------------------
    // Pinch and wheel zoom
    // ------------------------------------------------------------------

    private void OnCanvasPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_imageHost.IsVisible) return;
        _pointers[e.Pointer.Id] = e.GetPosition(_canvas);
        e.Pointer.Capture(_canvas);
        if (_pointers.Count == 2)
        {
            _pinchStartDist = PointerDistance();
            _pinchStartZoom = _zoom;
        }
    }

    private void OnCanvasMoved(object? sender, PointerEventArgs e)
    {
        if (!_pointers.ContainsKey(e.Pointer.Id)) return;
        _pointers[e.Pointer.Id] = e.GetPosition(_canvas);
        if (_pointers.Count == 2 && _pinchStartDist > 0)
        {
            var dist = PointerDistance();
            if (dist > 0) SetZoom(_pinchStartZoom * dist / _pinchStartDist);
        }
    }

    private void OnCanvasReleased(object? sender, PointerReleasedEventArgs e)
    {
        _pointers.Remove(e.Pointer.Id);
        _pinchStartDist = 0;
        e.Pointer.Capture(null);
    }

    private void OnCanvasCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _pointers.Remove(e.Pointer.Id);
        _pinchStartDist = 0;
    }

    private void OnCanvasWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!_imageHost.IsVisible || Math.Abs(e.Delta.Y) < 0.01) return;
        SetZoom(_zoom + e.Delta.Y * 0.15);
        e.Handled = true;
    }

    private double PointerDistance()
    {
        var points = _pointers.Values.Take(2).ToArray();
        if (points.Length < 2) return 0;
        var dx = points[0].X - points[1].X;
        var dy = points[0].Y - points[1].Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 1, 5);
        _scale.ScaleX = _zoom;
        _scale.ScaleY = _zoom;
    }

    // ------------------------------------------------------------------
    // Renderers (run on a background thread)
    // ------------------------------------------------------------------

    private static (Avalonia.Media.Imaging.Bitmap? Bitmap, int PageCount) LoadPdfPage(string path, int index)
    {
        Android.OS.ParcelFileDescriptor? pfd = null;
        Android.Graphics.Pdf.PdfRenderer? renderer = null;
        Android.Graphics.Bitmap? rendered = null;
        try
        {
            pfd = Android.OS.ParcelFileDescriptor.Open(new Java.IO.File(path), Android.OS.ParcelFileMode.ReadOnly);
            if (pfd == null) return (null, 0);
            renderer = new Android.Graphics.Pdf.PdfRenderer(pfd);
            var count = renderer.PageCount;
            if (count <= 0 || index < 0 || index >= count) return (null, count);
            var page = renderer.OpenPage(index);
            try
            {
                const int maxWidth = 1200;
                var scale = (float)maxWidth / Math.Max(1, page.Width);
                var width = maxWidth;
                var height = Math.Clamp((int)(page.Height * scale), 1, 3000);
                rendered = Android.Graphics.Bitmap.CreateBitmap(width, height, Android.Graphics.Bitmap.Config.Argb8888!)!;
                rendered.EraseColor(Android.Graphics.Color.White);
                page.Render(rendered, null, null, Android.Graphics.Pdf.PdfRenderMode.ForDisplay);
            }
            finally
            {
                page.Close();
            }
            using var stream = new MemoryStream();
            rendered.Compress(Android.Graphics.Bitmap.CompressFormat.Png!, 100, stream);
            stream.Position = 0;
            var bitmap = new Avalonia.Media.Imaging.Bitmap(stream);
            return (bitmap, count);
        }
        catch (Exception)
        {
            return (null, 0);
        }
        finally
        {
            try { rendered?.Recycle(); rendered?.Dispose(); } catch (Exception) { }
            try { renderer?.Close(); renderer?.Dispose(); } catch (Exception) { }
            try { pfd?.Close(); pfd?.Dispose(); } catch (Exception) { }
        }
    }

    private static Avalonia.Media.Imaging.Bitmap? DecodeImage(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return new Avalonia.Media.Imaging.Bitmap(stream);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string ReadTextPreview(string path)
    {
        const int limit = 120_000;
        var builder = new System.Text.StringBuilder();
        using var reader = new StreamReader(path, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[8192];
        while (builder.Length < limit)
        {
            var wanted = Math.Min(buffer.Length, limit - builder.Length);
            var read = reader.Read(buffer, 0, wanted);
            if (read <= 0) break;
            builder.Append(buffer, 0, read);
        }
        if (builder.Length >= limit) builder.Append(Loc.T("preview_text_truncated"));
        return builder.ToString();
    }
}
