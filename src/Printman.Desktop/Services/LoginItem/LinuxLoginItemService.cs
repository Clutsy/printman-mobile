namespace Printman.Desktop.Services;

/// <summary>
/// The Linux login item: an XDG autostart file in <c>$XDG_CONFIG_HOME/autostart</c>, which defaults
/// to <c>~/.config/autostart</c>. The config root and the executable path are injected, so the tests
/// run against a temp folder on any OS.
/// </summary>
internal sealed class LinuxLoginItemService : ILoginItemService
{
    private readonly string _configRoot;
    private readonly string _executablePath;

    public LinuxLoginItemService(string configRoot, string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        _configRoot = configRoot;
        _executablePath = executablePath;
    }

    /// <summary>The autostart file for one config root.</summary>
    internal static string EntryPathIn(string configRoot) =>
        Path.Combine(configRoot, "autostart", LinuxAutostartEntry.FileName);

    internal string EntryPath => EntryPathIn(_configRoot);

    public string CurrentTarget => _executablePath;

    public LoginItemStatus GetState()
    {
        try
        {
            if (!File.Exists(EntryPath))
            {
                return LoginItemStatus.Missing;
            }

            var text = File.ReadAllText(EntryPath);
            var target = LinuxAutostartEntry.ParseTarget(text);
            if (target is null)
            {
                return LoginItemStatus.Missing;
            }

            return new LoginItemStatus(
                LinuxAutostartEntry.IsDisabled(text) ? LoginItemState.Disabled : LoginItemState.Enabled,
                target);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"LoginItem: {ex.Message}");
            return LoginItemStatus.Missing;
        }
    }

    public void Enable(string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        try
        {
            var directory = Path.GetDirectoryName(EntryPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(EntryPath, LinuxAutostartEntry.Build(target));
        }
        catch (Exception ex)
        {
            throw new LoginItemException(ex);
        }
    }

    public void Disable()
    {
        try
        {
            if (File.Exists(EntryPath))
            {
                File.Delete(EntryPath);
            }
        }
        catch (Exception ex)
        {
            throw new LoginItemException(ex);
        }
    }

    /// <summary>A user-owned executable path works from any folder on Linux.</summary>
    public bool IsSupportedLocation(string target) => true;
}