#!/bin/bash
# The Windows 10 Mobile test app (tests/clr/mobileapp.cs, packaged as tests/clr/packagemobile10) through Pogue, end to
# end as a player gets it: an x86 .appx for the Windows.Mobile device family installed as Pogue's Install does
# (pogue --test-setup), started as Pogue's Play does (pogue --run), in a headless gamescope, with a screenshot of the
# phone window, then removed again (pogue --test-remove). Everything lives in a folder of its own (Pogue's data and
# settings, wine-pogue's prefix and logs): the player's library is never touched.
# Usage: tests/clr/pogue-mobile.sh [POGUE] [RUNNER]
#        POGUE: Pogue's binary (default ~/src/wine-uwp-gui/app/pogue-x86_64)
#        RUNNER: a runner folder or this checkout (default: Pogue's staged runner of this checkout,
#                ~/.local/share/pogue/runners/dev, made by `pogue --test-stage-dev`, else this checkout)
# Needs tests/clr/build.sh first. Exit status 0 means every check passed.
set -uo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
POGUE="${1:-$HOME/src/wine-uwp-gui/app/pogue-x86_64}"
RUNNER="${2:-$HOME/.local/share/pogue/runners/dev}"
[ -x "$RUNNER/bin/wine" ] || RUNNER="$REPO"
[ -x "$POGUE" ] || die "Pogue not found: $POGUE"
[ -f "$BUILD/tests/clr/mobileapp32.exe" ] || die "build the tests first: tests/clr/build.sh"
# a gamescope whose headless backend takes screenshots (build/rb: rebuilt for that), else the system's
GAMESCOPE="${GAMESCOPE:-$BUILD/rb/bin/gscope-rb}"
[ -x "$GAMESCOPE" ] || GAMESCOPE=gamescope
command -v "$GAMESCOPE" >/dev/null || die "gamescope is needed (headless)"
NAME=WinePogue.ClrTestMobile10
T="$BUILD/clr/pogue-mobile"
rm -rf "$T" && mkdir -p "$T/pkg" "$T/home"
# Pogue's and wine-pogue's folders, all inside $T
export XDG_DATA_HOME="$T/home/data" XDG_CONFIG_HOME="$T/home/config" XDG_CACHE_HOME="$T/home/cache"
export WINE_UWP_DIR="$RUNNER" WINEDEBUG="${WINEDEBUG:-err+all,fixme-all}" CLRTEST_LINGER=1
unset UWP_DATA_DIR UWP_LOGS
# the frameworks and the .NET runtime already fetched by build.sh: no download again
mkdir -p "$XDG_DATA_HOME/wine-pogue/frameworks" && cp -rl "$BUILD/clr/store/clr" "$XDG_DATA_HOME/wine-pogue/frameworks/" 2>/dev/null

# the package a player downloads: one .appx file
cp "$REPO/tests/clr/packagemobile10/AppxManifest.xml" "$BUILD/tests/clr/mobileapp32.exe" "$T/pkg/"
python3 -I -c 'import base64,sys; open(sys.argv[1],"wb").write(base64.b64decode(
"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="))' "$T/pkg/Logo.png"
(cd "$T/pkg" && python3 -I -c 'import sys, zipfile; z = zipfile.ZipFile(sys.argv[1], "w", zipfile.ZIP_DEFLATED)
for f in sys.argv[2:]: z.write(f)' "$T/PhoneTest.appx" AppxManifest.xml mobileapp32.exe Logo.png)

info "Pogue installs $T/PhoneTest.appx"
"$POGUE" --test-setup "$T/PhoneTest.appx" > "$T/setup.out" 2>&1 || { tail -20 "$T/setup.out"; die "pogue --test-setup failed"; }
tail -2 "$T/setup.out" | sed 's/^/  /'

info "Pogue plays it (headless gamescope, phone mode chosen by Pogue/wine-pogue for a Windows 10 Mobile app)"
# the screenshot is taken from inside gamescope (gamescopectl finds it there) while the app lingers on its results
export T NAME
timeout -s KILL 150 "$GAMESCOPE" --backend headless -W 1280 -H 1024 -w 1280 -h 1024 -- bash -c '
    (for i in $(seq 1 60); do
         sleep 1
         log="$(ls -t "$XDG_DATA_HOME"/wine-pogue/logs/run-"$NAME"-*.log 2>/dev/null | head -1)"
         [ -n "$log" ] && grep -q "StatusBar.HideAsync" "$log" 2>/dev/null && break
     done
     sleep 1; gamescopectl screenshot "$T/phone.png" >/dev/null 2>&1) &
    exec "$0" --run "$NAME" --from-gui' "$POGUE" > "$T/run.out" 2>&1
log="$(ls -t "$XDG_DATA_HOME"/wine-pogue/logs/run-"$NAME"-*.log 2>/dev/null | head -1)"
grep -E "^(ok|FAIL|runtime) |checks" "$log" 2>/dev/null | sed 's/^/  /'
RC=0
grep -q "^all checks passed" "$log" 2>/dev/null || { RC=1; info "FAILED (log in ${log:-$T/run.out})"; }
[ -f "$T/phone.png" ] && info "screenshot: $T/phone.png"

info "Pogue removes it"
"$POGUE" --test-remove "$NAME" --data > "$T/remove.out" 2>&1 || { RC=1; tail -5 "$T/remove.out"; info "pogue --test-remove failed"; }
tail -1 "$T/remove.out" | sed 's/^/  /'
[ $RC = 0 ] && info "the Windows 10 Mobile app passed through Pogue" || info "the Windows 10 Mobile app FAILED through Pogue"
exit $RC
