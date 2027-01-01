namespace Printman.Core.Models;

/// <summary>
/// Shared defaults for the embedded web server and network sharing endpoints.
/// </summary>
public static class ServerDefaults
{
    /// <summary>The original web UI port, still used on Windows and Linux.</summary>
    public const int LegacyWebPort = 5000;

    /// <summary>
    /// macOS web UI port. Control Center's AirPlay Receiver listens on 5000 by default,
    /// so port 5000 cannot bind there.
    /// </summary>
    public const int MacWebPort = 5050;

    /// <summary>
    /// Default web UI port: <see cref="LegacyWebPort"/> on Windows and Linux,
    /// <see cref="MacWebPort"/> on macOS.
    /// </summary>
    public static int WebPort => OperatingSystem.IsMacOS() ? MacWebPort : LegacyWebPort;
}
