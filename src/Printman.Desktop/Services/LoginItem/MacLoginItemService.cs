namespace Printman.Desktop.Services;

/// <summary>
/// The macOS login item: a LaunchAgent property list in <c>~/Library/LaunchAgents</c>. Printman is
/// unsigned, so SMAppService is not available, and the agent opens the <c>.app</c> bundle through
/// LaunchServices. The home root and the launchctl reader are injected, so the tests run on any OS.
/// </summary>
internal sealed class MacLoginItemService : ILoginItemService
{
    private readonly string _homeRoot;
    private readonly string _executablePath;
    private readonly Func<string?> _disabledOutput;
    private readonly Action<string> _enableLabel;

    public MacLoginItemService(
        string homeRoot,
        string executablePath,
        Func<string?>? disabledOutput = null,
        Action<string>? enableLabel = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(homeRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        _homeRoot = homeRoot;
        _executablePath = executablePath;
        _disabledOutput = disabledOutput ?? MacLaunchctl.DisabledOutput;
        _enableLabel = enableLabel ?? MacLaunchctl.EnableLabel;
    }

    /// <summary>The plist path for one home folder.</summary>
    internal static string PlistPathIn(string homeRoot) =>
        Path.Combine(homeRoot, "Library", "LaunchAgents", MacLaunchAgent.FileName);

    internal string PlistPath => PlistPathIn(_homeRoot);

    public string CurrentTarget => LoginItemPaths.MacBundleFor(_executablePath);

    public LoginItemStatus GetState()
    {
        try
        {
            if (!File.Exists(PlistPath))
            {
                return LoginItemStatus.Missing;
            }

            var target = MacLaunchAgent.ParseTarget(File.ReadAllText(PlistPath));
            if (target is null)
            {
                // An unreadable plist is not ours to trust. It counts as off, and self-heal leaves it alone.
                return LoginItemStatus.Missing;
            }

            bool disabled = MacLaunchctl.IsDisabled(SafeDisabledOutput(), MacLaunchAgent.Label);
            return new LoginItemStatus(disabled ? LoginItemState.Disabled : LoginItemState.Enabled, target);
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
            var directory = Path.GetDirectoryName(PlistPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(PlistPath, MacLaunchAgent.Build(target));
        }
        catch (Exception ex)
        {
            throw new LoginItemException(ex);
        }

        // A stale "disabled" override in launchd would keep the new plist from loading at login.
        // Self-heal only rewrites enabled entries, so this never turns on an entry the user turned off.
        try
        {
            _enableLabel(MacLaunchAgent.Label);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"LoginItem: {ex.Message}");
        }
    }

    public void Disable()
    {
        try
        {
            if (File.Exists(PlistPath))
            {
                File.Delete(PlistPath);
            }
        }
        catch (Exception ex)
        {
            throw new LoginItemException(ex);
        }
    }

    /// <summary>A mounted DMG or an App Translocation path moves, so it never owns a login entry.</summary>
    public bool IsSupportedLocation(string target) => LoginItemPaths.IsStableMacLocation(target);

    private string? SafeDisabledOutput()
    {
        try
        {
            return _disabledOutput();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"LoginItem: {ex.Message}");
            return null;
        }
    }
}