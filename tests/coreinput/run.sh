#!/bin/bash
# Runs coreinput.exe (CoreWindow key handlers added and removed as games do) in a throwaway Wine prefix (never the
# shared one), removed afterwards unless given: tests/coreinput/run.sh [keep-prefix-dir]. Opens a window for a moment,
# twice: with a title bar (WINE_CORE_WINDOWED) and borderless, starting full screen.
# Exit status 0 means every check passed.
set -uo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
[ -x "$WINE_ROOT/bin/wine" ] || die "patched Wine not found in $WINE_ROOT"
[ -f "$BUILD/tests/coreinput/coreinput.exe" ] || die "build the test first: tests/coreinput/build.sh"
TMP="${1:-$(mktemp -d)}"
mkdir -p "$TMP"
export WINEPREFIX="$TMP/prefix" WINEARCH=win64 PATH="$WINE_ROOT/bin:$PATH"
export WINEDLLOVERRIDES="mscoree,mshtml=d" WINEDEBUG="${WINEDEBUG:-err+all}"
[ -d "$WINEPREFIX" ] || { info "Creating a test prefix in $WINEPREFIX"; wineboot -i >/dev/null 2>&1; wineserver -w; }
cp "$BUILD/tests/coreinput/coreinput.exe" "$WINEPREFIX/drive_c/"
cd "$WINEPREFIX/drive_c" || exit 1
echo "with a title bar:"
WINE_CORE_WINDOWED=1 timeout 60 wine coreinput.exe; RC=$?
echo "borderless, full screen:"
timeout 60 wine coreinput.exe || RC=1
wineserver -w
[ -z "${1:-}" ] && { cd / && rm -rf "${TMP:?}"; }
exit $RC
