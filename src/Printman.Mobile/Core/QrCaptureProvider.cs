using Android.App;
using Android.Content;
using AndroidX.Core.Content;

namespace Printman.Mobile.Core;

/// <summary>File provider used only to hand a cache file to the system camera for QR capture.</summary>
[ContentProvider(new[] { "com.eslamx7.printman.mobile.qrcapture" },
    Name = "com.eslamx7.printman.mobile.util.QrCaptureProvider",
    Exported = false,
    GrantUriPermissions = true)]
[MetaData("android.support.FILE_PROVIDER_PATHS", Resource = "@xml/qr_paths")]
public class QrCaptureProvider : FileProvider
{
    public const string Authority = "com.eslamx7.printman.mobile.qrcapture";
    public const string ScanFileName = "qr-scan.jpg";

    public static Android.Net.Uri ScanUri =>
        Android.Net.Uri.Parse($"content://{Authority}/qr/{ScanFileName}")!;

    public static string ScanFilePath(Context context) =>
        Path.Combine(context.CacheDir!.AbsolutePath, "qr", ScanFileName);
}
