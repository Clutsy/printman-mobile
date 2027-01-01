namespace Printman.Desktop.Services;

/// <summary>
/// Command-line options for the desktop app. Unknown arguments are ignored so existing launchers
/// keep working. <c>--minimized</c> forces a hidden start for that launch only and never changes
/// the saved setting.
/// </summary>
public sealed record StartupOptions(bool Minimized)
{
    public const string MinimizedFlag = "--minimized";

    public static StartupOptions Parse(IEnumerable<string>? args)
    {
        var minimized = args?.Any(a => string.Equals(a, MinimizedFlag, StringComparison.OrdinalIgnoreCase)) == true;
        return new StartupOptions(minimized);
    }
}
