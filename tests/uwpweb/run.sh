#!/bin/bash
# Runs uwpweb.exe (the web view engine: pages from strings, files, virtual hosts and the web, scripts both ways,
# telemetry refused) in a throwaway Wine prefix (never the shared one), removed afterwards unless given:
# tests/uwpweb/run.sh [keep-prefix-dir]. UWPWEB_TEST_OFFLINE=1 skips the live web pages.
# Exit status 0 means every check passed.
set -uo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
[ -x "$WINE_ROOT/bin/wine" ] || die "patched Wine not found in $WINE_ROOT"
[ -f "$BUILD/tests/uwpweb/uwpweb.exe" ] || die "build the test first: tests/uwpweb/build.sh"
TMP="${1:-$(mktemp -d)}"
mkdir -p "$TMP"
export WINEPREFIX="$TMP/prefix" WINEARCH=win64 PATH="$WINE_ROOT/bin:$PATH"
export WINEDLLOVERRIDES="mscoree=d" WINEDEBUG="${WINEDEBUG:-err+all}"
[ -d "$WINEPREFIX" ] || { info "Creating a test prefix in $WINEPREFIX"; WINEDLLOVERRIDES="mscoree=d" wineboot -i >/dev/null 2>&1; wineserver -w; }
cp "$BUILD/tests/uwpweb/uwpweb.exe" "$WINEPREFIX/drive_c/"
cd "$WINEPREFIX/drive_c" || exit 1
timeout 180 wine uwpweb.exe; RC=$?
wineserver -w
[ -z "${1:-}" ] && { cd / && rm -rf "${TMP:?}"; }
exit $RC
