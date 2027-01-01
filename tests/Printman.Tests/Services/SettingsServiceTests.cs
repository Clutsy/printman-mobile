using Printman.Core.Models;
using Printman.Services;
using Printman.Tests.Support;

namespace Printman.Tests.Services;

[TestClass]
[DoNotParallelize]
public sealed class SettingsServiceTests
{
    [TestInitialize]
    public void ResetSeams()
    {
        SettingsStore.OverrideConfigDirectory = null;
        SettingsStore.OverrideIsMacOS = null;
    }

    [TestCleanup]
    public void ResetSeamsAfter()
    {
        SettingsStore.OverrideConfigDirectory = null;
        SettingsStore.OverrideIsMacOS = null;
    }

    [TestMethod]
    public void Current_ReturnsTheInitialSettings()
    {
        var settings = new Settings { General = new GeneralSettings { AutoStartServer = true } };
        var service = new SettingsService(settings);

        Assert.IsTrue(service.Current.General.AutoStartServer);
    }

    [TestMethod]
    public void Current_ReturnsAnIndependentSnapshot()
    {
        var service = new SettingsService(new Settings());

        var first = service.Current;
        var second = service.Current;

        Assert.AreNotSame(first, second, "Each read returns a fresh snapshot.");
        first.Sharing.ShareAllPrinters = true;
        Assert.IsFalse(service.Current.Sharing.ShareAllPrinters,
            "Mutating a snapshot must not change the service state.");
    }

    [TestMethod]
    public void Update_MutatesSavesAndRaisesChangedOnce()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        var service = new SettingsService(new Settings());
        int changed = 0;
        service.Changed += _ => changed++;

        service.Update(s => s.Sharing.ShareAllPrinters = true);

        Assert.AreEqual(1, changed, "Changed fires exactly once per Update.");
        Assert.IsTrue(service.Current.Sharing.ShareAllPrinters);
        Assert.IsTrue(SettingsStore.Load().Sharing.ShareAllPrinters, "Update persists to settings.json.");
    }

    [TestMethod]
    public void MigrateShareAll_SelectsEveryKnownPrinter_AndTurnsTheFlagOff_ThenIsANoOp()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        var service = new SettingsService(new Settings
        {
            Sharing = new SharingSettings { ShareAllPrinters = true, SelectedPrinters = ["Old"] }
        });
        int changed = 0;
        service.Changed += _ => changed++;

        Assert.IsTrue(service.MigrateShareAll(["Brother", "Canon", "brother"]));

        CollectionAssert.AreEqual(new[] { "Brother", "Canon" }, service.Current.Sharing.SelectedPrinters);
        Assert.IsFalse(service.Current.Sharing.ShareAllPrinters);
        var saved = SettingsStore.Load();
        Assert.IsFalse(saved.Sharing.ShareAllPrinters, "The retired flag is saved as off.");
        CollectionAssert.AreEqual(new[] { "Brother", "Canon" }, saved.Sharing.SelectedPrinters);
        Assert.AreEqual(1, changed);

        Assert.IsFalse(service.MigrateShareAll(["Other"]), "A second call changes nothing.");
        Assert.AreEqual(1, changed);
        CollectionAssert.AreEqual(new[] { "Brother", "Canon" }, service.Current.Sharing.SelectedPrinters);
    }

    [TestMethod]
    public void MigrateShareAll_WaitsUntilPrintersAreKnown_AndIgnoresAnOffFlag()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        var on = new SettingsService(new Settings { Sharing = new SharingSettings { ShareAllPrinters = true } });
        Assert.IsFalse(on.MigrateShareAll([]), "No printers known yet, so the flag stays for a later run.");
        Assert.IsTrue(on.Current.Sharing.ShareAllPrinters);

        var off = new SettingsService(new Settings { Sharing = new SharingSettings { SelectedPrinters = ["Keep"] } });
        Assert.IsFalse(off.MigrateShareAll(["Brother"]));
        CollectionAssert.AreEqual(new[] { "Keep" }, off.Current.Sharing.SelectedPrinters);
    }

    [TestMethod]
    public void Update_WhenMutateThrows_KeepsOldState()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        var service = new SettingsService(new Settings { WebUi = new WebUiSettings { Port = 8080 } });

        Assert.ThrowsExactly<InvalidOperationException>(
            () => service.Update(_ => throw new InvalidOperationException()));

        Assert.AreEqual(8080, service.Current.WebUi.Port, "The old state survives a failed mutation.");
        Assert.IsFalse(File.Exists(Path.Combine(dir.Path, "settings.json")), "A failed mutation must not save.");
    }

    [TestMethod]
    public void Update_NullAction_Throws()
    {
        var service = new SettingsService(new Settings());

        Assert.ThrowsExactly<ArgumentNullException>(() => service.Update(null!));
    }

    [TestMethod]
    public void Update_PassesSourceThroughChanged()
    {
        var service = new SettingsService(new Settings());
        object? received = null;
        service.Changed += source => received = source;

        var marker = new object();
        service.Update(_ => { }, marker);

        Assert.AreSame(marker, received, "The source tag flows through the Changed event.");
    }

    [TestMethod]
    public void Update_ConcurrentUpdates_AddDistinctPrintersSafely()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        var service = new SettingsService(new Settings());
        var tasks = Enumerable.Range(0, 50)
            .Select(i => Task.Run(() => service.Update(s => s.Sharing.SelectedPrinters.Add($"Printer {i}"))))
            .ToArray();

        Task.WaitAll(tasks);

        var current = service.Current.Sharing.SelectedPrinters;
        var saved = SettingsStore.Load().Sharing.SelectedPrinters;
        for (int i = 0; i < 50; i++)
        {
            var name = $"Printer {i}";
            CollectionAssert.Contains(current, name, "Every printer lands in Current.");
            CollectionAssert.Contains(saved, name, "Every printer lands in the saved file.");
        }
    }

    [TestMethod]
    public void IsEnabled_ReturnsFalse_WhenRegistryIsEmpty()
    {
        var service = new SettingsService(new Settings());

        Assert.IsFalse(service.IsEnabled("any-flag"));
    }
}
