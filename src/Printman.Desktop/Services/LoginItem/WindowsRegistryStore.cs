using Microsoft.Win32;

namespace Printman.Desktop.Services;

/// <summary>
/// The small registry surface the Windows login item needs. It exists so the service runs against a
/// fake registry in unit tests on any OS, and so no other file talks to the Windows registry.
/// </summary>
internal interface IRegistryStore
{
    /// <summary>A string value, or null when the key or the value is missing.</summary>
    string? GetString(string keyPath, string valueName);

    /// <summary>A binary value, or null when the key or the value is missing.</summary>
    byte[]? GetBytes(string keyPath, string valueName);

    /// <summary>Creates the key when needed and writes the string value.</summary>
    void SetString(string keyPath, string valueName, string value);

    /// <summary>Deletes the value. A missing key or value is not an error.</summary>
    void DeleteValue(string keyPath, string valueName);
}

/// <summary>
/// The real <c>HKCU</c> store. Every call is guarded by <see cref="OperatingSystem.IsWindows"/> so the
/// one desktop source tree builds on all three OS families. Nothing calls it off Windows, because the
/// factory picks the macOS or Linux service there.
/// </summary>
internal sealed class CurrentUserRegistryStore : IRegistryStore
{
    public string? GetString(string keyPath, string valueName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
        return key?.GetValue(valueName) as string;
    }

    public byte[]? GetBytes(string keyPath, string valueName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
        return key?.GetValue(valueName) as byte[];
    }

    public void SetString(string keyPath, string valueName, string value)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        using var key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
        if (key is null)
        {
            throw new LoginItemException();
        }

        key.SetValue(valueName, value, RegistryValueKind.String);
    }

    public void DeleteValue(string keyPath, string valueName)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}