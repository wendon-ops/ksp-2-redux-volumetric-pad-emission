#!/usr/bin/env bash
# Builds the mod against your real game files and assembles dist/VolumetricPadSteam.
# Usage: ./build.sh "/path/to/Redux install" [--install]
set -euo pipefail
cd "$(dirname "$0")"
GAME="${1:-${KSP2_DIR:-}}"
if [ -z "$GAME" ] || [ ! -d "$GAME/KSP2_x64_Data/Managed" ]; then
  echo "Pass the folder that contains KSP2_x64.exe (your Redux install): ./build.sh \"/path/to/game\"" >&2; exit 1
fi
rm -rf build dist/VolumetricPadSteam; mkdir -p dist/VolumetricPadSteam
dotnet build src/VolumetricPadSteam.csproj -c Release -o build -p:KSP2Dir="$GAME"
cp build/VolumetricPadSteam.dll mod/swinfo.json mod/config.json dist/VolumetricPadSteam/
echo "Built dist/VolumetricPadSteam"
if [ "${2:-}" = "--install" ]; then
  mkdir -p "$GAME/mods/VolumetricPadSteam"
  # keep an existing config.json so tweaks survive a rebuild
  [ -f "$GAME/mods/VolumetricPadSteam/config.json" ] && cp "$GAME/mods/VolumetricPadSteam/config.json" /tmp/vps-config.keep
  cp dist/VolumetricPadSteam/* "$GAME/mods/VolumetricPadSteam/"
  [ -f /tmp/vps-config.keep ] && mv /tmp/vps-config.keep "$GAME/mods/VolumetricPadSteam/config.json"
  echo "Installed to $GAME/mods/VolumetricPadSteam"
fi
