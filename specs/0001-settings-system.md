---
id: 0001-settings-system
title: Settings system (v2.4.0, v2.5.0, and v2.6.0)
status: in-progress
issue: "#23"
owner: EslaMx7
releases:
  - "2.4.0"
  - "2.5.0"
  - "2.6.0"
created: 2026-11-30
---

# Settings System

## Problem

Printman Desktop stores nine loose settings in `desktop.json` (`src/Printman.Desktop/Services/DesktopSettings.cs`).
Settings save in four places with no shared model.
Issue #23 asks for two features. Start the app minimized to the tray. Force all printers to print black and white.
The owner approved a broader settings system for these features and for future growth.

## Goals

- Move settings into Core as one `SettingsService` that the desktop UI, tray, CLI, and print policy share.
- Ship a sectioned, versioned `settings.json` with atomic writes and a safe migration from `desktop.json`.
- Show grouped settings cards inline on the main window with instant save.
- Add start minimized and force black and white in v2.4.0.
- Add launch at login in v2.5.0 (issue #37). Add a hidden Experimental group in v2.6.0.

## Non-Goals

Not in scope for this spec. A machine policy layer for admin lock. Per-printer policy UI. Default printer. Default copies, duplex, and paper. Theme. Notification settings. Settings import and export.

## Decisions

| # | Area | Decision |
|---|------|----------|
| 1 | Feature flags | One registry in code. Each flag has id, default, description, and `removeBy` version. A unit test fails when the app version passes a flag's `removeBy`. Flags live in the `features` section. A hidden Experimental tab opens with `--experimental` or 5 clicks on the version in About (v2.6.0). |
| 2 | Schema v2 | New file `settings.json` in the same folder as `desktop.json`. Windows uses `%APPDATA%\Printman`. Other systems use `$XDG_CONFIG_HOME/printman` or `~/.config/printman`. Sections are `general`, `printing`, `sharing`, `webUi`, `features`, plus `schemaVersion: 2`. On first run, migrate `desktop.json` once. Never modify or delete it. Keep the macOS port 5000 to 5050 migration. |
| 3 | Store hardening | Atomic write. Write a temp file, then replace the target. Rename a corrupt file to `settings.json.corrupt-<timestamp>` and load defaults. No silent loss. Layered loader: defaults then user file, with a reserved slot for a machine policy layer (admin lock later, not v1). |
| 4 | Settings service | Move settings code to Core (`src/Printman`) as `SettingsService` with `Current`, `Update(Action<...>)`, and a `Changed` event. The desktop UI, tray, and print policy react to `Changed`. Replace the four direct `DesktopSettingsStore.Save` call sites. Keep zero new NuGet packages. Use System.Text.Json source generation. |
| 5 | Print policy | Global default plus per-printer overrides keyed by printer name. The v1 UI shows the global switch only. |
| 6 | Force black and white | Register an `IPrintService` decorator in `Program.ConfigureServices`. It reads the policy on every job (no restart). It converts `Default` and `Color` to `Monochrome`. IPP advertises only `auto, monochrome` and `color-supported=false`. DNS-SD TXT sets `Color=F`. The web UI exposes `forceMonochrome` through an auth-gated `GET /api/settings`. The color menu shows black and white, disabled, with a note. The CLI loads the same settings and warns when the policy overrides `--color`. |
| 7 | Settings UI | Settings show inline on the main window in a column beside the dashboard, as two print lanes (Native printing and Browser printing) plus a slim General card, and a hidden Experimental group (v2.6.0). There is no Settings window, page, or toggle, and no tray Settings item. Changes save instantly. Only server-affecting settings show a "Restart sharing to apply" bar. Every control has an AutomationId and a Strings.resx key. |
| 8 | Start minimized | General group checkbox, default unchecked. `--minimized` CLI flag for the desktop app. macOS hides the window and keeps the Dock icon. Linux shows the window when no tray host exists (D-Bus `org.kde.StatusNotifierWatcher` missing). The one-time tray notice was dropped by the owner on 2026-11-30. A second launch shows the running window instead. |
| 9 | Launch at login (v2.5.0) | General group checkbox. Windows uses a HKCU Run key. macOS uses a LaunchAgent plist in `~/Library/LaunchAgents` (the app is unsigned, so no SMAppService). Linux uses an XDG autostart `.desktop` file. The checkbox reflects the real OS entry on load. Details in T6 (decided 2026-12-08, issue #37). |
| 10 | Releases | v2.4.0 ships T1 to T4. v2.5.0 ships launch at login only. v2.6.0 ships the Experimental group. Each release adds a CHANGELOG section. The owner pushes to `release` by hand. |
| 11 | Roadmap | Future work, not in scope. Admin lock policy file. Per-printer policy UI. Default printer. Default copies, duplex, and paper. Theme. Notification settings. Settings import and export. |

## Architecture

### Schema v2 example

```json
{
  "schemaVersion": 2,
  "general": {
    "startMinimized": false,
    "minimizeToTray": true,
    "launchAtLogin": false,
    "autoStartServer": false
  },
  "printing": {
    "forceMonochrome": false,
    "printerOverrides": {}
  },
  "sharing": {
    "enabled": true,
    "shareAllPrinters": false,
    "selectedPrinters": [],
    "keepCache": false
  },
  "webUi": {
    "enabled": true,
    "port": 5000,
    "requirePin": true,
    "pin": null
  },
  "features": {}
}
```

The `port` default is 5000. macOS writes 5050 for the existing AirPlay Receiver reason.
Migration maps the nine `DesktopSettings` fields into these sections and adds the two new keys.
The macOS port fix in `DesktopSettingsStore.Load` (`DesktopSettings.cs:78-81`) is preserved on first migration.

`keepCache` is a server option (`ServerOptions.cs:19`, `DesktopServerManager.cs:179`), not a web UI option. It maps to `sharing.keepCache`. It has no UI control in v1.
`AutoStartServer` already has a UI control today (`MainWindow.axaml:229`, the `AutoStartCheckBox`). That checkbox moves to the General group as Auto-start sharing.

### Layering

The loader reads in order. Machine policy (reserved, not v1). User file `settings.json`. Built-in defaults.
`SettingsService.Current` returns the merged result. `Update` mutates, runs atomic save, and raises `Changed`.

### SettingsService sketch

```csharp
public sealed class SettingsService
{
    public Settings Current { get; }
    public void Update(Action<Settings> mutate);
    public event Action? Changed;
}
```

The desktop UI, the tray, and the print policy subscribe to `Changed`.
The four save sites become `Update(...)` calls. The sites are `App.axaml.cs:175`, `App.axaml.cs:293`, `MainWindow.axaml.cs:225`, and `MainWindow.axaml.cs:497`.

### Print policy decorator

```csharp
public sealed class MonochromePrintService : IPrintService
{
    private readonly IPrintService _inner;
    private readonly SettingsService _settings;

    public Task<PrintJobResult> PrintAsync(PrintJobRequest request, ...)
    {
        if (_settings.Current.Printing.ForceMonochrome)
        {
            request = request with { ColorMode = PrintColorMode.Monochrome };
        }
        return _inner.PrintAsync(request, ...);
    }
}
```

`PrintJobRequest` is a plain class today (`PrintJobRequest.cs:3`), so `request with { ... }` does not compile. Change it to `public record class PrintJobRequest`. No code or test relies on its reference identity or value equality. This is the least risky fix and is idiomatic for a pure DTO. Then `request with { ... }` copies the request and sets `ColorMode` to `Monochrome`.
Register the decorator around the platform `IPrintService` in `Program.ConfigureServices` (`Program.cs:83-95`).
The same composition runs in the desktop via `DesktopServerManager.cs:61` and `DesktopServerManager.cs:129`.

### Override precedence

Two kinds of settings resolve in two ways.

Preferences, for example `--minimized` and `--experimental`, resolve as CLI flag, then saved user setting, then default.

Policies, the `printing.*` section, resolve as future machine policy, then saved user policy, then per-job request, then default. A per-job request is the CLI `--color`, a web UI job, or IPP job attributes. A per-job request never beats an active policy.

### Force monochrome surface

- IPP. `IppPrinterAttributeBuilder.cs:113-115` writes color defaults. Force mode builds `print-color-mode-supported` with only `auto, monochrome` and sets `color-supported=false`.
- DNS-SD. `IppDnsSdServiceFactory.cs:37` writes `Color=T` or `Color=F`. Force mode writes `Color=F`.
- Web UI. The embedded color menu (`src/Printman/Server/Web/index.html`) shows black and white, disabled, with the note "Black and white printing is on in Printman settings." A new auth-gated `GET /api/settings` returns `forceMonochrome`.
- CLI. `CliHandler.cs:174` calls `_printService.PrintAsync`. Force mode overrides `--color` and prints a warning. `InteractiveWizard` loads the same settings.

## UI group map

The group ids are `settings.group.native`, `settings.group.web`, and `settings.group.general`. "Share all printers" was retired in T2c. The `sharing.shareAllPrinters` key stays in the file so old files load. `SettingsService.MigrateShareAll` turns it into an explicit `sharing.selectedPrinters` list once.


| Group | Control | Label | Default | AutomationId | Section key |
|-----|---------|-------|---------|--------------|-------------|
| General | CheckBox | Print in black and white only | off | `settings.printing.force-monochrome` | `printing.forceMonochrome` |
| General | CheckBox | Minimize to the system tray | on (missing field loads as on) | `settings.general.minimize-to-tray` | `general.minimizeToTray` |
| General | CheckBox | Start minimized to the tray | off | `settings.general.start-minimized` | `general.startMinimized` |
| General | CheckBox | Launch at login (v2.5.0) | off | `settings.general.launch-at-login` | `general.launchAtLogin` |
| General | CheckBox | Start sharing when Printman opens | off | `settings.general.auto-start` | `general.autoStartServer` |
| Native printing | Switch | Native printing (AirPrint and Mopria) | on | `settings.sharing.enabled` | `sharing.enabled` |
| Native printing | CheckBox (each) | Printer name | default printer | `settings.sharing.printer.<slug>` | `sharing.selectedPrinters` |
| Native printing | Button | Refresh | n/a | `settings.sharing.refresh` | n/a |
| Browser printing | Switch | Browser printing (turns QR, address, port, PIN on or off) | on | `settings.web-ui.enabled` | `webUi.enabled` |
| Browser printing | TextBox | Port | 5000 (5050 macOS) | `settings.web-ui.port` | `webUi.port` |
| Browser printing | CheckBox | Require PIN | on | `settings.web-ui.require-pin` | `webUi.requirePin` |
| Browser printing | TextBox | PIN | empty | `settings.web-ui.pin` | `webUi.pin` |
| Experimental | CheckBox (each) | Flag name (v2.6.0) | flag default | `settings.experimental.flag.<id>` | `features.<id>` |
| Any | Banner | Restart sharing to apply | n/a | `settings.restart-bar` | n/a |

The new IDs follow the `window.purpose` convention in `src/Printman.Desktop/Views/AutomationIds.cs`.
The labels follow the `Area_Key` style in `src/Printman.Desktop/Resources/Strings.resx`.

## Per-OS behavior

| OS | Start minimized | Launch at login |
|----|-----------------|-----------------|
| Windows | Hide the window. Keep the tray icon. | HKCU Run key. |
| macOS | Hide the window. Keep the Dock icon. | LaunchAgent plist in `~/Library/LaunchAgents`. No SMAppService because the app is unsigned. |
| Linux | Hide only when a tray host exists (D-Bus watcher). Otherwise show the window. | XDG autostart `.desktop` file. |

The one-time tray notice was dropped by the owner on 2026-11-30. A second launch shows the running window instead.

### Second launch

The single-instance mutex makes a second launch exit. Before it exits, it tells the running instance to show the main window. Any second launch does this, with or without `--minimized`. This keeps a hidden start reachable when Windows 11 hides a new tray icon in the overflow flyout or a Linux desktop has no tray.

| OS | Channel |
|----|---------|
| Windows | Named event `Printman.Desktop.Show`, limited to the current user and session. The first instance waits on a background thread and posts the show to the UI thread. |
| Linux | Unix domain socket `printman-desktop.sock` in `$XDG_RUNTIME_DIR`. Without it, use a user-only (0700) folder in the temp path. The first instance accepts on a background task. A connection is the signal. |
| macOS | LaunchServices already sends Reopen to the running app. The Unix socket channel also runs, so a launch from the shell shows the window too. |

The first instance reserves the channel in `Main`, so an early second launch is not lost. It removes a stale socket file at start and deletes its own socket on exit. It never takes over a socket that a live process owns.

The Linux tray host check needs a watcher that owns `org.kde.StatusNotifierWatcher` and reports `IsStatusNotifierHostRegistered` as true. It runs off the UI thread. The window stays hidden until the check ends, and the server start does not wait for it.

## Risks

- The IPP and DNS-SD surface must stay honest. A forced monochrome printer must not offer `color` or `Color=T`.
- A corrupt file that gets renamed still means a settings loss for that run. The quarantine makes the loss visible instead of silent.
- Atomic write on a read-only directory must not crash. Fall back to a logged error.
- Launch at login on unsigned macOS may need the user to allow the LaunchAgent. No SMAppService is available unsigned.

## Test strategy

- `SettingsService`. Load defaults. Migrate `desktop.json` once. Atomic write uses temp then replace. Corrupt file renames and loads defaults. `removeBy` test fails after the app version passes the flag's version.
- Decorator. `Default` and `Color` become `Monochrome`. Explicit `Monochrome` stays. Off means no change.
- IPP. `color-supported=false` and `print-color-mode-supported` excludes `color` when forced.
- DNS-SD. `Color=F` when forced.
- Web UI. `GET /api/settings` is auth-gated and returns `forceMonochrome`.
- CLI. A warning prints when `--color` is overridden.
- Desktop UI. AutomationIds and Strings.resx keys are asserted. Mirror the existing LocalizationTests and UI tests.

## Roadmap

Estimates total about 38 hours (T1 6, T2 8, T3 4, T4 8, T5 2, T6 4, T7 4, T8 2). This is up from the first 17 to 23 hour guess. The window move and the policy surface are larger.

- v2.4.0. T1 to T4.
- v2.5.0. T6 and T8.
- v2.6.0. T7 and its own release prep.
- Later. Admin lock. Per-printer policy UI. Default printer. Copies, duplex, paper. Theme. Notifications. Import and export.

## Task checklist

### T0. Spec and design gate

- Goal: Write this spec. Write the design mockups. Approve both.
- Branch: `feat/settings-spec`
- Dependencies: none
- Estimate: 1 hour

- [x] Write `specs/0001-settings-system.md` and `specs/README.md`
- [x] Add F-007 to F-012 to `.factory/features.json`
- [x] Add the Settings system section to the app-factory spec and design docs
- [x] Add the compound rule to `registry/rules.yml` and pass `factory doctor`
- [x] Owner approves spec.md and design.md

Result: PR #24, merge commit 04910f5.

### T1. Settings foundation

- Goal: Add `SettingsService`, schema v2, migration, atomic write, quarantine, and the feature flag registry in Core.
- Branch: `feat/settings-foundation`
- Dependencies: T0
- Estimate: 6 hours

- [x] Add the sectioned `Settings` model with `schemaVersion: 2`
- [x] Add `SettingsService` with `Current`, `Update`, and `Changed`
- [x] Add config path resolution for all three OS families
- [x] Add one-time `desktop.json` migration that never deletes the old file
- [x] Add atomic write and corrupt file quarantine
- [x] Add the feature flag registry with `removeBy`
- [x] Register the service in DI and replace the four save sites
- [x] Unit tests pass and coverage ratchet holds

Acceptance: `./scripts/verify.sh` exits 0. No new NuGet packages. System.Text.Json source generation only.
Tests: loader, migration, atomic write, quarantine, `removeBy` gate.

Result: PR #25, merge commit 2cba04f.

### T2. Settings window and tab move (superseded by T2b)

- Goal: Add the tabbed Settings window. Move the sharing and web UI controls out of the main window.
- Branch: `feat/settings-window`
- Dependencies: T1
- Estimate: 8 hours

- [x] Add the Settings window with General, Printing, Sharing, and Web UI tabs
- [x] Move existing controls into the new tabs and update AutomationIds
- [x] Add instant save on every change
- [x] Add the "Restart sharing to apply" bar for server-affecting settings only
- [x] Add `Strings.resx` keys and follow the Loc patterns
- [x] Main window shows an Open Settings button and status plus quick actions

Acceptance: Controls save instantly. The restart bar shows only for the server-affecting set.
Tests: AutomationId and catalog parity tests pass. UI tests open each tab.

Result: PR #26, merge commit d16cf24.

### T2b. Settings inline on the main window

- Goal: Retire the Settings window and any settings page. Show the settings on the main window all the time.
- Branches: `feat/settings-in-main-window`, then `feat/settings-inline-dashboard`
- Dependencies: T2
- Reason: The owner does not want a second window, and there are too few options for a page.

- [x] Replace `SettingsWindow` with controls on the main window
- [x] Remove the footer Settings toggle and the tray Settings item (the tray Open item shows the window)
- [x] Keep the settings service, schema, restart bar, and AutomationIds
- [x] Commit a pending port and PIN when the main window hides

Acceptance: Settings show on launch with no click. No second window opens. Every setting keeps its behavior.

### T2c. Two print lanes

- Goal: Show native printing and browser printing as two lanes with their own switch and accent color (the owner approved layout Option A).
- Branch: `feat/two-lane-main-window`
- Dependencies: T2b

- [x] Native printing lane on the left (50 percent after T2d): one switch, device hint, one printer checklist with status tags ("Not shared", "Will be shared", "Shared"), the IPP address for each shared printer, a count, and Refresh
- [x] Browser printing lane on the right: one switch for the QR card, address, port, and PIN together
- [x] General card under the browser lane: black and white only, start minimized, start sharing when Printman opens. The Printing group is gone
- [x] Header chips (Native live, ready, or off. Browser live, ready, or off). Start Sharing is disabled with a hint when both lanes are off
- [x] Remove "Share all printers" and migrate the flag once (`SettingsService.MigrateShareAll`)
- [x] Lane accent colors (native blue, browser green) in `Themes/AppTheme.axaml` for Light and Dark with a contrast test
- [x] Default window 1300 by 780, minimum 1120 by 760 (T2e raised both). The page scrolls only in a smaller window

Acceptance: Both lanes show on launch. The web switch greys out the QR, address, port, and PIN together. A saved "Share all" file ticks every installed printer once.
Tests: lane UI tests, web switch test, migration tests (Core and desktop), theme tests, AutomationId tests. `ScreenshotTests` renders PNGs when `PRINTMAN_SHOTS_DIR` is set.

### T2d. Two-lane polish (round 4)

- Goal: Apply the owner feedback after testing T2c on real devices.
- Branch: `feat/two-lane-polish`
- Dependencies: T2c

- [x] Native lane title is "Native Wireless Printing". The two lanes split the width 50 and 50
- [x] Printer rows: a copy icon right after the IPP address, a status column aligned in every row. A shared and running printer shows a green dot and "Shared". Other states show "Will be shared" and "Not shared"
- [x] Browser lane: QR on the left, then Port, Require PIN, and the PIN box in one row. The address row spans the lane: address box, "Copy URL" icon, "Open in browser" icon (`main.lan-url.open`)
- [x] PIN status is quiet inline text: lock icon, "PIN 482913", small copy icon. With no PIN it shows an open lock and "No PIN needed"
- [x] One icon set (`Themes/Icons.axaml`): 16 pixel glyphs, 32 pixel hit targets, tooltips, AutomationIds
- [x] General card sits at the bottom, full width, just above the footer, as one slim row
- [x] Activity band has a fixed height and its own scroll. The lanes take the extra height and the printer list scrolls inside its lane. Minimum window is 1120 by 760
- [x] New setting "Minimize to the system tray" (`general.minimizeToTray`, default on, a missing field loads as on, no schema bump). On: closing the window hides it to the tray. Off: closing the window quits the app, and minimize is a normal taskbar minimize. The footer no longer explains tray behavior
- [x] Fix: "Start minimized to the tray" had no effect on Windows. Root cause: `App` assigned `desktop.MainWindow`, and Avalonia shows that window when the app finishes starting, so the hidden start opened it anyway. `StartupVisibility.AttachMainWindow` now leaves it unassigned on a hidden start (the app uses `ShutdownMode.OnExplicitShutdown`)

Acceptance: The layout holds at 1300 by 780, 1120 by 760, and 1300 by 1100 (screenshots). A hidden start never shows the window.
Tests: layout tests (50/50, General at the bottom, fixed Activity height), icon and AutomationId tests, printer alignment test, minimize-to-tray tests (UI and Core), start-minimized regression tests (`StartMinimizedTests`).

### T2e. Final polish (round 5)

- Goal: Fit the window on real screens and finish the lane layout.
- Branch: `feat/main-window-final-polish`
- Dependencies: T2d

- [x] Default window 1380 by 940, minimum 1200 by 900. No scroll at both sizes (tests). The page still scrolls below the minimum
- [x] Startup clamp: `WindowSizing.Fit` (pure, tested) limits the size to the screen working area minus 24 pixels, lowers the minimum when the screen is small, and centers the window. `MainWindow.OnOpened` applies it once
- [x] Browser lane: title "Browser Printing". A 200 pixel QR code centered on top. One centered row with Port, Require PIN, the PIN box, and the PIN status. The address row is last
- [x] Live Activity Copy and Clear are icon buttons with tooltips "Copy activity" and "Clear activity". AutomationIds `main.activity.copy` and `main.activity.clear` stay

Acceptance: At 1380 by 940 and 1200 by 900 the footer shows with no scroll. On a 1366 by 728 working area the window opens at 1342 by 704.
Tests: `WindowSizingTests`, size and layout tests in `MainWindowSettingsUiTests`, activity icon test.

### T3. Start minimized

- Goal: Add the start minimized checkbox and the `--minimized` flag.
- Branch: `feat/settings-start-minimized`
- Dependencies: T1
- Estimate: 4 hours

- [x] Add the General group checkbox and the `--minimized` CLI flag
- [x] Hide the window on start per platform rules
- [x] Drop the one-time tray notice (owner decision, 2026-11-30)
- [x] Add the Linux tray host check
- [x] Commit a valid pending port and PIN when the Settings section closes or the main window hides (T2 review carry-over)

Acceptance: The window hides on all three platforms. Linux falls back to a visible window with no tray host.
Tests: platform behavior unit tests. UI tests cover the hidden start, the second launch signal, and the tray fallback.

Result: PR #28, merge commit 0fb2ee8.

### T4. Force black and white

- Goal: Add the print policy decorator and the honest IPP, DNS-SD, web UI, and CLI surface.
- Branch: `feat/settings-force-monochrome`
- Dependencies: T1
- Estimate: 8 hours

- [x] Change `PrintJobRequest` to a record class so `request with { ... }` compiles
- [x] Add the `IPrintService` decorator in `Program.ConfigureServices`
- [x] Convert `Default` and `Color` to `Monochrome` on every job with no restart
- [x] Gate IPP color attributes on the policy
- [x] Set DNS-SD `Color=F` on the policy
- [x] Add auth-gated `GET /api/settings` with `forceMonochrome`
- [x] Disable the web color menu with the note
- [x] Warn in the CLI and InteractiveWizard when `--color` is overridden
- [x] Add the Force black and white checkbox to the Printing group

Acceptance: Forced printers never offer color. Saved policy applies immediately. No restart.
Tests: decorator, IPP attributes, DNS-SD TXT, web endpoint, CLI warning.

Notes from the build:

- The decorator is `MonochromePolicyPrintService` (`src/Printman/Services/MonochromePolicyPrintService.cs`). Every `IPrintService` consumer resolves it through DI: the CLI, `InteractiveWizard`, `PrintJobPipeline` (web UI and IPP).
- v1 resolves the global flag only. `printing.printerOverrides` is stored but not read. A later task can add a per-printer rule and must document it here.
- The IPP printer attributes read the policy on every request. The DNS-SD TXT records are built once when sharing starts. A policy change shows in IPP at once and in Bonjour (`Color=F`) after a sharing restart. So the Force black and white checkbox shows the "Restart sharing to apply" bar while sharing runs. Job enforcement stays live.
- `InteractiveWizard` has no color prompt, so it never asks for color and has nothing to override. Its jobs still go through the decorator.

Result: PR #27, merge commit 161e6fc.

### T5. v2.4.0 release prep

- Goal: Write the v2.4.0 CHANGELOG section. Run the full checks. The owner pushes `release`. Then reply to #23.
- Branch: `feat/settings-v2.4.0`
- Dependencies: T2, T3, T4
- Estimate: 2 hours plus owner

- [x] Write the `## [2.4.0]` CHANGELOG section
- [x] Run `./scripts/verify.sh` and confirm green
- [ ] Owner pushes `release` and tags
- [ ] Reply to issue #23

Acceptance: Release workflow finds a `[2.4.0]` section. Owner merges by hand. Issue #23 answered.
Tests: verify.sh and the changelog gate.

Result: PR #29 (docs only). The owner still pushes `release` and replies to issue #23.

### T6. Launch at login

- Goal: Add the launch at login checkbox with real OS entries.
- Issue: #37 (`ready-for-agent`, the agent brief is the contract)
- Branch: `feat/settings-launch-at-login`
- Dependencies: T1
- Estimate: 4 hours

- [x] Add the HKCU Run key path on Windows
- [x] Add the LaunchAgent plist on macOS (unsigned, no SMAppService)
- [x] Add the XDG autostart `.desktop` file on Linux
- [x] Reflect the real OS entry state in the checkbox on load
- [x] Self-heal a stale path on each launch
- [x] Block the checkbox on macOS DMG and translocated paths
- [x] Revert the checkbox and show an inline error on a failed write

Decisions (owner, 2026-12-08):

1. Off by default. No first-run prompt.
2. The entry has no `--minimized` flag. A login launch follows the Start minimized setting.
3. Launch at login is independent from Auto-start sharing.
4. The OS state wins. A missing entry, or one disabled in OS tools (Task Manager `StartupApproved`, `Hidden=true` or `X-GNOME-Autostart-enabled=false`, macOS Login Items), shows off and syncs the setting to false.
5. Self-heal. Release binaries have versioned names. On each launch, an enabled entry with a different path is rewritten to the current executable or bundle. Self-heal never re-creates a missing or disabled entry.
6. macOS only: a DMG (`/Volumes/...`) or App Translocation path disables the checkbox with a "move to Applications" hint. The plist launches the bundle with `/usr/bin/open -a`.
7. A failed write reverts the checkbox, shows an inline error, logs it, and leaves the setting unchanged.
8. Tests use injected home roots and a registry wrapper, so they run on any OS. The owner does a real login test on each OS. No new CI jobs.

Acceptance: The checkbox matches the OS entry on load and toggles it correctly per platform.
Tests: per-platform entry read and write tests.

Notes from the build:

- The abstraction is `ILoginItemService` (`src/Printman.Desktop/Services/LoginItem/`). `GetState` returns `Missing`, `Enabled`, or `Disabled` plus the entry path. No implementation throws on a read. A failed write throws `LoginItemException`, which carries the OS message.
- Windows is `WindowsLoginItemService` over an injected `IRegistryStore`. The real store is `CurrentUserRegistryStore`. Task Manager's on/off choice is the `StartupApproved\Run` binary value. Enabling deletes that value so a stale "disabled" flag cannot keep the entry off.
- macOS is `MacLoginItemService` with an injected home root and launchctl reader. The label and plist name are `com.eslamx7.printman.desktop`, the bundle id from `Assets/Info.plist`. Disabled detection runs `launchctl print-disabled gui/<uid>` and is best effort. When launchctl does not answer, the entry counts as enabled. `Enable` also runs `launchctl enable gui/<uid>/<label>` to clear a stale disabled override (owner, 2026-12-08). Self-heal only rewrites enabled entries, so this never turns on an entry the user turned off.
- Linux is `LinuxLoginItemService` with an injected config root. `$XDG_CONFIG_HOME/autostart/printman-desktop.desktop` holds a quoted `Exec` line.
- `LoginItemSync.Apply` runs in `App` before the window reads the settings. It sets the saved value from the OS state and heals a stale enabled path.
- Both generated file formats are built by pure helpers (`MacLaunchAgent`, `LinuxAutostartEntry`) so the markup is asserted without touching the real OS.

Result: PR #39 (merged, 7e97ee9).

### T7. Feature flag UI (Experimental group)

- Goal: Add the hidden Experimental group and the `--experimental` flag plus the 5-click About unlock.
- Branch: `feat/settings-experimental`
- Dependencies: T1
- Estimate: 4 hours
- Release: v2.6.0 (moved from v2.5.0 by the owner on 2026-12-08)

- [ ] Add the `--experimental` CLI flag
- [ ] Add the 5-click version unlock in About (v2.6.0)
- [ ] Render the flags in an Experimental group with AutomationIds
- [ ] Persist flag overrides in the `features` section

Acceptance: The group is hidden unless unlocked. Flags toggle and persist.
Tests: group visibility, unlock behavior, flag persistence.

Result: TBD.

### T8. v2.5.0 release prep

- Goal: Write the v2.5.0 CHANGELOG section and run the full checks. The owner pushes `release`.
- Branch: `feat/settings-v2.5.0`
- Dependencies: T6
- Estimate: 2 hours plus owner

- [x] Write the `## [2.5.0]` CHANGELOG section
- [x] Run `./scripts/verify.sh` and confirm green
- [ ] Owner pushes `release` and tags

Acceptance: Release workflow finds a `[2.5.0]` section. Owner merges by hand.
Tests: verify.sh and the changelog gate.

Result: Verified on `main` (`./scripts/verify.sh` passed) and tested on `alpha-latest` (`2.5.0-alpha.1`). Ready for the owner to merge `main` into `release`.

### T9. Compound lesson

- Goal: Add the settings durability rule to `registry/rules.yml`.
- Branch: none (app-factory repo)
- Dependencies: T0
- Estimate: done in T0

- [x] Add the rule and pass `factory doctor`

Result: app-factory commit `988fc7c`.

## How agents work this checklist

- One task per PR to `main`. Each PR targets a branch named `feat/settings-<slug>`.
- Run `./scripts/verify.sh` before every push. A red check blocks the merge.
- Tick boxes in the same PR that delivers the work. Fill the `Result:` line with the PR link and the merge commit.
- Never start a task whose dependencies are open. Open tasks list their dependencies under each heading.
- Stop and ask the owner on any decision that is not in the decision log.
- Never push to `release`. Never merge a release PR. The owner merges release PRs by hand.
