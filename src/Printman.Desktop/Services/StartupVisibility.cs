using Avalonia.Threading;
using Printman.Core.Models;
using Printman.Services;

namespace Printman.Desktop.Services;

/// <summary>
/// Decides whether the main window starts hidden. Preferences resolve as CLI flag, then saved
/// setting, then default. Linux also needs a tray host, otherwise the window would be unreachable.
/// </summary>
public static class StartupVisibility
{
    /// <summary>True when the CLI flag or the saved setting asks for a hidden start.</summary>
    public static bool IsHiddenStartRequested(StartupOptions options, Settings settings) =>
        options.Minimized || settings.General.StartMinimized;

    /// <summary>
    /// Hands the main window to the desktop lifetime, unless the start is hidden.
    /// Avalonia shows <c>ClassicDesktopStyleApplicationLifetime.MainWindow</c> by itself when the app
    /// finishes starting. Assigning it on a hidden start made the window open anyway (the Windows bug
    /// where "Start minimized to the tray" had no effect). On a hidden start the window stays unassigned.
    /// The app uses <c>ShutdownMode.OnExplicitShutdown</c>, so it needs no main window to stay alive.
    /// </summary>
    public static void AttachMainWindow(
        Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop,
        Views.MainWindow window,
        StartupOptions options,
        Settings settings)
    {
        if (!IsHiddenStartRequested(options, settings))
        {
            desktop.MainWindow = window;
        }
    }

    /// <summary>
    /// Shows the window unless the start is hidden. Returns true when the window stays hidden.
    /// Windows and macOS decide at once. Linux keeps the window hidden while the D-Bus check runs
    /// on a pool thread, then shows it when no tray host exists. The check never blocks the UI
    /// thread, so the caller can start the server at once and await this task later or never.
    /// </summary>
    public static async Task<bool> ApplyAsync(
        Views.MainWindow window,
        StartupOptions options,
        SettingsService settings,
        ITrayHostDetector trayHost,
        bool? isLinux = null)
    {
        if (!IsHiddenStartRequested(options, settings.Current))
        {
            window.Show();
            return false;
        }

        // The tray area on Windows and the Dock on macOS always exist. Only Linux can lack a host.
        if (!(isLinux ?? OperatingSystem.IsLinux()))
        {
            return true;
        }

        bool hasTrayHost;
        try
        {
            hasTrayHost = await Task.Run(trayHost.IsAvailable);
        }
        catch
        {
            hasTrayHost = false;
        }

        if (hasTrayHost)
        {
            return true;
        }

        await Dispatcher.UIThread.InvokeAsync(window.ShowFromTray);
        return false;
    }
}
