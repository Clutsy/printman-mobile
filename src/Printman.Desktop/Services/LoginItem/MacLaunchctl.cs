using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Printman.Desktop.Services;

/// <summary>
/// Reads the launchd "disabled" overrides. A user can turn a LaunchAgent off in System Settings,
/// which launchd records outside the plist. The read is best effort: when launchctl does not answer
/// (SSH session, a sandbox, an old macOS), the caller treats the entry as enabled.
/// </summary>
internal static class MacLaunchctl
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>The raw <c>launchctl print-disabled gui/&lt;uid&gt;</c> text, or null when unreadable.</summary>
    public static string? DisabledOutput()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        var uid = Run("/usr/bin/id", ["-u"]);
        if (string.IsNullOrWhiteSpace(uid))
        {
            return null;
        }

        return Run("/bin/launchctl", ["print-disabled", $"gui/{uid.Trim()}"]);
    }

    /// <summary>
    /// Clears a launchd "disabled" override with <c>launchctl enable gui/&lt;uid&gt;/&lt;label&gt;</c>.
    /// Only a user tick calls this. Best effort: a failure leaves the plist in place and is ignored.
    /// </summary>
    public static void EnableLabel(string label)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        var uid = Run("/usr/bin/id", ["-u"]);
        if (string.IsNullOrWhiteSpace(uid))
        {
            return;
        }

        _ = Run("/bin/launchctl", ["enable", $"gui/{uid.Trim()}/{label}"]);
    }

    /// <summary>
    /// True when the output names <paramref name="label"/> as disabled. launchd prints
    /// <c>"com.example.app" =&gt; disabled</c> inside the service list.
    /// </summary>
    public static bool IsDisabled(string? disabledOutput, string label)
    {
        if (string.IsNullOrWhiteSpace(disabledOutput))
        {
            return false;
        }

        var pattern = new Regex($"\"{Regex.Escape(label)}\"\\s*=>\\s*(disabled|true)", RegexOptions.CultureInvariant);
        return pattern.IsMatch(disabledOutput);
    }

    private static string? Run(string fileName, string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo(fileName)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(Timeout))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // The process already exited.
                }

                return null;
            }

            if (process.ExitCode != 0 || !output.Wait(Timeout))
            {
                return null;
            }

            return output.Result;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"LoginItem: {ex.Message}");
            return null;
        }
    }
}