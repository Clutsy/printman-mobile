namespace Printman.Desktop.Services;

/// <summary>
/// Picks the login item implementation for the current OS at startup. Windows uses the Run key,
/// macOS a LaunchAgent, and Linux an XDG autostart file.
/// </summary>
internal static class LoginItemServiceFactory
{
    public static ILoginItemService CreateForCurrentOs() =>
        Create(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS());

    /// <summary>The same choice with explicit OS flags, so a test can walk every branch.</summary>
    internal static ILoginItemService Create(bool isWindows, bool isMacOS)
    {
        var executable = LoginItemPaths.CurrentExecutable();
        if (isWindows)
        {
            return new WindowsLoginItemService(new CurrentUserRegistryStore(), executable);
        }

        if (isMacOS)
        {
            return new MacLoginItemService(LoginItemPaths.HomeDirectory(), executable);
        }

        return new LinuxLoginItemService(LoginItemPaths.ConfigRoot(), executable);
    }
}