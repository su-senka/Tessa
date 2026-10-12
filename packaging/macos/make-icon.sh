#!/usr/bin/env bash
# Renders the app icon (icon/render-icon.cs) and builds packaging/macos/Tessa.icns.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
dotnet run "$here/icon/render-icon.cs" -- "$work/Tessa.iconset"
iconutil --convert icns --output "$here/Tessa.icns" "$work/Tessa.iconset"
echo "Wrote $here/Tessa.icns"
