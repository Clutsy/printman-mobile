using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Core.Models;
using Printman.Desktop.Services;
using Printman.Desktop.Views;
using Printman.Services;

namespace Printman.Desktop.Tests;

[TestClass]
public sealed class AutomationIdTests
{
    private static HeadlessUnitTestSession Session =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(AutomationIdTests).Assembly);

    /// <summary>Controls a user can focus, click, toggle, type into, or select text in.</summary>
    internal static bool IsInteractive(Control c) =>
        c is Button or ComboBox or TextBox or MenuItem or SelectableTextBlock;

    /// <summary>
    /// Walks the visual tree and skips template parts (a CheckBox template owns inner controls that the
    /// app does not declare).
    /// </summary>
    internal static List<Control> DeclaredControls(Visual root) =>
        root.GetVisualDescendants()
            .OfType<Control>()
            .Where(c => c.TemplatedParent == null)
            .ToList();

    private static void AssertAutomation(Window window, string windowLabel, int minimumInteractive)
    {
        var controls = DeclaredControls(window);
        var interactive = controls.Where(IsInteractive).ToList();
        Assert.IsGreaterThanOrEqualTo(minimumInteractive, interactive.Count,
            $"{windowLabel}: expected at least {minimumInteractive} interactive controls, found {interactive.Count}.");

        foreach (var c in interactive)
        {
            var id = AutomationProperties.GetAutomationId(c);
            var name = AutomationProperties.GetName(c);
            var where = $"{windowLabel}: {c.GetType().Name} x:Name='{c.Name}'";
            Assert.IsFalse(string.IsNullOrWhiteSpace(id), $"{where} has no AutomationId.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(name), $"{where} (id '{id}') has no AutomationProperties.Name.");
            StringAssert.Matches(id!, new System.Text.RegularExpressions.Regex("^[a-z0-9]+([.-][a-z0-9]+)*$"),
                $"{where} AutomationId '{id}' must be lowercase kebab or dotted.");
        }

        var duplicates = controls
            .Select(c => AutomationProperties.GetAutomationId(c))
            .Where(id => !string.IsNullOrEmpty(id))
            .GroupBy(id => id!, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        Assert.AreEqual(0, duplicates.Count, $"{windowLabel}: duplicate AutomationIds: {string.Join(", ", duplicates)}");
    }

    private static ServerRuntimeInfo BuildRuntimeInfo() => new()
    {
        WebUiEnabled = true,
        WebPort = 5000,
        RequireAuth = true,
        Pin = "123456",
        LocalUrl = "http://localhost:5000/",
        LanUrls = ["http://192.168.1.25:5000/", "http://10.0.0.7:5000/"],
        LanIps = ["192.168.1.25", "10.0.0.7"],
        SharingEnabled = true,
        IppPort = 631,
        MdnsActive = true,
        SharedPrinters =
        [
            Shared("Brother HL-L2320D"),
            Shared("HP LaserJet Pro"),
            // Same slug as the previous printer: IDs must stay unique.
            Shared("HP LaserJet-Pro")
        ]
    };

    private static SharedPrinterEndpoint Shared(string name) => new()
    {
        SystemName = name,
        DisplayName = $"Printman - {name}",
        ResourcePath = $"ipp/print/{AutomationIds.Slug(name)}",
        IppUrls =
        [
            $"ipp://desk-pc.local:631/ipp/print/{AutomationIds.Slug(name)}",
            $"ipp://192.168.1.25:631/ipp/print/{AutomationIds.Slug(name)}"
        ]
    };

    [TestMethod]
    public async Task MainWindow_EveryInteractiveControl_HasUniqueAutomationIdAndName()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var shared = new[] { "Brother HL-L2320D", "HP LaserJet Pro", "HP LaserJet-Pro" };
            typeof(DesktopServerManager)
                .GetProperty(nameof(DesktopServerManager.InstalledPrinters))!
                .GetSetMethod(nonPublic: true)!
                .Invoke(serverManager, [shared.Select(n => new PrinterInfo { Name = n }).ToList()]);

            var window = new MainWindow(serverManager, new WebUiPresenter(),
                new SettingsService(new Settings { Sharing = new SharingSettings { Enabled = true, SelectedPrinters = shared.ToList() } }));
            window.Show();
            try
            {
                window.PreviewConnectionInfo(BuildRuntimeInfo());
                Dispatcher.UIThread.RunJobs();

                AssertAutomation(window, "MainWindow", minimumInteractive: 18);

                var ids = DeclaredControls(window)
                    .Select(c => AutomationProperties.GetAutomationId(c))
                    .Where(id => !string.IsNullOrEmpty(id))
                    .ToHashSet(StringComparer.Ordinal);

                // Static IDs and dynamic shared-printer IDs exist.
                CollectionAssert.IsSubsetOf(
                    new[] { AutomationIds.MainPrimaryAction, AutomationIds.MainFooterAbout, AutomationIds.MainCopyPin },
                    ids.ToList());
                Assert.IsTrue(ids.Contains(AutomationIds.SharedPrinterCopy("Brother HL-L2320D")));
                Assert.IsTrue(ids.Contains(AutomationIds.SharedPrinterUrl("HP LaserJet Pro")));
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task Settings_EveryInteractiveControl_HasUniqueAutomationIdAndName()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var printers = new List<PrinterInfo>
            {
                new() { Name = "Brother HL-L2320D", IsDefault = true },
                new() { Name = "HP LaserJet Pro" },
                new() { Name = "HP LaserJet-Pro" }
            };
            typeof(DesktopServerManager)
                .GetProperty(nameof(DesktopServerManager.InstalledPrinters))!
                .GetSetMethod(nonPublic: true)!
                .Invoke(serverManager, [printers]);

            var window = new MainWindow(serverManager, new WebUiPresenter(), new SettingsService(new Settings()));
            window.Show();
            try
            {
                AssertAutomation(window, "SettingsPanel", minimumInteractive: 10);
                var allIds = DeclaredControls(window)
                    .Select(c => AutomationProperties.GetAutomationId(c))
                    .Where(id => !string.IsNullOrEmpty(id))
                    .Select(id => id!)
                    .ToList();

                var ids = allIds.ToHashSet(StringComparer.Ordinal);
                CollectionAssert.IsSubsetOf(
                    new[]
                    {
                        AutomationIds.SettingsStartMinimized,
                        AutomationIds.SettingsAutoStart,
                        AutomationIds.SettingsSharingEnabled,
                        AutomationIds.SettingsRefresh,
                        AutomationIds.SettingsWebUiEnabled,
                        AutomationIds.SettingsWebPort,
                        AutomationIds.SettingsRequirePin,
                        AutomationIds.SettingsCustomPin,
                        AutomationIds.SettingsApplyRestart
                    },
                    ids.ToList());
                Assert.IsTrue(ids.Contains(AutomationIds.SettingsPrinter("Brother HL-L2320D")));
                Assert.IsTrue(ids.Contains(AutomationIds.SettingsPrinter("HP LaserJet Pro")));
                Assert.IsTrue(ids.Contains(AutomationIds.SettingsPrinter("HP LaserJet Pro") + "-2"));
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task AboutWindow_EveryInteractiveControl_HasUniqueAutomationIdAndName()
    {
        await Session.Dispatch(() =>
        {
            var about = new AboutWindow(new WebUiPresenter(), new UpdateChecker());
            about.Show();
            try
            {
                AssertAutomation(about, "AboutWindow", minimumInteractive: 10);
            }
            finally
            {
                about.Close();
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task TrayMenu_EveryItem_HasUniqueStableId()
    {
        await Session.Dispatch(() =>
        {
            var app = new App();
            var menu = new NativeMenu();
            var info = BuildRuntimeInfo();
            var printers = new List<PrinterInfo>
            {
                new() { Name = "Brother HL-L2320D", IsDefault = true },
                new() { Name = "HP LaserJet Pro" },
                new() { Name = "HP LaserJet-Pro" }
            };

            var seen = new List<(string Id, string Header)>();
            foreach (var state in new[] { DesktopServerState.Running, DesktopServerState.Stopped })
            {
                app.PopulateTrayMenu(menu, state, state == DesktopServerState.Running ? info : null,
                    state == DesktopServerState.Running ? printers : []);
                var items = Flatten(menu).ToList();
                Assert.IsGreaterThanOrEqualTo(6, items.Count, $"Tray menu for {state} has too few items.");

                foreach (var item in items)
                {
                    var id = TrayMenuIds.GetId(item);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(id), $"Tray item '{item.Header}' ({state}) has no ID.");
                    Assert.IsFalse(string.IsNullOrWhiteSpace(item.Header), $"Tray item '{id}' ({state}) has no header (accessible name).");
                    StringAssert.StartsWith(id!, "tray.");
                }

                var dupes = items.Select(i => TrayMenuIds.GetId(i)!).GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                Assert.AreEqual(0, dupes.Count, $"Duplicate tray IDs ({state}): {string.Join(", ", dupes)}");
                seen.AddRange(items.Select(i => (TrayMenuIds.GetId(i)!, i.Header!)));
            }

            var ids = seen.Select(s => s.Id).ToHashSet();
            foreach (var expected in new[]
                     {
                         AutomationIds.TrayOpen, AutomationIds.TrayStartSharing, AutomationIds.TrayStopSharing,
                         AutomationIds.TrayPrinters, AutomationIds.TrayRefreshPrinters,
                         AutomationIds.TrayOpenWebUi, AutomationIds.TrayCopyUrl, AutomationIds.TrayCopyPin,
                         AutomationIds.TrayCheckUpdates, AutomationIds.TrayAbout, AutomationIds.TrayQuit,
                         AutomationIds.TrayPrinter("HP LaserJet Pro") + "-2"
                     })
            {
                Assert.IsTrue(ids.Contains(expected), $"Tray ID '{expected}' was not produced.");
            }
        }, CancellationToken.None);
    }

    private static IEnumerable<NativeMenuItem> Flatten(NativeMenu menu)
    {
        foreach (var item in menu.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator))
        {
            yield return item;
            if (item.Menu is { } sub)
            {
                foreach (var child in Flatten(sub))
                {
                    yield return child;
                }
            }
        }
    }

    [TestMethod]
    public void Slug_IsStableKebabCase()
    {
        Assert.AreEqual("hp-laserjet-pro", AutomationIds.Slug("HP LaserJet  Pro"));
        Assert.AreEqual("brother-hl-l2320d", AutomationIds.Slug("Brother HL-L2320D"));
        Assert.AreEqual("cafe", AutomationIds.Slug("Caf\u00E9"));
        Assert.AreEqual("unnamed", AutomationIds.Slug("   "));
        var arabicA = AutomationIds.Slug("\u0645\u0637\u0628\u0639\u0629");
        var arabicB = AutomationIds.Slug("\u0637\u0627\u0628\u0639\u0629");
        StringAssert.StartsWith(arabicA, "u-");
        Assert.AreNotEqual(arabicA, arabicB);
        Assert.AreEqual(arabicA, AutomationIds.Slug("\u0645\u0637\u0628\u0639\u0629"));
    }
}
