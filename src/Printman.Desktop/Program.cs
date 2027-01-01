using Avalonia;
using Printman.Desktop.Services;

namespace Printman.Desktop;

public static class Program
{
    private static Mutex? _singleInstanceMutex;

    /// <summary>
    /// The first instance listens here. A second launch signals it to show the main window, then
    /// exits. Without this, a hidden first instance could leave the user with no way back (the
    /// Windows 11 tray overflow hides new icons, and some Linux desktops have no tray).
    /// A second launch always shows the window, with or without <c>--minimized</c>.
    /// </summary>
    internal static ISecondInstanceChannel? SecondInstance { get; private set; }

    private static readonly TimeSpan SignalRetryWindow = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SignalRetryStep = TimeSpan.FromMilliseconds(100);

    /// <summary>False when a live first instance owns the channel. This launch must exit at once.</summary>
    internal static bool ShouldRun(ChannelOpenResult result) => result != ChannelOpenResult.LiveOwnerExists;

    /// <summary>
    /// Signals the first instance. The first instance can hold the mutex before it opens the channel,
    /// so retry for a short time before giving up.
    /// </summary>
    internal static bool SignalFirstInstance(ISecondInstanceChannel channel, TimeSpan window, TimeSpan step)
    {
        var deadline = DateTime.UtcNow + window;
        while (true)
        {
            if (channel.TrySignalFirstInstance())
            {
                return true;
            }

            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            Thread.Sleep(step);
        }
    }

    [STAThread]
    public static void Main(string[] args)
    {
        bool createdNew = true;
        try
        {
            var mutexName = OperatingSystem.IsWindows()
                ? @"Local\Printman.Desktop.SingleInstance"
                : "Printman.Desktop.SingleInstance";
            _singleInstanceMutex = new Mutex(
                initiallyOwned: false,
                name: mutexName,
                out createdNew);
        }
        catch
        {
            createdNew = true;
        }

        if (!createdNew)
        {
            using var channel = SecondInstanceChannel.CreateForCurrentOs();
            SignalFirstInstance(channel, SignalRetryWindow, SignalRetryStep);
            return;
        }

        SecondInstance = SecondInstanceChannel.CreateForCurrentOs();
        if (!ShouldRun(SecondInstance.TryOpenAsFirstInstance()))
        {
            // On Unix, a named mutex is scoped to one session. An autostart launch and a menu launch
            // can be in different sessions, and both then see createdNew. The channel finds the real owner.
            SecondInstance.Dispose();
            SecondInstance = null;
            return;
        }

        try
        {
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            SecondInstance?.Dispose();
            try
            {
                _singleInstanceMutex?.Dispose();
            }
            catch
            {
                // Ignore mutex disposal errors on exit
            }
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
