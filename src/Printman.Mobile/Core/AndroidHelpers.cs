using Android.Content;
using Android.OS;
using Android.Widget;

namespace Printman.Mobile.Core;

public static class AndroidHelpers
{
    private sealed class ActionRunnable : Java.Lang.Object, Java.Lang.IRunnable
    {
        private readonly Action _action;
        public ActionRunnable(Action action) => _action = action;
        public void Run() => _action();
    }

    public static void RunOnMain(Action action)
    {
        if (Looper.MyLooper() == Looper.MainLooper)
        {
            action();
            return;
        }
        new Handler(Looper.MainLooper!).Post(new ActionRunnable(action));
    }

    public static Task<T> RunOnMainAsync<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        RunOnMain(() =>
        {
            try { tcs.TrySetResult(func()); }
            catch (Exception e) { tcs.TrySetException(e); }
        });
        return tcs.Task;
    }

    public static void Toast(Context? context, string message)
    {
        if (context == null) return;
        var app = context.ApplicationContext ?? context;
        RunOnMain(() =>
        {
            try { Android.Widget.Toast.MakeText(app, message, ToastLength.Long)?.Show(); }
            catch { /* ignore */ }
        });
    }

    public static void OpenUrl(Context context, string url)
    {
        try
        {
            var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(url));
            intent.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(intent);
        }
        catch (Exception)
        {
            Toast(context, Loc.T("error_generic", url));
        }
    }
}
