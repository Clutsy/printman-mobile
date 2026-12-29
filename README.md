# Printman Mobile

Native Android client for a Printman LAN print server, written in C# with .NET 10 and
Avalonia 12.2.2. The app talks directly to the Printman HTTP API. It does not use a
cloud service, a proxy, or a WebView for its UI.
The interface matches the Printman 2.6.0 design: light and dark palettes, a wash hero
card, bordered cards, rounded fields, and the same top bar.

## Screenshots

The screenshots below show the app in English.

| Print | Page options |
| --- | --- |
| <img src="docs/screenshots/print.png" width="260" alt="Print screen with server, files and print options"> | <img src="docs/screenshots/print-options.png" width="260" alt="Print options with page selection"> |

| Queue | Settings |
| --- | --- |
| <img src="docs/screenshots/queue.png" width="260" alt="Queue screen"> | <img src="docs/screenshots/settings.png" width="260" alt="Settings screen"> |

| Add server and nearby discovery |
| --- |
| <img src="docs/screenshots/discovery.png" width="260" alt="Add server screen with a nearby Printman server found through DNS-SD discovery"> |

## Features

- Multiple Printman servers with URL, QR code, and PIN pairing.
- In-app QR scanner with a live camera preview, continuous detection and a torch toggle.
- Automatic discovery of nearby Printman servers and Printman Desktop instances on the
  same network, through the DNS-SD records that Printman advertises for its shared printers.
- Pairing links (`printman://pair?...`) and QR payloads made by Printman Desktop or the server.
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
- The camera permission is optional; the app asks for it only when you open the QR scanner.

The server must be started with its web UI/API, for example `printman serve`.
The app does not include the Printman server.

## Build

Requirements: .NET SDK 10, the `.NET Android` workload, and an Android SDK with
platform API 36 (build-tools and platform-tools).

```bash
dotnet workload install android
dotnet publish src/Printman.Mobile/Printman.Mobile.csproj -c Release
```

If the Android SDK is not found automatically, pass
`-p:AndroidSdkDirectory="<path to Android SDK>"` (and set `ANDROID_HOME` if you use
the command-line tools).

The project builds three Android ABIs: `armeabi-v7a` (`android-arm`), `arm64-v8a`
(`android-arm64`), and `x86_64` (`android-x64`). The Release build uses SDK-only
linking and profile-guided AOT compilation, which keeps the APK smaller and makes
cold start much faster on older 32-bit ARM phones. The Release APK is written to:

```text
src/Printman.Mobile/bin/Release/net10.0-android/com.eslamx7.printman.mobile-Signed.apk
```

For development, `dotnet build src/Printman.Mobile/Printman.Mobile.csproj -c Debug`
skips linking and AOT and writes the Debug APK to
`src/Printman.Mobile/bin/Debug/net10.0-android/com.eslamx7.printman.mobile-Signed.apk`.

A prebuilt Release APK is kept at `src/Printman.Mobile/dist/PrintmanMobile-1.5.0.apk`
when it is present locally. This one universal APK contains the `armeabi-v7a`,
`arm64-v8a` and `x86_64` libraries, so the same file works on every supported phone.
The `dist/` folder is ignored by Git.

Release APKs are also attached to [GitHub Releases](https://github.com/Clutsy/printman-mobile/releases).

## Tests

```bash
dotnet test tests/Printman.Mobile.Tests/Printman.Mobile.Tests.csproj
```

The unit tests cover pairing URL parsing, nearby-server DNS-SD parsing, page-range
validation, page-mode helpers, and print-service mapping. They do not print to a physical printer.

## Continuous integration

`.github/workflows/android.yml` installs the .NET Android workload, runs the unit
tests, builds the Release APK on every push and pull request, and uploads the APK as a
workflow artifact. It can also be started manually with `workflow_dispatch`. Pushing a
tag that starts with `v` (for example `v1.5.0`) creates a GitHub Release with
`PrintmanMobile-<version>.apk` attached.

## Credits

- **Printman Mobile**: [Clutsy/printman-mobile](https://github.com/Clutsy/printman-mobile),
  the standalone community Android client in this repository.
- **Printman**: [EslaMx7/printman](https://github.com/EslaMx7/printman) by Eslam Hamouda.
  The Printman server, desktop app, browser UI, and the 2.6.0 visual design are his work.
- The home printer illustration (`home_printer.png`) and the 2.6.0 color tokens come
  from the Printman project (MIT License).

## Relationship with Printman

Printman is one .NET codebase (CLI, server, and Avalonia desktop app). The Printman
maintainer asked to keep `EslaMx7/printman` .NET-only and to publish this Android client
as a standalone community project under `Clutsy/printman-mobile`. This repository
therefore lives outside the upstream repo.

This Android client is now a .NET app as well: .NET 10 for Android with Avalonia 12.2.2,
the same UI toolkit as Printman Desktop, and C# code for all screens. It shares the
desktop theme dictionary (`Themes/AppTheme.axaml`, copied from
`src/Printman.Desktop/Themes/AppTheme.axaml`), finds nearby Printman Desktop and server
instances from the mDNS records that Printman publishes for its shared printers, and
opens `printman://pair` pairing links and QR payloads. The Android-specific parts
(PrintService, share intents, PDF rendering, the HTML-to-PDF WebView with network
blocked, Keystore encryption, the in-app QR scanner and network service discovery for
QR pairing) use the .NET for Android bindings. No Java or Kotlin sources are used.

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

English, Italian, Spanish, French, German, and Portuguese. Translations live in
`src/Printman.Mobile/Localization/Strings*.resx`.

## Limitations

- The app needs a running Printman server; it cannot print without one.
- Legacy servers may not report batch status or extended capabilities.
- Physical printer testing depends on the server and its printers. Use a virtual
  printer or `--output-dir` for automated tests.

## License

MIT. See [LICENSE](LICENSE).
