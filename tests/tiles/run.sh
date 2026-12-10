#!/bin/bash
# Runs tiles.exe from a package folder of its own (package identity: the tiles are saved), with server.py serving its
# periodic URIs, then again to read them back, and prints the package's Settings\tiles.xml.
#   PREFIX=...   the prefix (the shared one unless given)
#   PKG=...      the package folder to make and run from (build/tiles-test/pkg unless given): run.sh also makes the
#                pictures and the manifest a launcher shows the tile with
#   RUN_DIR=...  where tiles.exe runs from (PKG unless given): a launcher's copy of the package, set up from PKG
#   PORT=...     the server's port (one free unless given); the server is left running with KEEP_SERVER=1
TEST_PREFIX="${PREFIX:-}"
source "$(dirname "$0")/../../scripts/common.sh"
HERE="$(cd "$(dirname "$0")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
PREFIX="${TEST_PREFIX:-$PREFIX}"
PKG="${PKG:-$REPO/build/tiles-test/pkg}"
export WINEPREFIX="$PREFIX" PATH="$WINE_ROOT/bin:$PATH" WINEDEBUG="${WINEDEBUG:--all}"
python3 -I "$HERE/make-package.py" "$PKG" "$HERE/tiles.exe" || exit 1
RUN_DIR="${RUN_DIR:-$PKG}"
cp "$HERE/tiles.exe" "$RUN_DIR/" 2>/dev/null
exec 3< <(exec python3 -I "$HERE/server.py" ${PORT:-})
read -r PORT <&3
[ -z "$KEEP_SERVER" ] && trap 'kill %1 2>/dev/null; pkill -f "tests/tiles/server.py" 2>/dev/null' EXIT
echo "server on port $PORT"
# a picture in the app's LocalState (ms-appdata:///local/photo.png)
FAMILY=$(python3 -I "$REPO/scripts/uwptool.py" family "$PKG")
USERDIR="$(winepath -u 'C:\users' 2>/dev/null)/$USER"
LOCAL="$USERDIR/AppData/Local/Packages/$FAMILY/LocalState"
mkdir -p "$LOCAL" && cp "$PKG/Assets/photo.png" "$LOCAL/photo.png"
wine "$RUN_DIR/tiles.exe" send "$PORT" || exit 1
wine "$RUN_DIR/tiles.exe" check || exit 1
cat "$USERDIR/AppData/Local/Packages/$FAMILY/Settings/tiles.xml"
