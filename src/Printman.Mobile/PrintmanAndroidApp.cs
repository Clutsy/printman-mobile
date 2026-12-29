using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Printman.Mobile.Core;

namespace Printman.Mobile;

[Application]
public class PrintmanAndroidApp : AvaloniaAndroidApplication<App>
{
    public static AppGraph Graph { get; private set; } = null!;

    protected PrintmanAndroidApp(nint javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
    {
    }

    public override void OnCreate()
    {
        base.OnCreate();
        Loc.CaptureSystemCulture();
        Graph = new AppGraph(this);
        Loc.Apply(Graph.Settings.LanguageTag);
        Graph.FileStager.CleanupOldStagingFiles();
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        return base.CustomizeAppBuilder(builder);
    }
}
