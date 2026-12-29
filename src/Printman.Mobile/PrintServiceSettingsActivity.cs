using Android.App;
using Android.Content;
using Android.OS;

namespace Printman.Mobile;

/// <summary>
/// Entry point opened by Android print settings. It forwards to MainActivity, which shows the
/// Printman print-service settings screen inside the Avalonia UI.
/// </summary>
[Activity(
    Name = "com.eslamx7.printman.mobile.PrintServiceSettingsActivity",
    Exported = true,
    Label = "@string/print_service_settings",
    Permission = "android.permission.START_PRINT_SERVICE_CONFIG_ACTIVITY",
    Theme = "@style/MyTheme.NoActionBar",
    NoHistory = true)]
public class PrintServiceSettingsActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var intent = new Intent(this, typeof(MainActivity));
        intent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        intent.PutExtra(MainActivity.ExtraOpenPrintServiceSettings, true);
        StartActivity(intent);
        Finish();
    }
}
