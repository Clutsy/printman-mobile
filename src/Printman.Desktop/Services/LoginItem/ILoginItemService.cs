namespace Printman.Desktop.Services;

/// <summary>The three states an OS login entry can have.</summary>
public enum LoginItemState
{
    /// <summary>There is no entry for Printman.</summary>
    Missing,

    /// <summary>There is an entry and the OS runs it at login.</summary>
    Enabled,

    /// <summary>There is an entry, but the OS or the user turned it off in a system tool.</summary>
    Disabled
}

/// <summary>What the OS currently holds for Printman, plus the path the entry points at.</summary>
public readonly record struct LoginItemStatus(LoginItemState State, string? Target)
{
    /// <summary>No entry at all.</summary>
    public static LoginItemStatus Missing => new(LoginItemState.Missing, null);
}

/// <summary>
/// One per-user login entry, written in the form its OS understands. Windows uses the
/// <c>HKCU</c> Run key, macOS a LaunchAgent plist, and Linux an XDG autostart file.
/// Reads never throw. A failed write throws <see cref="LoginItemException"/> so the caller can
/// revert its control and show a message.
/// </summary>
public interface ILoginItemService
{
    /// <summary>
    /// The path a login entry must point at right now. On macOS this is the <c>.app</c> bundle,
    /// because LaunchServices must open the bundle and not the inner binary.
    /// </summary>
    string CurrentTarget { get; }

    /// <summary>The real OS state, with the path the existing entry points at. Never throws.</summary>
    LoginItemStatus GetState();

    /// <summary>Writes an enabled entry that points at <paramref name="target"/>.</summary>
    /// <exception cref="LoginItemException">The OS write failed.</exception>
    void Enable(string target);

    /// <summary>Removes the entry. Missing entry is a successful no-op.</summary>
    /// <exception cref="LoginItemException">The OS delete failed.</exception>
    void Disable();

    /// <summary>
    /// False when the current build cannot own a stable login entry, for example Printman running
    /// from a mounted DMG or an App Translocation folder. Windows and Linux always return true.
    /// </summary>
    bool IsSupportedLocation(string target);
}

/// <summary>A login entry write or delete failed. The message is safe to show to the user.</summary>
public sealed class LoginItemException : Exception
{
    public LoginItemException(Exception? inner = null)
        : base(inner?.Message ?? string.Empty, inner)
    {
    }
}