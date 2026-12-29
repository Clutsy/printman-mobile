using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia.Android;
using Printman.Mobile.Core;
using Printman.Mobile.UI;

namespace Printman.Mobile;

[Activity(
    Name = "com.eslamx7.printman.mobile.MainActivity",
    Label = "@string/app_name",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@mipmap/ic_launcher",
    RoundIcon = "@mipmap/ic_launcher_round",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTop,
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode |
                           ConfigChanges.Locale | ConfigChanges.LayoutDirection)]
[IntentFilter(new[] { Intent.ActionMain }, Categories = new[] { Intent.CategoryLauncher })]
[IntentFilter(new[] { Intent.ActionSend }, Categories = new[] { Intent.CategoryDefault }, DataMimeType = "*/*")]
[IntentFilter(new[] { Intent.ActionSendMultiple }, Categories = new[] { Intent.CategoryDefault }, DataMimeType = "*/*")]
[IntentFilter(new[] { Intent.ActionView }, Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable }, DataScheme = "printman", DataHost = "pair")]
public class MainActivity : AvaloniaMainActivity
{
    public const string ExtraOpenPrintServiceSettings = "open_print_service_settings";
    public const int RequestCodeQr = 4001;
    public const int RequestCodeQrPermission = 4002;

    public static MainActivity? Current { get; private set; }
    public static Action<int, Result, Intent?>? ActivityResultHandler { get; set; }
    public static Action<bool>? PermissionResultHandler { get; set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Current = this;
        HandleIntent(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (intent != null)
        {
            Intent = intent;
            HandleIntent(intent);
        }
    }

    protected override void OnStart()
    {
        base.OnStart();
        PrintmanAndroidApp.Graph?.Events.SetActive(true);
    }

    protected override void OnStop()
    {
        PrintmanAndroidApp.Graph?.Events.SetActive(false);
        base.OnStop();
    }

    protected override void OnDestroy()
    {
        ActivityResultHandler = null;
        PermissionResultHandler = null;
        if (ReferenceEquals(Current, this)) Current = null;
        base.OnDestroy();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == RequestCodeQrPermission)
        {
            var granted = grantResults.Length > 0 && grantResults[0] == Permission.Granted;
            PermissionResultHandler?.Invoke(granted);
        }
    }

    public override void OnBackPressed()
    {
        if (MainView.Current?.HandleBack() == true) return;
        base.OnBackPressed();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == RequestCodeQr)
            ActivityResultHandler?.Invoke(requestCode, resultCode, data);
    }

    private void HandleIntent(Intent? intent)
    {
        if (intent == null) return;
        var graph = PrintmanAndroidApp.Graph;
        if (graph == null) return;

        if (intent.GetBooleanExtra(ExtraOpenPrintServiceSettings, false))
        {
            intent.RemoveExtra(ExtraOpenPrintServiceSettings);
            graph.OpenPrintServiceSettingsRequested = true;
            MainView.Current?.OpenPrintServiceSettings();
        }

        if (intent.Action == Intent.ActionView)
        {
            var data = intent.DataString;
            if (!string.IsNullOrWhiteSpace(data) &&
                data!.StartsWith("printman://", StringComparison.OrdinalIgnoreCase))
            {
                graph.SetPendingPairing(data);
                MainView.Current?.OpenPendingPairing();
                return;
            }
        }

        if (AddSharedContent(intent, graph))
        {
            MainView.Current?.HandleNewShare();
        }
    }

    private static bool AddSharedContent(Intent intent, AppGraph graph)
    {
        if (intent.Action == Intent.ActionSend)
        {
            var uri = SingleStreamUri(intent);
            if (uri != null)
            {
                graph.AddShare(uri, MimeOf(intent, uri));
                return true;
            }
            var text = intent.GetStringExtra(Intent.ExtraText)?.Trim();
            if (!string.IsNullOrEmpty(text))
            {
                graph.AddShareText(text!);
                return true;
            }
        }
        else if (intent.Action == Intent.ActionSendMultiple)
        {
            var uris = StreamUris(intent);
            if (uris.Count > 0)
            {
                foreach (var uri in uris) graph.AddShare(uri, MimeOf(intent, uri));
                return true;
            }
        }
        return false;
    }

    private static string? MimeOf(Intent intent, Android.Net.Uri uri)
    {
        var type = intent.Type;
        if (!string.IsNullOrWhiteSpace(type) && type != "*/*") return type;
        try { return PrintmanAndroidApp.Graph?.Context.ContentResolver?.GetType(uri); }
        catch (Exception) { return null; }
    }

    private static bool IsShareable(Android.Net.Uri? uri) =>
        uri != null && uri.Scheme == ContentResolver.SchemeContent;

    private static Android.Net.Uri? SingleStreamUri(Intent intent)
    {
        var extra = intent.GetParcelableExtra(Intent.ExtraStream);
        return extra is Android.Net.Uri uri && IsShareable(uri) ? uri : null;
    }

    private static List<Android.Net.Uri> StreamUris(Intent intent)
    {
        var result = new List<Android.Net.Uri>();
        var list = intent.GetParcelableArrayListExtra(Intent.ExtraStream);
        if (list != null)
        {
            foreach (var item in list)
            {
                if (item is Android.Net.Uri uri && IsShareable(uri) && !result.Contains(uri))
                    result.Add(uri);
            }
        }
        var clip = intent.ClipData;
        if (clip != null)
        {
            for (var i = 0; i < clip.ItemCount; i++)
            {
                var uri = clip.GetItemAt(i)?.Uri;
                if (IsShareable(uri) && !result.Contains(uri!)) result.Add(uri!);
            }
        }
        return result;
    }
}
