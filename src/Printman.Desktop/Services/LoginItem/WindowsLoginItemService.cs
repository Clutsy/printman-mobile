namespace Printman.Desktop.Services;

/// <summary>
/// The Windows login item: one value under <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>,
/// holding the quoted path of the running executable. Task Manager stores its on/off choice as a
/// binary value with the same name under <c>...\Explorer\StartupApproved\Run</c>, so that flag decides whether
/// the entry counts as enabled. The service compiles and runs on any OS against an injected
/// <see cref="IRegistryStore"/>.
/// </summary>
internal sealed class WindowsLoginItemService : ILoginItemService
{
    internal static readonly string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal static readonly string StartupApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    internal const string ValueName = "Printman";

    /// <summary>First byte of the StartupApproved blob. 0x02 means enabled, 0x03 and 0x06 mean disabled.</summary>
    private const byte StartupApprovedEnabled = 0x02;

    private readonly IRegistryStore _registry;
    private readonly string _executablePath;

    public WindowsLoginItemService(IRegistryStore registry, string executablePath)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        _registry = registry;
        _executablePath = executablePath;
    }

    public string CurrentTarget => _executablePath;

    public LoginItemStatus GetState()
    {
        string? raw;
        byte[]? approved;
        try
        {
            raw = _registry.GetString(RunKeyPath, ValueName);
            approved = _registry.GetBytes(StartupApprovedKeyPath, ValueName);
        }
        catch (Exception ex)
        {
            // A registry read that fails shows as "no entry", so the checkbox falls back to off.
            System.Diagnostics.Trace.WriteLine($"LoginItem: {ex.Message}");
            return LoginItemStatus.Missing;
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return LoginItemStatus.Missing;
        }

        var target = Unquote(raw);
        bool enabled = approved is not { Length: > 0 } || approved[0] == StartupApprovedEnabled;
        return new LoginItemStatus(enabled ? LoginItemState.Enabled : LoginItemState.Disabled, target);
    }

    public void Enable(string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        try
        {
            _registry.SetString(RunKeyPath, ValueName, Quote(target));
            // A disabled StartupApproved flag from Task Manager would keep the entry off. Clearing it
            // makes a fresh enable real. A missing value already means enabled.
            _registry.DeleteValue(StartupApprovedKeyPath, ValueName);
        }
        catch (LoginItemException)
        {
            throw;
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
            _registry.DeleteValue(RunKeyPath, ValueName);
            _registry.DeleteValue(StartupApprovedKeyPath, ValueName);
        }
        catch (LoginItemException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new LoginItemException(ex);
        }
    }

    /// <summary>Windows keeps the executable path stable across updates, so any path is fine.</summary>
    public bool IsSupportedLocation(string target) => true;

    /// <summary>Run key values hold a quoted path, as Windows itself writes them.</summary>
    internal static string Quote(string path) => $"\"{path}\"";

    /// <summary>Strips the surrounding quotes. Text after the closing quote (an old argument) is dropped.</summary>
    internal static string Unquote(string raw)
    {
        var text = raw.Trim();
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            return end > 0 ? text[1..end] : text[1..];
        }

        return text;
    }
}