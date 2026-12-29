using Path = System.IO.Path;
using OperationCanceledException = System.OperationCanceledException;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Pdf;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Webkit;
using AndroidBitmap = Android.Graphics.Bitmap;
using AndroidCanvas = Android.Graphics.Canvas;
using AndroidColor = Android.Graphics.Color;
using AndroidPaint = Android.Graphics.Paint;
using AndroidPdfDocument = Android.Graphics.Pdf.PdfDocument;
using AndroidRect = Android.Graphics.Rect;
using AndroidRectF = Android.Graphics.RectF;
using JFile = Java.IO.File;
using Uri = Android.Net.Uri;

namespace Printman.Mobile.Core;

public enum StageStatus { Preparing, Ready, Error }

public enum StageError { Office, Unsupported, TooLarge, Empty, CopyFailed, ConvertFailed }

public sealed class StagedFile
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string OriginalName { get; set; } = "File";
    public string PreparedName { get; set; } = "File";
    public string? LocalPath { get; set; }
    public string? WorkDir { get; set; }
    public long SizeBytes { get; set; }
    public int PageCount { get; set; }
    public StageStatus Status { get; set; } = StageStatus.Preparing;
    public StageError? Error { get; set; }
    public long ErrorLimitBytes { get; set; }

    public bool IsReady => Status == StageStatus.Ready && LocalPath != null && File.Exists(LocalPath);
}

public sealed class FileStager
{
    private readonly Context _context;
    private readonly ContentResolver _resolver;
    private readonly string _stagingRoot;

    private static readonly HashSet<string> OfficeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "ods", "odp",
        "rtf", "epub", "pages", "numbers", "key", "vsd", "vsdx", "msg",
    };

    private static readonly HashSet<string> DirectTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "txt", "log", "csv", "json", "md", "xml", "ini", "yaml", "yml", "sql", "cmd", "ps1",
    };

    private enum Kind { Pdf, Png, Jpeg, Gif, Bmp, Tiff, Pwg, Urf, Html, Text, OtherImage, Binary }

    private sealed class TooLargeException : Exception { }
    private sealed class EmptyFileException : Exception { }

    public FileStager(Context context)
    {
        _context = context.ApplicationContext ?? context;
        _resolver = _context.ContentResolver!;
        _stagingRoot = Path.Combine(_context.CacheDir!.AbsolutePath, "staging");
        try { Directory.CreateDirectory(_stagingRoot); } catch { /* ignore */ }
    }

    public string DisplayName(Uri uri)
    {
        string? name = null;
        try
        {
            using var cursor = _resolver.Query(uri, new[] { OpenableColumns.DisplayName! }, null, null, null);
            if (cursor != null && cursor.MoveToFirst())
            {
                var index = cursor.GetColumnIndex(OpenableColumns.DisplayName!);
                if (index >= 0 && !cursor.IsNull(index)) name = cursor.GetString(index);
            }
        }
        catch (Exception) { }
        var raw = !string.IsNullOrWhiteSpace(name) ? name! : uri.LastPathSegment?.Split('/').LastOrDefault();
        if (string.IsNullOrWhiteSpace(raw)) raw = "file";
        return SanitizeDisplayName(raw!);
    }

    public StagedFile CreatePlaceholderForUri(Uri uri)
    {
        var name = DisplayName(uri);
        return new StagedFile { OriginalName = name, PreparedName = name };
    }

    public StagedFile CreatePlaceholderForText() =>
        new() { OriginalName = "shared-text.txt", PreparedName = "shared-text.txt" };

    public void Cleanup(StagedFile staged)
    {
        try
        {
            if (!string.IsNullOrEmpty(staged.WorkDir) && Directory.Exists(staged.WorkDir))
                Directory.Delete(staged.WorkDir, true);
        }
        catch (Exception) { }
        staged.LocalPath = null;
    }

    public void CleanupOldStagingFiles(long maxAgeMs = 24 * 60 * 60 * 1000L)
    {
        try
        {
            var cutoff = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - maxAgeMs;
            foreach (var dir in Directory.GetDirectories(_stagingRoot))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(dir).ToUniversalTime() is var modified &&
                        new DateTimeOffset(modified).ToUnixTimeMilliseconds() < cutoff)
                        Directory.Delete(dir, true);
                }
                catch (Exception) { }
            }
        }
        catch (Exception) { }
    }

    public async Task<StagedFile> StageTextAsync(StagedFile placeholder, string text, CancellationToken ct = default)
    {
        var dir = Path.Combine(_stagingRoot, placeholder.Id);
        Directory.CreateDirectory(dir);
        placeholder.WorkDir = dir;
        try
        {
            var output = Path.Combine(dir, "shared.txt");
            await File.WriteAllTextAsync(output, text, new UTF8Encoding(false), ct).ConfigureAwait(false);
            placeholder.LocalPath = output;
            placeholder.PreparedName = "shared-text.txt";
            placeholder.SizeBytes = new FileInfo(output).Length;
            placeholder.PageCount = CountPages(text);
            placeholder.Status = StageStatus.Ready;
        }
        catch (Exception)
        {
            Fail(placeholder, StageError.CopyFailed);
        }
        return placeholder;
    }

    public Task<StagedFile> StageUriAsync(StagedFile placeholder, Uri uri, string? mimeType,
        Capabilities capabilities, CancellationToken ct = default)
    {
        var knownSize = QuerySize(uri);
        return StageCoreAsync(placeholder, DisplayName(uri), knownSize,
            () => Task.FromResult<Stream?>(_resolver.OpenInputStream(uri)), mimeType, capabilities, ct);
    }

    public Task<StagedFile> StageFileAsync(StagedFile placeholder, string displayName, long? knownSize,
        Func<Task<Stream>> open, string? mimeType, Capabilities capabilities, CancellationToken ct = default)
    {
        return StageCoreAsync(placeholder, SanitizeDisplayName(displayName), knownSize,
            async () => await open().ConfigureAwait(false), mimeType, capabilities, ct);
    }

    private async Task<StagedFile> StageCoreAsync(StagedFile placeholder, string rawName, long? knownSize,
        Func<Task<Stream?>> open, string? mimeType, Capabilities capabilities, CancellationToken ct)
    {
        var maxBytes = capabilities.MaxUploadBytes;
        var dir = Path.Combine(_stagingRoot, placeholder.Id);
        Directory.CreateDirectory(dir);
        placeholder.WorkDir = dir;

        if (knownSize != null && knownSize > maxBytes)
        {
            Fail(placeholder, StageError.TooLarge, maxBytes);
            return placeholder;
        }

        placeholder.OriginalName = rawName;
        placeholder.PreparedName = rawName;
        var rawExt = ExtensionOf(rawName);
        var lowerMime = (mimeType ?? "").ToLowerInvariant();
        var rawFile = Path.Combine(dir, "source.bin");

        try
        {
            await CopyStreamAsync(open, rawFile, maxBytes, ct).ConfigureAwait(false);
        }
        catch (TooLargeException)
        {
            TryDelete(rawFile);
            Fail(placeholder, StageError.TooLarge, maxBytes);
            return placeholder;
        }
        catch (EmptyFileException)
        {
            TryDelete(rawFile);
            Fail(placeholder, StageError.Empty);
            return placeholder;
        }
        catch (OperationCanceledException)
        {
            TryDelete(rawFile);
            throw;
        }
        catch (Exception)
        {
            TryDelete(rawFile);
            Fail(placeholder, StageError.CopyFailed);
            return placeholder;
        }

        var length = new FileInfo(rawFile).Length;
        if (length == 0)
        {
            Fail(placeholder, StageError.Empty);
            return placeholder;
        }
        placeholder.SizeBytes = length;

        try
        {
            await PrepareFileAsync(placeholder, dir, rawFile, rawName, rawExt, lowerMime, capabilities, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            Fail(placeholder, StageError.ConvertFailed);
        }
        return placeholder;
    }

    private async Task PrepareFileAsync(StagedFile placeholder, string dir, string rawFile, string rawName,
        string rawExt, string lowerMime, Capabilities capabilities, CancellationToken ct)
    {
        var kind = DetectKind(rawFile);
        switch (kind)
        {
            case Kind.Pdf:
                PassThrough(placeholder, rawFile, "pdf", PdfPageCount(rawFile));
                return;
            case Kind.Png:
            case Kind.Jpeg:
            case Kind.Gif:
            case Kind.Bmp:
            case Kind.Tiff:
            {
                var ext = kind switch
                {
                    Kind.Png => "png",
                    Kind.Jpeg => "jpg",
                    Kind.Gif => "gif",
                    Kind.Bmp => "bmp",
                    _ => "tiff",
                };
                if (capabilities.SupportsExtension("." + ext))
                    PassThrough(placeholder, rawFile, ext, 1);
                else if (kind == Kind.Gif && capabilities.SupportsExtension(".pdf"))
                    ConvertToPdf(placeholder, dir, rawFile);
                else
                    Fail(placeholder, StageError.Unsupported);
                return;
            }
            case Kind.Pwg:
                if (capabilities.SupportsExtension(".pwg")) PassThrough(placeholder, rawFile, "pwg", 1);
                else Fail(placeholder, StageError.Unsupported);
                return;
            case Kind.Urf:
                if (capabilities.SupportsExtension(".urf")) PassThrough(placeholder, rawFile, "urf", 1);
                else Fail(placeholder, StageError.Unsupported);
                return;
            case Kind.Html:
                await HandleHtmlAsync(placeholder, dir, rawFile, rawName).ConfigureAwait(false);
                return;
            case Kind.Text:
                if (rawExt is "html" or "htm" || lowerMime is "text/html" or "application/xhtml+xml")
                    await HandleHtmlAsync(placeholder, dir, rawFile, rawName).ConfigureAwait(false);
                else
                    HandleText(placeholder, dir, rawFile, rawName, rawExt, capabilities);
                return;
            case Kind.OtherImage:
                if (!ConvertToPdf(placeholder, dir, rawFile)) Fail(placeholder, StageError.Unsupported);
                return;
            case Kind.Binary:
            {
                if (OfficeExtensions.Contains(rawExt) || IsOfficeMime(lowerMime))
                {
                    Fail(placeholder, StageError.Office);
                    return;
                }
                var imageLike = lowerMime.StartsWith("image/", StringComparison.Ordinal) ||
                                rawExt is "webp" or "heic" or "heif" or "avif" or "jfif";
                if (imageLike && ConvertToPdf(placeholder, dir, rawFile)) return;
                Fail(placeholder, OfficeExtensions.Contains(rawExt) || IsOfficeMime(lowerMime)
                    ? StageError.Office
                    : StageError.Unsupported);
                return;
            }
        }
    }

    private async Task HandleHtmlAsync(StagedFile placeholder, string dir, string rawFile, string rawName)
    {
        var html = ReadTextFlexible(rawFile);
        var pdfPath = Path.Combine(dir, "output.pdf");
        var converted = await HtmlToPdfAsync(html, pdfPath).ConfigureAwait(false);
        if (converted && new FileInfo(pdfPath).Length > 0)
        {
            placeholder.LocalPath = pdfPath;
            placeholder.PreparedName = BuildPreparedName(rawName, "pdf");
            placeholder.SizeBytes = new FileInfo(pdfPath).Length;
            placeholder.PageCount = Math.Max(1, PdfPageCount(pdfPath));
            placeholder.Status = StageStatus.Ready;
            return;
        }

        var plain = WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " "));
        var txtPath = Path.Combine(dir, "normalized.txt");
        File.WriteAllText(txtPath, plain, new UTF8Encoding(false));
        placeholder.LocalPath = txtPath;
        placeholder.PreparedName = BuildPreparedName(rawName, "txt");
        placeholder.SizeBytes = new FileInfo(txtPath).Length;
        placeholder.PageCount = CountPages(plain);
        placeholder.Status = StageStatus.Ready;
    }

    private void HandleText(StagedFile placeholder, string dir, string rawFile, string rawName, string rawExt,
        Capabilities capabilities)
    {
        var outExt = DirectTextExtensions.Contains(rawExt) && capabilities.SupportsExtension("." + rawExt)
            ? rawExt
            : "txt";
        var outPath = Path.Combine(dir, "normalized." + outExt);
        var text = ReadTextFlexible(rawFile);
        File.WriteAllText(outPath, text, new UTF8Encoding(false));
        placeholder.LocalPath = outPath;
        placeholder.PreparedName = BuildPreparedName(rawName, outExt);
        placeholder.SizeBytes = new FileInfo(outPath).Length;
        placeholder.PageCount = CountPages(text);
        placeholder.Status = StageStatus.Ready;
    }

    private static void PassThrough(StagedFile placeholder, string rawFile, string ext, int pageCount)
    {
        placeholder.LocalPath = rawFile;
        placeholder.PreparedName = BuildPreparedName(placeholder.OriginalName, ext);
        placeholder.SizeBytes = new FileInfo(rawFile).Length;
        placeholder.PageCount = pageCount > 0 ? pageCount : 1;
        placeholder.Status = StageStatus.Ready;
    }

    private static bool ConvertToPdf(StagedFile placeholder, string dir, string rawFile)
    {
        var output = Path.Combine(dir, "output.pdf");
        if (!ImageToPdf(rawFile, output)) return false;
        placeholder.LocalPath = output;
        placeholder.PreparedName = BuildPreparedName(placeholder.OriginalName, "pdf");
        placeholder.SizeBytes = new FileInfo(output).Length;
        placeholder.PageCount = Math.Max(1, PdfPageCount(output));
        placeholder.Status = StageStatus.Ready;
        return true;
    }

    private static bool ImageToPdf(string input, string output)
    {
        AndroidBitmap? bitmap = null;
        AndroidPdfDocument? document = null;
        try
        {
            bitmap = DecodeBitmap(input);
            if (bitmap == null) return false;
            document = new AndroidPdfDocument();
            var width = Math.Max(1, bitmap.Width);
            var height = Math.Max(1, bitmap.Height);
            const int pageWidth = 595;
            var pageHeight = Math.Clamp((int)(595.0 * height / width), 100, 2400);
            var pageInfo = new AndroidPdfDocument.PageInfo.Builder(pageWidth, pageHeight, 1)!.Create()!;
            var page = document.StartPage(pageInfo)!;
            using var paint = new AndroidPaint(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
            page.Canvas!.DrawColor(AndroidColor.White);
            page.Canvas.DrawBitmap(bitmap, null, new AndroidRectF(0, 0, pageWidth, pageHeight), paint);
            document.FinishPage(page);
            using var stream = new FileStream(output, FileMode.Create, FileAccess.Write);
            document.WriteTo(stream);
            return new FileInfo(output).Length > 0;
        }
        catch (Exception)
        {
            TryDelete(output);
            return false;
        }
        finally
        {
            try { document?.Close(); } catch (Exception) { }
            try { bitmap?.Recycle(); } catch (Exception) { }
        }
    }

    private sealed class DecodeListener : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(ImageDecoder? decoder, ImageDecoder.ImageInfo? info, ImageDecoder.Source? source)
        {
            if (decoder == null || info == null) return;
            decoder.Allocator = Android.Graphics.ImageDecoderAllocator.Software;
            const int maxDimension = 2400;
            var size = info.Size;
            var maxSide = Math.Max(size?.Width ?? 0, size?.Height ?? 0);
            if (maxSide > maxDimension && size != null)
            {
                var scale = (double)maxDimension / maxSide;
                decoder.SetTargetSize(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale)));
            }
        }
    }

    private static AndroidBitmap? DecodeBitmap(string input)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
        {
            try
            {
                var source = ImageDecoder.CreateSource(new JFile(input));
                return ImageDecoder.DecodeBitmap(source, new DecodeListener());
            }
            catch (Exception)
            {
                // Fall through to BitmapFactory.
            }
        }
        try
        {
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeFile(input, bounds);
            if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0) return null;
            var sample = 1;
            var maxSide = Math.Max(bounds.OutWidth, bounds.OutHeight);
            while (maxSide / sample > 2400) sample *= 2;
            var options = new BitmapFactory.Options { InSampleSize = sample };
            return BitmapFactory.DecodeFile(input, options);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private sealed class BlockingWebViewClient : WebViewClient
    {
        private readonly Action _onFinished;
        public BlockingWebViewClient(Action onFinished) => _onFinished = onFinished;

        public override void OnPageFinished(WebView? view, string? url) => _onFinished();

        public override bool ShouldOverrideUrlLoading(WebView? view, IWebResourceRequest? request) => true;

        public override WebResourceResponse? ShouldInterceptRequest(WebView? view, IWebResourceRequest? request) =>
            BlockNonLocal(request?.Url);

        private static WebResourceResponse? BlockNonLocal(Uri? uri)
        {
            var scheme = uri?.Scheme?.ToLowerInvariant();
            if (scheme == "data" || scheme == "about") return null;
            return new WebResourceResponse("text/plain", "utf-8", new MemoryStream(Array.Empty<byte>()));
        }
    }

    private sealed class ActionRunnable : Java.Lang.Object, Java.Lang.IRunnable
    {
        private readonly Action _action;
        public ActionRunnable(Action action) => _action = action;
        public void Run() => _action();
    }

    private Task<bool> HtmlToPdfAsync(string html, string outputPath)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        AndroidHelpers.RunOnMain(() =>
        {
            WebView? webView = null;
            AndroidBitmap? bitmap = null;
            var finished = 0;
            var handler = new Handler(Looper.MainLooper!);

            void Finish()
            {
                if (Interlocked.Exchange(ref finished, 1) != 0) return;
                var ok = false;
                try { ok = RenderHtml(webView, ref bitmap, outputPath); }
                catch (Exception) { ok = false; }
                try { bitmap?.Recycle(); } catch (Exception) { }
                try { webView?.Destroy(); } catch (Exception) { }
                tcs.TrySetResult(ok);
            }

            try
            {
                webView = new WebView(_context);
                webView.SetBackgroundColor(AndroidColor.White);
                var settings = webView.Settings!;
                settings.JavaScriptEnabled = false;
                settings.AllowFileAccess = false;
                settings.AllowContentAccess = false;
                settings.DatabaseEnabled = false;
                settings.CacheMode = CacheModes.NoCache;
                settings.BlockNetworkImage = true;
                settings.BlockNetworkLoads = true;
                webView.SetWebViewClient(new BlockingWebViewClient(() =>
                    handler.PostDelayed(new ActionRunnable(Finish), 80)));
                handler.PostDelayed(new ActionRunnable(Finish), 8000);
                webView.LoadDataWithBaseURL(null, html, "text/html", "utf-8", null);
            }
            catch (Exception)
            {
                try { webView?.Destroy(); } catch (Exception) { }
                tcs.TrySetResult(false);
            }
        });
        return tcs.Task;
    }

    private static bool RenderHtml(WebView? webView, ref AndroidBitmap? bitmap, string outputPath)
    {
        if (webView == null) return false;
        const int width = 1000;
        webView.Measure(View.MeasureSpec.MakeMeasureSpec(width, MeasureSpecMode.Exactly),
            View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
        var contentHeight = Math.Clamp(webView.MeasuredHeight, 1, 20000);
        webView.Layout(0, 0, Math.Max(width, webView.MeasuredWidth), contentHeight);
        var height = Math.Min(contentHeight, 6000);
        var bmp = AndroidBitmap.CreateBitmap(width, height, AndroidBitmap.Config.Argb8888!)!;
        bitmap = bmp;
        var canvas = new AndroidCanvas(bmp);
        canvas.DrawColor(AndroidColor.White);
        canvas.Save();
        canvas.Scale((float)width / Math.Max(1, webView.Width), (float)height / Math.Max(1, contentHeight));
        webView.Draw(canvas);
        canvas.Restore();

        using var document = new AndroidPdfDocument();
        const int pageWidth = 595;
        const int pageHeight = 842;
        var rowsPerPage = Math.Max(1, (int)((pageHeight / (float)pageWidth) * width));
        var row = 0;
        var pageNumber = 1;
        using var paint = new AndroidPaint(PaintFlags.FilterBitmap);
        while (row < height)
        {
            var rows = Math.Min(rowsPerPage, height - row);
            var pageInfo = new AndroidPdfDocument.PageInfo.Builder(pageWidth, pageHeight, pageNumber)!.Create()!;
            var page = document.StartPage(pageInfo)!;
            page.Canvas!.DrawColor(AndroidColor.White);
            var src = new AndroidRect(0, row, width, row + rows);
            var dst = new AndroidRectF(0, 0, pageWidth, pageHeight * (float)rows / rowsPerPage);
            page.Canvas.DrawBitmap(bmp, src, dst, paint);
            document.FinishPage(page);
            row += rowsPerPage;
            pageNumber++;
        }
        using var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
        document.WriteTo(output);
        return new FileInfo(outputPath).Length > 0;
    }

    private static int CountPages(string text)
    {
        var visualLines = 0;
        var lineLength = 0;
        foreach (var c in text)
        {
            if (c == '\n' || c == '\r' || c == '\f')
            {
                visualLines += lineLength / 80 + 1;
                lineLength = 0;
            }
            else
            {
                lineLength++;
            }
        }
        if (lineLength > 0 || visualLines == 0) visualLines += lineLength / 80 + 1;
        return Math.Max(1, (int)Math.Ceiling(visualLines / 60.0));
    }

    private static readonly char[] Cp1252Upper =
    {
        '\u20AC', '\u0081', '\u201A', '\u0192', '\u201E', '\u2026', '\u2020', '\u2021',
        '\u02C6', '\u2030', '\u0160', '\u2039', '\u0152', '\u008D', '\u017D', '\u008F',
        '\u0090', '\u2018', '\u2019', '\u201C', '\u201D', '\u2022', '\u2013', '\u2014',
        '\u02DC', '\u2122', '\u0161', '\u203A', '\u0153', '\u009D', '\u017E', '\u0178',
    };

    private static string DecodeCp1252(byte[] data)
    {
        var chars = new char[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            var b = data[i];
            chars[i] = b >= 0x80 && b <= 0x9F ? Cp1252Upper[b - 0x80] : (char)b;
        }
        return new string(chars);
    }

    private static bool IsValidUtf8(byte[] data)
    {
        try
        {
            _ = new UTF8Encoding(false, true).GetString(data);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static string DecodeText(byte[] data)
    {
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            return Encoding.UTF8.GetString(data, 3, data.Length - 3);
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
            return Encoding.Unicode.GetString(data, 2, data.Length - 2);
        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
        return IsValidUtf8(data) ? new UTF8Encoding(false, true).GetString(data) : DecodeCp1252(data);
    }

    private static string ReadTextFlexible(string path) => DecodeText(File.ReadAllBytes(path));

    private static Kind DetectKind(string file)
    {
        var header = new byte[4096];
        int read;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            read = stream.Read(header, 0, header.Length);
        }
        catch (Exception)
        {
            read = -1;
        }
        if (read <= 0) return Kind.Binary;

        bool StartsWith(params int[] bytes)
        {
            if (read < bytes.Length) return false;
            for (var i = 0; i < bytes.Length; i++)
                if (header[i] != bytes[i]) return false;
            return true;
        }

        if (StartsWith(0x25, 0x50, 0x44, 0x46)) return Kind.Pdf;
        if (StartsWith(0x89, 0x50, 0x4E, 0x47)) return Kind.Png;
        if (StartsWith(0xFF, 0xD8, 0xFF)) return Kind.Jpeg;
        if (StartsWith(0x47, 0x49, 0x46, 0x38)) return Kind.Gif;
        if (StartsWith(0x42, 0x4D)) return Kind.Bmp;
        if (StartsWith(0x49, 0x49, 0x2A, 0x00) || StartsWith(0x4D, 0x4D, 0x00, 0x2A)) return Kind.Tiff;
        if (StartsWith(0x52, 0x61, 0x53, 0x32)) return Kind.Pwg;
        if (StartsWith(0x55, 0x4E, 0x49, 0x52, 0x41, 0x53, 0x54)) return Kind.Urf;

        if (StartsWith(0x52, 0x49, 0x46, 0x46) && read >= 12 &&
            header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50)
            return Kind.OtherImage;

        if (read >= 12 && header[4] == 0x66 && header[5] == 0x74 && header[6] == 0x79 && header[7] == 0x70)
            return Kind.OtherImage;

        if (StartsWith(0xFF, 0xFE) || StartsWith(0xFE, 0xFF)) return Kind.Text;

        if (StartsWith(0xEF, 0xBB, 0xBF))
        {
            var str = Encoding.UTF8.GetString(header, 3, read - 3).TrimStart().ToLowerInvariant();
            return str.StartsWith("<!doctype html", StringComparison.Ordinal) ||
                   str.StartsWith("<html", StringComparison.Ordinal)
                ? Kind.Html
                : Kind.Text;
        }

        var nul = 0;
        var control = 0;
        var inspect = Math.Min(read, 1024);
        for (var i = 0; i < inspect; i++)
        {
            var b = header[i];
            if (b == 0) nul++;
            else if (b < 0x09 || (b >= 0x0E && b <= 0x1F)) control++;
        }
        if (nul > 0) return Kind.Binary;
        if (control > inspect / 10) return Kind.Binary;

        if (StartsWith(0x50, 0x4B, 0x03, 0x04) || StartsWith(0xD0, 0xCF, 0x11, 0xE0)) return Kind.Binary;

        var head = Encoding.Latin1.GetString(header, 0, Math.Min(read, 1024)).TrimStart().ToLowerInvariant();
        if (head.StartsWith("<!doctype html", StringComparison.Ordinal) ||
            head.StartsWith("<html", StringComparison.Ordinal) ||
            (head.StartsWith("<?xml", StringComparison.Ordinal) && head.Contains("<html", StringComparison.Ordinal)) ||
            head.StartsWith("<body", StringComparison.Ordinal) ||
            head.StartsWith("<head", StringComparison.Ordinal))
            return Kind.Html;

        return Kind.Text;
    }

    private long? QuerySize(Uri uri)
    {
        try
        {
            using var cursor = _resolver.Query(uri, new[] { OpenableColumns.Size! }, null, null, null);
            if (cursor != null && cursor.MoveToFirst())
            {
                var index = cursor.GetColumnIndex(OpenableColumns.Size!);
                if (index >= 0 && !cursor.IsNull(index)) return cursor.GetLong(index);
            }
        }
        catch (Exception) { }
        return null;
    }

    private static async Task CopyStreamAsync(Func<Task<Stream?>> open, string destination, long maxBytes,
        CancellationToken ct)
    {
        await using var source = await open().ConfigureAwait(false) ?? throw new IOException("Cannot open input stream");
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None,
            32 * 1024, useAsync: true);
        var buffer = new byte[32 * 1024];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            total += read;
            if (total > maxBytes) throw new TooLargeException();
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }
        if (total == 0) throw new EmptyFileException();
    }

    private static int PdfPageCount(string path)
    {
        try
        {
            using var pfd = ParcelFileDescriptor.Open(new JFile(path), ParcelFileMode.ReadOnly);
            using var renderer = new PdfRenderer(pfd);
            return renderer.PageCount;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static void Fail(StagedFile placeholder, StageError error, long limitBytes = 0)
    {
        placeholder.Status = StageStatus.Error;
        placeholder.Error = error;
        placeholder.ErrorLimitBytes = limitBytes;
        placeholder.LocalPath = null;
    }

    private static bool IsOfficeMime(string mime) =>
        mime.Contains("msword", StringComparison.Ordinal) ||
        mime.Contains("officedocument", StringComparison.Ordinal) ||
        mime.Contains("ms-excel", StringComparison.Ordinal) ||
        mime.Contains("ms-powerpoint", StringComparison.Ordinal) ||
        mime.Contains("opendocument", StringComparison.Ordinal) ||
        mime.Contains("rtf", StringComparison.Ordinal) ||
        mime.Contains("epub", StringComparison.Ordinal) ||
        mime == "application/vnd.ms-visio.drawing";

    private static string ExtensionOf(string name)
    {
        var dot = name.LastIndexOf('.');
        if (dot < 0 || dot == name.Length - 1) return "";
        return name[(dot + 1)..].ToLowerInvariant()[..Math.Min(10, name.Length - dot - 1)];
    }

    private static string SanitizeDisplayName(string raw)
    {
        var name = raw.Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        if (slash >= 0) name = name[(slash + 1)..];
        name = Regex.Replace(name, @"[\u0000-\u001F\u007F]", "").Trim();
        if (name.Length == 0) name = "file";
        if (name.Length > 140)
        {
            var dot = name.LastIndexOf('.');
            name = dot > 0 && name.Length - dot <= 12
                ? name[..120] + name[dot..]
                : name[..140];
        }
        return name;
    }

    private static string BuildPreparedName(string originalName, string ext)
    {
        var baseName = originalName;
        var dot = baseName.LastIndexOf('.');
        if (dot > 0) baseName = baseName[..dot];
        baseName = Regex.Replace(baseName, @"[^A-Za-z0-9._() \-]", "_").Trim('.', ' ');
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "document";
        if (baseName.Length > 80) baseName = baseName[..80];
        return $"{baseName}.{ext.ToLowerInvariant()}";
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
    }
}
