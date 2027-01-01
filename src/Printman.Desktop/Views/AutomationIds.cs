using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;

namespace Printman.Desktop.Views;

/// <summary>
/// Single source of truth for UI automation identifiers.
/// IDs are stable, lowercase, and derived from purpose: <c>window.purpose</c> with kebab-case words.
/// Windows reference them from XAML with <c>{x:Static views:AutomationIds.Name}</c>.
/// Tests and external UI drivers reference the same constants.
/// </summary>
public static class AutomationIds
{
    public const string NavHome = "main.nav.home";
    public const string NavConnect = "main.nav.connect";
    public const string NavActivity = "main.nav.activity";
    public const string NavSettings = "main.nav.settings";

    // Main window: header
    public const string MainOpenWebUi = "main.open-web-ui";
    public const string MainPrimaryAction = "main.primary-action";
    public const string MainStatusBadge = "main.status-badge";
    public const string MainSubtitle = "main.subtitle";

    public const string FirewallCopy = "main.firewall.copy";
    public const string FirewallRefresh = "main.firewall.refresh";
    public const string FirewallRun = "main.firewall.run";

    // Main window: alert banner
    public const string MainAlertTitle = "main.alert.title";
    public const string MainAlertBody = "main.alert.body";
    public const string MainAlertCopy = "main.alert.copy-fix";
    public const string MainAlertRetry = "main.alert.retry";

    // Main window: connection and shared printers
    public const string MainLanUrlSelector = "main.lan-url.selector";
    public const string MainLanUrlText = "main.lan-url.text";
    public const string MainCopyLanUrl = "main.lan-url.copy";
    public const string MainOpenLanUrl = "main.lan-url.open";
    public const string MainPinDisplay = "main.pin.display";
    public const string MainCopyPin = "main.pin.copy";
    public const string MainIppHostSelector = "main.shared-printers.host-selector";

    // Main window: live activity feed
    public const string MainActivityCopy = "main.activity.copy";
    public const string MainActivityClear = "main.activity.clear";

    // Main window: footer
    public const string MainFooterStatus = "main.footer.status";
    public const string MainFooterUpdate = "main.footer.update";
    public const string MainFooterWebsite = "main.footer.website";
    public const string MainFooterAbout = "main.footer.about";

    // Settings section: groups
    public const string SettingsGroupNative = "settings.group.native";
    public const string SettingsGroupWeb = "settings.group.web";
    public const string MainChipNative = "main.chip.native";
    public const string MainChipWeb = "main.chip.web";
    public const string SettingsGroupGeneral = "settings.group.general";

    // Settings section: General group
    public const string SettingsStartMinimized = "settings.general.start-minimized";
    public const string SettingsLaunchAtLogin = "settings.general.launch-at-login";
    public const string SettingsAutoStart = "settings.general.auto-start";
    public const string SettingsMinimizeToTray = "settings.general.minimize-to-tray";

    // Settings section: Printing group
    public const string SettingsForceMonochrome = "settings.printing.force-monochrome";

    // Settings section: Sharing group
    public const string SettingsSharingEnabled = "settings.sharing.enabled";
    public const string SettingsRefresh = "settings.sharing.refresh";

    // Settings section: Web UI group
    public const string SettingsWebUiEnabled = "settings.web-ui.enabled";
    public const string SettingsWebPort = "settings.web-ui.port";
    public const string SettingsRequirePin = "settings.web-ui.require-pin";
    public const string SettingsCustomPin = "settings.web-ui.pin";

    // Settings section: restart bar
    public const string SettingsRestartBar = "settings.restart-bar";
    public const string SettingsApplyRestart = "settings.apply-restart";

    // About window
    public const string AboutVersion = "about.version";
    public const string AboutUpdateStatus = "about.update-status";
    public const string AboutDownloadUpdate = "about.download-update";
    public const string AboutCheckUpdates = "about.check-updates";
    public const string AboutAuthorLink = "about.author-link";
    public const string AboutWebsiteLink = "about.website-link";
    public const string AboutGuidesLink = "about.guides-link";
    public const string AboutGitHubLink = "about.github-link";
    public const string AboutReleasesLink = "about.releases-link";
    public const string AboutSponsorLink = "about.sponsor-link";
    public const string AboutSupportEmail = "about.support-email";
    public const string AboutCopySupportEmail = "about.copy-support-email";
    public const string AboutClose = "about.close";

    // Tray menu items (NativeMenuItem has no AutomationProperties, see TrayMenuIds)
    public const string TrayStatus = "tray.status";
    public const string TrayOpen = "tray.open";
    public const string TrayStartSharing = "tray.start-sharing";
    public const string TrayStopSharing = "tray.stop-sharing";
    public const string TrayPrinters = "tray.printers";
    public const string TrayNoPrinters = "tray.printers.none";
    public const string TrayRefreshPrinters = "tray.printers.refresh";
    public const string TrayOpenWebUi = "tray.open-web-ui";
    public const string TrayCopyUrl = "tray.copy-url";
    public const string TrayCopyPin = "tray.copy-pin";
    public const string TrayCheckUpdates = "tray.check-updates";
    public const string TrayAbout = "tray.about";
    public const string TrayQuit = "tray.quit";

    /// <summary>ID for one printer checkbox in the Settings Sharing group.</summary>
    public static string SettingsPrinter(string printerName) => $"settings.sharing.printer.{Slug(printerName)}";

    /// <summary>ID for the copy button of one shared printer card.</summary>
    public static string SharedPrinterCopy(string printerName) => $"main.shared-printer.{Slug(printerName)}.copy";

    /// <summary>ID for the URL text of one shared printer card.</summary>
    public static string SharedPrinterUrl(string printerName) => $"main.shared-printer.{Slug(printerName)}.url";

    /// <summary>ID for one printer entry in the tray printers submenu.</summary>
    public static string TrayPrinter(string printerName) => $"tray.printers.item.{Slug(printerName)}";

    /// <summary>
    /// Turns any text into a stable kebab-case token (ASCII letters and digits, single dashes).
    /// Blank input becomes "unnamed". Text without any ASCII letter or digit (for example an Arabic
    /// printer name) becomes "u-" plus a stable 8-digit hash, so different names keep different IDs.
    /// </summary>
    public static string Slug(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "unnamed";
        }

        var sb = new StringBuilder(text.Length);
        bool pendingDash = false;
        foreach (char raw in text.Normalize(NormalizationForm.FormKD))
        {
            char c = char.ToLowerInvariant(raw);
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                if (pendingDash && sb.Length > 0)
                {
                    sb.Append('-');
                }
                sb.Append(c);
                pendingDash = false;
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(raw) != UnicodeCategory.NonSpacingMark)
            {
                pendingDash = true;
            }
        }

        return sb.Length == 0 ? $"u-{StableHash(text):x8}" : sb.ToString();
    }

    /// <summary>FNV-1a over UTF-16 code units. Stable across runs, unlike string.GetHashCode.</summary>
    private static uint StableHash(string text)
    {
        uint hash = 2166136261;
        foreach (char c in text)
        {
            hash = (hash ^ c) * 16777619;
        }
        return hash;
    }
}

/// <summary>
/// Stable identifier for tray <see cref="NativeMenuItem"/> entries.
/// Avalonia's <c>AutomationProperties</c> only exists on <c>StyledElement</c>, and
/// <c>NativeMenuItem</c> is a plain <c>AvaloniaObject</c> rendered by the OS menu, so it has no
/// AutomationId. This attached property keeps a deterministic ID on each item for tests and
/// tooling. The OS exposes the item <c>Header</c> as its accessible name.
/// </summary>
public static class TrayMenuIds
{
    public static readonly AttachedProperty<string?> IdProperty =
        AvaloniaProperty.RegisterAttached<NativeMenuItemBase, NativeMenuItemBase, string?>("Id");

    public static string? GetId(NativeMenuItemBase item) => item.GetValue(IdProperty);

    public static void SetId(NativeMenuItemBase item, string? value) => item.SetValue(IdProperty, value);

    /// <summary>Creates a tray item with a stable ID.</summary>
    public static NativeMenuItem Create(string id, string header)
    {
        var item = new NativeMenuItem(header);
        SetId(item, id);
        return item;
    }
}
