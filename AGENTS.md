# AGENTS.md — Agent Guidelines & Architecture Manual

This document provides context, architectural constraints, and operational instructions for AI agents working in this repository.

---

## 1. Project Overview

**Printman** is a zero-dependency, high-performance CLI and mobile LAN printing platform built on modern .NET for Windows, Linux, macOS and Raspberry Pi.

- **Two builds from one project** (`src/Printman/Printman.csproj` picks by runtime identifier):
  - **Windows** (`win-*` RID, or a plain build on Windows): `net10.0-windows` with `TargetPlatformVersion 10.0.19041.0`; GDI+ printing, WinRT `Windows.Data.Pdf`, `winspool.drv`.
  - **Linux / macOS** (`linux-x64`, `linux-arm64`, `linux-arm`, `osx-x64`, `osx-arm64`, or a plain build there): `net10.0`; documents are handed unchanged to CUPS over IPP (Printman's own codec, cupsd domain socket with PeerCred auth, or `localhost:631` / `CUPS_SERVER`).
- **Primary Binary:** `printman.exe` on Windows, `printman` on Linux / macOS (built from `src/Printman/`)
- **Desktop GUI Binary:** `printman-desktop.exe` / `printman-desktop` (built from `src/Printman.Desktop/`, Avalonia cross-platform tray & setup GUI wrapping `Printman`)
- **Solution:** `Printman.slnx` — `src/Printman` (CLI/server), `src/Printman.Desktop` (desktop GUI), `tests/Printman.Tests` (unit tests, MSTest 4 + Microsoft.Testing.Platform), and `tests/Printman.Desktop.Tests` (headless Avalonia UI tests)
- **Current State:** CLI commands, interactive launcher menu, PDF/Image/Text rendering, printer discovery and fuzzy matching, plus embedded mobile LAN web server (`serve`) and network printer sharing (`share`).

---

## 2. Fundamental Architectural Rules & Constraints

### ⚠️ Critical Constraints
1. **Zero Third-Party NuGet Dependencies (shipped code):**
   - Under no circumstances should third-party NuGet packages (e.g., iTextSharp, PdfSharp, CommandLineParser, Spectre.Console) be added to the shipping project (`src/Printman`).
   - All functionality must rely strictly on standard .NET BCL, Microsoft framework references (`Microsoft.AspNetCore.App`, `Microsoft.WindowsDesktop.App`), native Windows SDK / WinRT (`Windows.Data.Pdf`) on Windows, and the system CUPS service and its command-line tools (`cupsfilter`; optionally `pdfinfo` / `qpdf`) on Linux / macOS.
   - **Desktop GUI & Test exceptions:** `src/Printman.Desktop` uses Avalonia (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`) for the desktop tray/window shell; `src/Printman` itself remains strictly zero-NuGet-dependency. `tests/Printman.Tests` may reference **Microsoft-owned** test packages (MSTest 4 via `MSTest.Sdk`, Microsoft.Testing.Platform) and `tests/Printman.Desktop.Tests` adds `Avalonia.Headless`. Test dependencies must never flow into `printman.exe` or the published output.
2. **Platform Code Placement:**
   - Windows-only code lives in `*.Windows.cs` files or `Services/Windows/`; Linux / macOS-only code in `*.Unix.cs` files. The csproj removes the other platform's files, so no `#if` is needed except in `Program` (`#if WINDOWS` around service registration and the CUPS readiness check).
   - `Services/Cups/` is portable BCL code (IPP over HTTP, process runner) and compiles on every platform so the unit tests cover it with an in-memory cupsd (`tests/Printman.Tests/Fakes/FakeCupsServer.cs`); it is only registered off Windows.
   - On Linux / macOS, `CupsReadiness.EnsureAsync` runs before every command except `help` / `version`: when cupsd does not answer it prints the install / start commands for the detected package manager (never "install" on macOS, where CUPS is built in) and offers a retry on a terminal, exit code 1 otherwise. `CupsClient` turns connect timeouts into `CupsException` (`IsUnreachable`), never a bare `TaskCanceledException`.
   - Shared code must compile for both: never reference `System.Drawing`, WinRT or `winspool` outside Windows files. Always build both flavours: `dotnet build` and `dotnet build src/Printman -r linux-x64`.
   - Use `OperatingSystem.IsWindows()` for small runtime differences in shared code (e.g. `ShareOptions.DefaultIppPort`: 631 on Windows, 8631 elsewhere).
3. **Strict Adherence to SOLID Principles:**
   - **Single Responsibility (SRP):** Keep discovery (`IPrinterDiscoveryService`), document rendering (`IDocumentRenderer`), validation (`IPrintJobValidator`), and spooling (`IPrintService`) strictly isolated. Presentation code (CLI / Interactive) must never talk directly to Windows spoolers, GDI+ graphics or CUPS.
   - **Open/Closed (OCP):** New document formats must be added by implementing `IDocumentRenderer` (format + page count, portable) and, for Windows drawing, `IGdiDocumentRenderer` in a `*.Windows.cs` partial; register in `Program.ConfigureServices` without modifying `WindowsPrintService` / `CupsPrintService`.
   - **Interface Segregation (ISP):** Keep interfaces fine-grained in `Core/Abstractions/`.
   - **Dependency Inversion (DIP):** Presentation and web servers must depend exclusively on abstractions injected via `IServiceProvider`.

---

## 3. Directory Layout & Module Roles

```
printman/
├── src/
│   └── Printman/                # Shipping application (printman.exe)
│       ├── Core/
│       │   ├── Abstractions/            # Fine-grained interfaces
│       │   │   ├── IPrinterDiscoveryService.cs  # Enumerate & fuzzy-match printers
│       │   │   ├── IDocumentRenderer.cs         # Supported format + page count (portable)
│       │   │   ├── IGdiDocumentRenderer.Windows.cs # Windows: draws pages onto a GDI+ Graphics
│       │   │   ├── IDocumentRendererResolver.cs # Resolves renderer by file extension
│       │   │   ├── IPrintJobValidator.cs        # Pre-execution request validation
│       │   │   ├── IFileCacheService.cs         # Content-addressed hashing & LRU cache
│       │   │   ├── IPrintEventHub.cs            # SSE streaming abstraction
│       │   │   ├── IPrintQueueService.cs        # Spooler & pipeline queue management
│       │   │   ├── IPrintJobPipeline.cs         # Serialized print queue shared by web UI and IPP
│       │   │   ├── ISharedPrinterRegistry.cs    # Printers shared on the network (+ cached caps/status)
│       │   │   ├── IIppRequestHandler.cs        # IPP operation processing (transport independent)
│       │   │   ├── IIppJobStore.cs              # IPP job ids and state tracking
│       │   │   ├── IDnsSdServiceFactory.cs      # Shared printers -> DNS-SD service descriptions
│       │   │   ├── IServiceAdvertiser.cs        # mDNS / DNS-SD advertising
│       │   │   ├── IFirewallInspector.cs        # Read-only inbound firewall check
│       │   │   └── IPrintService.cs             # Print orchestration and spooling
│       │   └── Models/                  # Pure data structures / DTOs
│       │       ├── PrintJobRequest.cs           # Agnostic print job payload
│       │       ├── PrintJobResult.cs            # Outcome status, counts, error messages
│       │       ├── PrintJobInfo.cs              # Spooler & pipeline job metadata
│       │       ├── PrinterStatusInfo.cs         # Real-time hardware status flags
│       │       ├── PrinterInfo.cs               # Printer metadata, paper sizes, duplex
│       │       ├── PaperSizeOption.cs           # Name, width/height mm, Keyword (PWG media name on CUPS)
│       │       ├── ServerModels.cs              # Web upload, batch print, and SSE event payloads
│       │       ├── PageRange.cs                 # Expression parser (1:3, 1-3, 1,3,5, all)
│       │       ├── PrintEnums.cs                # Orientation, Duplex, ColorMode
│       │       ├── ServerOptions.cs             # `serve` options incl. ShareOptions (--share, --ipp-port)
│       │       ├── PipelineModels.cs            # PipelineBatch / PipelineItem / PipelineTicket
│       │       ├── IppModels.cs                 # IPP message/attribute model, IppJob, SharedPrinter, settings
│       │       └── DnsSdService.cs              # DNS-SD service instance description
│       ├── Services/                    # Concrete implementations
│       │   ├── PrintJobValidator.cs              # Validates paths, pages, and capabilities
│       │   ├── DocumentRendererResolver.cs       # Extension-based resolver
│       │   ├── FileCacheService.cs               # SHA-256 disk cache & LRU quota manager (Unix: $XDG_CACHE_HOME/printman)
│       │   ├── PrintEventHub.cs                  # SSE subscription & channel broadcast
│       │   ├── PrintJobPipeline.cs               # Serialized queue worker (web + IPP jobs)
│       │   ├── MonochromePolicyPrintService.cs   # IPrintService decorator: Force black and white policy, read live per job
│       │   ├── PipelineJobTracker.cs             # In-flight pipeline jobs, shared by both queue services
│       │   ├── PrinterMatcher.cs                 # Fuzzy printer name matching, shared by both discovery services
│       │   ├── SharedPrinterRegistry.cs          # Resolves --share names, slugs, stable UUIDs
│       │   ├── Windows/                          # Windows build only
│       │   │   ├── WindowsPrinterDiscoveryService.cs # System.Drawing.Printing discovery
│       │   │   ├── WindowsPrintQueueService.cs   # winspool.drv native spooler
│       │   │   ├── WindowsPrintService.cs        # PrintDocument spooling & page loop (IGdiDocumentRenderer)
│       │   │   └── WindowsFirewallInspector.cs   # HNetCfg.FwPolicy2 read-only rule check
│       │   ├── Cups/                             # Linux / macOS build only
│       │   │   ├── CupsClient.cs                 # IPP client for cupsd (domain socket + PeerCred, or TCP)
│       │   │   ├── CupsPrinterDiscoveryService.cs # CUPS-Get-Printers / CUPS-Get-Default (lp default precedence)
│       │   │   ├── CupsPrintService.cs           # Print-Job with the original file; print-to-file via cupsfilter
│       │   │   ├── CupsPrintQueueService.cs      # Get-Jobs / Get-Printer-Attributes / Cancel-Job
│       │   │   ├── NoFirewallInspector.cs        # No firewall hints on Unix
│       │   │   ├── ExternalTool.cs               # IExternalTools: runs cupsfilter / pdfinfo / qpdf (argument list, no shell)
│       │   │   └── CupsReadiness.cs              # Startup check: cupsd reachable, else install / start hints + retry
│       │   ├── Ipp/
│       │   │   ├── IppMessageReader.cs / IppMessageWriter.cs  # application/ipp binary codec
│       │   │   ├── IppRequestHandler.cs          # IPP Everywhere operations -> pipeline
│       │   │   ├── IppPrinterAttributeBuilder.cs # Printer description attributes
│       │   │   ├── IppJobStore.cs                # Job ids / states
│       │   │   ├── IppDocumentFormats.cs         # MIME <-> extension, magic-byte sniffing
│       │   │   ├── PwgMediaMapper.cs             # Paper sizes <-> PWG media names (parses CUPS media-supported)
│       │   │   └── IppDnsSdServiceFactory.cs     # _ipp._tcp TXT records (AirPrint / Mopria keys)
│       │   ├── Discovery/
│       │   │   ├── DnsMessage.cs                 # DNS wire format (names, compression, records)
│       │   │   └── MdnsResponder.cs              # Per-interface mDNS responder on UDP 5353 (Windows: bound per address;
│       │   │                                     #   Linux/macOS: wildcard bind + IP_PKTINFO, coexists with Avahi/mDNSResponder)
│       │   └── Renderers/                        # X.cs portable part, X.Windows.cs GDI+ drawing, X.Unix.cs page count
│       │       ├── PdfDocumentRenderer*.cs       # Windows: WinRT Windows.Data.Pdf (300 DPI); Unix: PdfPageCounter
│       │       ├── PdfPageCounter.cs             # Dependency-free PDF page count (page tree + object streams)
│       │       ├── ImageDocumentRenderer*.cs     # Windows: GDI+ image rasterization; Unix: 1 page
│       │       ├── TextDocumentRenderer*.cs      # Monospaced line-wrapped text
│       │       ├── RasterDocumentRenderer*.cs    # Shared CUPS-style raster decoder base
│       │       ├── PwgRasterDocumentRenderer.cs  # PWG Raster (.pwg)
│       │       └── UrfDocumentRenderer.cs        # Apple Raster / AirPrint (.urf)
│       ├── Server/                      # Embedded Kestrel LAN Web Server
│       │   ├── PrintingWebServerHost.cs          # Minimal API routes, listeners, banner
│       │   ├── IppEndpoints.cs                   # /ipp/print routes (LAN filter, body limits)
│       │   ├── WebAssets.cs                      # In-assembly embedded resource loader & live-reload
│       │   └── Web/
│       │       └── index.html                    # Mobile-responsive web SPA & CSS/JS
│       ├── CLI/                         # Command-Line Parser & Subcommand Dispatcher
│       │   ├── ParsedArguments.cs
│       │   ├── CommandLineParser.cs              # Positional + flag parser
│       │   └── CliHandler.cs
│       ├── Interactive/                 # Terminal UI & Interactive Wizard
│       │   ├── ConsoleUi.cs                      # ANSI colors, tables, banner
│       │   ├── PrinterPicker.cs                  # Multi-select printer checklist (share --select, launcher)
│       │   ├── ConsoleMenu.cs                    # Single-select arrow-key menu (launcher)
│       │   └── InteractiveWizard.cs              # No-arg launcher menu + "More tools" (print wizard, queue)
│       ├── Printman.csproj              # Project configuration
│       ├── app.ico                      # Application icon
│       └── Program.cs                   # Composition Root & DI configuration
├── tests/
│   ├── Printman.Tests/                  # MSTest 4 unit tests (net10.0-windows, MTP)
│   │   ├── Printman.Tests.csproj        # MSTest.Sdk project
│   │   ├── MSTestSettings.cs            # Assembly-level parallelization
│   │   ├── Cli/                         # Command-line parsing (share/serve flags)
│   │   ├── Ipp/                         # IPP codec round-trips, malformed input, PWG media
│   │   └── Models/                      # PageRange parser and other DTO behaviour
│   └── fixtures/
│       ├── sample.txt                   # Sample test text file
│       └── test_sample.pdf              # Sample 3-page test PDF
├── eng/
│   └── check-coverage.ps1       # Coverage ratchet gate (CI + local)
├── Printman.slnx                # Solution (src + tests)
├── global.json                  # .NET SDK pin + Microsoft.Testing.Platform runner
├── Directory.Build.props        # Shared build settings
└── coverage.runsettings         # Scopes coverage to unit-testable code
```

---

## 4. Web Server Architecture (`server` / `serve`)

The embedded LAN Web Server is implemented via ASP.NET Core Minimal APIs / Kestrel (enabled via `<FrameworkReference Include="Microsoft.AspNetCore.App" />`):
1. **Command:** `printman server [options]` (aliases: `serve`)
   - `--port <port>`: Port to bind (default: `5000`; `5050` on macOS, where Control Center's AirPlay Receiver owns 5000).
   - `--ip <address>`: IP binding address (default: `0.0.0.0`).
   - `--pin <pin>`: Explicit 4-8 character PIN (default: auto-generates secure 6-digit random PIN).
   - `--no-auth` / `--allow-anonymous`: Disable PIN authentication (open access mode).
   - `--max-upload-mb <n>`: Maximum file upload size limit in MB (default: `50`).
   - `--cache-limit-mb <n>`: Total disk cache limit in MB before LRU eviction (default: `500`).
   - `--keep-cache`: Retain cached print files on disk for deduplication (by default, cached files are deleted after printing and cleared on server startup/shutdown for privacy).
   - `--share [printer]`: Also share printers next to the web UI; repeatable; no name = system default printer. Advertised as `Printman - <printer>`.
   - `--share-select`: Same, picking printers from a checklist (`Interactive/PrinterPicker.cs`, run by `CliHandler` before the server starts; `--share` names are preselected; falls back to typed numbers when stdin/stdout are redirected).
   - `--ipp-port <n>`: IPP port (default: `631` on Windows, `8631` on Linux / macOS where CUPS owns 631; falls back to the web port if busy).
   - `--no-mdns`: Serve IPP without mDNS / DNS-SD announcements.
   - Hidden/dev: `--output-dir <dir>` (print every server job to a file), `--ipp-allow-any-source`.
   **Command:** `printman share [printer ...] [options]` (alias: `share-select` = `share --select`)
   - Network printers only: same host with `ServerOptions.EnableWebUi = false`. Kestrel listens only on the IPP port, everything outside `/ipp/*` is a 404, no PIN is generated and `printer-more-info` / `adminurl` never point at a web port.
   - Positional printer names (fuzzy); no name = system default printer. `--select` (checklist), `--all` (every printer), `--web` / `--ui` (also start the web UI; equivalent to `serve --share`).
   - Accepts `--ipp-port`, `--no-mdns`, `--ip`, `--cache-limit-mb`, `--keep-cache`, the hidden flags, and the web flags (used with `--web`; `--port` is also the IPP fallback port). Exits with code 1 when nothing can be shared.
   **No arguments:** `InteractiveWizard` shows a launcher menu (`Interactive/ConsoleMenu.cs`): web UI / share default printer / choose printers to share / both / More tools / Exit.
2. **Features & Security Architecture:**
   - Detects local LAN IPv4 network interfaces and displays mobile-accessible URLs with quick-auth token links (e.g. `http://192.168.1.X:5000/?pin=123456`, or port 5050 on macOS).
   - Mobile-first responsive web SPA in `Server/Web/index.html` (embedded into assembly via MSBuild `<EmbeddedResource>` and loaded via in-memory cached loader `Server/WebAssets.cs` with development live-reload support; auto/manual light & dark theme, PIN lock screen, drag-and-drop, multi-file queue, printer picker, paper size filter, copies, duplex, and color options).
   - **PIN Authentication & Session Security (`sec-01`):**
     - Constant-time PIN verification preventing timing attacks.
     - Ephemeral session tokens issued via HTTP-only / SameSite cookies (`printman_auth`) or `X-Printer-Pin` / `X-Session-Token` headers.
     - All API routes and SSE streams require active authentication when PIN protection is enabled.
   - **Intranet CSRF Mitigation (`sec-04`):**
     - Custom anti-CSRF header enforcement (`X-Requested-With: Printman`).
     - Strict `Origin` and `Referer` validation against local server binding hosts for state-changing requests.
   - **Strict File Type Whitelist & DoS Protection (`sec-02`):**
     - Extension whitelist (`.pdf`, `.png`, `.jpg`, `.jpeg`, `.bmp`, `.tiff`, `.tif`, `.txt`, `.log`, `.csv`, `.json`, `.md`).
     - Kestrel request body limit and streaming byte counter enforcement (`MaxFileSizeBytes`).
   - **LRU Cache Quota Eviction (`sec-05`):**
     - `IFileCacheService` tracks disk usage against `MaxCacheSizeBytes` (default 500 MB) and evicts oldest unreferenced files on disk.
   - **Serialized Print Spooling Queue (`sec-06`):**
     - `IPrintJobPipeline` (`Services/PrintJobPipeline.cs`) serializes print jobs from both the web UI and IPP clients to prevent GDI+/spooler (or CUPS submission) race conditions and thread pool starvation. Enqueue returns a `PipelineTicket` (state, cancel, completion).
   - **Network Printer Sharing (`share` / `serve --share`, IPP Everywhere / AirPrint / Mopria):**
     - Second Kestrel listener on the IPP port (the only listener for `share` without `--web`); a port-separation middleware serves only `/ipp/*` there and never on the web port.
     - `POST /ipp/print/{slug}` (`/ipp/print` = first shared printer). Unauthenticated by design (native dialogs cannot send a PIN); restricted to private source IPs and `Content-Type: application/ipp`.
     - Documents are sniffed by magic bytes (PDF, JPEG, PNG, PWG `RaS2`, URF `UNIRAST`) and cached via `IFileCacheService.StoreFileAsync(..., maxFileSizeBytes, ...)`.
     - IPP jobs render with `PrintJobRequest.FullPage = true` (whole sheet, not the 1-inch default margins).
     - `MdnsResponder` uses UDP 5353 per IPv4 interface (shared with Windows/Bonjour, Avahi, mDNSResponder), probes, announces `_ipp._tcp` + `_universal` / `_print` subtypes, answers queries and sends goodbyes on shutdown. `_universal` and `URF=` are only advertised when a `.urf` renderer is registered.
   - **Generic Sanitized Error Responses (`sec-03`):**
     - Internal stack traces and file paths stripped from API client responses; detailed traces logged to console only.
   - **Fast Hash File Cache (`IFileCacheService` / `FileCacheService`):**
     - Uploads are SHA-256 hashed and cached in `cache/{hash}{ext}` next to the executable (Linux / macOS: `$XDG_CACHE_HOME/printman`, default `~/.cache/printman`).
     - Automatically deduplicates existing files to avoid redundant writes.
   - **Real-Time Streaming via SSE (`IPrintEventHub` / `PrintEventHub`):**
     - Real-time updates delivered to web clients via Server-Sent Events (`GET /api/events`) over HTTP without WebSockets.
   - **REST API Endpoints:**
     - `GET /` -> Mobile SPA web page.
     - `GET /api/auth/status` -> Check if authentication is enabled and session is authenticated.
     - `POST /api/auth/verify` -> Verify PIN and obtain session cookie/token.
     - `GET /api/printers` -> JSON list of installed printers.
     - `GET /api/printers/{name}` -> JSON details of a specific printer.
      - `GET /api/printers/{name}/status` -> Real-time hardware status flags (Paper Jam, Out of Paper, Offline, Busy, Paused).
      - `GET /api/queue` -> Real-time unified spooler & pipeline queue snapshot (?printer=<name>).
      - `POST /api/queue/cancel` -> Cancels a specific job by integer ID or pipeline ID.
      - `POST /api/queue/purge` -> Bulk purge/cancels all jobs on a printer queue.
     - `POST /api/upload` -> Multipart file upload with fast hash deduplication & page count discovery.
     - `POST /api/print` -> Submits batch print request; enqueues into serialized print worker with live SSE progress.
     - `GET /api/events` -> SSE event stream (`text/event-stream`).

---

## 5. Testing & Verification Protocols

When verifying changes:
1. **Never send test jobs to physical printers:**
   Always use virtual printers (`-printer "XPS"` or `Print to PDF`) along with `-output "output.xps"` to ensure tests run headlessly and silently without paper or toner consumption. On Linux / macOS, `-output` runs `cupsfilter` and never reaches a printer; for real CUPS jobs use a `cups-pdf` queue.
2. **Unit tests + coverage ratchet:**
   ```powershell
   dotnet test Printman.slnx --coverage --coverage-output-format cobertura --coverage-settings coverage.runsettings
   ./eng/check-coverage.ps1            # enforces the floor; CI runs this on every PR
   ```
   Must report **0 failures** and pass the coverage gate. Tests live in `tests/Printman.Tests` and cover pure logic (IPP codec, PWG media mapping, CLI parsing, models). `coverage.runsettings` measures only unit-testable code; platform-bound layers are excluded and verified by the smoke tests below.
   **Coverage is a ratchet**: the floors in `eng/check-coverage.ps1` (currently **99% lines / 92% branches**) may only be raised, never lowered. Adding production code to a measured area without tests fails the build on purpose - add the tests, then bump the floor if coverage improved.
3. **Compilation check:**
   `dotnet build` (auto-discovers `Printman.slnx`) **and** `dotnet build src/Printman -r linux-x64` (the CUPS flavour; both compile from any OS) must always produce **0 warnings and 0 errors**.
4. **Core commands smoke test:**
   ```powershell
   dotnet run --project src/Printman -- list
   dotnet run --project src/Printman -- info "HP Laser"
   dotnet run --project src/Printman -- "tests/fixtures/test_sample.pdf" -printer "XPS" -pages 1:2 -output "test.xps"
   ```
5. **Network printer sharing smoke test (headless):**
   ```powershell
   dotnet run --project src/Printman -- share "Microsoft Print to PDF" --output-dir out                    # network printers only
   dotnet run --project src/Printman -- serve --no-auth --share "Microsoft Print to PDF" --output-dir out  # web UI + network printers
   dns-sd -B _ipp._tcp,_universal          # Bonjour tool, if installed: lists "Printman - Microsoft Print to PDF"
   ```
   Send IPP requests (Get-Printer-Attributes / Print-Job with `application/ipp` bodies) to `http://localhost:631/ipp/print/microsoft-print-to-pdf`; jobs land in `out/` as PDFs.
6. **Linux / CUPS smoke test (headless, Docker or WSL):**
   ```bash
   dotnet publish src/Printman/Printman.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o ./publish/linux-x64
   # In an Ubuntu container: apt-get install cups cups-filters cups-pdf poppler-utils avahi-daemon avahi-utils cups-ipp-utils,
   # start cupsd, then: lpadmin -p PDF -E -v cups-pdf:/ -P /usr/share/ppd/cups-pdf/CUPS-PDF_opt.ppd
   printman list
   printman tests/fixtures/test_sample.pdf -printer PDF -pages 1:2 -output out/test.pdf   # pdfinfo: Pages 2
   printman share PDF --output-dir out                       # IPP on :8631; avahi-browse -rt _ipp._tcp lists it
   ipptool -t -f tests/fixtures/test_sample.pdf ipp://localhost:8631/ipp/print/pdf print-job.test
   ```
   Run the queue / cancel tests as a non-root user (CUPS only lets job owners cancel; Printman authenticates with PeerCred).
7. **Publishing standalone binary:**
   ```powershell
   dotnet publish src/Printman/Printman.csproj -c Release -r win-x64 --self-contained false -o ./publish
   dotnet publish src/Printman/Printman.csproj -c Release -r linux-arm64 --self-contained true -p:PublishSingleFile=true -o ./publish/linux-arm64
   ```
   Publish `osx-*` on macOS so the executable gets signed.

---

## 6. Printman Mobile (Android App)

`src/Printman.Mobile` is the native Android client: .NET 10 for Android with Avalonia 12.2.2, written in C# only. No Java/Kotlin sources, no XML layouts, no Compose, and no WebView UI. It talks directly to a Printman server (no proxy or cloud service). It has its own unit tests in `tests/Printman.Mobile.Tests` (pure logic) and workflow `.github/workflows/android.yml`. The mobile projects are not in `Printman.slnx` because they need the Android workload.

- **Build and test:** use the .NET 10 SDK with the `android` workload and Android SDK platform 36.

  ```bash
  dotnet workload install android
  dotnet test tests/Printman.Mobile.Tests/Printman.Mobile.Tests.csproj
  dotnet publish src/Printman.Mobile/Printman.Mobile.csproj -c Release
  ```

  Pass `-p:AndroidSdkDirectory="<path to Android SDK>"` if the SDK is not found automatically. Keep `RuntimeIdentifiers` covering `android-arm` (`armeabi-v7a`), `android-arm64`, and `android-x64`. Release must stay linked (`SdkOnly`) with profile-guided AOT. The Release APK is written to `src/Printman.Mobile/bin/Release/net10.0-android/com.eslamx7.printman.mobile-Signed.apk`.
- **Keep working:** the Android `PrintService` (every saved server's printers in the system print dialog, jobs upload the PDF to the server), `allowBackup=false`, PIN encryption through Android Keystore (AES-GCM), existing SharedPreferences names and JSON keys, the `printman://pair` deep link, and `ServerEditOverlay` pairing prefill.
- **Themes and UI:** shared light and dark tokens live in `src/Printman.Mobile/Themes/AppTheme.axaml`, copied verbatim from `src/Printman.Desktop/Themes/AppTheme.axaml`; `UI/Theme.cs` reads them by key (`Themes/ThemeKeys.cs`) and defines only mobile-only tokens. Keep both aligned with Printman 2.6.0 colors. The UI is built in C# (no XAML views apart from `App.axaml`) and must rebuild with the current palette and language when either changes. Keep edge-to-edge insets with `MainView` safe-area handling (`ISafeAware`).
- **Strings:** add every new string to all six files: `Strings.resx`, `Strings.it.resx`, `Strings.es.resx`, `Strings.fr.resx`, `Strings.de.resx`, `Strings.pt.resx`. Keep placeholders identical.
- **Features to keep:** page modes (all, even, odd, range, single page; convert even/odd to explicit page numbers per file), file sources (gallery, files, PDF), the adaptive icon with its monochrome layer, the in-app QR scanner, and nearby-server discovery from `_ipp._tcp` TXT records (`ty`/`product` containing "Printman" and `adminurl`; never list services without `adminurl`).
- **Power and network:** do not poll while a screen is hidden or paused (start in `OnShown`, stop in `OnHidden`); keep queue polling at 8 seconds or slower and skip it while SSE is connected; keep printer discovery debounced and rate-limited; cancel long-running work with `CancellationTokenSource`; never add background services, wake locks, or periodic alarms.
- **Release:** `.github/workflows/android.yml` runs the mobile tests, builds the Release APK, uploads it as an artifact, and attaches it to a GitHub Release for `v*` tags. A release APK must be signed with a private keystore; never commit keystores or passwords.
