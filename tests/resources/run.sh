#!/bin/bash
# Unpacks a bundle with language resource packages (BUNDLE, by default Gaming Services' from a Windows 11 copy) for a
# German player with uwptool extract-package, then reads strings with resprobe.exe in the unpacked folder: German
# ones come from the language resource package, as on Windows; with an English locale the app's own.
# Needs tests/resources/build.sh first. Console only (no window), in its own prefix.
set -uo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
BUNDLE="${BUNDLE:-/vm/share/win11/UWP/even more/Microsoft.GamingApp_2701.1001.36.0_x64__8wekyb3d8bbwe/gamingservices-signed.appxbundle}"
NAMES=("${@:-Resources/ChangeRelationship_AcceptFriendRequest}")
TMP=$BUILD/tests/resources/run
[ -f "$BUNDLE" ] || die "no $BUNDLE (set BUNDLE= to a bundle with language resource packages)"
rm -rf "$TMP/root" && mkdir -p "$TMP"
dir="$(LANGUAGE= LC_ALL= LANG=de_DE.UTF-8 python3 -I "$REPO/scripts/uwptool.py" extract-package "$BUNDLE" "$TMP/root" | tail -1)"
ls "$dir/.wine-pogue-resources" >/dev/null 2>&1 || die "no resource package was unpacked"
cp "$BUILD/tests/resources/resprobe.exe" "$dir/"
export PATH="$WINE_ROOT/bin:$PATH" WINEPREFIX="$TMP/prefix" WINEDEBUG="${WINEDEBUG:-err+all,fixme-all}" WINEDLLOVERRIDES="mshtml=d"
rc=0
for locale in de_DE.UTF-8 en_US.UTF-8; do
    echo "== $locale"
    LANGUAGE= LC_ALL=$locale LANG=$locale wine "$dir/resprobe.exe" "${NAMES[@]}" 2>"$TMP/wine-$locale.err" | tr -d '\r' | tee "$TMP/out-$locale"
done
grep -qi '\[de-' "$TMP/out-de_DE.UTF-8" || { echo "FAIL: no German string with a German locale"; rc=1; }
grep -qi '\[de-' "$TMP/out-en_US.UTF-8" && { echo "FAIL: a German string with an English locale"; rc=1; }
[ $rc = 0 ] && echo "ok: resource packages' strings are merged"
exit $rc
