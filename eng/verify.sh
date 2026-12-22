#!/usr/bin/env bash
# Runs every OPEN-LRD verification suite in one command so forgetting a runner is impossible.
# Usage: ./eng/verify.sh [--skip-scale-gate] [--skip-desktop]
set -euo pipefail
cd "$(dirname "$0")/.."

skip_scale_gate=0
skip_desktop=0
for arg in "$@"; do
  case "$arg" in
    --skip-scale-gate) skip_scale_gate=1 ;;
    --skip-desktop) skip_desktop=1 ;;
    *) echo "unknown argument: $arg" >&2; exit 2 ;;
  esac
done

windows=0
case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*) windows=1 ;;
esac
if [[ $windows -eq 1 ]]; then
  targeting=()
else
  targeting=(-p:EnableWindowsTargeting=true)
fi

step() {
  echo
  echo "=== $*"
  "$@"
}

step dotnet build OPEN-LRD.slnx "${targeting[@]}"
step dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj
if [[ $skip_scale_gate -eq 0 ]]; then
  step dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --scale-gate
fi
if [[ $skip_desktop -eq 0 && $windows -eq 1 ]]; then
  step dotnet run --project OPEN-LRD.Desktop/Tests/OPEN-LRD.Desktop.Tests.csproj
fi
step dotnet run --project OPEN-LRD.ModelFormats.Tests/OPEN-LRD.ModelFormats.Tests.csproj
step dotnet run --project tools/ModelInspector.Tests/ModelInspector.Tests.csproj
step dotnet run --project tools/HardInspector.Tests/HardInspector.Tests.csproj

echo
echo "All verification suites passed."
