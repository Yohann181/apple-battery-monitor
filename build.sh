#!/usr/bin/env bash
# Builds, tests and packages Apple Battery Monitor.
# Works on macOS, Linux and Windows (Git Bash); needs the .NET 10 SDK.
#
#   ./build.sh            tests + self-contained executables for x64 and ARM64
#   COMPACT=1 ./build.sh  experimental trimmed executables (~53 MB instead of ~130 MB)
set -euo pipefail
cd "$(dirname "$0")"

version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
release=artifacts/release
rm -rf "$release" artifacts/publish
mkdir -p "$release"

echo "== Tests"
dotnet test --project tests/AppleBatteryMonitor.Core.Tests -c Release

extra=()
suffix=""
if [[ "${COMPACT:-}" == "1" ]]; then
  extra+=(-p:Compact=true)
  suffix="-compact"
fi

for rid in win-x64 win-arm64; do
  echo "== Publication $rid"
  dotnet publish src/AppleBatteryMonitor -c Release -r "$rid" -o "artifacts/publish/$rid" ${extra[@]+"${extra[@]}"}
  cp "artifacts/publish/$rid/AppleBatteryMonitor.exe" "$release/AppleBatteryMonitor-$version-$rid$suffix.exe"
done

(cd "$release" && if command -v sha256sum >/dev/null; then sha256sum ./*.exe; else shasum -a 256 ./*.exe; fi > SHA256SUMS.txt)
echo "== Terminé"
ls -lh "$release"
