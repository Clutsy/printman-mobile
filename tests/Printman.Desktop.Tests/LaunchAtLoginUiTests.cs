using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Core.Models;
using Printman.Desktop.Localization;
using Printman.Desktop.Resources;
using Printman.Desktop.Services;
using Printman.Desktop.Views;
using Printman.Services;

namespace Printman.Desktop.Tests;

/// <summary>
/// The Launch at login checkbox, the inline hint and error, and the write-then-save order. Every
/// OS call goes through a fake service, so the tests run on any OS.
/// </summary>
[TestClass]
public sealed class LaunchAtLoginUiTests
{
    private static HeadlessUnitTestSession Session =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(LaunchAtLoginUiTests).Assembly);

    private const string Current = "/opt/printman/printman-desktop";

    private string? _previousConfigDir;
    private string _configDir = "";

    [TestInitialize]
    public void UseTempConfigDir()
    {
        _previousConfigDir = SettingsStore.OverrideConfigDirectory;
        _configDir = Path.Combine(Path.GetTempPath(), "printman-launch-login-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_configDir);
        SettingsStore.OverrideConfigDirectory = _configDir;
    }

    [TestCleanup]
    public void RestoreConfigDir()
    {
        SettingsStore.OverrideConfigDirectory = _previousConfigDir;
        try
        {
            Directory.Delete(_configDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of the temp folder.
        }
    }

    private sealed class FakeLoginItem : ILoginItemService
    {
        public LoginItemStatus Status { get; set; } = LoginItemStatus.Missing;
        public bool Supported { get; set; } = true;
        public Exception? EnableError { get; set; }
        public Exception? DisableError { get; set; }
        public List<string> EnableCalls { get; } = [];
        public int DisableCalls { get; private set; }

        public string CurrentTarget => Current;

        public LoginItemStatus GetState() => Status;

        public void Enable(string target)
        {
            if (EnableError is not null)
            {
                throw EnableError;
            }

            EnableCalls.Add(target);
            Status = new LoginItemStatus(LoginItemState.Enabled, target);
        }

        public void Disable()
        {
            DisableCalls++;
            if (DisableError is not null)
            {
                throw DisableError;
            }

            Status = LoginItemStatus.Missing;
        }

        public bool IsSupportedLocation(string target) => Supported;
    }

    private static void WithWindow(Settings initial, FakeLoginItem loginItem, Action<MainWindow, SettingsService> body)
    {
        var serverManager = new DesktopServerManager();
        var settings = new SettingsService(initial);
        var window = new MainWindow(serverManager, new WebUiPresenter(), settings, updateChecker: null, loginItem: loginItem);
        window.Show();
        try
        {
            body(window, settings);
        }
        finally
        {
            window.MarkQuitting();
            window.Close();
            serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static IReadOnlyList<string> ActivityLines(MainWindow window) =>
        window.FindControl<StackPanel>("ActivityLogPanel")!
            .Children.OfType<SelectableTextBlock>()
            .Select(b => b.Text ?? "")
            .ToList();

    [TestMethod]
    public async Task LaunchAtLogin_IsInTheGeneralGroup_OffByDefault()
    {
        await Session.Dispatch(() =>
        {
            WithWindow(new Settings(), new FakeLoginItem(), (window, _) =>
            {
                var box = window.FindControl<CheckBox>("LaunchAtLoginCheckBox")!;
                Assert.IsTrue(box.IsChecked == false, "Off by default.");
                Assert.IsTrue(box.IsEffectivelyEnabled);
                Assert.AreEqual("Launch at login", box.Content);
                Assert.AreEqual(AutomationIds.SettingsLaunchAtLogin, AutomationProperties.GetAutomationId(box));
                Assert.AreEqual("settings.general.launch-at-login", AutomationProperties.GetAutomationId(box));
                Assert.AreEqual(Strings.A11y_LaunchAtLogin, AutomationProperties.GetName(box));

                var general = window.GetLogicalDescendants().OfType<Border>()
                    .Single(b => AutomationProperties.GetAutomationId(b) == AutomationIds.SettingsGroupGeneral);
                Assert.IsTrue(general.GetLogicalDescendants().Contains(box), "The checkbox sits in the General group.");

                Assert.IsFalse(window.FindControl<TextBlock>("LaunchAtLoginHintText")!.IsVisible, "No hint on a stable path.");
                Assert.IsFalse(window.FindControl<TextBlock>("LaunchAtLoginErrorText")!.IsVisible, "No error before a write.");
            });
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task LaunchAtLogin_Checked_WritesTheEntryBeforeItSaves()
    {
        await Session.Dispatch(() =>
        {
            var loginItem = new FakeLoginItem();
            WithWindow(new Settings(), loginItem, (window, settings) =>
            {
                window.FindControl<CheckBox>("LaunchAtLoginCheckBox")!.IsChecked = true;
                Dispatcher.UIThread.RunJobs();

                CollectionAssert.AreEqual(new[] { Current }, loginItem.EnableCalls);
                Assert.IsTrue(settings.Current.General.LaunchAtLogin, "The setting follows the OS write.");
                Assert.IsTrue(SettingsStore.Load().General.LaunchAtLogin, "The value is saved.");
                Assert.IsFalse(window.FindControl<TextBlock>("LaunchAtLoginErrorText")!.IsVisible);
            });
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task LaunchAtLogin_Unchecked_RemovesTheEntryAndSaves()
    {
        await Session.Dispatch(() =>
        {
            var loginItem = new FakeLoginItem { Status = new LoginItemStatus(LoginItemState.Enabled, Current) };
            var initial = new Settings { General = new GeneralSettings { LaunchAtLogin = true } };
            WithWindow(initial, loginItem, (window, settings) =>
            {
                var box = window.FindControl<CheckBox>("LaunchAtLoginCheckBox")!;
                Assert.IsTrue(box.IsChecked == true, "A saved on setting loads as checked.");

                box.IsChecked = false;
                Dispatcher.UIThread.RunJobs();

                Assert.AreEqual(1, loginItem.DisableCalls);
                Assert.IsFalse(settings.Current.General.LaunchAtLogin);
                Assert.IsFalse(SettingsStore.Load().General.LaunchAtLogin);
            });
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task LaunchAtLogin_EnableFailure_RevertsShowsErrorLogsAndKeepsTheSetting()
    {
        await Session.Dispatch(() =>
        {
            var loginItem = new FakeLoginItem { EnableError = new UnauthorizedAccessException("registry denied") };
            WithWindow(new Settings(), loginItem, (window, settings) =>
            {
                var changes = 0;
                settings.Changed += _ => changes++;
                var box = window.FindControl<CheckBox>("LaunchAtLoginCheckBox")!;

                box.IsChecked = true;
                Dispatcher.UIThread.RunJobs();

                Assert.IsFalse(box.IsChecked == true, "The checkbox reverts.");
                Assert.IsFalse(settings.Current.General.LaunchAtLogin, "The setting stays off.");
                Assert.AreEqual(0, changes, "Nothing is saved after a failed write.");
                Assert.IsTrue(window.FindControl<TextBlock>("LaunchAtLoginErrorText")!.IsVisible, "The inline error shows.");
                Assert.AreEqual(Strings.Error_LaunchAtLoginFailed, window.FindControl<TextBlock>("LaunchAtLoginErrorText")!.Text);

                var lines = ActivityLines(window);
                Assert.AreEqual(1, lines.Count);
                Assert.AreEqual(
                    Loc.Format(nameof(Strings.Activity_LaunchAtLoginFailed), "registry denied"),
                    lines[0]);
            });
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task LaunchAtLogin_DisableFailure_RevertsAndKeepsTheSettingOn()
    {
        await Session.Dispatch(() =>
        {
            var loginItem = new FakeLoginItem
            {
                Status = new LoginItemStatus(LoginItemState.Enabled, Current),
                DisableError = new UnauthorizedAccessException("delete denied")
            };
            var initial = new Settings { General = new GeneralSettings { LaunchAtLogin = true } };
            WithWindow(initial, loginItem, (window, settings) =>
            {
                var box = window.FindControl<CheckBox>("LaunchAtLoginCheckBox")!;
                box.IsChecked = false;
                Dispatcher.UIThread.RunJobs();

                Assert.IsTrue(box.IsChecked == true, "The checkbox reverts to on.");
                Assert.IsTrue(settings.Current.General.LaunchAtLogin, "The setting stays on.");
                Assert.IsTrue(window.FindControl<TextBlock>("LaunchAtLoginErrorText")!.IsVisible);
                Assert.AreEqual(1, ActivityLines(window).Count);
            });
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task LaunchAtLogin_VolatileLocation_DisablesTheCheckboxAndShowsTheHint()
    {
        await Session.Dispatch(() =>
        {
            var loginItem = new FakeLoginItem { Supported = false };
            WithWindow(new Settings(), loginItem, (window, _) =>
            {
                var box = window.FindControl<CheckBox>("LaunchAtLoginCheckBox")!;
                Assert.IsFalse(box.IsEffectivelyEnabled, "A disk image or translocation path cannot own an entry.");
                Assert.IsTrue(window.FindControl<TextBlock>("LaunchAtLoginHintText")!.IsVisible);
                Assert.AreEqual(Strings.Hint_LaunchAtLoginMoveToApplications, window.FindControl<TextBlock>("LaunchAtLoginHintText")!.Text);
            });
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task LaunchAtLogin_OtherGeneralOptionsLeaveTheSettingAlone()
    {
        await Session.Dispatch(() =>
        {
            var loginItem = new FakeLoginItem();
            WithWindow(new Settings(), loginItem, (window, settings) =>
            {
                window.FindControl<CheckBox>("StartMinimizedCheckBox")!.IsChecked = true;
                window.FindControl<CheckBox>("AutoStartCheckBox")!.IsChecked = true;
                window.FindControl<CheckBox>("MinimizeToTrayCheckBox")!.IsChecked = false;
                Dispatcher.UIThread.RunJobs();

                Assert.IsFalse(settings.Current.General.LaunchAtLogin, "No other option writes the login setting.");
                Assert.AreEqual(0, loginItem.EnableCalls.Count);
                Assert.AreEqual(0, loginItem.DisableCalls);
            });
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task LaunchAtLogin_ExternalChangeRefreshesTheCheckbox()
    {
        await Session.Dispatch(() =>
        {
            WithWindow(new Settings(), new FakeLoginItem(), (window, settings) =>
            {
                var box = window.FindControl<CheckBox>("LaunchAtLoginCheckBox")!;
                Assert.IsTrue(box.IsChecked == false);

                settings.Update(s => s.General.LaunchAtLogin = true);
                Dispatcher.UIThread.RunJobs();

                Assert.IsTrue(box.IsChecked == true, "The control follows an external change.");
            });
        }, CancellationToken.None);
    }
}