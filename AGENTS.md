# AGENTS.md — Printman Mobile

This repository contains only the native Android client. The Printman server source
is not part of this repository. Do not add server code or a WebView UI.

## Architecture

- .NET 10 Android app written in C#, with Avalonia 12.2.2 for the UI.
  No Java or Kotlin sources, no XML layouts, no Compose, no WebView UI.
- `src/Printman.Mobile/`
  - `Core/` — direct HTTP API client, SSE client, models, parsers, repositories,
    settings, file staging, page selection and validation, the Android `PrintService`
    and print-job mapping, QR capture helpers, nearby-server discovery
    (`Core/Discovery/PrintmanNsdParser.cs`, `Core/NsdDiscoveryService.cs`).
  - `UI/` — Avalonia views built in C# (`MainView`, tabs, overlays, dialogs, theme
    palettes in `Theme.cs`, icons).
  - `Localization/` — `Strings.resx` plus five satellite `.resx` files.
  - `Resources/` — Android resources: adaptive icon, print-service XML, locales
    config, file-provider paths, splash and theme styles.
  - `Properties/AndroidManifest.xml` — manifest (`allowBackup=false`, cleartext true).
- The app calls the Printman server directly. Do not add a proxy or cloud service.
- Keep the Android `PrintService` working: every saved server's printers must appear
  in the system print dialog, and jobs must upload the PDF to the server.
- Keep `allowBackup=false` and PIN encryption through Android Keystore (AES-GCM).
- Keep existing SharedPreferences names and JSON keys so data from earlier versions
  still loads.

## Build and test

Use the .NET 10 SDK with the `android` workload and an Android SDK that provides
platform API 36.

```bash
dotnet workload install android
dotnet test tests/Printman.Mobile.Tests/Printman.Mobile.Tests.csproj
dotnet publish src/Printman.Mobile/Printman.Mobile.csproj -c Release
```

If the Android SDK is not found automatically, pass
`-p:AndroidSdkDirectory="<path to Android SDK>"`.

The Release APK is written to
`src/Printman.Mobile/bin/Release/net10.0-android/com.eslamx7.printman.mobile-Signed.apk`.
Keep `RuntimeIdentifiers` covering `android-arm` (`armeabi-v7a`), `android-arm64`,
and `android-x64`. Release must stay linked (`SdkOnly`) with profile-guided AOT so
32-bit ARM devices start quickly. For local UI work the Debug build
(`dotnet build ... -c Debug`) is acceptable; its APK is written to
`src/Printman.Mobile/bin/Debug/net10.0-android/com.eslamx7.printman.mobile-Signed.apk`.

Do not print to physical printers in tests. Use a test server with `--output-dir`
or a virtual printer. Never send test jobs to a real printer.

## UI rules

- Keep edge-to-edge insets on every screen: use `MainView` safe-area handling
  (`ISafeAware`) for overlays and dialogs.
- Shared light and dark color tokens live in `Themes/AppTheme.axaml`, copied verbatim
  from `src/Printman.Desktop/Themes/AppTheme.axaml`. `UI/Theme.cs` reads them by key
  (`Themes/ThemeKeys.cs`) and defines only mobile-only tokens. Keep both aligned with
  the Printman 2.6.0 colors.
- Nearby-server discovery reads the `_ipp._tcp` TXT keys that Printman advertises
  (`ty`/`product` with "Printman" and `adminurl`). Do not list services without `adminurl`
  or without the Printman marker.
- Keep the `printman://pair` deep link and `ServerEditOverlay` pairing prefill working.
- Add every new string to all six `.resx` files: `Strings.resx`, `Strings.it.resx`,
  `Strings.es.resx`, `Strings.fr.resx`, `Strings.de.resx`, `Strings.pt.resx`.
  Keep placeholders identical.
- Keep the adaptive icon and its monochrome layer for Android themed icons.
- Keep the page modes: all, even, odd, range, single page. Even/odd must be converted
  to explicit page numbers per file because the server accepts explicit expressions.
- Keep file sources: gallery, files, and PDF.
- The UI is built in C# (no XAML views apart from `App.axaml`). Views must rebuild
  with current palette and language when the theme or language changes.

## Power and network rules

- Do not poll while a screen is hidden or paused. Start polling in `OnShown`, stop it
  in `OnHidden`.
- Keep queue polling at 8 seconds or slower, and skip polling while SSE is connected.
- Keep printer discovery debounced and rate-limited.
- Cancel long-running work with `CancellationTokenSource` when a tab is reloaded or
  an overlay closes; never poll from background services.
- Do not add background services, wake locks, or periodic alarms.

## Release

The GitHub Actions workflow tests the pure logic, builds the Release APK, uploads it
as an artifact, and attaches it to a GitHub Release for `v*` tags. A release APK must
be signed with a private keystore; never commit keystores or passwords.
