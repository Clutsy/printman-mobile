# Printman Mobile

Native Android client for a Printman LAN print server. The app talks directly to the
Printman HTTP API. It does not use a cloud service, a proxy, or a WebView for its UI.
The interface matches the Printman 2.6.0 design: light and dark palettes, a wash hero
card, bordered cards, rounded fields, and the same top bar.

## Screenshots

The screenshots below are from the app in English.

| Print | Page options |
| --- | --- |
| <img src="docs/screenshots/print.png" width="260" alt="Print screen with server, files and print options"> | <img src="docs/screenshots/print-options.png" width="260" alt="Print options with page selection"> |

| Queue | Settings |
| --- | --- |
| <img src="docs/screenshots/queue.png" width="260" alt="Queue screen"> | <img src="docs/screenshots/settings.png" width="260" alt="Settings screen"> |

## Features

- Multiple Printman servers with URL, QR code, and PIN pairing.
- Print files from the app, from Android Share, or from the Android system print dialog.
- Android `PrintService` that publishes every printer of every saved server.
- File sources: gallery, files, and PDF picker.
- Page selection: all pages, even pages, odd pages, a range, or one page.
- In-app preview for PDF, images, and text, with page navigation and pinch zoom.
- Printer capabilities, paper sizes, copies, orientation, duplex, and color options.
- Queue view with cancel and purge actions.
- Activity log with live server events.
- Light and dark theme, six languages, and an adaptive icon with a monochrome layer
  for Android themed icons.
- Credits for the app author and the Printman project, with links in the Print screen
  footer and in Settings.
- Low-power defaults: no background polling while the app is hidden, slower queue
  refresh, and debounced printer discovery.

## Requirements

- Android 6.0 (API 23) or newer.
- A reachable Printman server with the web API enabled.
- The phone and the server on the same local network, or a reachable VPN/tunnel.

The server must be started with its web UI/API, for example `printman serve`.
The app does not include the Printman server.

## Build

Requirements: JDK 17, Android SDK with API 36.1, and Gradle 8.13.

```bash
gradle -p src/Printman.Mobile testDebugUnitTest assembleDebug
```

The debug APK is written to:

```text
src/Printman.Mobile/app/build/outputs/apk/debug/app-debug.apk
```

A prebuilt debug APK is kept at `src/Printman.Mobile/dist/PrintmanMobile-1.3.0.apk`
when it is present locally. The `dist/` folder is ignored by Git.

The release APK is attached to [GitHub Releases](https://github.com/Clutsy/printman-mobile/releases).

## Tests

```bash
gradle -p src/Printman.Mobile testDebugUnitTest
```

The unit tests cover API parsing, page-range validation, page-mode helpers, settings,
and print-service mapping. They do not print to a physical printer.

## Continuous integration

`.github/workflows/android.yml` builds and tests the app on every push and pull
request, and uploads the debug APK as a workflow artifact. It can also be started
manually with `workflow_dispatch`. Pushing a tag that starts with `v` (for example
`v1.3.0`) creates a GitHub Release with `PrintmanMobile-<version>.apk` attached.

## Credits

- **Printman Mobile**: [Clutsy/printman-mobile](https://github.com/Clutsy/printman-mobile),
  the standalone community Android client in this repository.
- **Printman**: [EslaMx7/printman](https://github.com/EslaMx7/printman) by Eslam Hamouda.
  The Printman server, desktop app, browser UI, and the 2.6.0 visual design are his work.
- The home printer illustration (`home_printer.png`) and the 2.6.0 color tokens come
  from the Printman project (MIT License).

## Relationship with Printman and .NET

Printman is one .NET codebase (CLI, server, and Avalonia desktop app). The Printman
maintainer asked to keep `EslaMx7/printman` .NET-only and to publish this Android client
as a standalone community project under `Clutsy/printman-mobile`. This repository
therefore lives outside the upstream repo.

A .NET Android client is technically possible:

- **Avalonia for Android** (`Avalonia.Android` 12.1.6, the same version as
  `src/Printman.Desktop`) or **.NET MAUI** can build Android apps on .NET 10.
- Android-specific parts (PrintService, share intents, PDF rendering, WebView, Keystore)
  are available through the .NET for Android bindings, with Java/Kotlin interop where needed.
- A test build in this workspace succeeded: .NET SDK 10.0.405, `dotnet workload install
  android`, `Avalonia.Android` 12.1.6, and the Android API 36 platform produced a signed
  debug APK from the Avalonia cross-platform template.
- That test needed a separate setup: this machine had only .NET runtimes 8 and 9, no .NET
  SDK. The SDK, the Android workload (about 3 GB), and Android API 36 are extra downloads.
  The Kotlin build here uses Android API 36.1.

This repository keeps the Kotlin/Gradle app: it is already complete and tested, and a
.NET rewrite would still be a standalone client, not an upstream pull request.

## Security and privacy

- Server PINs are encrypted with an Android Keystore AES-GCM key.
- Android backup is disabled.
- Shared files are accepted only as `content://` URIs; other apps cannot pass `file://`
  paths into the app.
- HTML previews are converted to PDF in a WebView with JavaScript off, file access off,
  network loads and images blocked, and subrequests to non-inline URLs rejected.
- LAN connections use HTTP without TLS. Use Printman only on trusted networks.
- No analytics, advertising, or cloud upload is included.

## Languages

English, Italian, Spanish, French, German, and Portuguese.

## Limitations

- The app needs a running Printman server; it cannot print without one.
- Legacy servers may not report batch status or extended capabilities.
- Physical printer testing depends on the server and its printers. Use a virtual
  printer or `--output-dir` for automated tests.

## License

MIT. See [LICENSE](LICENSE).
