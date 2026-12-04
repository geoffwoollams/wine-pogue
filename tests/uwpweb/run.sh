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
# a prefix of our own is removed however the test ends (it is 1.8 GB)
[ -z "${1:-}" ] && trap 'wineserver -k >/dev/null 2>&1; cd / && rm -rf "${TMP:?}"' EXIT
export WINEPREFIX="$TMP/prefix" WINEARCH=win64 PATH="$WINE_ROOT/bin:$PATH"
export WINEDLLOVERRIDES="mscoree=d" WINEDEBUG="${WINEDEBUG:-err+all}"
[ -d "$WINEPREFIX" ] || { info "Creating a test prefix in $WINEPREFIX"; WINEDLLOVERRIDES="mscoree=d" wineboot -i >/dev/null 2>&1; wineserver -w; }
cp "$BUILD/tests/uwpweb/uwpweb.exe" "$WINEPREFIX/drive_c/"
cd "$WINEPREFIX/drive_c" || exit 1
if [ -n "${UWPWEB_PAGE:-}" ]; then   # UWPWEB_PAGE=/path/page.html [UWPWEB_SECONDS=10]: run one page, print its messages and errors
    cp "$UWPWEB_PAGE" "$WINEPREFIX/drive_c/page.html"
    for f in ${UWPWEB_FILES:-}; do cp "$f" "$WINEPREFIX/drive_c/"; done
    [ -n "${UWPWEB_MESSAGE:-}" ] && cp "$UWPWEB_MESSAGE" "$WINEPREFIX/drive_c/message.json" && export UWPWEB_MESSAGE='C:\message.json'
    [ -n "${UWPWEB_MESSAGE2:-}" ] && cp "$UWPWEB_MESSAGE2" "$WINEPREFIX/drive_c/message2.json" && export UWPWEB_MESSAGE2='C:\message2.json'
    [ -n "${UWPWEB_SITE:-}" ] && cp -r "$UWPWEB_SITE"/. "$WINEPREFIX/drive_c/"   # UWPWEB_SITE=folder: its files, for UWPWEB_URL's path
    timeout 180 wine uwpweb.exe 'C:\page.html' "${UWPWEB_SECONDS:-10}"; RC=$?
    [ -f "$WINEPREFIX/drive_c/capture.png" ] && cp "$WINEPREFIX/drive_c/capture.png" "${UWPWEB_CAPTURE:-$BUILD/tests/uwpweb/capture.png}"
else
    timeout 180 wine uwpweb.exe; RC=$?
fi
wineserver -w
exit $RC
