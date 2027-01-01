using Printman.Services;

namespace Printman.Desktop.Services;

/// <summary>
/// Startup work for the sharing server. It does not depend on the main window, so a hidden start
/// still starts the server when <c>general.autoStartServer</c> is on.
/// </summary>
public static class ServerStartup
{
    public static async Task InitializeAsync(
        SettingsService settings,
        Func<Printman.Core.Models.Settings, Task> startServer,
        Func<Task> refreshEnvironment)
    {
        if (settings.Current.General.AutoStartServer)
        {
            await startServer(settings.Current);
        }
        else
        {
            await refreshEnvironment();
        }
    }
}
