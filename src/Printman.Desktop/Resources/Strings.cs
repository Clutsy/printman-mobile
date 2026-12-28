using Printman.Desktop.Localization;

namespace Printman.Desktop.Resources;

/// <summary>
/// Strongly typed accessors for <c>Strings.resx</c>. One property per key, in the same order as the resx.
/// <c>LocalizationTests</c> fail when a key is missing on either side.
/// Use <c>Loc.Format</c> or <c>Loc.Plural</c> for keys with placeholders or plural forms.
/// </summary>
public static class Strings
{
    public static string Firewall_Message => Loc.Get(nameof(Firewall_Message));
    public static string Firewall_Public => Loc.Get(nameof(Firewall_Public));
    public static string Firewall_Block => Loc.Get(nameof(Firewall_Block));
    public static string Firewall_Copy => Loc.Get(nameof(Firewall_Copy));
    public static string Firewall_Run => Loc.Get(nameof(Firewall_Run));
    public static string Firewall_Help => Loc.Get(nameof(Firewall_Help));
    public static string Firewall_Copied => Loc.Get(nameof(Firewall_Copied));
    public static string Firewall_CopyFailed => Loc.Get(nameof(Firewall_CopyFailed));
    public static string Firewall_Working => Loc.Get(nameof(Firewall_Working));
    public static string Firewall_Failed => Loc.Get(nameof(Firewall_Failed));
    public static string Firewall_Cancelled => Loc.Get(nameof(Firewall_Cancelled));
    public static string Firewall_Success => Loc.Get(nameof(Firewall_Success));
    public static string Firewall_Host => Loc.Get(nameof(Firewall_Host));

    public static string Nav_Home => Loc.Get(nameof(Nav_Home));
    public static string Nav_Connect => Loc.Get(nameof(Nav_Connect));
    public static string Nav_Activity => Loc.Get(nameof(Nav_Activity));
    public static string Nav_Settings => Loc.Get(nameof(Nav_Settings));
    public static string Home_Ready => Loc.Get(nameof(Home_Ready));
    public static string Home_Web => Loc.Get(nameof(Home_Web));
    public static string Home_Printer_One => Loc.Get(nameof(Home_Printer_One));
    public static string Home_Printer_Other => Loc.Get(nameof(Home_Printer_Other));

    /// <summary>Printman - Wireless Printer Sharing &amp; Web Print Server</summary>
    public static string Main_WindowTitle => Loc.Get(nameof(Main_WindowTitle));

    /// <summary>About Printman</summary>
    public static string About_WindowTitle => Loc.Get(nameof(About_WindowTitle));

    /// <summary>General</summary>
    public static string Settings_GroupGeneral => Loc.Get(nameof(Settings_GroupGeneral));

    /// <summary>Restart sharing to apply</summary>
    public static string Settings_RestartBarText => Loc.Get(nameof(Settings_RestartBarText));

    /// <summary>Print in black and white only</summary>
    public static string Option_ForceMonochrome => Loc.Get(nameof(Option_ForceMonochrome));

    /// <summary>Print every job in black and white. This applies to the desktop, the web UI, IPP clients, and the CLI.</summary>
    public static string Help_ForceMonochrome => Loc.Get(nameof(Help_ForceMonochrome));

    /// <summary>Print in black and white only: print every job in black and white</summary>
    public static string A11y_ForceMonochrome => Loc.Get(nameof(A11y_ForceMonochrome));

    /// <summary>Stopped</summary>
    public static string Status_Stopped => Loc.Get(nameof(Status_Stopped));

    /// <summary>Running</summary>
    public static string Status_Running => Loc.Get(nameof(Status_Running));

    /// <summary>Starting...</summary>
    public static string Status_Starting => Loc.Get(nameof(Status_Starting));

    /// <summary>CUPS Unavailable</summary>
    public static string Status_CupsUnavailable => Loc.Get(nameof(Status_CupsUnavailable));

    /// <summary>Error</summary>
    public static string Status_Error => Loc.Get(nameof(Status_Error));

    /// <summary>Start Sharing</summary>
    public static string Action_StartSharing => Loc.Get(nameof(Action_StartSharing));

    /// <summary>Stop Sharing</summary>
    public static string Action_StopSharing => Loc.Get(nameof(Action_StopSharing));

    /// <summary>Retry Start</summary>
    public static string Action_RetryStart => Loc.Get(nameof(Action_RetryStart));

    /// <summary>Choose how devices print, then start sharing.</summary>
    public static string Subtitle_Stopped => Loc.Get(nameof(Subtitle_Stopped));

    /// <summary>Server is active on your local network.</summary>
    public static string Subtitle_RunningFallback => Loc.Get(nameof(Subtitle_RunningFallback));

    /// <summary>Local CUPS service is required on Linux and macOS.</summary>
    public static string Subtitle_CupsUnavailable => Loc.Get(nameof(Subtitle_CupsUnavailable));

    /// <summary>Failed to start. Check details below.</summary>
    public static string Subtitle_Error => Loc.Get(nameof(Subtitle_Error));

    /// <summary>AirPrint and Mopria on port {0}</summary>
    public static string Subtitle_Sharing => Loc.Get(nameof(Subtitle_Sharing));

    /// <summary>Web printing on port {0}</summary>
    public static string Subtitle_WebUi => Loc.Get(nameof(Subtitle_WebUi));

    /// <summary>Starting HTTP, IPP, and mDNS services...</summary>
    public static string Starting_Services => Loc.Get(nameof(Starting_Services));

    /// <summary>Stopped.</summary>
    public static string Footer_Stopped => Loc.Get(nameof(Footer_Stopped));

    /// <summary>Running: {0}.</summary>
    public static string Footer_Running => Loc.Get(nameof(Footer_Running));

    /// <summary>Running.</summary>
    public static string Footer_RunningBare => Loc.Get(nameof(Footer_RunningBare));

    /// <summary>CUPS service unavailable. Check diagnostics banner above.</summary>
    public static string Footer_CupsUnavailable => Loc.Get(nameof(Footer_CupsUnavailable));

    /// <summary>Error: server stopped.</summary>
    public static string Footer_Error => Loc.Get(nameof(Footer_Error));

    /// <summary>Sharing 1 printer</summary>
    public static string Footer_Sharing_One => Loc.Get(nameof(Footer_Sharing_One));

    /// <summary>Sharing {0} printers</summary>
    public static string Footer_Sharing_Other => Loc.Get(nameof(Footer_Sharing_Other));

    /// <summary>IPP :{0}</summary>
    public static string Footer_Ipp => Loc.Get(nameof(Footer_Ipp));

    /// <summary>Web UI :{0}</summary>
    public static string Footer_WebUi => Loc.Get(nameof(Footer_WebUi));

    /// <summary>Active</summary>
    public static string Footer_Active => Loc.Get(nameof(Footer_Active));

    /// <summary>Update available: v{0}</summary>
    public static string Footer_UpdateAvailable => Loc.Get(nameof(Footer_UpdateAvailable));

    /// <summary>, </summary>
    public static string List_Separator => Loc.Get(nameof(List_Separator));

    /// <summary>Notice</summary>
    public static string Alert_NoticeTitle => Loc.Get(nameof(Alert_NoticeTitle));

    /// <summary>CUPS Print Service Required</summary>
    public static string Alert_CupsTitle => Loc.Get(nameof(Alert_CupsTitle));

    /// <summary>Startup Error</summary>
    public static string Alert_StartupErrorTitle => Loc.Get(nameof(Alert_StartupErrorTitle));

    /// <summary>Network &amp; Firewall Notes</summary>
    public static string Alert_NetworkTitle => Loc.Get(nameof(Alert_NetworkTitle));

    /// <summary>Custom PIN must be 4-8 characters. Use 4-8 characters, or clear the field to auto-generate a 6-digit PIN.</summary>
    public static string Alert_CustomPinInvalid => Loc.Get(nameof(Alert_CustomPinInvalid));

    /// <summary>Port must be a number from 1 to 65535.</summary>
    public static string Alert_PortInvalid => Loc.Get(nameof(Alert_PortInvalid));

    /// <summary>Could not open system browser for {0}.</summary>
    public static string Alert_OpenBrowserFailed => Loc.Get(nameof(Alert_OpenBrowserFailed));

    /// <summary>Apply</summary>
    public static string Action_ApplyRestart => Loc.Get(nameof(Action_ApplyRestart));

    /// <summary>Open Web UI</summary>
    public static string Action_OpenWebUi => Loc.Get(nameof(Action_OpenWebUi));

    /// <summary>Copy Fix</summary>
    public static string Action_CopyFix => Loc.Get(nameof(Action_CopyFix));

    /// <summary>Retry</summary>
    public static string Action_Retry => Loc.Get(nameof(Action_Retry));

    /// <summary>Refresh</summary>
    public static string Action_Refresh => Loc.Get(nameof(Action_Refresh));

    /// <summary>Copy URL</summary>
    public static string Action_CopyUrl => Loc.Get(nameof(Action_CopyUrl));

    /// <summary>Copy PIN</summary>
    public static string Action_CopyPin => Loc.Get(nameof(Action_CopyPin));

    /// <summary>Copy</summary>
    public static string Action_Copy => Loc.Get(nameof(Action_Copy));

    /// <summary>Copied</summary>
    public static string Action_Copied => Loc.Get(nameof(Action_Copied));

    /// <summary>About</summary>
    public static string Action_About => Loc.Get(nameof(Action_About));

    /// <summary>Close</summary>
    public static string Action_Close => Loc.Get(nameof(Action_Close));

    /// <summary>Download Update</summary>
    public static string Action_DownloadUpdate => Loc.Get(nameof(Action_DownloadUpdate));

    /// <summary>Download v{0}</summary>
    public static string Action_DownloadVersion => Loc.Get(nameof(Action_DownloadVersion));

    /// <summary>Check for Updates</summary>
    public static string Action_CheckUpdates => Loc.Get(nameof(Action_CheckUpdates));

    /// <summary>Guides</summary>
    public static string Action_Guides => Loc.Get(nameof(Action_Guides));

    /// <summary>Releases</summary>
    public static string Action_Releases => Loc.Get(nameof(Action_Releases));

    /// <summary>Require PIN</summary>
    public static string Option_RequirePin => Loc.Get(nameof(Option_RequirePin));

    /// <summary>Start sharing when Printman opens</summary>
    public static string Option_AutoStart => Loc.Get(nameof(Option_AutoStart));

    /// <summary>Start minimized to the tray</summary>
    public static string Option_StartMinimized => Loc.Get(nameof(Option_StartMinimized));

    /// <summary>Launch at login</summary>
    public static string Option_LaunchAtLogin => Loc.Get(nameof(Option_LaunchAtLogin));

    /// <summary>Open Printman when you sign in to this computer. It follows the Start minimized setting.</summary>
    public static string Help_LaunchAtLogin => Loc.Get(nameof(Help_LaunchAtLogin));

    /// <summary>Move Printman.app to Applications to turn on Launch at login.</summary>
    public static string Hint_LaunchAtLoginMoveToApplications => Loc.Get(nameof(Hint_LaunchAtLoginMoveToApplications));

    /// <summary>Could not change the login item. See the activity log.</summary>
    public static string Error_LaunchAtLoginFailed => Loc.Get(nameof(Error_LaunchAtLoginFailed));

    /// <summary>Login item change failed: {0}</summary>
    public static string Activity_LaunchAtLoginFailed => Loc.Get(nameof(Activity_LaunchAtLoginFailed));

    /// <summary>Port</summary>
    public static string Label_Port => Loc.Get(nameof(Label_Port));

    /// <summary>Host:</summary>
    public static string Label_Host => Loc.Get(nameof(Label_Host));

    /// <summary>Auto 6-digit</summary>
    public static string Placeholder_AutoPin => Loc.Get(nameof(Placeholder_AutoPin));

    /// <summary>PIN</summary>
    public static string Pin_Label => Loc.Get(nameof(Pin_Label));

    /// <summary>No PIN needed</summary>
    public static string Pin_OpenAccess => Loc.Get(nameof(Pin_OpenAccess));

    /// <summary>{0} (mDNS)</summary>
    public static string Shared_HostMdns => Loc.Get(nameof(Shared_HostMdns));

    /// <summary>No installed printers detected. Connect your printer and click Refresh.</summary>
    public static string Printers_None => Loc.Get(nameof(Printers_None));

    /// <summary>{0} (Default)</summary>
    public static string Printer_Default => Loc.Get(nameof(Printer_Default));

    /// <summary>Live Activity</summary>
    public static string Activity_Title => Loc.Get(nameof(Activity_Title));

    /// <summary>No print activity yet.</summary>
    public static string Activity_Empty => Loc.Get(nameof(Activity_Empty));

    /// <summary>Copy activity</summary>
    public static string Activity_Copy => Loc.Get(nameof(Activity_Copy));

    /// <summary>Clear activity</summary>
    public static string Activity_Clear => Loc.Get(nameof(Activity_Clear));

    /// <summary>Share a USB printer over Wi-Fi with AirPrint, Mopria or a browser.</summary>
    public static string About_Tagline => Loc.Get(nameof(About_Tagline));

    /// <summary>Created by</summary>
    public static string About_CreatedBy => Loc.Get(nameof(About_CreatedBy));

    /// <summary>Official Website</summary>
    public static string About_OfficialWebsite => Loc.Get(nameof(About_OfficialWebsite));

    /// <summary>Source Code</summary>
    public static string About_SourceCode => Loc.Get(nameof(About_SourceCode));

    /// <summary>Support Project</summary>
    public static string About_SupportProject => Loc.Get(nameof(About_SupportProject));

    /// <summary>Support Email</summary>
    public static string About_SupportEmail => Loc.Get(nameof(About_SupportEmail));

    /// <summary>© 2026 Eslam Hamouda. Released under the MIT License.</summary>
    public static string About_CopyrightLicense => Loc.Get(nameof(About_CopyrightLicense));

    /// <summary>Software updates</summary>
    public static string About_Updates => Loc.Get(nameof(About_Updates));

    /// <summary>Checking GitHub Releases for updates...</summary>
    public static string About_Checking => Loc.Get(nameof(About_Checking));

    /// <summary>Could not check updates right now (GitHub API rate limit).</summary>
    public static string Update_RateLimit => Loc.Get(nameof(Update_RateLimit));

    /// <summary>Could not check updates (HTTP {0}).</summary>
    public static string Update_HttpError => Loc.Get(nameof(Update_HttpError));

    /// <summary>Could not read release information from GitHub.</summary>
    public static string Update_ReleaseUnreadable => Loc.Get(nameof(Update_ReleaseUnreadable));

    /// <summary>Could not compare version v{0} with v{1}.</summary>
    public static string Update_CompareFailed => Loc.Get(nameof(Update_CompareFailed));

    /// <summary>Update available: v{0} (installed: v{1}).</summary>
    public static string Update_Available => Loc.Get(nameof(Update_Available));

    /// <summary>You are up to date (v{0}).</summary>
    public static string Update_UpToDate => Loc.Get(nameof(Update_UpToDate));

    /// <summary>Update check timed out.</summary>
    public static string Update_Timeout => Loc.Get(nameof(Update_Timeout));

    /// <summary>Could not check updates: {0}</summary>
    public static string Update_Failed => Loc.Get(nameof(Update_Failed));

    /// <summary>No printers are installed and the Web UI is disabled.</summary>
    public static string Error_NothingToShare => Loc.Get(nameof(Error_NothingToShare));

    /// <summary>Failed to start server.</summary>
    public static string Error_StartFailed => Loc.Get(nameof(Error_StartFailed));

    /// <summary>{0} (On macOS, port 5000 belongs to Control Center's AirPlay Receiver by default - use port 5050 or another port, or turn off AirPlay Receiver.)</summary>
    public static string Error_MacPort5000 => Loc.Get(nameof(Error_MacPort5000));

    /// <summary>Printman - Ready</summary>
    public static string Tray_ToolTipReady => Loc.Get(nameof(Tray_ToolTipReady));

    /// <summary>Printman - {0}</summary>
    public static string Tray_ToolTip => Loc.Get(nameof(Tray_ToolTip));

    /// <summary>Status: {0}</summary>
    public static string Tray_StatusFormat => Loc.Get(nameof(Tray_StatusFormat));

    /// <summary>Starting...</summary>
    public static string Tray_Starting => Loc.Get(nameof(Tray_Starting));

    /// <summary>Running</summary>
    public static string Tray_Running => Loc.Get(nameof(Tray_Running));

    /// <summary>CUPS Not Running</summary>
    public static string Tray_CupsNotRunning => Loc.Get(nameof(Tray_CupsNotRunning));

    /// <summary>Error</summary>
    public static string Tray_Error => Loc.Get(nameof(Tray_Error));

    /// <summary>Stopped</summary>
    public static string Tray_Stopped => Loc.Get(nameof(Tray_Stopped));

    /// <summary>1 printer shared</summary>
    public static string Tray_Shared_One => Loc.Get(nameof(Tray_Shared_One));

    /// <summary>{0} printers shared</summary>
    public static string Tray_Shared_Other => Loc.Get(nameof(Tray_Shared_Other));

    /// <summary>Web :{0}</summary>
    public static string Tray_Web => Loc.Get(nameof(Tray_Web));

    /// <summary>Open Printman</summary>
    public static string Tray_Open => Loc.Get(nameof(Tray_Open));

    /// <summary>Printers</summary>
    public static string Tray_Printers => Loc.Get(nameof(Tray_Printers));

    /// <summary>No printers detected</summary>
    public static string Tray_NoPrinters => Loc.Get(nameof(Tray_NoPrinters));

    /// <summary>Refresh Printers</summary>
    public static string Tray_RefreshPrinters => Loc.Get(nameof(Tray_RefreshPrinters));

    /// <summary>Copy Network URL</summary>
    public static string Tray_CopyNetworkUrl => Loc.Get(nameof(Tray_CopyNetworkUrl));

    /// <summary>Update Available (v{0})</summary>
    public static string Tray_UpdateAvailable => Loc.Get(nameof(Tray_UpdateAvailable));

    /// <summary>About Printman</summary>
    public static string Tray_About => Loc.Get(nameof(Tray_About));

    /// <summary>Quit Printman</summary>
    public static string Tray_Quit => Loc.Get(nameof(Tray_Quit));

    /// <summary>Apply changes and restart sharing</summary>
    public static string A11y_ApplyRestart => Loc.Get(nameof(A11y_ApplyRestart));

    /// <summary>Open Web UI in browser</summary>
    public static string A11y_OpenWebUi => Loc.Get(nameof(A11y_OpenWebUi));

    /// <summary>Copy fix command</summary>
    public static string A11y_CopyFix => Loc.Get(nameof(A11y_CopyFix));

    /// <summary>Native printing: share printers over AirPrint and Mopria</summary>
    public static string A11y_EnableSharing => Loc.Get(nameof(A11y_EnableSharing));

    /// <summary>Refresh printer list</summary>
    public static string A11y_RefreshPrinters => Loc.Get(nameof(A11y_RefreshPrinters));

    /// <summary>Browser printing: turn on the web page for printing</summary>
    public static string A11y_EnableWebUi => Loc.Get(nameof(A11y_EnableWebUi));

    /// <summary>Web UI port</summary>
    public static string A11y_WebPort => Loc.Get(nameof(A11y_WebPort));

    /// <summary>Custom PIN</summary>
    public static string A11y_CustomPin => Loc.Get(nameof(A11y_CustomPin));

    /// <summary>Start Printman hidden in the tray</summary>
    public static string A11y_StartMinimized => Loc.Get(nameof(A11y_StartMinimized));

    /// <summary>Launch at login: open Printman when you sign in</summary>
    public static string A11y_LaunchAtLogin => Loc.Get(nameof(A11y_LaunchAtLogin));

    /// <summary>Start sharing automatically when Printman opens</summary>
    public static string A11y_AutoStart => Loc.Get(nameof(A11y_AutoStart));

    /// <summary>Network address</summary>
    public static string A11y_NetworkAddress => Loc.Get(nameof(A11y_NetworkAddress));

    /// <summary>Copy network address</summary>
    public static string A11y_CopyNetworkAddress => Loc.Get(nameof(A11y_CopyNetworkAddress));

    /// <summary>Printer host address</summary>
    public static string A11y_HostAddress => Loc.Get(nameof(A11y_HostAddress));

    /// <summary>Open Printman website</summary>
    public static string A11y_OpenWebsite => Loc.Get(nameof(A11y_OpenWebsite));

    /// <summary>Download update</summary>
    public static string A11y_DownloadUpdate => Loc.Get(nameof(A11y_DownloadUpdate));

    /// <summary>Check for updates</summary>
    public static string A11y_CheckUpdates => Loc.Get(nameof(A11y_CheckUpdates));

    /// <summary>Open author website</summary>
    public static string A11y_OpenAuthor => Loc.Get(nameof(A11y_OpenAuthor));

    /// <summary>Open guides</summary>
    public static string A11y_OpenGuides => Loc.Get(nameof(A11y_OpenGuides));

    /// <summary>Open source code on GitHub</summary>
    public static string A11y_OpenGitHub => Loc.Get(nameof(A11y_OpenGitHub));

    /// <summary>Open releases page</summary>
    public static string A11y_OpenReleases => Loc.Get(nameof(A11y_OpenReleases));

    /// <summary>Support the project</summary>
    public static string A11y_Sponsor => Loc.Get(nameof(A11y_Sponsor));

    /// <summary>Email support</summary>
    public static string A11y_EmailSupport => Loc.Get(nameof(A11y_EmailSupport));

    /// <summary>Copy support email address</summary>
    public static string A11y_CopySupportEmail => Loc.Get(nameof(A11y_CopySupportEmail));

    /// <summary>Update available</summary>
    public static string A11y_UpdateAvailable => Loc.Get(nameof(A11y_UpdateAvailable));

    /// <summary>Share printer {0}</summary>
    public static string A11y_SharePrinter => Loc.Get(nameof(A11y_SharePrinter));

    /// <summary>Copy network address for {0}</summary>
    public static string A11y_CopyAddressFor => Loc.Get(nameof(A11y_CopyAddressFor));

    /// <summary>Network address of {0}</summary>
    public static string A11y_AddressOf => Loc.Get(nameof(A11y_AddressOf));

    /// <summary>Copy activity log</summary>
    public static string A11y_ActivityCopy => Loc.Get(nameof(A11y_ActivityCopy));

    /// <summary>Clear activity log</summary>
    public static string A11y_ActivityClear => Loc.Get(nameof(A11y_ActivityClear));

    /// <summary>Native Wireless Printing</summary>
    public static string Lane_NativeTitle => Loc.Get(nameof(Lane_NativeTitle));

    /// <summary>Choose which printers appear in the Print menu on nearby devices.</summary>
    public static string Lane_NativeHelp => Loc.Get(nameof(Lane_NativeHelp));

    /// <summary>iPhone, iPad, Mac, Android, ChromeOS</summary>
    public static string Lane_NativeDevices => Loc.Get(nameof(Lane_NativeDevices));

    /// <summary>Web Browser Printing</summary>
    public static string Lane_WebTitle => Loc.Get(nameof(Lane_WebTitle));

    /// <summary>On the same Wi-Fi, scan the code or enter the address to print a file.</summary>
    public static string Lane_WebHelp => Loc.Get(nameof(Lane_WebHelp));

    /// <summary>On</summary>
    public static string Lane_On => Loc.Get(nameof(Lane_On));

    /// <summary>Off</summary>
    public static string Lane_Off => Loc.Get(nameof(Lane_Off));

    /// <summary>Native live</summary>
    public static string Chip_NativeLive => Loc.Get(nameof(Chip_NativeLive));

    /// <summary>Native ready</summary>
    public static string Chip_NativeReady => Loc.Get(nameof(Chip_NativeReady));

    /// <summary>Native off</summary>
    public static string Chip_NativeOff => Loc.Get(nameof(Chip_NativeOff));

    /// <summary>Browser live</summary>
    public static string Chip_WebLive => Loc.Get(nameof(Chip_WebLive));

    /// <summary>Browser ready</summary>
    public static string Chip_WebReady => Loc.Get(nameof(Chip_WebReady));

    /// <summary>Browser off</summary>
    public static string Chip_WebOff => Loc.Get(nameof(Chip_WebOff));

    /// <summary>Not shared</summary>
    public static string Printer_TagNotShared => Loc.Get(nameof(Printer_TagNotShared));

    /// <summary>Will be shared</summary>
    public static string Printer_TagWillShare => Loc.Get(nameof(Printer_TagWillShare));

    /// <summary>{0} of {1} shared</summary>
    public static string Printer_Summary => Loc.Get(nameof(Printer_Summary));

    /// <summary>Default printer</summary>
    public static string Printer_DefaultNote => Loc.Get(nameof(Printer_DefaultNote));

    /// <summary>Start sharing to get the address and the QR code.</summary>
    public static string Web_NotRunning => Loc.Get(nameof(Web_NotRunning));

    /// <summary>Browser printing is off.</summary>
    public static string Web_LaneOff => Loc.Get(nameof(Web_LaneOff));

    /// <summary>Turn on native printing or browser printing to start sharing.</summary>
    public static string Subtitle_NoLane => Loc.Get(nameof(Subtitle_NoLane));

    /// <summary>1 printer</summary>
    public static string Shared_Count_One => Loc.Get(nameof(Shared_Count_One));

    /// <summary>{0} printers</summary>
    public static string Shared_Count_Other => Loc.Get(nameof(Shared_Count_Other));

    /// <summary>Shared</summary>
    public static string Printer_TagShared => Loc.Get(nameof(Printer_TagShared));

    /// <summary>Open in browser</summary>
    public static string Action_OpenInBrowser => Loc.Get(nameof(Action_OpenInBrowser));

    /// <summary>Open network address in browser</summary>
    public static string A11y_OpenNetworkAddress => Loc.Get(nameof(A11y_OpenNetworkAddress));

    /// <summary>Minimize to the system tray</summary>
    public static string Option_MinimizeToTray => Loc.Get(nameof(Option_MinimizeToTray));

    /// <summary>Minimize to the system tray: closing the window keeps Printman running in the tray</summary>
    public static string A11y_MinimizeToTray => Loc.Get(nameof(A11y_MinimizeToTray));
}
