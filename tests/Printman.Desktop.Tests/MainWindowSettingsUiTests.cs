using System.Net;
using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Core.Models;
using Printman.Desktop.Services;
using Printman.Desktop.Views;
using Printman.Services;

namespace Printman.Desktop.Tests;

[TestClass]
public sealed class MainWindowSettingsUiTests
{
    private static HeadlessUnitTestSession Session =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(MainWindowSettingsUiTests).Assembly);

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition())
            {
                return;
            }
            if (DateTime.UtcNow >= deadline)
            {
                Assert.Fail($"Condition was not met within {timeout.TotalSeconds:0.#}s.");
            }
            Thread.Sleep(15);
        }
    }

    [TestMethod]
    public async Task Settings_ControlsLoadValuesFromSettings()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settings = new Settings
            {
                Sharing = new SharingSettings { Enabled = true },
                WebUi = new WebUiSettings { Enabled = true, Port = 5050, RequirePin = true, Pin = "246810" },
                General = new GeneralSettings { AutoStartServer = true }
            };
            var window = new MainWindow(serverManager, new WebUiPresenter(), new SettingsService(settings));
            window.Show();
            try
            {
                Assert.IsTrue(window.FindControl<CheckBox>("AutoStartCheckBox")!.IsChecked == true);

                Assert.IsTrue(window.FindControl<ToggleSwitch>("EnableSharingCheckBox")!.IsChecked == true);

                Assert.IsTrue(window.FindControl<ToggleSwitch>("EnableWebUiCheckBox")!.IsChecked == true);
                Assert.AreEqual("5050", window.FindControl<TextBox>("WebPortTextBox")!.Text);
                Assert.IsTrue(window.FindControl<CheckBox>("RequirePinCheckBox")!.IsChecked == true);
                Assert.AreEqual("246810", window.FindControl<TextBox>("CustomPinTextBox")!.Text);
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
    public async Task Settings_CheckboxChangePersistsThroughUpdate()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settingsService = new SettingsService(new Settings());
            var window = new MainWindow(serverManager, new WebUiPresenter(), settingsService);
            window.Show();
            try
            {
                var requirePin = window.FindControl<CheckBox>("RequirePinCheckBox")!;
                Assert.IsTrue(requirePin.IsChecked == true, "Require PIN defaults to on.");

                requirePin.IsChecked = false;
                Dispatcher.UIThread.RunJobs();
                Assert.IsFalse(settingsService.Current.WebUi.RequirePin, "A checkbox change saves through Update.");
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
    public async Task Settings_ExternalChangeRefreshesControls()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settingsService = new SettingsService(new Settings());
            var window = new MainWindow(serverManager, new WebUiPresenter(), settingsService);
            window.Show();
            try
            {
                var portBox = window.FindControl<TextBox>("WebPortTextBox")!;
                Assert.AreEqual("5000", portBox.Text);

                settingsService.Update(s => s.WebUi.Port = 5050);
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual("5050", portBox.Text, "An external change reloads the controls from settings.");
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None);
    }

    /// <summary>Runs a test body with settings saves redirected to a throwaway folder.</summary>
    private static async Task WithTempConfigAsync(Func<Task> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"printman-settings-ui-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        SettingsStore.OverrideConfigDirectory = dir;
        try
        {
            await body();
        }
        finally
        {
            SettingsStore.OverrideConfigDirectory = null;
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [TestMethod]
    public async Task General_ForceMonochrome_LoadsSavesAndReloadsOnExternalChange()
    {
        await WithTempConfigAsync(() => Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settingsService = new SettingsService(new Settings());
            var window = new MainWindow(serverManager, new WebUiPresenter(), settingsService);
            window.Show();
            try
            {
                var checkBox = window.FindControl<CheckBox>("ForceMonochromeCheckBox")!;
                Assert.AreEqual("Print in black and white only", checkBox.Content);
                Assert.AreEqual("settings.printing.force-monochrome",
                    Avalonia.Automation.AutomationProperties.GetAutomationId(checkBox));
                StringAssert.Contains(
                    Avalonia.Automation.AutomationProperties.GetName(checkBox),
                    "Print in black and white only",
                    "The accessible name must contain the visible label (WCAG 2.5.3).");
                Assert.IsFalse(checkBox.IsChecked == true, "Force black and white defaults to off.");

                // Instant save.
                checkBox.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.IsTrue(settingsService.Current.Printing.ForceMonochrome);

                // External change reloads the control.
                settingsService.Update(s => s.Printing.ForceMonochrome = false);
                Dispatcher.UIThread.RunJobs();
                Assert.IsFalse(checkBox.IsChecked == true, "An external change reloads the checkbox.");
                settingsService.Update(s => s.Printing.ForceMonochrome = true);
                Dispatcher.UIThread.RunJobs();
                Assert.IsTrue(checkBox.IsChecked == true);
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None));
    }

    [TestMethod]
    public async Task General_ForceMonochrome_LoadsSavedOnValue()
    {
        await WithTempConfigAsync(() => Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settings = new Settings { Printing = new PrintingSettings { ForceMonochrome = true } };
            var window = new MainWindow(serverManager, new WebUiPresenter(), new SettingsService(settings));
            window.Show();
            try
            {
                Assert.IsTrue(window.FindControl<CheckBox>("ForceMonochromeCheckBox")!.IsChecked == true);
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None));
    }

    [TestMethod]
    public async Task General_ForceMonochrome_ShowsRestartBarWhileSharingRuns()
    {
        int port = GetFreeTcpPort();

        await WithTempConfigAsync(() => Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settings = new Settings
            {
                Sharing = new SharingSettings { Enabled = true },
                WebUi = new WebUiSettings { Enabled = true, Port = port, RequirePin = false }
            };
            var settingsService = new SettingsService(settings);
            var window = new MainWindow(serverManager, new WebUiPresenter(), settingsService);
            window.Show();
            try
            {
                var restartBar = window.FindControl<Border>("RestartBar")!;

                // While stopped, the change saves and shows no bar.
                var checkBox = window.FindControl<CheckBox>("ForceMonochromeCheckBox")!;
                checkBox.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.IsFalse(restartBar.IsVisible);

                var startTask = serverManager.StartAsync(settingsService.Current);
                WaitUntil(() => serverManager.State == DesktopServerState.Running, TimeSpan.FromSeconds(10));
                startTask.GetAwaiter().GetResult();
                Dispatcher.UIThread.RunJobs();

                // Bonjour TXT records are built at server start, so a policy change needs a restart to show there.
                checkBox.IsChecked = false;
                Dispatcher.UIThread.RunJobs();
                Assert.IsTrue(restartBar.IsVisible, "The policy toggle shows the restart bar while sharing runs.");
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None));
    }

    [TestMethod]
    public async Task General_ForceMonochrome_ShowsNoRestartBarWhenSharingIsOff()
    {
        int port = GetFreeTcpPort();

        await WithTempConfigAsync(() => Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settings = new Settings
            {
                Sharing = new SharingSettings { Enabled = false },
                WebUi = new WebUiSettings { Enabled = true, Port = port, RequirePin = false }
            };
            var settingsService = new SettingsService(settings);
            var window = new MainWindow(serverManager, new WebUiPresenter(), settingsService);
            window.Show();
            try
            {
                var restartBar = window.FindControl<Border>("RestartBar")!;

                // While stopped, the change saves and shows no bar.
                var checkBox = window.FindControl<CheckBox>("ForceMonochromeCheckBox")!;
                checkBox.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.IsFalse(restartBar.IsVisible);

                var startTask = serverManager.StartAsync(settingsService.Current);
                WaitUntil(() => serverManager.State == DesktopServerState.Running, TimeSpan.FromSeconds(10));
                startTask.GetAwaiter().GetResult();
                Dispatcher.UIThread.RunJobs();

                // Without sharing there is no DNS-SD record, so the policy needs no restart.
                checkBox.IsChecked = false;
                Dispatcher.UIThread.RunJobs();
                Assert.IsFalse(restartBar.IsVisible, "A web-UI-only server reads the policy per job, so it needs no restart.");
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None));
    }

    [TestMethod]
    public async Task Settings_RestartBar_ShowsForServerAffectingChanges_AndHidesAfterApply()
    {
        int port = GetFreeTcpPort();

        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settings = new Settings
            {
                Sharing = new SharingSettings { Enabled = false },
                WebUi = new WebUiSettings { Enabled = true, Port = port, RequirePin = false },
                General = new GeneralSettings { AutoStartServer = false }
            };
            var settingsService = new SettingsService(settings);
            var window = new MainWindow(serverManager, new WebUiPresenter(), settingsService);
            window.Show();

            try
            {
                var startTask = serverManager.StartAsync(settingsService.Current);
                WaitUntil(() => serverManager.State == DesktopServerState.Running, TimeSpan.FromSeconds(10));
                startTask.GetAwaiter().GetResult();
                Dispatcher.UIThread.RunJobs();

                var restartBar = window.FindControl<Border>("RestartBar")!;
                Assert.IsFalse(restartBar.IsVisible, "The restart bar starts hidden.");

                // A server-affecting change shows the bar while running.
                window.FindControl<CheckBox>("RequirePinCheckBox")!.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.IsTrue(restartBar.IsVisible, "A server-affecting change shows the restart bar while running.");

                // Invalid connection fields must be visible when Apply is used on another page.
                var applyBtn = window.FindControl<Button>("ApplyRestartButton")!;
                Navigate(window, "ConnectButton");
                var portBox = window.FindControl<TextBox>("WebPortTextBox")!;
                portBox.Text = "65536";
                Navigate(window, "HomeButton");
                Navigate(window, "ApplyRestartButton");
                Assert.IsTrue(window.FindControl<TextBlock>("PortValidationText")!.IsEffectivelyVisible);
                Assert.IsTrue(restartBar.IsVisible);
                portBox.Text = port.ToString();
                var pinBox = window.FindControl<TextBox>("CustomPinTextBox")!;
                pinBox.Text = "12";
                Navigate(window, "SettingsButton");
                Navigate(window, "ApplyRestartButton");
                Assert.IsTrue(window.FindControl<TextBlock>("ValidationNoticeText")!.IsEffectivelyVisible);
                Assert.IsTrue(restartBar.IsVisible);
                pinBox.Text = "234567";

                // Apply hides the bar and restarts the server.
                applyBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitUntil(() => !restartBar.IsVisible, TimeSpan.FromSeconds(10));

                // A non-server-affecting change must not show the bar.
                window.FindControl<CheckBox>("AutoStartCheckBox")!.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.IsFalse(restartBar.IsVisible, "Auto-start is not a server-affecting change.");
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
    public async Task Settings_RestartBar_HidesAfterStopAndStart()
    {
        int port = GetFreeTcpPort();

        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settings = new Settings
            {
                Sharing = new SharingSettings { Enabled = false },
                WebUi = new WebUiSettings { Enabled = true, Port = port, RequirePin = false },
                General = new GeneralSettings { AutoStartServer = false }
            };
            var settingsService = new SettingsService(settings);
            var window = new MainWindow(serverManager, new WebUiPresenter(), settingsService);
            window.Show();

            try
            {
                var startTask = serverManager.StartAsync(settingsService.Current);
                WaitUntil(() => serverManager.State == DesktopServerState.Running, TimeSpan.FromSeconds(10));
                startTask.GetAwaiter().GetResult();
                Dispatcher.UIThread.RunJobs();

                var restartBar = window.FindControl<Border>("RestartBar")!;
                window.FindControl<CheckBox>("RequirePinCheckBox")!.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.IsTrue(restartBar.IsVisible, "A server-affecting change shows the bar while running.");

                var stopTask = serverManager.StopAsync();
                WaitUntil(() => serverManager.State == DesktopServerState.Stopped && !restartBar.IsVisible, TimeSpan.FromSeconds(10));
                stopTask.GetAwaiter().GetResult();
                Dispatcher.UIThread.RunJobs();

                var restartTask = serverManager.StartAsync(settingsService.Current);
                WaitUntil(() => serverManager.State == DesktopServerState.Running && !restartBar.IsVisible, TimeSpan.FromSeconds(10));
                restartTask.GetAwaiter().GetResult();
                Dispatcher.UIThread.RunJobs();

                Assert.IsFalse(restartBar.IsVisible, "The bar must stay hidden after stop then start.");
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
    public async Task Settings_ExternalUpdateWhileRunning_HidesRestartBar()
    {
        int port = GetFreeTcpPort();

        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settings = new Settings
            {
                Sharing = new SharingSettings { Enabled = false },
                WebUi = new WebUiSettings { Enabled = true, Port = port, RequirePin = false },
                General = new GeneralSettings { AutoStartServer = false }
            };
            var settingsService = new SettingsService(settings);
            var window = new MainWindow(serverManager, new WebUiPresenter(), settingsService);
            window.Show();

            try
            {
                var startTask = serverManager.StartAsync(settingsService.Current);
                WaitUntil(() => serverManager.State == DesktopServerState.Running, TimeSpan.FromSeconds(10));
                startTask.GetAwaiter().GetResult();
                Dispatcher.UIThread.RunJobs();

                var restartBar = window.FindControl<Border>("RestartBar")!;
                var requirePin = window.FindControl<CheckBox>("RequirePinCheckBox")!;
                requirePin.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.IsTrue(restartBar.IsVisible);

                // A tray-like external change has no source and clears the pending bar.
                settingsService.Update(s => s.WebUi.RequirePin = false);
                WaitUntil(() => !restartBar.IsVisible, TimeSpan.FromSeconds(5));
                Assert.IsFalse(requirePin.IsChecked == true, "The external change reloads the control.");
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
    public async Task Settings_PortSavesOnlyOnCommit_AndRejectsInvalid()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settingsService = new SettingsService(new Settings());
            var window = new MainWindow(serverManager, new WebUiPresenter(), settingsService);
            window.Show();

            try
            {
                var portBox = window.FindControl<TextBox>("WebPortTextBox")!;
                var portError = window.FindControl<TextBlock>("PortValidationText")!;
                Assert.AreEqual("5000", portBox.Text);
                Assert.IsFalse(portError.IsVisible);

                // A half-typed value must not save on a keystroke.
                portBox.Text = "50";
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual(5000, settingsService.Current.WebUi.Port, "A keystroke must not save the port.");
                Assert.IsFalse(portError.IsVisible, "50 is in range so no inline error shows.");

                // An out-of-range value shows an inline error and does not save on commit.
                portBox.Text = "70000";
                Dispatcher.UIThread.RunJobs();
                Assert.IsTrue(portError.IsVisible, "An out-of-range port shows an inline error.");
                portBox.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual(5000, settingsService.Current.WebUi.Port, "An invalid port must not save.");
                Assert.IsTrue(portError.IsVisible, "An invalid port keeps the inline error visible.");

                // A valid value saves only on commit.
                portBox.Text = "5050";
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual(5000, settingsService.Current.WebUi.Port, "A keystroke must not save the port.");
                Assert.IsFalse(portError.IsVisible);
                portBox.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual(5050, settingsService.Current.WebUi.Port, "A valid port saves on commit.");
                Assert.IsFalse(portError.IsVisible);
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
    public async Task Settings_ShortPin_ShowsNoticeAndDoesNotSave()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settings = new Settings
            {
                WebUi = new WebUiSettings { Enabled = true, RequirePin = true, Pin = "246810" }
            };
            var settingsService = new SettingsService(settings);
            var window = new MainWindow(serverManager, new WebUiPresenter(), settingsService);
            window.Show();

            try
            {
                var pinBox = window.FindControl<TextBox>("CustomPinTextBox")!;
                var notice = window.FindControl<TextBlock>("ValidationNoticeText")!;
                Assert.AreEqual("246810", pinBox.Text);
                Assert.IsFalse(notice.IsVisible);

                // A short PIN shows the notice at once and does not save on commit.
                pinBox.Text = "12";
                Dispatcher.UIThread.RunJobs();
                Assert.IsTrue(notice.IsVisible, "A short PIN shows the notice at once.");
                pinBox.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual("246810", settingsService.Current.WebUi.Pin, "A short PIN must not save.");
                Assert.IsTrue(notice.IsVisible);

                // A valid PIN saves only on commit.
                pinBox.Text = "987654";
                Dispatcher.UIThread.RunJobs();
                Assert.IsFalse(notice.IsVisible);
                pinBox.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual("987654", settingsService.Current.WebUi.Pin, "A valid PIN saves on commit.");
                Assert.IsFalse(notice.IsVisible);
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
    public async Task Settings_PrinterCheckboxChange_SavesSelection()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var printers = new List<PrinterInfo>
            {
                new() { Name = "Brother HL-L2320D", IsDefault = true },
                new() { Name = "HP LaserJet Pro" }
            };
            typeof(DesktopServerManager)
                .GetProperty(nameof(DesktopServerManager.InstalledPrinters))!
                .GetSetMethod(nonPublic: true)!
                .Invoke(serverManager, [printers]);

            var settings = new Settings
            {
                Sharing = new SharingSettings { Enabled = true, SelectedPrinters = ["Brother HL-L2320D"] }
            };
            var settingsService = new SettingsService(settings);
            var window = new MainWindow(serverManager, new WebUiPresenter(), settingsService);
            window.Show();

            try
            {
                var checkBoxes = window.FindControl<StackPanel>("PrintersListPanel")!
                    .GetLogicalDescendants().OfType<CheckBox>().ToList();
                Assert.AreEqual(2, checkBoxes.Count);

                var hp = checkBoxes.Single(cb => (string)cb.Tag! == "HP LaserJet Pro");
                Assert.IsFalse(hp.IsChecked == true, "The second printer starts unselected.");

                hp.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                CollectionAssert.Contains(settingsService.Current.Sharing.SelectedPrinters, "HP LaserJet Pro");
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None);
    }


    private static void SetInstalledPrinters(DesktopServerManager serverManager, params (string Name, bool IsDefault)[] printers) =>
        typeof(DesktopServerManager)
            .GetProperty(nameof(DesktopServerManager.InstalledPrinters))!
            .GetSetMethod(nonPublic: true)!
            .Invoke(serverManager, [printers.Select(p => new PrinterInfo { Name = p.Name, IsDefault = p.IsDefault }).ToList()]);

    private static async Task WithWindow(Settings initial, Action<MainWindow, SettingsService, DesktopServerManager> body, params (string Name, bool IsDefault)[] printers)
    {
        await WithTempConfigAsync(() => Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            if (printers.Length > 0)
            {
                SetInstalledPrinters(serverManager, printers);
            }
            var settings = new SettingsService(initial);
            var window = new MainWindow(serverManager, new WebUiPresenter(), settings);
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                body(window, settings, serverManager);
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None));
    }

    private static Border GroupById(MainWindow window, string id) =>
        window.GetLogicalDescendants().OfType<Border>()
            .Single(b => Avalonia.Automation.AutomationProperties.GetAutomationId(b) == id);

    [TestMethod]
    public Task Home_NavigationKeepsOneWindowAndPreservesControls() => WithWindow(new Settings(), (window, _, _) =>
    {
        var home = GroupById(window, AutomationIds.SettingsGroupNative);
        var connection = GroupById(window, AutomationIds.SettingsGroupWeb);
        var options = GroupById(window, AutomationIds.SettingsGroupGeneral);
        Assert.IsTrue(home.IsEffectivelyVisible);
        Assert.IsFalse(connection.IsEffectivelyVisible);
        Assert.IsFalse(options.IsEffectivelyVisible);
        Navigate(window, "ConnectButton");
        Assert.IsTrue(connection.IsEffectivelyVisible);
        Assert.IsFalse(home.IsEffectivelyVisible);
        Navigate(window, "SettingsButton");
        Assert.IsTrue(options.IsEffectivelyVisible);
        Assert.IsFalse(connection.IsEffectivelyVisible);
        Navigate(window, "ActivityButton");
        Assert.IsTrue(window.FindControl<Control>("ActivityLogPanel")!.IsEffectivelyVisible);
        Navigate(window, "HomeButton");
        Assert.IsTrue(home.IsEffectivelyVisible);
        Assert.IsFalse(options.IsEffectivelyVisible);
        Assert.AreEqual(0, window.OwnedWindows.Count);

        var texts = window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        CollectionAssert.Contains(texts, "Native Wireless Printing");
        CollectionAssert.Contains(texts, "Web Browser Printing");
        CollectionAssert.Contains(texts, "General");
        Assert.IsNull(window.FindControl<CheckBox>("ShareAllCheckBox"), "Share all printers is gone.");

        // General holds exactly the five options.
        var general = GroupById(window, AutomationIds.SettingsGroupGeneral);
        var general3 = general.GetLogicalDescendants().OfType<CheckBox>().Select(c => c.Name).ToList();
        CollectionAssert.AreEquivalent(new[] { "ForceMonochromeCheckBox", "MinimizeToTrayCheckBox", "StartMinimizedCheckBox", "LaunchAtLoginCheckBox", "AutoStartCheckBox" }, general3);
        Assert.AreEqual("Minimize to the system tray", window.FindControl<CheckBox>("MinimizeToTrayCheckBox")!.Content);
        Assert.IsTrue(window.FindControl<CheckBox>("MinimizeToTrayCheckBox")!.IsChecked == true, "Minimize to the tray defaults to on.");
        Assert.AreEqual("Print in black and white only", window.FindControl<CheckBox>("ForceMonochromeCheckBox")!.Content);
        Assert.AreEqual("Start sharing when Printman opens", window.FindControl<CheckBox>("AutoStartCheckBox")!.Content);

        // The browser lane holds the web switch, QR card, port, and PIN. The native lane holds its switch and the list.
        var web = GroupById(window, AutomationIds.SettingsGroupWeb);
        foreach (var name in new[] { "EnableWebUiCheckBox", "LanQrCode", "WebPortTextBox", "RequirePinCheckBox", "CustomPinTextBox" })
        {
            Assert.IsTrue(web.GetLogicalDescendants().OfType<Control>().Any(c => c.Name == name), name + " is in the browser lane.");
        }
        var native = GroupById(window, AutomationIds.SettingsGroupNative);
        foreach (var name in new[] { "EnableSharingCheckBox", "PrintersListPanel", "RefreshPrintersButton" })
        {
            Assert.IsTrue(native.GetLogicalDescendants().OfType<Control>().Any(c => c.Name == name), name + " is in the native lane.");
        }
    });

    [TestMethod]
    public Task WebSwitch_Off_DisablesQrAddressPortAndPinTogether() => WithWindow(new Settings(), (window, settings, _) =>
    {
        var toggle = window.FindControl<ToggleSwitch>("EnableWebUiCheckBox")!;
        var body = window.FindControl<StackPanel>("WebBody")!;
        Assert.IsTrue(body.IsEnabled);
        Assert.IsTrue(window.FindControl<TextBox>("WebPortTextBox")!.IsEffectivelyEnabled);
        Assert.IsTrue(window.FindControl<TextBox>("CustomPinTextBox")!.IsEffectivelyEnabled);

        toggle.IsChecked = false;
        Dispatcher.UIThread.RunJobs();

        Assert.IsFalse(settings.Current.WebUi.Enabled, "One switch saves the web lane setting.");
        Assert.IsFalse(body.IsEnabled);
        Assert.IsTrue(body.Opacity < 1, "The lane body is greyed out.");
        foreach (var name in new[] { "WebPortTextBox", "RequirePinCheckBox", "CustomPinTextBox", "LanQrCode" })
        {
            Assert.IsFalse(window.FindControl<Control>(name)!.IsEffectivelyEnabled, name + " is disabled with the switch.");
        }
        Assert.IsTrue(toggle.IsEffectivelyEnabled, "The switch itself stays usable.");
        Assert.AreEqual("Browser printing is off.", window.FindControl<SelectableTextBlock>("SingleLanUrlText")!.Text);
        Assert.AreEqual("Browser off", window.FindControl<TextBlock>("WebChipText")!.Text);

        toggle.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.IsTrue(body.IsEnabled);
        Assert.IsTrue(window.FindControl<TextBox>("WebPortTextBox")!.IsEffectivelyEnabled);
        Assert.AreEqual("Browser ready", window.FindControl<TextBlock>("WebChipText")!.Text);
    });

    [TestMethod]
    public Task NativeSwitch_Off_DisablesThePrinterList() => WithWindow(new Settings(), (window, settings, _) =>
    {
        var toggle = window.FindControl<ToggleSwitch>("EnableSharingCheckBox")!;
        var list = window.FindControl<StackPanel>("PrintersListPanel")!;
        Assert.IsTrue(list.IsEffectivelyEnabled);
        Assert.AreEqual("Native ready", window.FindControl<TextBlock>("NativeChipText")!.Text);

        toggle.IsChecked = false;
        Dispatcher.UIThread.RunJobs();

        Assert.IsFalse(settings.Current.Sharing.Enabled);
        Assert.IsFalse(list.IsEffectivelyEnabled);
        Assert.IsFalse(window.FindControl<Button>("RefreshPrintersButton")!.IsEffectivelyEnabled);
        Assert.AreEqual("Native off", window.FindControl<TextBlock>("NativeChipText")!.Text);
    });

    [TestMethod]
    public Task StartButton_IsDisabledWithAHint_WhenBothLanesAreOff() => WithWindow(
        new Settings { Sharing = new SharingSettings { Enabled = false }, WebUi = new WebUiSettings { Enabled = false } },
        (window, _, _) =>
        {
            var start = window.FindControl<Button>("PrimaryActionButton")!;
            Assert.IsFalse(start.IsEnabled);
            StringAssert.Contains(window.FindControl<TextBlock>("SubtitleText")!.Text, "Turn on native printing or browser printing");

            window.FindControl<ToggleSwitch>("EnableWebUiCheckBox")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.IsTrue(start.IsEnabled, "One lane is enough to start.");
            Assert.AreEqual("Choose how devices print, then start sharing.", window.FindControl<TextBlock>("SubtitleText")!.Text);
        });

    [TestMethod]
    public Task PrinterList_TickOneByOne_SavesTheSelection_AndShowsTags() => WithWindow(
        new Settings(),
        (window, settings, _) =>
        {
            var list = window.FindControl<StackPanel>("PrintersListPanel")!;
            var boxes = list.GetLogicalDescendants().OfType<CheckBox>().ToList();
            Assert.AreEqual(3, boxes.Count);
            Assert.AreEqual("1 of 3 printers shared", window.FindControl<TextBlock>("PrinterSummaryText")!.Text,
                "The default printer is ticked when nothing is chosen yet.");

            boxes[1].IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            boxes[2].IsChecked = true;
            Dispatcher.UIThread.RunJobs();

            CollectionAssert.AreEquivalent(new[] { "Brother", "Canon", "PDF" }, settings.Current.Sharing.SelectedPrinters);
            Assert.AreEqual("3 of 3 printers shared", window.FindControl<TextBlock>("PrinterSummaryText")!.Text);

            boxes[0].IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            CollectionAssert.AreEquivalent(new[] { "Canon", "PDF" }, settings.Current.Sharing.SelectedPrinters);
            var tags = list.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Text is "Not shared" or "Will be shared" or "Shared").Select(t => t.Text).ToList();
            CollectionAssert.AreEqual(new[] { "Not shared", "Will be shared", "Will be shared" }, tags);
        },
        ("Brother", true), ("Canon", false), ("PDF", false));

    [TestMethod]
    public Task ShareAllFlag_IsMigratedOnceToAnExplicitSelection() => WithWindow(
        new Settings { Sharing = new SharingSettings { Enabled = true, ShareAllPrinters = true } },
        (window, settings, _) =>
        {
            Assert.IsFalse(settings.Current.Sharing.ShareAllPrinters, "The flag is retired once the printers are known.");
            CollectionAssert.AreEquivalent(new[] { "Brother", "Canon" }, settings.Current.Sharing.SelectedPrinters);
            Assert.IsFalse(SettingsStore.Load().Sharing.ShareAllPrinters, "The change is persisted.");
            var boxes = window.FindControl<StackPanel>("PrintersListPanel")!.GetLogicalDescendants().OfType<CheckBox>().ToList();
            Assert.IsTrue(boxes.All(b => b.IsChecked == true), "Every printer is ticked after the migration.");
        },
        ("Brother", true), ("Canon", false));

    private static double Top(Control c, Control root) => c.TranslatePoint(new Point(0, 0), root)!.Value.Y;

    private static void Navigate(MainWindow window, string name)
    {
        window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    [TestMethod]
    public Task Home_FitsSmallScreensAndGrowsPrinterList() => WithWindow(new Settings(), (window, _, _) =>
    {
        window.Width = 800;
        window.Height = 650;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.IsTrue(window.MinWidth <= 800 && window.MinHeight <= 650);
        var native = GroupById(window, AutomationIds.SettingsGroupNative);
        Assert.IsTrue(native.Bounds.Width > 700);
        Assert.IsTrue(Top(native, window) > Top(window.FindControl<Button>("PrimaryActionButton")!, window));
        var height = native.Bounds.Height;
        window.Height = 1000;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.IsTrue(native.Bounds.Height > height + 200);
        Navigate(window, "ConnectButton");
        Assert.IsTrue(GroupById(window, AutomationIds.SettingsGroupWeb).Bounds.Width > 700);
    });

    [TestMethod]
    public Task BrowserLane_IconButtons_HaveIconsTooltipsAndAutomationIds() => WithWindow(new Settings(), (window, _, _) =>
    {
        var expected = new (string Name, string Id, string Tip)[]
        {
            ("CopyLanUrlButton", AutomationIds.MainCopyLanUrl, "Copy URL"),
            ("OpenLanUrlButton", AutomationIds.MainOpenLanUrl, "Open in browser"),
            ("CopyPinButton", AutomationIds.MainCopyPin, "Copy PIN")
        };
        foreach (var (name, id, tip) in expected)
        {
            var button = window.FindControl<Button>(name)!;
            Assert.AreEqual(id, Avalonia.Automation.AutomationProperties.GetAutomationId(button));
            Assert.AreEqual(tip, ToolTip.GetTip(button));
            Assert.IsTrue(button.Classes.Contains("iconButton"), name + " is an icon button.");
            Assert.IsInstanceOfType<Avalonia.Controls.Shapes.Path>(button.Content, name + " shows an icon, not text.");
            Assert.AreEqual(32, button.Width);
            Assert.AreEqual(32, button.Height);
            Assert.IsFalse(string.IsNullOrWhiteSpace(Avalonia.Automation.AutomationProperties.GetName(button)));
        }

        Navigate(window, "ConnectButton");
        // QR code on top and centered. Settings in one centered row under it. Address row last.
        window.UpdateLayout();
        var port = window.FindControl<TextBox>("WebPortTextBox")!;
        var pinBox = window.FindControl<TextBox>("CustomPinTextBox")!;
        var requirePin = window.FindControl<CheckBox>("RequirePinCheckBox")!;
        var qr = window.FindControl<Control>("QrFrame")!;
        var address = window.FindControl<Control>("SingleLanUrlBorder")!;
        var lane = GroupById(window, AutomationIds.SettingsGroupWeb);
        var laneCenter = lane.TranslatePoint(new Point(lane.Bounds.Width / 2, 0), window)!.Value.X;
        var qrCenter = qr.TranslatePoint(new Point(qr.Bounds.Width / 2, 0), window)!.Value.X;
        Assert.IsTrue(Math.Abs(laneCenter - qrCenter) < 2, "The QR code is centered in the lane.");
        Assert.IsTrue(qr.Bounds.Width >= 180 && qr.Bounds.Width <= 220, "The QR code is large: " + qr.Bounds.Width);
        Assert.IsTrue(Math.Abs(Top(port, window) - Top(pinBox, window)) < 8, "Port and PIN share one row.");
        Assert.IsTrue(Math.Abs(Top(port, window) - Top(requirePin, window)) < 10, "Require PIN is in the same row.");
        Assert.IsTrue(Top(port, window) > Top(qr, window) + qr.Bounds.Height - 1, "The settings row is under the QR code.");
        Assert.IsTrue(Top(address, window) > Top(port, window), "The address row is under the settings row.");
        var rowLeft = port.TranslatePoint(new Point(0, 0), window)!.Value.X;
        var rowRight = pinBox.TranslatePoint(new Point(pinBox.Bounds.Width, 0), window)!.Value.X;
        Assert.IsTrue(Math.Abs((rowLeft + rowRight) / 2 - laneCenter) < 140, "The settings row sits around the lane center.");
    });

    [TestMethod]
    public Task PinStatus_IsQuietInlineText_NotAButton() => WithWindow(new Settings(), (window, _, _) =>
    {
        window.PreviewConnectionInfo(new ServerRuntimeInfo
        {
            WebUiEnabled = true, WebPort = 5000, RequireAuth = true, Pin = "482913",
            LocalUrl = "http://localhost:5000/", LanUrls = ["http://192.168.1.20:5000/"]
        });
        Dispatcher.UIThread.RunJobs();
        var status = window.FindControl<StackPanel>("PinDisplayBadge")!;
        Assert.AreEqual(0, status.GetLogicalDescendants().OfType<Border>().Count(), "The PIN status has no framed border.");
        Assert.IsTrue(window.FindControl<Avalonia.Controls.Shapes.Path>("PinLockIcon")!.IsVisible);
        Assert.IsFalse(window.FindControl<Avalonia.Controls.Shapes.Path>("PinOpenIcon")!.IsVisible);
        Assert.AreEqual("PIN", window.FindControl<TextBlock>("PinLabelText")!.Text);
        Assert.AreEqual("482913", window.FindControl<TextBlock>("PinDisplayText")!.Text);
        Assert.IsTrue(window.FindControl<Button>("CopyPinButton")!.IsVisible);

        window.PreviewConnectionInfo(new ServerRuntimeInfo
        {
            WebUiEnabled = true, WebPort = 5000, RequireAuth = false,
            LocalUrl = "http://localhost:5000/", LanUrls = ["http://192.168.1.20:5000/"]
        });
        Dispatcher.UIThread.RunJobs();
        Assert.IsFalse(window.FindControl<Avalonia.Controls.Shapes.Path>("PinLockIcon")!.IsVisible);
        Assert.IsTrue(window.FindControl<Avalonia.Controls.Shapes.Path>("PinOpenIcon")!.IsVisible);
        Assert.AreEqual("No PIN needed", window.FindControl<TextBlock>("PinLabelText")!.Text);
        Assert.IsFalse(window.FindControl<Button>("CopyPinButton")!.IsVisible);
    });

    [TestMethod]
    public Task PrinterList_StatusColumnIsAligned_AndSharedRowsShowAGreenDot() => WithWindow(
        new Settings { Sharing = new SharingSettings { Enabled = true, SelectedPrinters = ["Brother", "Canon"] } },
        (window, _, _) =>
        {
            window.PreviewConnectionInfo(new ServerRuntimeInfo
            {
                WebUiEnabled = true, WebPort = 5000, LocalUrl = "http://localhost:5000/", LanUrls = ["http://192.168.1.20:5000/"],
                SharingEnabled = true, IppPort = 631,
                SharedPrinters =
                [
                    new SharedPrinterEndpoint { SystemName = "Brother", DisplayName = "Brother", ResourcePath = "ipp/print/brother", IppUrls = ["ipp://192.168.1.20:631/ipp/print/brother"] },
                    new SharedPrinterEndpoint { SystemName = "Canon", DisplayName = "Canon", ResourcePath = "ipp/print/canon", IppUrls = ["ipp://192.168.1.20:631/ipp/print/canon"] }
                ]
            });
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var list = window.FindControl<StackPanel>("PrintersListPanel")!;
            var tags = list.GetLogicalDescendants().OfType<TextBlock>()
                .Where(t => t.Text is "Shared" or "Will be shared" or "Not shared").ToList();
            CollectionAssert.AreEqual(new[] { "Shared", "Shared", "Not shared" }, tags.Select(t => t.Text).ToList());

            var xs = tags.Select(t => (t.GetLogicalParent<StackPanel>()!).TranslatePoint(new Point(0, 0), window)!.Value.X).ToList();
            Assert.IsTrue(xs.Max() - xs.Min() < 0.5, "The status column is aligned in every row: " + string.Join(", ", xs));

            var dots = list.GetLogicalDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().ToList();
            CollectionAssert.AreEqual(new[] { true, true, false }, dots.Select(d => d.IsVisible).ToList());

            var copy = list.GetLogicalDescendants().OfType<Button>()
                .Where(b => ToolTip.GetTip(b) as string == "Copy URL").ToList();
            Assert.AreEqual(3, copy.Count);
            Assert.IsTrue(copy.All(b => b.Content is Avalonia.Controls.Shapes.Path), "Copy is an icon button.");
            Assert.AreEqual(2, copy.Count(b => b.IsVisible), "Only a shared printer shows copy.");
        },
        ("Brother", true), ("Canon", false), ("PDF", false));

    [TestMethod]
    public Task MinimizeToTray_DefaultsOn_PersistsAndReloads() => WithWindow(new Settings(), (window, settings, _) =>
    {
        var box = window.FindControl<CheckBox>("MinimizeToTrayCheckBox")!;
        Assert.IsTrue(box.IsChecked == true);
        Assert.AreEqual("settings.general.minimize-to-tray", Avalonia.Automation.AutomationProperties.GetAutomationId(box));

        box.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.IsFalse(settings.Current.General.MinimizeToTray);
        Assert.IsFalse(SettingsStore.Load().General.MinimizeToTray, "The setting is saved through the settings service.");
        Assert.IsFalse(window.FindControl<Border>("RestartBar")!.IsVisible, "It needs no sharing restart.");

        settings.Update(s => s.General.MinimizeToTray = true);
        Dispatcher.UIThread.RunJobs();
        Assert.IsTrue(box.IsChecked == true, "An external change reloads the control.");
    });

    [TestMethod]
    public Task Close_WithMinimizeToTrayOn_HidesTheWindow() => WithWindow(new Settings(), (window, _, _) =>
    {
        int quits = 0;
        window.QuitRequested = () => quits++;
        window.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.IsFalse(window.IsVisible, "Close hides the window to the tray.");
        Assert.AreEqual(0, quits, "The app keeps running.");
    });

    [TestMethod]
    public Task Close_WithMinimizeToTrayOff_AsksTheAppToQuit() => WithWindow(
        new Settings { General = new GeneralSettings { MinimizeToTray = false } },
        (window, _, _) =>
        {
            int quits = 0;
            window.QuitRequested = () => quits++;
            window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.AreEqual(1, quits, "Close exits the app through the quit path.");
        });

    [TestMethod]
    public Task ActivityButtons_AreIconButtons_WithTooltipsAndAutomationIds() => WithWindow(new Settings(), (window, _, _) =>
    {
        var expected = new (string Name, string Id, string Tip)[]
        {
            ("ActivityCopyButton", AutomationIds.MainActivityCopy, "Copy activity"),
            ("ActivityClearButton", AutomationIds.MainActivityClear, "Clear activity")
        };
        foreach (var (name, id, tip) in expected)
        {
            var button = window.FindControl<Button>(name)!;
            Assert.AreEqual(id, Avalonia.Automation.AutomationProperties.GetAutomationId(button));
            Assert.AreEqual(tip, ToolTip.GetTip(button));
            Assert.IsTrue(button.Classes.Contains("iconButton"));
            Assert.IsInstanceOfType<Avalonia.Controls.Shapes.Path>(button.Content);
            Assert.AreEqual(32, button.Width);
            Assert.AreEqual(32, button.Height);
            Assert.IsFalse(string.IsNullOrWhiteSpace(Avalonia.Automation.AutomationProperties.GetName(button)));
        }
    });

    [TestMethod]
    public Task Firewall_CompactActionsPreserveOtherWarnings() => WithWindow(new Settings(), (window, _, _) =>
    {
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        var info = new ServerRuntimeInfo
        {
            SharingEnabled = true, IppPort = 8631, MdnsActive = true,
            Firewall = new FirewallReport(["[FIREWALL] test", "netsh untrusted"], true, true),
            Warnings = ["Printer unavailable", "[FIREWALL] test", "netsh untrusted"]
        };
        window.PreviewConnectionInfo(info);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var notice = window.FindControl<Border>("FirewallBanner")!;
        Assert.IsTrue(notice.IsEffectivelyVisible);
        Assert.IsTrue(notice.Bounds.Height is > 0 and <= 54);
        Assert.AreEqual("Printer unavailable", window.FindControl<TextBlock>("AlertBodyText")!.Text);
        Assert.IsTrue(window.FindControl<Button>("CopyFirewallButton")!.IsEffectivelyVisible);
        Assert.IsTrue(window.FindControl<Button>("RunFirewallButton")!.IsEffectivelyVisible);
        window.PreviewConnectionInfo(info with { Warnings = [], Firewall = FirewallReport.Empty });
        Assert.IsFalse(notice.IsVisible);
    });

    [TestMethod]
    public Task Firewall_ExternalApprovalClearsOnlyFirewallWarning() => WithWindow(new Settings(), (window, _, _) =>
    {
        var info = new ServerRuntimeInfo
        {
            SharingEnabled = true, IppPort = 8631, MdnsActive = true,
            Firewall = new FirewallReport(["blocked"], false, false, Blocked: true),
            Warnings = ["Printer unavailable", "blocked"]
        };
        window.PreviewConnectionInfo(info);
        var refresh = window.FindControl<Button>("RefreshFirewallButton")!;
        Assert.IsTrue(refresh.IsEffectivelyVisible);
        var banner = window.FindControl<Border>("FirewallBanner")!;
        window.FirewallProbe = _ => Task.FromResult(FirewallReport.Unknown);
        Navigate(window, "RefreshFirewallButton");
        Assert.IsTrue(banner.IsVisible);
        window.FirewallProbe = _ => Task.FromResult(FirewallReport.Empty);
        Navigate(window, "RefreshFirewallButton");
        Assert.IsFalse(banner.IsVisible);
        Assert.IsTrue(window.FindControl<Border>("AlertBanner")!.IsVisible);
        Assert.AreEqual("Printer unavailable", window.FindControl<TextBlock>("AlertBodyText")!.Text);
    });

    [TestMethod]
    public Task Firewall_LateProbeCannotClearNewSession() => WithWindow(new Settings(), (window, _, _) =>
    {
        var info = new ServerRuntimeInfo
        {
            SharingEnabled = true, IppPort = 8631,
            Firewall = new FirewallReport(["blocked"], false, false, Blocked: true)
        };
        window.PreviewConnectionInfo(info);
        var pending = new TaskCompletionSource<FirewallReport>();
        window.FirewallProbe = _ => pending.Task;
        var work = window.RefreshFirewallAsync();
        window.PreviewConnectionInfo(info with { IppPort = 8640 });
        pending.SetResult(FirewallReport.Empty);
        Dispatcher.UIThread.RunJobs();
        Assert.IsTrue(work.IsCompletedSuccessfully);
        Assert.IsTrue(window.FindControl<Border>("FirewallBanner")!.IsVisible);
    });

    [TestMethod]
    public Task Home_FiveSharedPrintersFitAtDefaultSize() => WithWindow(
        new Settings { Sharing = new SharingSettings { Enabled = true, SelectedPrinters = ["A", "B", "C", "D", "E"] } },
        (window, _, _) =>
        {
            Assert.AreEqual("Web Browser Printing", window.FindControl<Button>("ConnectButton")!.Content);
            window.PreviewConnectionInfo(new ServerRuntimeInfo
            {
                SharingEnabled = true, IppPort = 8631, MdnsActive = true,
                SharedPrinters = new[] { "A", "B", "C", "D", "E" }.Select(name => new SharedPrinterEndpoint
                {
                    SystemName = name, DisplayName = name, ResourcePath = $"printers/{name}",
                    IppUrls = [$"ipp://192.168.1.20:8631/printers/{name}"]
                }).ToList()
            });
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var panel = window.FindControl<StackPanel>("PrintersListPanel")!;
            Assert.AreEqual(5, panel.Children.Count);
            var list = panel.GetLogicalAncestors().OfType<ScrollViewer>().First();
            Assert.IsTrue(list.Extent.Height <= list.Viewport.Height + 0.5,
                $"Five printers need {list.Extent.Height}, viewport {list.Viewport.Height}.");
        }, ("A", true), ("B", false), ("C", false), ("D", false), ("E", false));

    [TestMethod]
    public Task DefaultAndMinimumSize_FitTheContent_WithSpare() => WithWindow(new Settings(), (window, _, _) =>
    {
        Assert.AreEqual(930, window.Width);
        Assert.AreEqual(890, window.Height);
        Assert.AreEqual(760, window.MinWidth);
        Assert.AreEqual(650, window.MinHeight);

        var scroller = window.FindControl<ScrollViewer>("RootScroller")!;
        foreach (var (w, h) in new[] { (window.Width, window.Height), (window.MinWidth, window.MinHeight) })
        {
            window.Width = w;
            window.Height = h;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.IsTrue(scroller.Extent.Height <= scroller.Viewport.Height + 0.5,
                $"No scroll at {w}x{h}: content {scroller.Extent.Height}, viewport {scroller.Viewport.Height}, " +
                $"hero {window.FindControl<Border>("HomeHero")!.Bounds.Height}, printers {GroupById(window, AutomationIds.SettingsGroupNative).Bounds.Height}.");
        }

        foreach (var page in new[] { "ActivityButton", "SettingsButton", "HomeButton", "ConnectButton" })
        {
            Navigate(window, page);
            Assert.IsTrue(scroller.Extent.Height <= scroller.Viewport.Height + 0.5,
                $"{page}: content {scroller.Extent.Height}, viewport {scroller.Viewport.Height}.");
        }
        Navigate(window, "HomeButton");

        // Below the minimum the scroll fallback takes over.
        window.MinHeight = 0;
        window.Height = 450;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.IsTrue(scroller.Extent.Height > scroller.Viewport.Height, "Below the minimum the page scrolls.");
    });

    [TestMethod]
    public Task Home_LongPrinterListScrollsInsideItsPanel() => WithWindow(new Settings(), (window, _, _) =>
    {
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var root = window.FindControl<ScrollViewer>("RootScroller")!;
        var list = window.FindControl<StackPanel>("PrintersListPanel")!.GetLogicalAncestors().OfType<ScrollViewer>().First();
        Assert.IsTrue(list.Extent.Height > list.Viewport.Height && list.Viewport.Height >= 64);
        Assert.IsTrue(root.Extent.Height <= root.Viewport.Height + 0.5);
    }, Enumerable.Range(1, 20).Select(i => ($"Printer {i}", i == 1)).ToArray());

    [TestMethod]
    public Task ConnectionPage_FitsAtDefaultSize() => WithWindow(new Settings(), (window, _, _) =>
    {
        var native = GroupById(window, AutomationIds.SettingsGroupNative);
        var web = GroupById(window, AutomationIds.SettingsGroupWeb);
        Navigate(window, "ConnectButton");
        Assert.IsFalse(native.IsEffectivelyVisible);
        Assert.IsTrue(web.IsEffectivelyVisible);
        var body = window.FindControl<Control>("WebBody")!;
        var free = web.Bounds.Height - (body.TranslatePoint(new Point(0, body.Bounds.Height), web)!.Value.Y) - 14;
        Assert.IsTrue(free is >= -0.5 and <= 200, "The browser lane fills its height with at most 200px spare (the window adds headroom): " + free);
    });
}
