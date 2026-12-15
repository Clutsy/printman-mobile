# AGENTS.md — Printman Mobile

This repository contains only the native Android client. The Printman server source
is not part of this repository. Do not add server code or a WebView UI.

## Architecture

- Kotlin + XML layouts + ViewBinding. No Compose, no WebView UI.
- `src/Printman.Mobile/app/src/main/java/com/eslamx7/printman/mobile/`
  - `net/` — direct HTTP API client, SSE client, session handling.
  - `data/` — models, parsers, repositories, settings.
  - `ui/` — activities/fragments, preview dialog, shared UI helpers.
  - `print/` — Android `PrintService` and print-job mapping.
  - `util/` — file staging, page selection, validation.
- The app calls the Printman server directly. Do not add a proxy or cloud service.
- Keep the Android `PrintService` working: every saved server's printers must appear
  in the system print dialog, and jobs must upload the PDF to the server.
- Keep `allowBackup=false` and PIN encryption through Android Keystore.

## Build and test

Use JDK 17 and Gradle 8.13. The Android SDK must provide API 36.1.

```bash
gradle -p src/Printman.Mobile testDebugUnitTest assembleDebug
```

Do not print to physical printers in tests. Use a test server with `--output-dir`
or a virtual printer. Never send test jobs to a real printer.

## UI rules

- Keep edge-to-edge insets on every activity.
- Keep light and dark colors in `values/` and `values-night/`.
- Add every new string to all locale files: `values`, `values-it`, `values-es`,
  `values-fr`, `values-de`, `values-pt`. Keep placeholders identical.
- Keep the adaptive icon and its monochrome layer for Android themed icons.
- Keep the page modes: all, even, odd, range, single page. Even/odd must be converted
  to explicit page numbers per file because the server accepts explicit expressions.
- Keep file sources: gallery, files, and PDF.

## Power and network rules

- Do not poll while a screen is hidden or paused.
- Keep queue polling at 8 seconds or slower.
- Keep printer discovery debounced and rate-limited.
- Use `lifecycleScope`/`viewLifecycleOwner` and cancel jobs in `onDestroyView`.
- Do not add background services, wake locks, or periodic alarms.

## Release

The GitHub Actions workflow builds the debug APK. A release APK must be signed with
a private keystore; never commit keystores or passwords.
