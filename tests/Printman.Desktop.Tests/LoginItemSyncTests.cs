using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Core.Models;
using Printman.Desktop.Services;
using Printman.Services;

namespace Printman.Desktop.Tests;

/// <summary>
/// The launch reconciliation: the OS state wins, a stale enabled entry self-heals, and a missing or
/// disabled entry is never re-created.
/// </summary>
[TestClass]
public sealed class LoginItemSyncTests
{
    private const string Current = "/opt/printman/2.5.0/printman-desktop";
    private const string Older = "/opt/printman/2.4.0/printman-desktop";

    private string? _previousConfigDir;
    private string _configDir = "";

    [TestInitialize]
    public void UseTempConfigDir()
    {
        _previousConfigDir = SettingsStore.OverrideConfigDirectory;
        _configDir = Path.Combine(Path.GetTempPath(), "printman-login-sync-" + Guid.NewGuid().ToString("N")[..8]);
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
        public string CurrentTarget { get; set; } = Current;
        public bool Supported { get; set; } = true;
        public List<string> EnableCalls { get; } = [];
        public int DisableCalls { get; private set; }
        public Exception? EnableError { get; set; }
        public Exception? StateError { get; set; }

        public LoginItemStatus GetState() => StateError is null ? Status : throw StateError;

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
            Status = LoginItemStatus.Missing;
        }

        public bool IsSupportedLocation(string target) => Supported;
    }

    private static SettingsService NewSettings(bool launchAtLogin) =>
        new(new Settings { General = new GeneralSettings { LaunchAtLogin = launchAtLogin } });

    [TestMethod]
    public void MissingEntry_TurnsTheSettingOff_AndWritesTheFile()
    {
        var settings = NewSettings(launchAtLogin: true);
        var service = new FakeLoginItem();

        var outcome = LoginItemSync.Apply(service, settings);

        Assert.AreEqual(LoginItemState.Missing, service.Status.State);
        Assert.IsFalse(settings.Current.General.LaunchAtLogin);
        Assert.IsTrue(SettingsStore.Load().General.LaunchAtLogin == false, "The file matches the OS state.");
        Assert.IsTrue(outcome.SettingChanged);
        Assert.AreEqual(0, service.EnableCalls.Count, "A missing entry is never re-created.");
    }

    [TestMethod]
    public void EnabledEntry_TurnsTheSettingOn()
    {
        var settings = NewSettings(launchAtLogin: false);
        var service = new FakeLoginItem { Status = new LoginItemStatus(LoginItemState.Enabled, Current) };

        var outcome = LoginItemSync.Apply(service, settings);

        Assert.IsTrue(settings.Current.General.LaunchAtLogin);
        Assert.IsTrue(outcome.SettingChanged);
        Assert.AreEqual(0, service.EnableCalls.Count, "A matching path needs no write.");
    }

    [TestMethod]
    public void DisabledEntry_TurnsTheSettingOff_AndIsNotReCreated()
    {
        var settings = NewSettings(launchAtLogin: true);
        var service = new FakeLoginItem { Status = new LoginItemStatus(LoginItemState.Disabled, Older) };

        var outcome = LoginItemSync.Apply(service, settings);

        Assert.IsFalse(settings.Current.General.LaunchAtLogin);
        Assert.AreEqual(0, service.EnableCalls.Count, "Self-heal never turns a disabled entry back on.");
        Assert.AreEqual(LoginItemState.Disabled, service.Status.State);
        Assert.AreEqual(0, service.DisableCalls, "Self-heal never deletes an entry either.");
        Assert.IsTrue(outcome.SettingChanged);
    }

    [TestMethod]
    public void StaleEnabledEntry_IsRewrittenToTheCurrentPath()
    {
        var settings = NewSettings(launchAtLogin: true);
        var service = new FakeLoginItem { Status = new LoginItemStatus(LoginItemState.Enabled, Older) };

        var outcome = LoginItemSync.Apply(service, settings);

        CollectionAssert.AreEqual(new[] { Current }, service.EnableCalls);
        Assert.IsTrue(outcome.SelfHealed);
        Assert.IsFalse(outcome.SettingChanged, "A healed entry is still on.");
        Assert.IsTrue(settings.Current.General.LaunchAtLogin);
        Assert.AreEqual(Current, service.Status.Target);
    }

    [TestMethod]
    public void StaleEnabledEntry_IsLeftAlone_WhenTheLocationIsVolatile()
    {
        var settings = NewSettings(launchAtLogin: true);
        var service = new FakeLoginItem
        {
            Status = new LoginItemStatus(LoginItemState.Enabled, Older),
            Supported = false
        };

        var outcome = LoginItemSync.Apply(service, settings);

        Assert.AreEqual(0, service.EnableCalls.Count);
        Assert.IsFalse(outcome.SelfHealed);
        Assert.IsTrue(settings.Current.General.LaunchAtLogin, "The entry is still on, so the setting stays on.");
    }

    [TestMethod]
    public void SelfHealFailure_KeepsTheSettingOn_AndNeverThrows()
    {
        var settings = NewSettings(launchAtLogin: true);
        var service = new FakeLoginItem
        {
            Status = new LoginItemStatus(LoginItemState.Enabled, Older),
            EnableError = new UnauthorizedAccessException("denied")
        };

        var outcome = LoginItemSync.Apply(service, settings);

        Assert.IsFalse(outcome.SelfHealed);
        Assert.IsTrue(settings.Current.General.LaunchAtLogin);
        Assert.AreEqual(0, service.EnableCalls.Count);
    }

    [TestMethod]
    public void ReadFailure_ChangesNothing_AndNeverThrows()
    {
        var settings = NewSettings(launchAtLogin: false);
        var service = new FakeLoginItem { StateError = new UnauthorizedAccessException("denied") };

        var outcome = LoginItemSync.Apply(service, settings);

        Assert.IsFalse(outcome.SettingChanged);
        Assert.IsFalse(settings.Current.General.LaunchAtLogin);
        Assert.IsFalse(File.Exists(SettingsStore.GetSettingsPath()), "A failed read writes nothing.");
    }

    [TestMethod]
    public void MatchingState_WritesNothing()
    {
        var settings = NewSettings(launchAtLogin: false);
        var changes = 0;
        settings.Changed += _ => changes++;

        LoginItemSync.Apply(new FakeLoginItem(), settings);

        Assert.AreEqual(0, changes);
        Assert.IsFalse(File.Exists(SettingsStore.GetSettingsPath()), "No write when the setting already matches.");
    }

    [TestMethod]
    public void Apply_RejectsNullArguments()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => LoginItemSync.Apply(null!, NewSettings(false)));
        Assert.ThrowsExactly<ArgumentNullException>(() => LoginItemSync.Apply(new FakeLoginItem(), null!));
    }
}