using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Hardware;
using Android.OS;
using Android.Views;
using Android.Widget;
using Printman.Mobile.Core;
using AView = Android.Views.View;
using Camera = Android.Hardware.Camera;

namespace Printman.Mobile;

/// <summary>In-app QR scanner: live camera preview, continuous decoding and a torch toggle.</summary>
[Activity(
    Name = "com.eslamx7.printman.mobile.QrScannerActivity",
    Exported = false,
    Theme = "@style/MyTheme.NoActionBar",
    ScreenOrientation = ScreenOrientation.Portrait,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize)]
public class QrScannerActivity : Activity, TextureView.ISurfaceTextureListener, Camera.IPreviewCallback
{
    public const string ExtraError = "qr_scanner_error";

    private TextureView? _preview;
    private TextView? _torchButton;
    private Camera? _camera;
    private int _previewWidth;
    private int _previewHeight;
    private byte[]? _luma;
    private int _decoding;
    private long _lastDecodeAt;
    private bool _torchOn;
    private bool _hasFlash;
    private bool _finished;
    private bool _paused;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.AddFlags(WindowManagerFlags.Fullscreen | WindowManagerFlags.KeepScreenOn);
        Window?.SetBackgroundDrawable(new ColorDrawable(Color.Black));

        var root = new FrameLayout(this);
        root.SetBackgroundColor(Color.Black);

        _preview = new TextureView(this);
        _preview.SurfaceTextureListener = this;
        root.AddView(_preview, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        root.AddView(new ScannerOverlayView(this), new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        var close = MakeButton("✕", Loc.T("cancel"), 22);
        close.Click += (_, _) => FinishNow(Android.App.Result.Canceled, null);
        var closeParams = new FrameLayout.LayoutParams(Dp(48), Dp(48))
        {
            Gravity = GravityFlags.Top | GravityFlags.Start,
            LeftMargin = Dp(16),
            TopMargin = Dp(24),
        };
        root.AddView(close, closeParams);

        _torchButton = MakeButton(Loc.T("qr_torch"), Loc.T("qr_torch"), 15);
        _torchButton.SetPadding(Dp(16), Dp(12), Dp(16), Dp(12));
        _torchButton.Visibility = ViewStates.Gone;
        _torchButton.Click += (_, _) => ToggleTorch();
        var torchParams = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            Gravity = GravityFlags.Top | GravityFlags.End,
            RightMargin = Dp(16),
            TopMargin = Dp(24),
        };
        root.AddView(_torchButton, torchParams);

        var hint = new TextView(this)
        {
            Text = Loc.T("qr_scanner_hint"),
            TextSize = 16,
            Gravity = GravityFlags.Center,
        };
        hint.SetTextColor(Color.White);
        hint.SetBackgroundDrawable(Rounded(Color.Argb(160, 0, 0, 0), 12));
        hint.SetPadding(Dp(16), Dp(10), Dp(16), Dp(10));
        var hintParams = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            Gravity = GravityFlags.Bottom | GravityFlags.CenterHorizontal,
            LeftMargin = Dp(24),
            RightMargin = Dp(24),
            BottomMargin = Dp(56),
        };
        root.AddView(hint, hintParams);

        SetContentView(root);
    }

    protected override void OnResume()
    {
        base.OnResume();
        _paused = false;
        if (_preview?.IsAvailable == true) StartCamera();
    }

    protected override void OnPause()
    {
        _paused = true;
        StopCamera();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        StopCamera();
        base.OnDestroy();
    }

    // ------------------------------------------------------------------
    // Camera preview
    // ------------------------------------------------------------------

    public void OnSurfaceTextureAvailable(SurfaceTexture surface, int width, int height) => StartCamera();

    public void OnSurfaceTextureSizeChanged(SurfaceTexture surface, int width, int height)
    {
    }

    public bool OnSurfaceTextureDestroyed(SurfaceTexture surface)
    {
        StopCamera();
        return true;
    }

    public void OnSurfaceTextureUpdated(SurfaceTexture surface)
    {
    }

    private void StartCamera()
    {
        if (_camera != null || _paused || _finished || _preview == null || !_preview.IsAvailable) return;
        Camera? camera = null;
        try
        {
            camera = Camera.Open();
            if (camera == null)
            {
                Fail();
                return;
            }
            var parameters = camera.GetParameters();
            var size = ChoosePreviewSize(parameters.SupportedPreviewSizes);
            if (size != null)
            {
                parameters.SetPreviewSize(size.Width, size.Height);
                _previewWidth = size.Width;
                _previewHeight = size.Height;
            }
            else
            {
                var current = parameters.PreviewSize;
                _previewWidth = current?.Width ?? 0;
                _previewHeight = current?.Height ?? 0;
            }
            if (_previewWidth <= 0 || _previewHeight <= 0)
            {
                try { camera.Release(); } catch (Exception) { }
                Fail();
                return;
            }
            parameters.PreviewFormat = ImageFormatType.Nv21;
            var focusModes = parameters.SupportedFocusModes;
            if (focusModes != null)
            {
                string? focus = null;
                if (focusModes.Contains(Camera.Parameters.FocusModeContinuousPicture))
                    focus = Camera.Parameters.FocusModeContinuousPicture;
                else if (focusModes.Contains(Camera.Parameters.FocusModeContinuousVideo))
                    focus = Camera.Parameters.FocusModeContinuousVideo;
                else if (focusModes.Contains(Camera.Parameters.FocusModeAuto))
                    focus = Camera.Parameters.FocusModeAuto;
                if (focus != null) parameters.FocusMode = focus;
            }
            var flashModes = parameters.SupportedFlashModes;
            _hasFlash = flashModes != null && flashModes.Contains(Camera.Parameters.FlashModeTorch);
            camera.SetParameters(parameters);
            camera.SetDisplayOrientation(90);
            camera.SetPreviewTexture(_preview.SurfaceTexture!);
            var bufferSize = _previewWidth * _previewHeight * 3 / 2;
            for (var i = 0; i < 3; i++) camera.AddCallbackBuffer(new byte[bufferSize]);
            camera.SetPreviewCallbackWithBuffer(this);
            camera.StartPreview();
            _camera = camera;
            if (_torchButton != null)
                _torchButton.Visibility = _hasFlash ? ViewStates.Visible : ViewStates.Gone;
        }
        catch (Exception)
        {
            try { camera?.Release(); } catch (Exception) { }
            Fail();
        }
    }

    private void StopCamera()
    {
        var camera = _camera;
        _camera = null;
        _torchOn = false;
        if (_torchButton != null) _torchButton.Visibility = ViewStates.Gone;
        if (camera == null) return;
        try { camera.SetPreviewCallbackWithBuffer(null); } catch (Exception) { }
        try { camera.StopPreview(); } catch (Exception) { }
        try { camera.Release(); } catch (Exception) { }
    }

    private void ToggleTorch()
    {
        var camera = _camera;
        if (camera == null || !_hasFlash) return;
        try
        {
            var parameters = camera.GetParameters();
            var next = !_torchOn;
            parameters.FlashMode = next ? Camera.Parameters.FlashModeTorch : Camera.Parameters.FlashModeOff;
            camera.SetParameters(parameters);
            _torchOn = next;
            if (_torchButton != null) _torchButton.Alpha = _torchOn ? 1f : 0.72f;
        }
        catch (Exception)
        {
            _torchOn = false;
        }
    }

    private static Camera.Size? ChoosePreviewSize(System.Collections.Generic.IList<Camera.Size>? sizes)
    {
        if (sizes == null || sizes.Count == 0) return null;
        Camera.Size? best = null;
        var bestScore = int.MaxValue;
        foreach (var size in sizes)
        {
            if (size.Width <= 0 || size.Height <= 0) continue;
            var longSide = Math.Max(size.Width, size.Height);
            var shortSide = Math.Min(size.Width, size.Height);
            var score = Math.Abs(longSide - 1280) + Math.Abs(shortSide - 720);
            if (score < bestScore)
            {
                bestScore = score;
                best = size;
            }
        }
        return best;
    }

    // ------------------------------------------------------------------
    // Preview frames -> ZXing decode
    // ------------------------------------------------------------------

    public void OnPreviewFrame(byte[] data, Camera camera)
    {
        if (data == null || camera == null) return;
        var w = _previewWidth;
        var h = _previewHeight;
        if (_finished || _paused || w <= 0 || h <= 0 || data.Length < w * h)
        {
            try { camera.AddCallbackBuffer(data); } catch (Exception) { }
            return;
        }
        var now = System.Environment.TickCount64;
        if (now - _lastDecodeAt >= 200 && Interlocked.CompareExchange(ref _decoding, 1, 0) == 0)
        {
            _lastDecodeAt = now;
            if (_luma == null || _luma.Length != w * h) _luma = new byte[w * h];
            Buffer.BlockCopy(data, 0, _luma, 0, w * h);
            var frame = _luma;
            var fw = w;
            var fh = h;
            ThreadPool.QueueUserWorkItem(_ => DecodeFrame(frame, fw, fh));
        }
        try { camera.AddCallbackBuffer(data); } catch (Exception) { }
    }

    private void DecodeFrame(byte[] luma, int width, int height)
    {
        try
        {
            if (_finished || _paused) return;
            var text = QrDecoder.DecodeLuminance(luma, width, height);
            if (string.IsNullOrWhiteSpace(text)) return;
            var parsed = PairUrlParser.Parse(text);
            // Ignore unrelated QR codes; keep scanning until a Printman pairing code is in view.
            if (!parsed.Success && parsed.Error != PairUrlError.InvalidPin) return;
            RunOnUiThread(() => FinishNow(Android.App.Result.Ok, text));
        }
        catch (Exception)
        {
        }
        finally
        {
            Interlocked.Exchange(ref _decoding, 0);
        }
    }

    private void FinishNow(Android.App.Result result, string? text)
    {
        if (_finished || IsFinishing) return;
        _finished = true;
        StopCamera();
        var data = new Intent();
        if (text != null) data.PutExtra("SCAN_RESULT", text);
        SetResult(result, data);
        Finish();
    }

    private void Fail()
    {
        if (_finished || IsFinishing) return;
        _finished = true;
        StopCamera();
        var data = new Intent();
        data.PutExtra(ExtraError, true);
        SetResult(Android.App.Result.Canceled, data);
        Finish();
    }

    // ------------------------------------------------------------------
    // Small UI helpers (native Android views, no XML layout)
    // ------------------------------------------------------------------

    private int Dp(int value) => (int)(value * (Resources?.DisplayMetrics?.Density ?? 1f) + 0.5f);

    private GradientDrawable Rounded(Color color, int radiusDp)
    {
        var drawable = new GradientDrawable();
        drawable.SetColor(color);
        drawable.SetCornerRadius(Dp(radiusDp));
        return drawable;
    }

    private TextView MakeButton(string text, string description, int textSize)
    {
        var button = new TextView(this)
        {
            Text = text,
            TextSize = textSize,
            Gravity = GravityFlags.Center,
        };
        button.SetTextColor(Color.White);
        button.SetBackgroundDrawable(Rounded(Color.Argb(170, 0, 0, 0), 12));
        button.ContentDescription = description;
        button.Clickable = true;
        button.Focusable = true;
        return button;
    }

    private sealed class ScannerOverlayView : AView
    {
        private readonly Paint _dim = new() { AntiAlias = true };
        private readonly Paint _frame = new() { AntiAlias = true };

        public ScannerOverlayView(Context context) : base(context)
        {
            SetWillNotDraw(false);
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            var w = Width;
            var h = Height;
            if (w <= 0 || h <= 0 || canvas == null) return;
            var density = Resources?.DisplayMetrics?.Density ?? 1f;
            var side = (int)(Math.Min(w, h) * 0.68f);
            var left = (w - side) / 2;
            var top = (int)((h - side) * 0.42f);
            var bottom = top + side;
            _dim.Color = Color.Argb(150, 0, 0, 0);
            canvas.DrawRect(0, 0, w, top, _dim);
            canvas.DrawRect(0, bottom, w, h, _dim);
            canvas.DrawRect(0, top, left, bottom, _dim);
            canvas.DrawRect(left + side, top, w, bottom, _dim);
            _frame.Color = Color.White;
            _frame.SetStyle(Paint.Style.Stroke);
            _frame.StrokeWidth = 3f * density;
            canvas.DrawRect(left, top, left + side, bottom, _frame);
        }
    }
}
