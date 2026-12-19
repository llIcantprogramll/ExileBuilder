#!/usr/bin/env bash
# Builds ExileBuilder's Windows release: a self-contained app (no .NET needed) and
# Velopack's installer (ExileBuilder-win-Setup.exe), update packages and portable zip.
# Works on Windows (Git Bash) or Linux (vpk cross-packs for Windows).
#   tools/release.sh 1.0.0
set -euo pipefail
version="${1:?version, for example 1.0.0}"
root="$(cd "$(dirname "$0")/.." && pwd)"
out="$root/dist/release"
app="$out/app"
rm -rf "$app"
mkdir -p "$app"
# Both executables self-contained into one folder (they share the runtime files).
dotnet publish "$root/src/ExileBuilder.App" -c Release -r win-x64 --self-contained -p:Version="$version" -p:DebugType=none -o "$app"
dotnet publish "$root/src/ExileBuilder.EngineHost" -c Release -r win-x64 --self-contained -p:DebugType=none -o "$app"
# Velopack needs zstd to build the small update packages (deltas) on Linux.
if [[ "$(uname -s)" == Linux ]] && ! command -v zstd >/dev/null; then echo "Install zstd first (sudo apt install zstd)"; exit 1; fi
vpk_cmd=(vpk)
if [[ "$(uname -s)" != MINGW* && "$(uname -s)" != MSYS* ]]; then vpk_cmd=(vpk "[win]"); fi
"${vpk_cmd[@]}" pack \
  --packId ExileBuilder \
  --packVersion "$version" \
  --packDir "$app" \
  --mainExe ExileBuilder.exe \
  --packTitle "ExileBuilder" \
  --packAuthors "ExileBuilder contributors" \
  --icon "$root/src/ExileBuilder.App/Assets/exilebuilder.ico" \
  --outputDir "$out/installer"
echo "Release $version is in $out/installer"
