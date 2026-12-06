#!/bin/bash
# Runs uwp.exe against server.py on this computer. Needs build-wine.sh, and a prefix updated since (PREFIX=...).
# "run.sh dialogs" also opens each picker dialog for a moment and cancels it.
TEST_PREFIX="${PREFIX:-}"   # read before common.sh, which sets PREFIX to the shared prefix (or UWP_PREFIX)
source "$(dirname "$0")/../../scripts/common.sh"
HERE="$(cd "$(dirname "$0")" && pwd)"
PREFIX="${TEST_PREFIX:-$PREFIX}"
export WINEPREFIX="$PREFIX" PATH="$WINE_ROOT/bin:$PATH" WINEDEBUG="${WINEDEBUG:--all}"
exec 3< <(exec python3 -I "$HERE/server.py")
SERVER=$!
trap 'kill $SERVER 2>/dev/null' EXIT
read -r PORT <&3
wine "$HERE/uwp.exe" "$PORT" "$@" || exit 1
# a copy in a package folder of its own, for package identity (ms-appx: links)
PKG="$(mktemp -d)"
trap 'kill $SERVER 2>/dev/null; rm -rf "$PKG"' EXIT
mkdir -p "$PKG/Assets"
echo hello > "$PKG/Assets/hello world.txt"
cp "$HERE/uwp.exe" "$PKG/"
cat > "$PKG/AppxManifest.xml" <<EOT
<?xml version="1.0" encoding="utf-8"?>
<Package><Identity Name="WineUwp.Test" Publisher="CN=wine-pogue" Version="1.0.0.0" ProcessorArchitecture="x64"/>
<Applications><Application Id="App" Executable="uwp.exe"/></Applications></Package>
EOT
wine "$PKG/uwp.exe" package
