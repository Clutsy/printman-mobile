# Changelog
All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

A rendered version of this file is available at [printman.eslamx.com/changelog](https://printman.eslamx.com/changelog).

## [Unreleased]

### Fixed
- The firewall notice now rechecks Windows after approval. A Refresh button appears when no rule can be added (#49).

### Changed
- The desktop window opens taller to fit five printers. Home now calls the browser page Web Browser Printing (#49).
- Desktop About now uses the Home design. A compact Windows Firewall notice can copy PowerShell commands or request administrator approval for missing private network rules (#47).
- Desktop opens on Home with sharing status and a full-width printer list. Use Web Browser Printing for browser access, QR codes, and PIN settings. Activity and Settings now have separate views (#45).
- Browser printing uses the Home colors in both themes. Wide screens show uploads and print settings side by side. The file picker supports keyboard activation (#45).

## [2.5.0] - 2026-12-08

### Added
- Printman Desktop: "Launch at login" in the General row, off by default. Windows writes an `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value with the quoted executable path. macOS writes a LaunchAgent in `~/Library/LaunchAgents` that opens the app bundle through LaunchServices. Linux writes an XDG autostart file in `$XDG_CONFIG_HOME/autostart`, default `~/.config/autostart`. The entry has no arguments, so a login launch follows the Start minimized setting (#37).
- Printman Desktop: the checkbox shows the real OS state when Printman opens. A missing entry, or one turned off in the OS tools (Task Manager, `Hidden=true` or `X-GNOME-Autostart-enabled=false`, disabled in launchd), shows off and turns the saved setting off (#37).
- Printman Desktop: after an update, an enabled login entry that points at the old path is rewritten to the current executable or bundle. A missing or turned-off entry is never re-created (#37).
- Printman Desktop: a failed login item write or delete reverts the checkbox, shows an inline error under it, writes the reason to the activity log, and leaves the saved setting unchanged (#37).
- Printman Desktop on macOS: when Printman runs from a mounted disk image or an App Translocation folder, the checkbox is disabled with a hint to move Printman.app to Applications first. No such guard exists on Windows or Linux (#37).

## [2.4.0] - 2026-12-03

### Added
- Printman Desktop: the main window shows two print lanes. "Native Wireless Printing" (AirPrint and Mopria) is on the left with one printer checklist. "Browser Printing" (web page and QR code) is on the right. Each lane has its own switch and accent color in Light and Dark themes, and the header shows a chip for each lane. There is no settings page and no second window (#23).
- Printman Desktop, Native Wireless Printing lane: a status for each printer ("Shared" with a green dot, "Will be shared", or "Not shared"), a copy icon next to each IPP address, and a Refresh button.
- Printman Desktop, Browser Printing lane: a 200 pixel QR code centered at the top. Under it, one row with Port, Require PIN, the PIN box, and the PIN status (lock icon, PIN, and copy icon, or "No PIN needed"). Under that, the address with a host menu, a copy icon, and an "Open in browser" icon.
- Printman Desktop: one General row at the bottom with four options: "Print in black and white only", "Minimize to the system tray", "Start minimized to the tray", and "Start sharing when Printman opens".
- Printman Desktop: "Minimize to the system tray" is on by default, and settings files without it load as on. On, closing the window hides it to the tray. Off, closing the window quits the app, and minimize is a normal taskbar minimize.
- Printman Desktop: start minimized to the tray. Use the General option or the `--minimized` flag for one launch. On Linux, the window stays visible when the desktop has no tray (#23).
- Printman Desktop: one icon set for copy, open, and clear buttons, with tooltips and screen reader names. The Live Activity log has "Copy activity" and "Clear activity" icon buttons.
- Printman Desktop: a second launch now shows the window of the running app instead of doing nothing.
- Force black and white printing. One switch in the General row makes every job print in black and white from the desktop app, the web UI, IPP clients (AirPrint and Mopria), and the CLI. IPP clients and Bonjour no longer advertise color. The web UI color menu shows black and white and is disabled. The CLI warns when the policy overrides `--color` (#23).
- Web UI: `GET /api/settings` returns the print policy (`forceMonochrome`). It needs the PIN when the PIN is on.
- Web UI: the activity log is selectable and has Copy and Clear buttons.

### Changed
- Settings now live in `settings.json` with a versioned schema. Printman Desktop migrates `desktop.json` once and never changes it, so older versions keep working (#23).
- Settings save instantly. The "Restart sharing to apply" bar shows only for changes that need it. Port and PIN save when you leave the box or press Enter, and wrong values show an inline error (#23).
- The default window is 1380 by 940 and the minimum is 1200 by 900, so the footer shows without a scroll. At startup the size is limited to the screen working area, and the window is centered. On a small screen the page scrolls.
- "Share all printers" is gone. You tick printers one by one. When a saved file has "Share all" on, Printman ticks every installed printer once and turns the flag off. The file format does not change. The CLI `--all` flag is not affected.
- "Enable sharing" is now the Native Wireless Printing switch. One Browser Printing switch turns the QR code, address, port, and PIN on or off together. Start Sharing starts the lanes that are on, and it is disabled when both are off.
- The tray "Settings" item and the Share all tray item are removed. The tray printer list still ticks printers one by one.
- Default web UI port is now `5050` on macOS, because Control Center's AirPlay Receiver always listens on `5000`. Windows and Linux keep `5000`. When Printman migrates `desktop.json` for the first time, a saved macOS port of `5000` becomes `5050`. After that, the port you choose is never changed. If you want `5000` on macOS, turn off AirPlay Receiver first.

### Fixed
- Printman Desktop on Windows: "Start minimized to the tray" now works. The window no longer opens at startup when this option or `--minimized` is set.
- Settings saves are atomic. A corrupt `settings.json` is renamed to `settings.json.corrupt-<timestamp>` and replaced with defaults, so the loss is visible and not silent.

## [2.3.0] - 2026-11-29

### Added
- Printman Desktop: automation IDs on every control and tray item, light and dark theme resources, and a localization layer (resx strings, right-to-left safe layout, left-to-right Latin data such as URLs and PINs).
- Print layout diagnostics: each page logs file type, fit-to-page, DPI, paper name, page bounds, and printable area to help trace wrong-size prints.

### Fixed
- Idle CPU use (about 2% on a desktop CPU) caused by the queue observer sweeping every printer every 1.5 s. The observer now backs off to 5 s while the queue is empty, and the Windows sweep lists printer names only instead of rebuilding full printer capabilities.
- PDF pages printed without fit-to-page (`print-scaling=none`) now draw at the PDF's natural physical size. `Windows.Data.Pdf` reports page sizes in 1/96 inch units, so the render scale and natural size now use 96 instead of 72.

## [2.2.0] - 2026-11-27

### Added
- Cross-platform **Printman Desktop** system-tray and menu-bar application (`printman-desktop` / `Printman.app`) for Windows, macOS, and Linux.
- Printer sharing setup panel, live connection info with QR code and PIN badge, multi-printer IPP URL cards with host selector and one-click copy, and live activity feed.
- About window with dynamic app version, author credits, official links, support email, and GitHub Releases update checker (`UpdateChecker`).
- Dynamic build versioning (`Directory.Build.targets`) and headless Avalonia UI test suite (`tests/Printman.Desktop.Tests`).

### Changed
- Browser-first Web UI integration from Desktop (`Open Web UI` opens directly in the system browser).
- Split `PrintingWebServerHost.RunAsync` into `StartAsync` + `RunningWebServer` with a `ServerRuntimeInfo` snapshot for in-process lifecycle management.
- Added `.ConfigureAwait(false)` on async calls in `CupsClient`.

## [2.1.1] - 2026-11-15

### Added
- `--keep-cache` flag on `printman serve` and `printman share` to optionally retain cached print files on disk for hash-based deduplication.

### Changed
- Simplified README documentation for clearer setup and quick-start instructions (#7).

### Fixed
- Automatically delete cached print files after each print job completes (for both Web UI uploads and IPP network printing) and clear the cache directory on server startup and shutdown so sensitive documents are not left on disk (#6, #9).

## [2.0.0] - 2026-10-13

### Added
- Linux, macOS and Raspberry Pi support (`linux-x64`, `linux-arm64`, `linux-arm`, `osx-x64`, `osx-arm64`). Printing, printer discovery, queue, cancel/purge, the web UI and network sharing go through CUPS over IPP (its local socket, as the calling user); documents are handed to CUPS as-is, so no PDF engine is bundled. Print-to-file (`-output`, `--output-dir`) uses `cupsfilter` and writes PDF.
- Windows ARM64 standalone single-file distribution (`win-arm64`).
- Dependency-free PDF page counter for platforms without WinRT (falls back to `pdfinfo` / `qpdf` for encrypted files).
- Release archives for Linux, macOS and Windows ARM64, and Linux/macOS CI jobs (the Linux job prints to a CUPS virtual PDF printer and exercises `queue`, `cancel`, `purge` and `share` with `ipptool` / Avahi).
- Startup check on Linux / macOS: when CUPS is not installed or not running, printman explains how to install or start it for the detected package manager (macOS only needs the service started) and offers a retry instead of showing a menu that cannot work.
- Unit tests for the CUPS services against an in-memory cupsd (`FakeCupsServer`).
- Automated SHA-256 `checksums.txt` asset verification in release pipeline.

### Changed
- On Linux and macOS the default IPP port is `8631` (CUPS owns `631`), the file cache lives in `$XDG_CACHE_HOME/printman` (default `~/.cache/printman`), and the mDNS responder binds the wildcard address so it coexists with Avahi / mDNSResponder.
- `IDocumentRenderer` is platform neutral (format + page count); GDI+ page drawing moved to the Windows-only `IGdiDocumentRenderer`. `SharedPrinter.WindowsName` is now `SystemName`.

### Fixed
- Absolute Unix paths (`/home/me/doc.pdf`) are no longer rejected as unknown `/switch` arguments.

## [1.1.0] - 2026-10-06

### Added
- Network printer sharing (`printman share [printer ...]`, or `printman serve --share [printer]` alongside the web UI): shared printers appear as `Printman - <printer>` in the native print dialogs of iOS/iPadOS (AirPrint), Android (Mopria / Default Print Service), Windows, macOS and Linux.
- IPP Everywhere / AirPrint print server (port 631, `--ipp-port`) supporting Print-Job, Validate-Job, Create-Job, Send-Document, Close-Job, Get-Jobs, Get-Job-Attributes, Cancel-Job, Cancel-My-Jobs, Identify-Printer and Get-Printer-Attributes.
- `printman share --select` (alias `share-select`; `serve --share-select` with the web UI): choose the printers to share from an interactive checklist; named printers start ticked.
- `printman share --all` shares every installed printer; `printman share --web` also starts the web UI.
- `printman share` runs network printing on its own: no web UI, API, PIN or web port.
- Built-in mDNS / DNS-SD responder (`_ipp._tcp` with `_universal` and `_print` subtypes); disable with `--no-mdns`.
- PWG Raster (`.pwg`) and Apple Raster (`.urf`) renderers.
- Read-only Windows Firewall check that prints the exact `netsh` commands when inbound printing traffic looks blocked.
- Hidden `--output-dir <dir>` server option that prints every job to a file (headless testing with virtual printers).
- Solution restructure: the app now lives in `src/Printman/` with `Printman.slnx`, `global.json` (SDK pin + Microsoft.Testing.Platform runner) and `Directory.Build.props`; existing file history is preserved.
- Unit test project `tests/Printman.Tests` (MSTest 4 + Microsoft.Testing.Platform) with 799 tests covering the IPP wire codec and request handler, DNS wire codec, print pipeline, file cache, shared printer registry, CLI parsing, models and DTOs.
- Code coverage ratchet: `coverage.runsettings` scopes measurement to unit-testable code and `eng/check-coverage.ps1` enforces 99% line / 92% branch coverage in CI, including pull requests; the build posts a sticky coverage report comment on PRs.

### Changed
- `printman version` / `-v` / `--version` reports the running version, and the startup banner shows it.
- Running `printman` without arguments now opens a small launcher menu (web UI, share default printer, choose printers to share, both); the print wizard, printer list and queue tools moved under "More tools". The wizard no longer prompts for port and PIN; use `serve` flags for custom values.
- The serialized print queue is now a shared `IPrintJobPipeline` service used by both the web UI and network printing.
- Startup banner lists addresses of adapters with a default gateway (Wi-Fi / Ethernet) before virtual and VPN adapters.

## [1.0.0] - 2026-10-03

### Added
- Initial public release of Printman: zero-dependency Windows CLI and mobile LAN printing utility.
- Mobile LAN Web Server (`serve` / `server`) with pairing PIN authentication and automatic network IP discovery.
- Mobile-first responsive web SPA with light and dark themes (automatic OS preference detection + manual toggle).
- Native vector PDF rendering at 300 DPI via Windows WinRT (`Windows.Data.Pdf`).
- Image rendering with automatic aspect-ratio scaling and page fitting (`.png`, `.jpg`, `.jpeg`, `.bmp`, `.gif`, `.tiff`).
- Monospaced line-wrapped text rendering with automatic pagination (`.txt`, `.log`, `.csv`, `.json`, `.md`).
- CLI mode with complete print options: page ranges (`1:3`, `1,3,5`, `2-`), paper sizes (`A4`, `Letter`), copies, duplex, orientation, and color modes.
- Interactive terminal wizard (`printman`) with guided prompts and file drag-and-drop.
- Native Windows Print Spooler management (`winspool.drv`) with live hardware status flags (Paper Jam, Out of Paper, Offline, Door Open, Paused, Busy).
- Unified queue control with live monitoring (`printman queue`), individual job cancellation (`printman cancel <id>`), and full queue purging (`printman purge`).
- Real-time streaming updates to web clients using Server-Sent Events (SSE).
- Duplicate print prevention safeguard warning before submitting jobs already in the queue.
- Fuzzy printer name matching (e.g. `-printer "HP Laser"` finds `"HP LaserJet Professional P1102"`).
- SHA-256 file caching with automatic LRU storage quota eviction.
- Dual-package release pipeline: standalone single-file executable (zero setup required) and lightweight framework-dependent package.
- Zero third-party NuGet dependencies.
