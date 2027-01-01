using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Printman.Core.Models;

namespace Printman.Services;

/// <summary>The v1 desktop.json shape. Read once during migration and never written back.</summary>
internal sealed class LegacyDesktopSettings
{
    public bool EnableSharing { get; set; } = true;
    public bool ShareAllPrinters { get; set; }
    public List<string> SelectedPrinters { get; set; } = [];
    public bool EnableWebUi { get; set; } = true;
    public int WebPort { get; set; } = ServerDefaults.LegacyWebPort;
    public bool RequirePin { get; set; } = true;
    public string? CustomPin { get; set; }
    public bool AutoStartServer { get; set; }
    public bool KeepCache { get; set; }
}

[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(LegacyDesktopSettings))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

/// <summary>
/// Reads and writes the settings.json file. A layered loader starts from the built-in defaults,
/// applies the user file, and reserves a slot for a future machine policy layer. It never
/// modifies or deletes desktop.json.
/// </summary>
public static class SettingsStore
{
    private const string SettingsFileName = "settings.json";
    private const string LegacyFileName = "desktop.json";

    public static string? OverrideConfigDirectory { get; set; }

    /// <summary>Test seam: when set, replaces the real macOS check during load.</summary>
    public static bool? OverrideIsMacOS { get; set; }

    private static bool IsMacOS() => OverrideIsMacOS ?? OperatingSystem.IsMacOS();

    public static string GetConfigDirectory()
    {
        if (!string.IsNullOrWhiteSpace(OverrideConfigDirectory))
        {
            return OverrideConfigDirectory;
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Printman");
        }

        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var baseDir = !string.IsNullOrWhiteSpace(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(baseDir, "printman");
    }

    public static string GetSettingsPath() => Path.Combine(GetConfigDirectory(), SettingsFileName);

    public static string GetLegacyPath() => Path.Combine(GetConfigDirectory(), LegacyFileName);

    /// <summary>
    /// The temp file used for an atomic write. The process ID in the name keeps the CLI and the
    /// desktop app from sharing a temp file when both write at once.
    /// </summary>
    internal static string GetTempPath(string settingsPath) => $"{settingsPath}.{Environment.ProcessId}.tmp";

    public static Settings Load()
    {
        var settingsPath = GetSettingsPath();
        var legacyPath = GetLegacyPath();

        Settings result;
        var persistDefaults = false;
        if (File.Exists(settingsPath))
        {
            if (TryReadUserSettings(settingsPath, out var loaded))
            {
                result = loaded;
            }
            else
            {
                // A corrupt file was quarantined. Persist the defaults so the next launch reads
                // settings.json instead of migrating desktop.json a second time.
                result = CreateDefaultSettings();
                persistDefaults = true;
            }
        }
        else if (File.Exists(legacyPath))
        {
            result = TryMigrateLegacy(legacyPath, out var migrated) ? migrated : CreateDefaultSettings();
        }
        else
        {
            result = CreateDefaultSettings();
        }

        ApplyMachinePolicyLayer(result);
        if (persistDefaults)
        {
            Save(result);
        }
        return result;
    }

    /// <summary>
    /// Writes settings.json atomically. A temp file is written, then replaced. A write
    /// failure is logged and never throws.
    /// </summary>
    public static void Save(Settings settings)
    {
        var path = GetSettingsPath();
        var dir = Path.GetDirectoryName(path);
        string? tmp = null;
        try
        {
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.Settings);
            tmp = GetTempPath(path);
            File.WriteAllText(tmp, json);

            if (File.Exists(path))
            {
                File.Replace(tmp, path, destinationBackupFileName: null);
            }
            else
            {
                File.Move(tmp, path, overwrite: true);
            }
            tmp = null;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Settings save failed: {ex.Message}");
        }
        finally
        {
            if (tmp != null)
            {
                try
                {
                    File.Delete(tmp);
                }
                catch
                {
                    // Best-effort cleanup of the temp file.
                }
            }
        }
    }

    /// <summary>Reserved for a future admin lock layer. No file is read in v1.</summary>
    private static void ApplyMachinePolicyLayer(Settings settings)
    {
        _ = settings;
    }

    private static bool TryReadUserSettings(string path, out Settings settings)
    {
        try
        {
            var json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.Settings);
            if (loaded is null)
            {
                Quarantine(path);
                settings = new Settings();
                return false;
            }
            settings = NormalizeSections(loaded);
            return true;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"settings.json is corrupt: {ex.Message}");
            Quarantine(path);
            settings = new Settings();
            return false;
        }
    }

    /// <summary>
    /// Fills any section or collection that deserialized as null with its default, so a partial
    /// or null-valued settings.json never crashes a caller that reads a nested property.
    /// </summary>
    private static Settings NormalizeSections(Settings settings)
    {
        settings.General ??= new GeneralSettings();
        settings.Printing ??= new PrintingSettings();
        settings.Sharing ??= new SharingSettings();
        settings.WebUi ??= new WebUiSettings();
        settings.Features ??= new Dictionary<string, bool>();
        settings.Printing.PrinterOverrides ??= new Dictionary<string, bool>();
        settings.Sharing.SelectedPrinters ??= [];
        return settings;
    }

    /// <summary>The defaults for a fresh install, with the macOS port fix applied once up front.</summary>
    private static Settings CreateDefaultSettings() => NormalizePort(new Settings());

    private static void Quarantine(string path)
    {
        try
        {
            File.Move(path, GetQuarantinePath(path, DateTime.UtcNow));
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Corrupt settings quarantine failed: {ex.Message}");
        }
    }

    /// <summary>
    /// The quarantine target for a corrupt file. The name carries a UTC millisecond timestamp and
    /// gains a numeric suffix when that exact name already exists, so no two corrupt files collide.
    /// </summary>
    internal static string GetQuarantinePath(string path, DateTime utcNow)
    {
        var baseName = $"{path}.corrupt-{utcNow:yyyyMMddHHmmssfff}";
        var target = baseName;
        for (int n = 2; File.Exists(target); n++)
        {
            target = $"{baseName}-{n}";
        }
        return target;
    }

    private static bool TryMigrateLegacy(string legacyPath, out Settings migrated)
    {
        try
        {
            var json = File.ReadAllText(legacyPath);
            var legacy = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.LegacyDesktopSettings);
            if (legacy is null)
            {
                migrated = new Settings();
                return false;
            }
            migrated = NormalizePort(MapLegacy(legacy));
            Save(migrated);
            return true;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"desktop.json migration failed: {ex.Message}");
            migrated = new Settings();
            return false;
        }
    }

    private static Settings MapLegacy(LegacyDesktopSettings legacy) => new()
    {
        SchemaVersion = 2,
        General = new GeneralSettings { AutoStartServer = legacy.AutoStartServer },
        Sharing = new SharingSettings
        {
            Enabled = legacy.EnableSharing,
            ShareAllPrinters = legacy.ShareAllPrinters,
            SelectedPrinters = legacy.SelectedPrinters ?? [],
            KeepCache = legacy.KeepCache,
        },
        WebUi = new WebUiSettings
        {
            Enabled = legacy.EnableWebUi,
            Port = legacy.WebPort > 0 ? legacy.WebPort : ServerDefaults.LegacyWebPort,
            RequirePin = legacy.RequirePin,
            Pin = legacy.CustomPin,
        },
    };

    /// <summary>
    /// Keeps the macOS port 5000 to 5050 fix on first migration. 5000 is owned by AirPlay
    /// Receiver there. It runs only when a fresh default is built or desktop.json is migrated,
    /// never over a saved settings.json, so a user who turns off AirPlay keeps port 5000.
    /// </summary>
    private static Settings NormalizePort(Settings settings)
    {
        if (IsMacOS() && settings.WebUi.Port == ServerDefaults.LegacyWebPort)
        {
            settings.WebUi.Port = ServerDefaults.MacWebPort;
        }
        return settings;
    }
}

/// <summary>
/// The single source of truth for settings. The desktop UI, tray, and print policy share it.
/// </summary>
public sealed class SettingsService
{
    private readonly object _sync = new();
    private Settings _current;

    public SettingsService(Settings initial)
    {
        _current = initial;
    }

    /// <summary>
    /// Returns an independent snapshot of the current settings. Mutating the returned object
    /// never changes the service; use <see cref="Update(Action{Settings})"/> to persist a change.
    /// </summary>
    public Settings Current
    {
        get
        {
            lock (_sync)
            {
                return Clone(_current);
            }
        }
    }

    /// <summary>
    /// Copies the current settings, applies the mutation, saves atomically, and swaps the
    /// reference. If the mutation throws, the old state is kept. Then raises Changed.
    /// Thread-safe.
    /// </summary>
    public void Update(Action<Settings> mutate) => Update(mutate, source: null);

    /// <summary>
    /// Same as <see cref="Update(Action{Settings})"/>, with an optional source tag passed to the
    /// <see cref="Changed"/> event so a caller can ignore its own change.
    /// </summary>
    public void Update(Action<Settings> mutate, object? source)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        Settings next;
        lock (_sync)
        {
            next = Clone(_current);
            mutate(next);
            SettingsStore.Save(next);
            _current = next;
        }
        Changed?.Invoke(source);
    }

    /// <summary>
    /// Retires the old "Share all printers" flag once. When the flag is on and the installed printer
    /// list is known, the explicit selection becomes every installed printer and the flag turns off.
    /// Returns true when it changed the settings. An empty list changes nothing, so the flag waits
    /// until Printman knows the printers. The file format stays the same.
    /// </summary>
    public bool MigrateShareAll(IReadOnlyCollection<string> installedPrinterNames, object? source = null)
    {
        ArgumentNullException.ThrowIfNull(installedPrinterNames);
        if (installedPrinterNames.Count == 0)
        {
            return false;
        }

        bool migrate;
        lock (_sync)
        {
            migrate = _current.Sharing.ShareAllPrinters;
        }
        if (!migrate)
        {
            return false;
        }

        var names = installedPrinterNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Update(s =>
        {
            s.Sharing.SelectedPrinters = names;
            s.Sharing.ShareAllPrinters = false;
        }, source);
        return true;
    }

    public bool IsEnabled(string id)
    {
        lock (_sync)
        {
            return FeatureFlags.IsEnabled(FeatureFlags.All, _current.Features, id);
        }
    }

    /// <summary>Raised after a successful update, with the source tag passed to <see cref="Update(Action{Settings}, object)"/>.</summary>
    public event Action<object?>? Changed;

    private static Settings Clone(Settings source) =>
        JsonSerializer.Deserialize(
            JsonSerializer.Serialize(source, SettingsJsonContext.Default.Settings),
            SettingsJsonContext.Default.Settings)!;
}
