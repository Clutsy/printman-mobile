using Printman.Core.Models;
using Printman.Services;
using Printman.Tests.Support;

namespace Printman.Tests.Services;

[TestClass]
[DoNotParallelize]
public sealed class SettingsStoreTests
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
    public void Load_WithNoFiles_ReturnsSectionedDefaults()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        var s = SettingsStore.Load();

        Assert.AreEqual(2, s.SchemaVersion);
        Assert.IsFalse(s.General.StartMinimized);
        Assert.IsTrue(s.General.MinimizeToTray, "Close hides to the tray by default.");
        Assert.IsFalse(s.General.LaunchAtLogin);
        Assert.IsFalse(s.General.AutoStartServer);
        Assert.IsFalse(s.Printing.ForceMonochrome);
        Assert.AreEqual(0, s.Printing.PrinterOverrides.Count);
        Assert.IsTrue(s.Sharing.Enabled);
        Assert.IsFalse(s.Sharing.ShareAllPrinters);
        Assert.AreEqual(0, s.Sharing.SelectedPrinters.Count);
        Assert.IsFalse(s.Sharing.KeepCache);
        Assert.IsTrue(s.WebUi.Enabled);
        Assert.AreEqual(ServerDefaults.LegacyWebPort, s.WebUi.Port);
        Assert.IsTrue(s.WebUi.RequirePin);
        Assert.IsNull(s.WebUi.Pin);
        Assert.AreEqual(0, s.Features.Count);
    }

    [TestMethod]
    public void Load_OnMacOS_UsesMacPort5050()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = true;

        Assert.AreEqual(ServerDefaults.MacWebPort, SettingsStore.Load().WebUi.Port);
    }

    [TestMethod]
    public void MinimizeToTray_MissingFromTheFile_LoadsAsTrue_AndPersistsWhenOff_WithoutAVersionBump()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;
        File.WriteAllText(
            SettingsStore.GetSettingsPath(),
            """{"schemaVersion":2,"general":{"startMinimized":true,"launchAtLogin":false,"autoStartServer":false}}""");

        var loaded = SettingsStore.Load();
        Assert.IsTrue(loaded.General.MinimizeToTray, "An older file without the field keeps the tray behaviour.");
        Assert.IsTrue(loaded.General.StartMinimized);
        Assert.AreEqual(2, loaded.SchemaVersion);

        loaded.General.MinimizeToTray = false;
        SettingsStore.Save(loaded);
        var reloaded = SettingsStore.Load();
        Assert.IsFalse(reloaded.General.MinimizeToTray);
        Assert.AreEqual(2, reloaded.SchemaVersion);
    }

    [TestMethod]
    public void Load_WithTheDroppedTrayNoticeKey_IgnoresIt_AndKeepsSchemaV2()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;
        File.WriteAllText(
            SettingsStore.GetSettingsPath(),
            """{"schemaVersion":2,"general":{"startMinimized":true,"launchAtLogin":false,"autoStartServer":true,"trayNoticeShown":true}}""");

        var loaded = SettingsStore.Load();

        Assert.IsTrue(loaded.General.StartMinimized);
        Assert.IsTrue(loaded.General.AutoStartServer);
        Assert.AreEqual(2, loaded.SchemaVersion);

        SettingsStore.Save(loaded);
        Assert.IsFalse(
            File.ReadAllText(SettingsStore.GetSettingsPath()).Contains("trayNoticeShown"),
            "The next save drops the old key.");
    }

    [TestMethod]
    public void Save_ThenLoad_RoundTrips_AndLeavesNoTempFile()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        var settings = new Settings
        {
            General = new GeneralSettings { AutoStartServer = true },
            Sharing = new SharingSettings
            {
                Enabled = false,
                ShareAllPrinters = true,
                SelectedPrinters = ["Printer A", "Printer B"],
                KeepCache = true,
            },
            WebUi = new WebUiSettings { Port = 8080, RequirePin = false, Pin = "2468" },
        };
        SettingsStore.Save(settings);

        var loaded = SettingsStore.Load();

        Assert.IsTrue(loaded.General.AutoStartServer);
        Assert.IsFalse(loaded.Sharing.Enabled);
        Assert.IsTrue(loaded.Sharing.ShareAllPrinters);
        CollectionAssert.AreEqual(new[] { "Printer A", "Printer B" }, loaded.Sharing.SelectedPrinters);
        Assert.IsTrue(loaded.Sharing.KeepCache);
        Assert.AreEqual(8080, loaded.WebUi.Port);
        Assert.IsFalse(loaded.WebUi.RequirePin);
        Assert.AreEqual("2468", loaded.WebUi.Pin);
        Assert.IsFalse(Directory.EnumerateFiles(dir.Path, "*.tmp").Any(), "No temp file may remain after a save.");
    }

    [TestMethod]
    public void Save_WhenTargetExists_ReplacesAtomically()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        SettingsStore.Save(new Settings { WebUi = new WebUiSettings { Port = 5000 } });
        SettingsStore.Save(new Settings { WebUi = new WebUiSettings { Port = 8080 } });

        Assert.AreEqual(8080, SettingsStore.Load().WebUi.Port);
        Assert.IsFalse(Directory.EnumerateFiles(dir.Path, "*.tmp").Any());
    }

    [TestMethod]
    public void Load_ReadsSettingsJson_AndIgnoresDesktopJson()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        // A stale desktop.json must not be read once settings.json exists.
        File.WriteAllText(Path.Combine(dir.Path, "desktop.json"), """{"webPort":7070}""");
        SettingsStore.Save(new Settings { WebUi = new WebUiSettings { Port = 6060 } });

        var loaded = SettingsStore.Load();
        Assert.AreEqual(6060, loaded.WebUi.Port, "settings.json wins over desktop.json.");
        Assert.IsTrue(File.Exists(Path.Combine(dir.Path, "desktop.json")));
    }

    [TestMethod]
    public void Migration_FromV1DesktopJson_MapsAllNineFields()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        var legacyJson = """
            {
              "enableSharing": true,
              "shareAllPrinters": false,
              "selectedPrinters": ["Printer A", "Printer B"],
              "enableWebUi": true,
              "webPort": 5050,
              "requirePin": true,
              "customPin": "654321",
              "autoStartServer": true,
              "keepCache": true
            }
            """;
        var legacyPath = Path.Combine(dir.Path, "desktop.json");
        File.WriteAllText(legacyPath, legacyJson);

        var migrated = SettingsStore.Load();

        Assert.IsTrue(migrated.Sharing.Enabled);
        Assert.IsFalse(migrated.Sharing.ShareAllPrinters);
        CollectionAssert.AreEqual(new[] { "Printer A", "Printer B" }, migrated.Sharing.SelectedPrinters);
        Assert.IsTrue(migrated.Sharing.KeepCache);
        Assert.IsTrue(migrated.WebUi.Enabled);
        Assert.AreEqual(5050, migrated.WebUi.Port);
        Assert.IsTrue(migrated.WebUi.RequirePin);
        Assert.AreEqual("654321", migrated.WebUi.Pin);
        Assert.IsTrue(migrated.General.AutoStartServer);
        Assert.AreEqual(2, migrated.SchemaVersion);

        Assert.IsTrue(File.Exists(Path.Combine(dir.Path, "settings.json")), "Migration writes settings.json.");
        Assert.AreEqual(legacyJson, File.ReadAllText(legacyPath), "Migration must not modify desktop.json.");
    }

    [TestMethod]
    public void Migration_OnMacOS_MovesLegacyPort5000To5050()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = true;

        var legacyPath = Path.Combine(dir.Path, "desktop.json");
        File.WriteAllText(legacyPath, """{"webPort":5000,"customPin":"123456"}""");

        var migrated = SettingsStore.Load();

        Assert.AreEqual(ServerDefaults.MacWebPort, migrated.WebUi.Port);
        Assert.AreEqual("123456", migrated.WebUi.Pin);
        Assert.AreEqual("""{"webPort":5000,"customPin":"123456"}""", File.ReadAllText(legacyPath));
    }

    [TestMethod]
    public void Migration_WhenWebPortMissingOrZero_UsesDefault()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        File.WriteAllText(Path.Combine(dir.Path, "desktop.json"), """{"webPort":0,"selectedPrinters":null}""");

        var migrated = SettingsStore.Load();

        Assert.AreEqual(ServerDefaults.LegacyWebPort, migrated.WebUi.Port);
        Assert.AreEqual(0, migrated.Sharing.SelectedPrinters.Count, "A null selectedPrinters list maps to an empty list.");
    }

    [TestMethod]
    public void CorruptSettingsJson_IsQuarantined_AndLoadsDefaults()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), "{ invalid json");

        var loaded = SettingsStore.Load();

        Assert.AreEqual(2, loaded.SchemaVersion);
        Assert.AreEqual(ServerDefaults.LegacyWebPort, loaded.WebUi.Port);

        var quarantine = Directory.EnumerateFiles(dir.Path, "settings.json.corrupt-*").ToList();
        Assert.AreEqual(1, quarantine.Count, "A corrupt file is renamed, not deleted.");
        Assert.IsTrue(File.Exists(Path.Combine(dir.Path, "settings.json")), "Defaults are persisted after quarantine.");
    }

    [TestMethod]
    public void CorruptSettingsJson_WithDesktopJsonPresent_LoadsDefaults_NotMigration()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), "{ broken");
        File.WriteAllText(Path.Combine(dir.Path, "desktop.json"), """{"webPort":8080}""");

        var loaded = SettingsStore.Load();

        Assert.AreEqual(ServerDefaults.LegacyWebPort, loaded.WebUi.Port,
            "A corrupt settings.json loads defaults. It must not re-migrate desktop.json.");
    }

    [TestMethod]
    public void CorruptDesktopJson_LoadsDefaults()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        File.WriteAllText(Path.Combine(dir.Path, "desktop.json"), "{ not json");

        var loaded = SettingsStore.Load();

        Assert.AreEqual(ServerDefaults.LegacyWebPort, loaded.WebUi.Port);
    }

    [TestMethod]
    public void SettingsJson_ContainingNull_IsQuarantined_AndLoadsDefaults()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), "null");

        var loaded = SettingsStore.Load();

        Assert.AreEqual(ServerDefaults.LegacyWebPort, loaded.WebUi.Port);
        Assert.AreEqual(1, Directory.EnumerateFiles(dir.Path, "settings.json.corrupt-*").Count());
    }

    [TestMethod]
    public void DesktopJson_ContainingNull_LoadsDefaults()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        File.WriteAllText(Path.Combine(dir.Path, "desktop.json"), "null");

        var loaded = SettingsStore.Load();

        Assert.AreEqual(ServerDefaults.LegacyWebPort, loaded.WebUi.Port);
        Assert.IsFalse(File.Exists(Path.Combine(dir.Path, "settings.json")));
    }

    [TestMethod]
    public void Load_WithNoMacOSOverride_UsesRealOsDefault()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        // OverrideIsMacOS stays null so the real OS check runs.

        Assert.AreEqual(ServerDefaults.WebPort, SettingsStore.Load().WebUi.Port);
    }

    [TestMethod]
    public void Save_WriteFailure_DoesNotThrow()
    {
        // Point the config directory at an existing file so directory creation fails.
        var filePath = Path.Combine(Path.GetTempPath(), $"printman-block-{Guid.NewGuid():N}");
        File.WriteAllText(filePath, "block");

        SettingsStore.OverrideConfigDirectory = filePath;
        SettingsStore.OverrideIsMacOS = false;
        try
        {
            SettingsStore.Save(new Settings());
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [TestMethod]
    public void Save_WhenMoveFails_CleansUpTempFile()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        // A directory named settings.json makes the atomic move fail after the temp file is written.
        Directory.CreateDirectory(Path.Combine(dir.Path, "settings.json"));

        SettingsStore.Save(new Settings());

        Assert.IsFalse(Directory.EnumerateFiles(dir.Path, "*.tmp").Any(), "The temp file is cleaned up after a failed save.");
    }

    [TestMethod]
    public void GetConfigDirectory_WithoutOverride_MatchesPlatform()
    {
        SettingsStore.OverrideConfigDirectory = null;
        var dir = SettingsStore.GetConfigDirectory();

        Assert.IsFalse(string.IsNullOrWhiteSpace(dir));
        StringAssert.EndsWith(dir, OperatingSystem.IsWindows() ? "Printman" : "printman");
    }

    [TestMethod]
    public void CorruptSettingsJson_SavesDefaults_SoSecondLoadDoesNotRemigrate()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), "{ corrupt");
        File.WriteAllText(Path.Combine(dir.Path, "desktop.json"), """{"webPort":8080}""");

        var first = SettingsStore.Load();
        Assert.AreEqual(ServerDefaults.LegacyWebPort, first.WebUi.Port, "A corrupt file loads defaults, not desktop.json.");

        var second = SettingsStore.Load();
        Assert.AreEqual(ServerDefaults.LegacyWebPort, second.WebUi.Port,
            "The second load reads the persisted defaults and does not migrate desktop.json again.");
    }

    [TestMethod]
    public void SettingsJson_WithNullSections_LoadsDefaults()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        File.WriteAllText(Path.Combine(dir.Path, "settings.json"),
            """{"general":null,"printing":null,"sharing":null,"webUi":null,"features":null}""");

        var loaded = SettingsStore.Load();

        Assert.IsNotNull(loaded.General);
        Assert.IsFalse(loaded.General.AutoStartServer);
        Assert.IsNotNull(loaded.Printing);
        Assert.IsFalse(loaded.Printing.ForceMonochrome);
        Assert.IsNotNull(loaded.Sharing);
        Assert.IsTrue(loaded.Sharing.Enabled);
        Assert.IsNotNull(loaded.WebUi);
        Assert.AreEqual(ServerDefaults.LegacyWebPort, loaded.WebUi.Port);
        Assert.IsNotNull(loaded.Features);
        Assert.AreEqual(0, loaded.Features.Count);
    }

    [TestMethod]
    public void SettingsJson_WithNullCollections_LoadsEmptyDefaults()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        File.WriteAllText(Path.Combine(dir.Path, "settings.json"),
            """{"printing":{"printerOverrides":null},"sharing":{"selectedPrinters":null}}""");

        var loaded = SettingsStore.Load();

        Assert.IsNotNull(loaded.Printing.PrinterOverrides);
        Assert.AreEqual(0, loaded.Printing.PrinterOverrides.Count);
        Assert.IsNotNull(loaded.Sharing.SelectedPrinters);
        Assert.AreEqual(0, loaded.Sharing.SelectedPrinters.Count);
    }

    [TestMethod]
    public void Quarantine_Name_UsesUtcMilliseconds()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = false;

        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), "{ broken");

        SettingsStore.Load();

        var quarantine = Directory.EnumerateFiles(dir.Path, "settings.json.corrupt-*").Single();
        var suffix = quarantine[(quarantine.LastIndexOf("corrupt-", StringComparison.Ordinal) + "corrupt-".Length)..];
        StringAssert.Matches(suffix, new System.Text.RegularExpressions.Regex(@"^\d{17}$"),
            "The quarantine name carries a UTC millisecond timestamp (yyyyMMddHHmmssfff).");
    }

    [TestMethod]
    public void TempPath_IncludesProcessId()
    {
        var tmp = SettingsStore.GetTempPath("/config/settings.json");

        StringAssert.StartsWith(tmp, "/config/settings.json.");
        StringAssert.EndsWith(tmp, $".{Environment.ProcessId}.tmp");
    }

    [TestMethod]
    public void QuarantinePath_IsUnique_WhenTheTargetExists()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "settings.json");
        var utcNow = new DateTime(2026, 11, 30, 12, 34, 56, 789, DateTimeKind.Utc);

        var first = SettingsStore.GetQuarantinePath(path, utcNow);
        Assert.AreEqual($"{path}.corrupt-20261130123456789", first, "The base name uses the UTC millisecond timestamp.");

        File.WriteAllText(first, "taken");
        var second = SettingsStore.GetQuarantinePath(path, utcNow);
        Assert.AreEqual($"{path}.corrupt-20261130123456789-2", second,
            "A colliding name gains a numeric suffix so no two corrupt files clash.");
    }

    [TestMethod]
    public void Save_ThenLoad_OnMacOS_DoesNotRewriteSavedPort5000()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        SettingsStore.OverrideIsMacOS = true;

        SettingsStore.Save(new Settings { WebUi = new WebUiSettings { Port = 5000 } });

        Assert.AreEqual(5000, SettingsStore.Load().WebUi.Port,
            "The macOS port fix runs only on migration. A saved port 5000 is respected.");
    }
}
