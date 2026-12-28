using System.ComponentModel;
using System.Diagnostics;
using Printman.Core.Models;

namespace Printman.Desktop.Services;

internal static class FirewallActions
{
    // Release assets have versioned file names. Do not grant access to a shared dotnet host.
    internal static bool IsDesktopHost(string? path)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(path)) return false;
        try
        {
            return string.Equals(FileVersionInfo.GetVersionInfo(path).OriginalFilename,
                "printman-desktop.dll", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return false;
        }
    }

    internal sealed record Rule(string Name, string Protocol, int Port)
    {
        internal string[] Arguments => ["advfirewall", "firewall", "add", "rule",
            $"name=Printman {Name}", "dir=in", "action=allow", $"protocol={Protocol}",
            $"localport={Port}", $"program={Environment.ProcessPath}", "profile=private"];
    }

    internal static IReadOnlyList<Rule> Plan(ServerRuntimeInfo info)
    {
        if (!info.Firewall.Inspected || !info.SharingEnabled || info.IppPort is < 1 or > 65535 || info.Firewall.Blocked ||
            string.IsNullOrEmpty(Environment.ProcessPath))
        {
            return [];
        }

        var rules = new List<Rule>();
        if (info.Firewall.NeedsIpp) rules.Add(new("IPP", "TCP", info.IppPort));
        if (info.Firewall.NeedsMdns && info.MdnsActive) rules.Add(new("mDNS", "UDP", 5353));
        return rules;
    }

    private static string Netsh => Path.Combine(Environment.SystemDirectory, "netsh.exe");

    // PowerShell treats curly single quotes as delimiters too.
    private static string Literal(string value) =>
        "'" + value.Replace("'", "''").Replace("‘", "‘‘").Replace("’", "’’")
            .Replace("‚", "‚‚").Replace("‛", "‛‛") + "'";

    internal static string CopyScript(IReadOnlyList<Rule> rules) =>
        string.Join(Environment.NewLine, rules.Select(rule =>
            $"& {Literal(Netsh)} {string.Join(" ", rule.Arguments.Select(Literal))}"));

    internal static async Task<bool> RunAsync(IReadOnlyList<Rule> rules, Func<bool> stillCurrent,
        Func<Rule, Task<bool>> run)
    {
        foreach (var rule in rules)
        {
            if (!stillCurrent() || !await run(rule)) return false;
        }
        return rules.Count > 0;
    }

    internal static async Task<(bool Succeeded, bool Cancelled, FirewallReport Report)> ApplyAsync(
        IReadOnlyList<Rule> rules, Func<bool> stillCurrent, Func<Rule, Task<bool>> run,
        Func<Task<FirewallReport>> inspect)
    {
        bool succeeded = false, cancelled = false;
        try
        {
            succeeded = await RunAsync(rules, stillCurrent, run);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            cancelled = true;
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
        }

        // Each rule has a separate prompt. An earlier rule may already be active.
        var report = stillCurrent() ? await inspect() : FirewallReport.Unknown;
        return (succeeded && report.Inspected, cancelled, report);
    }

    internal static Task<FirewallReport> InspectAsync(ServerRuntimeInfo info)
    {
#if WINDOWS
        return Task.Run(() => new Printman.Services.Discovery.WindowsFirewallInspector()
            .Inspect(info.IppPort, info.MdnsActive));
#else
        return Task.FromResult(FirewallReport.Unknown);
#endif
    }

    internal static Task<bool> AddRuleAsync(Rule rule) => Task.Run(async () =>
    {
        if (!OperatingSystem.IsWindows()) return false;
        var start = new ProcessStartInfo(Netsh)
        {
            WorkingDirectory = Environment.SystemDirectory,
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };
        foreach (var arg in rule.Arguments) start.ArgumentList.Add(arg);
        using var process = Process.Start(start);
        if (process == null) return false;
        await process.WaitForExitAsync();
        return process.ExitCode == 0;
    });
}
