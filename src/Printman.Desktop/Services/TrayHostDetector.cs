using System.Text.RegularExpressions;
using Printman.Services.Cups;

namespace Printman.Desktop.Services;

/// <summary>Tells whether the desktop has a tray host, so a hidden window stays reachable.</summary>
public interface ITrayHostDetector
{
    bool IsAvailable();
}

/// <summary>Windows and macOS always have a tray area or a Dock, so the answer is always yes.</summary>
public sealed class AssumedTrayHostDetector : ITrayHostDetector
{
    public bool IsAvailable() => true;
}

/// <summary>
/// Linux check. A tray icon needs a StatusNotifier host on the session bus. The check passes only
/// when a process owns <c>org.kde.StatusNotifierWatcher</c> and that watcher reports
/// <c>IsStatusNotifierHostRegistered</c> as true. A watcher without a host shows no icon. Any
/// failure or timeout counts as "no tray host", so the window stays visible.
/// Call <see cref="IsAvailable"/> off the UI thread. It can wait for the timeout twice.
/// </summary>
public sealed class DBusTrayHostDetector(IExternalTools tools, TimeSpan? timeout = null) : ITrayHostDetector
{
    public const string WatcherName = "org.kde.StatusNotifierWatcher";
    public const string WatcherPath = "/StatusNotifierWatcher";
    public const string HostRegisteredProperty = "IsStatusNotifierHostRegistered";

    private static readonly Regex TrueReply = new(@"boolean\s+true", RegexOptions.Compiled);

    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(2);

    public static string[] BuildArguments() =>
    [
        "--session",
        "--print-reply",
        "--dest=org.freedesktop.DBus",
        "/org/freedesktop/DBus",
        "org.freedesktop.DBus.NameHasOwner",
        $"string:{WatcherName}"
    ];

    /// <summary>Arguments that read the watcher's <c>IsStatusNotifierHostRegistered</c> property.</summary>
    public static string[] BuildHostRegisteredArguments() =>
    [
        "--session",
        "--print-reply",
        $"--dest={WatcherName}",
        WatcherPath,
        "org.freedesktop.DBus.Properties.Get",
        $"string:{WatcherName}",
        $"string:{HostRegisteredProperty}"
    ];

    /// <summary>True when a <c>dbus-send</c> reply says <c>boolean true</c>.</summary>
    public static bool ParseReply(ExternalToolResult result) =>
        result.ExitCode == 0 &&
        TrueReply.IsMatch(result.StandardOutput);

    public bool IsAvailable()
    {
        try
        {
            var dbusSend = tools.Find("dbus-send");
            if (dbusSend is null)
            {
                return false;
            }

            return AskBus(dbusSend, BuildArguments()) &&
                   AskBus(dbusSend, BuildHostRegisteredArguments());
        }
        catch
        {
            return false;
        }
    }

    private bool AskBus(string dbusSend, string[] arguments)
    {
        // Run on the thread pool so a synchronization context cannot deadlock the wait.
        var result = Task.Run(() => tools.RunAsync(dbusSend, arguments, timeout: _timeout))
            .GetAwaiter().GetResult();
        return ParseReply(result);
    }

    /// <summary>The detector for the running OS.</summary>
    public static ITrayHostDetector CreateForCurrentOs() =>
        OperatingSystem.IsLinux() ? new DBusTrayHostDetector(new ExternalTool()) : new AssumedTrayHostDetector();
}
