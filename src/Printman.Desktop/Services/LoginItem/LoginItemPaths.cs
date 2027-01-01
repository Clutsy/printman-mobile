namespace Printman.Desktop.Services;

/// <summary>
/// Path math shared by the login item implementations. Every member is pure, and each OS service
/// takes its roots from here by default so tests can inject a temp folder instead.
/// </summary>
internal static class LoginItemPaths
{
    private const string MacBundleMarker = ".app/Contents/MacOS/";

    /// <summary>The running executable. Single-file publish reports the real file.</summary>
    public static string CurrentExecutable()
    {
        if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
        {
            return Environment.ProcessPath;
        }

        var name = OperatingSystem.IsWindows() ? "printman-desktop.exe" : "printman-desktop";
        return Path.Combine(AppContext.BaseDirectory, name);
    }

    /// <summary>
    /// The <c>.app</c> bundle that holds <paramref name="executablePath"/>, or the path itself when
    /// the executable is not inside a bundle (a developer build or a shell test host).
    /// </summary>
    public static string MacBundleFor(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return executablePath;
        }

        var normalized = executablePath.Replace('\\', '/');
        int index = normalized.IndexOf(MacBundleMarker, StringComparison.Ordinal);
        if (index <= 0)
        {
            return executablePath;
        }

        // Keep ".app" and drop "/Contents/MacOS/<binary>".
        var bundle = normalized[..(index + 4)];
        return executablePath.Contains('\\') ? bundle.Replace('/', '\\') : bundle;
    }

    /// <summary>
    /// False for a mounted disk image and for an App Translocation folder. Both move the bundle when
    /// the disk is unmounted or the quarantine clears, so a login entry there would point at nothing.
    /// </summary>
    public static bool IsStableMacLocation(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var normalized = path.Replace('\\', '/');
        return !normalized.StartsWith("/Volumes/", StringComparison.OrdinalIgnoreCase)
               && !normalized.Contains("/AppTranslocation/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The user's home folder, or the environment value when a service account lies.</summary>
    public static string HomeDirectory() =>
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The XDG config root: <c>$XDG_CONFIG_HOME</c>, else <c>~/.config</c>.</summary>
    public static string ConfigRoot()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        return !string.IsNullOrWhiteSpace(xdg) ? xdg : Path.Combine(HomeDirectory(), ".config");
    }

    /// <summary>True when two entry paths are the same location. Linux paths are case sensitive.</summary>
    public static bool TargetEquals(string? left, string? right) =>
        string.Equals(
            left?.TrimEnd(Path.DirectorySeparatorChar, '/'),
            right?.TrimEnd(Path.DirectorySeparatorChar, '/'),
            OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
}