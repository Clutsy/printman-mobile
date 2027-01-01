using Avalonia.Threading;

namespace Printman.Desktop.Services;

/// <summary>Wires a second-instance signal to the main window.</summary>
public static class SecondInstanceHandler
{
    /// <summary>
    /// Each signal shows, restores, and activates the window on the UI thread. The channel calls
    /// back on a background thread, so the show posts to the UI thread.
    /// </summary>
    public static void Attach(ISecondInstanceChannel? channel, Views.MainWindow window) =>
        channel?.StartAccepting(() => Dispatcher.UIThread.Post(window.ShowFromTray));
}
