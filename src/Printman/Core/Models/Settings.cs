namespace Printman.Core.Models;

/// <summary>
/// User settings, stored in settings.json as schema v2.
/// Sections group related options. Defaults come from the field initializers.
/// </summary>
public sealed class Settings
{
    public int SchemaVersion { get; set; } = 2;

    public GeneralSettings General { get; set; } = new();

    public PrintingSettings Printing { get; set; } = new();

    public SharingSettings Sharing { get; set; } = new();

    public WebUiSettings WebUi { get; set; } = new();

    /// <summary>Feature flag overrides, keyed by flag id.</summary>
    public Dictionary<string, bool> Features { get; set; } = new();
}

/// <summary>General app behaviour.</summary>
public sealed class GeneralSettings
{
    public bool StartMinimized { get; set; }

    public bool LaunchAtLogin { get; set; }

    public bool AutoStartServer { get; set; }

    /// <summary>
    /// True (the default) keeps Printman running in the system tray when the window closes.
    /// False makes closing the window exit the app. A file without this field loads as true.
    /// </summary>
    public bool MinimizeToTray { get; set; } = true;
}

/// <summary>Print policy. A global default plus per-printer overrides.</summary>
public sealed class PrintingSettings
{
    public bool ForceMonochrome { get; set; }

    /// <summary>Per-printer force-monochrome override, keyed by printer name.</summary>
    public Dictionary<string, bool> PrinterOverrides { get; set; } = new();
}

/// <summary>Network printer sharing.</summary>
public sealed class SharingSettings
{
    public bool Enabled { get; set; } = true;

    public bool ShareAllPrinters { get; set; }

    public List<string> SelectedPrinters { get; set; } = [];

    public bool KeepCache { get; set; }
}

/// <summary>Embedded web UI and PIN authentication.</summary>
public sealed class WebUiSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Default 5000. macOS uses 5050 where AirPlay Receiver owns 5000.</summary>
    public int Port { get; set; } = ServerDefaults.LegacyWebPort;

    public bool RequirePin { get; set; } = true;

    /// <summary>Custom PIN. Null means auto-generate a random one.</summary>
    public string? Pin { get; set; }
}
