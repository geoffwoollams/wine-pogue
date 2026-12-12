#!/bin/bash
# Runs sockets.exe in the wine-pogue prefix (needs build-wine.sh done)
source "$(dirname "$0")/../../scripts/common.sh"
PREFIX="${PREFIX:-$HOME/.local/share/wine-pogue/prefix}"
export WINEPREFIX="$PREFIX" PATH="$WINE_ROOT/bin:$PATH" WINEDEBUG="${WINEDEBUG:--all}"
wine "$(dirname "$0")/sockets.exe"
