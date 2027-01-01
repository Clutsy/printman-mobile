using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Printman.Core.Models;
using Printman.Desktop.Resources;
using Printman.Desktop.Services;

namespace Printman.Desktop.Views;

public partial class MainWindow
{
    private ServerRuntimeInfo? _firewallSession;
    private FirewallReport? _latestReport;
    private IReadOnlyList<FirewallActions.Rule> _firewallRules = [];
    private bool _applyingFirewall;

    private readonly DispatcherTimer _firewallTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _checkingFirewall;
    private int _firewallRevision;
    private int _quickChecks;
    private bool _firewallClosed;
    internal Func<ServerRuntimeInfo, Task<FirewallReport>> FirewallProbe { get; set; } = FirewallActions.InspectAsync;

    private void InitializeFirewallRefresh()
    {
        _firewallTimer.Tick += async (_, _) =>
        {
            if (!IsVisible || WindowState == WindowState.Minimized) return;
            await RefreshFirewallAsync();
            if (++_quickChecks == 10) _firewallTimer.Interval = TimeSpan.FromSeconds(15);
        };
        Activated += async (_, _) =>
        {
            if (!_previewRunning) await RefreshFirewallAsync();
        };
        Closed += (_, _) =>
        {
            _firewallClosed = true;
            _firewallTimer.Stop();
        };
    }

    private async void OnRefreshFirewallClick(object? sender, RoutedEventArgs e) =>
        await RefreshFirewallAsync();

    internal async Task RefreshFirewallAsync()
    {
        var session = _firewallSession;
        if (session == null || _firewallClosed || !FirewallBanner.IsVisible || _checkingFirewall || _applyingFirewall) return;

        var revision = _firewallRevision;
        _checkingFirewall = true;
        RefreshFirewallButton.IsEnabled = false;
        try
        {
            var report = await FirewallProbe(session);
            // An old read must never replace a newer session or the result of Run as admin.
            if (_firewallClosed || revision != _firewallRevision || !report.Inspected) return;
            var previous = _latestReport ?? session.Firewall;
            if (report with { Hints = previous.Hints } == previous && report.Hints.SequenceEqual(previous.Hints)) return;
            _latestReport = report;
            UpdateFirewallBanner(session);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine(ex);
        }
        finally
        {
            _checkingFirewall = false;
            RefreshFirewallButton.IsEnabled = true;
        }
    }

    private void UpdateFirewallBanner(ServerRuntimeInfo? info)
    {
        if (!ReferenceEquals(info, _firewallSession))
        {
            _firewallRevision++;
            _quickChecks = 0;
            _firewallTimer.Interval = TimeSpan.FromSeconds(2);
            _firewallSession = info;
            _latestReport = null;
        }
        var report = _latestReport ?? info?.Firewall ?? FirewallReport.Empty;
        FirewallBanner.IsVisible = report.Hints.Count > 0;
        _firewallTimer.IsEnabled = FirewallBanner.IsVisible && !_previewRunning && !_firewallClosed && OperatingSystem.IsWindows();
        if (info == null || !FirewallBanner.IsVisible)
        {
            _firewallRules = [];
            return;
        }

        var supported = _previewRunning || FirewallActions.IsDesktopHost(Environment.ProcessPath);
        _firewallRules = supported ? FirewallActions.Plan(info with { Firewall = report }) : [];
        FirewallText.Text = _applyingFirewall ? Strings.Firewall_Working :
            !supported ? Strings.Firewall_Host :
            report.Blocked ? Strings.Firewall_Block :
            report.PublicNetwork ? Strings.Firewall_Public : Strings.Firewall_Message;
        var script = FirewallActions.CopyScript(_firewallRules);
        ToolTip.SetTip(FirewallText, _firewallRules.Count == 0 ? FirewallText.Text : Strings.Firewall_Help);
        ToolTip.SetTip(CopyFirewallButton, script);
        CopyFirewallButton.IsVisible = RunFirewallButton.IsVisible = _firewallRules.Count > 0;
        RefreshFirewallButton.IsVisible = _firewallRules.Count == 0 && !_applyingFirewall;
        RunFirewallButton.IsEnabled = CopyFirewallButton.IsEnabled = !_applyingFirewall;
    }

    private async void OnCopyFirewallClick(object? sender, RoutedEventArgs e)
    {
        var session = _firewallSession;
        if (session == null || _firewallRules.Count == 0) return;
        try
        {
            if (Clipboard == null) throw new InvalidOperationException();
            await CopyTextAsync(FirewallActions.CopyScript(_firewallRules));
            if (ReferenceEquals(session, _firewallSession)) FirewallText.Text = Strings.Firewall_Copied;
        }
        catch (Exception)
        {
            if (ReferenceEquals(session, _firewallSession)) FirewallText.Text = Strings.Firewall_CopyFailed;
        }
    }

    private async void OnRunFirewallClick(object? sender, RoutedEventArgs e)
    {
        var session = _firewallSession;
        if (_previewRunning || session == null || _applyingFirewall || _firewallRules.Count == 0) return;
        bool Current() => !_firewallClosed && ReferenceEquals(session, _firewallSession) && ReferenceEquals(session, _serverManager.RuntimeInfo);
        if (!Current()) return;

        _firewallRevision++;
        _applyingFirewall = true;
        RunFirewallButton.IsEnabled = CopyFirewallButton.IsEnabled = false;
        FirewallText.Text = Strings.Firewall_Working;
        string? error = null;
        try
        {
            // Recheck first. The user may already have pasted the commands or accepted a Windows prompt.
            var report = await FirewallActions.InspectAsync(session);
            if (!Current()) return;
            if (!report.Inspected)
            {
                error = Strings.Firewall_Failed;
                return;
            }
            var pending = FirewallActions.Plan(session with { Firewall = report }).Intersect(_firewallRules).ToArray();
            _latestReport = report;
            if (pending.Length == 0) return;

            var result = await FirewallActions.ApplyAsync(pending, Current, FirewallActions.AddRuleAsync,
                () => FirewallActions.InspectAsync(session));
            if (!Current()) return;
            _latestReport = result.Report.Inspected ? result.Report : report with { Inspected = false };
            if (!result.Succeeded || FirewallActions.Plan(session with { Firewall = result.Report }).Intersect(pending).Any())
            {
                error = result.Cancelled ? Strings.Firewall_Cancelled : Strings.Firewall_Failed;
                return;
            }
            AppendActivityLine(Strings.Firewall_Success);
        }
        catch (Exception ex)
        {
            error = Strings.Firewall_Failed;
            System.Diagnostics.Trace.WriteLine(ex);
        }
        finally
        {
            _applyingFirewall = false;
            RunFirewallButton.IsEnabled = CopyFirewallButton.IsEnabled = true;
            UpdateFirewallBanner(_firewallSession);
            if (Current() && error != null) FirewallText.Text = error;
        }
    }
}
