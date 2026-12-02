#!/bin/bash
# Runs uwp.exe against server.py on this computer. Needs build-wine.sh, and a prefix updated since (PREFIX=...).
# "run.sh dialogs" also opens each picker dialog for a moment and cancels it.
source "$(dirname "$0")/../../scripts/common.sh"
HERE="$(cd "$(dirname "$0")" && pwd)"
PREFIX="${PREFIX:-$HOME/.local/share/wine-uwp/prefix}"
export WINEPREFIX="$PREFIX" PATH="$WINE_ROOT/bin:$PATH" WINEDEBUG="${WINEDEBUG:--all}"
exec 3< <(exec python3 -I "$HERE/server.py")
SERVER=$!
trap 'kill $SERVER 2>/dev/null' EXIT
read -r PORT <&3
wine "$HERE/uwp.exe" "$PORT" "$@"
