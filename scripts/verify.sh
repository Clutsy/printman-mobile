#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

# Mirrors .github/workflows/build.yml (minus the coverage ratchet, which needs pwsh).
# Tests target net10.0-windows on Windows and net10.0 elsewhere (same split as src/Printman).
export EnableWindowsTargeting=true

echo "[verify] dotnet restore"
dotnet restore Printman.slnx
echo "[verify] dotnet build (Release)"
dotnet build Printman.slnx --no-restore --configuration Release
echo "[verify] Linux flavour build (src/Printman -r linux-x64)"
dotnet build src/Printman/Printman.csproj --configuration Release -r linux-x64 --no-self-contained
echo "[verify] unit tests"
dotnet test --project tests/Printman.Tests/Printman.Tests.csproj --no-build --configuration Release
# Screenshot capture switches Avalonia to Skia. Always check the CI renderer first.
desktop_tests=(dotnet test --project tests/Printman.Desktop.Tests/Printman.Desktop.Tests.csproj --no-build --configuration Release)
echo "[verify] desktop UI tests (CI renderer)"
PRINTMAN_SHOTS_DIR= "${desktop_tests[@]}"
if [[ -n "${PRINTMAN_SHOTS_DIR:-}" ]]; then
    echo "[verify] desktop UI tests (Skia and screenshots)"
    "${desktop_tests[@]}"
fi
echo "[verify] All checks passed."
