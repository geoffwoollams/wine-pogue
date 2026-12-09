#!/bin/bash
# Runs the IL-only WinRT test apps (tests/clr/build.sh) on CoreCLR in a throwaway Wine prefix (never the shared one),
# set up as for a player's app: uwptool.py install-clr puts the .NET Core runtime (x64 and x86) and the WinRT metadata
# in it. The XAML app runs in a headless gamescope (Xvfb when there is no gamescope). Each app runs as 64-bit and as
# 32-bit (*32.exe: Any CPU preferring 32-bit), then once more as a Windows 8.1 app package set up by setup-prefix.sh.
# Removes its folder afterwards unless given: tests/clr/run.sh [folder]
# Exit status 0 means every check passed.
set -uo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
[ -x "$WINE_ROOT/bin/wine" ] || die "patched Wine not found in $WINE_ROOT"
[ -f "$BUILD/tests/clr/xamlapp.exe" ] || die "build the tests first: tests/clr/build.sh"
TMP="${1:-$BUILD/clr/test-run}"
export WINEPREFIX="$TMP/prefix" WINEARCH=win64 PATH="$WINE_ROOT/bin:$PATH"
# mscoree stays on: it is what starts CoreCLR for these apps
export WINEDLLOVERRIDES="mshtml=d" WINE_CORE_WINDOWED=1 WINEDEBUG="${WINEDEBUG:-err+all,fixme-all}"
[ -d "$WINEPREFIX" ] || { info "Creating a test prefix in $WINEPREFIX"; wineboot -i >/dev/null 2>&1; wineserver -w; }
python3 -I "$REPO/scripts/uwptool.py" install-clr "$WINEPREFIX/drive_c" "$BUILD/clr/store" x64 x86 | sed 's/^/  /' ||
    die "could not install the .NET Core runtime"
mkdir -p "$WINEPREFIX/drive_c/clrtest" && cd "$WINEPREFIX/drive_c/clrtest" || exit 1
cp "$BUILD"/tests/clr/*.exe .
if command -v gamescope >/dev/null; then HEADLESS=(gamescope --backend headless -W 1280 -H 720 -w 1280 -h 720 --)
else HEADLESS=(xvfb-run -a -s "-screen 0 1280x720x24"); fi
RC=0
for t in winrtcore winrtcore32 xamlapp xamlapp32; do
    info "$t"
    out="$BUILD/clr/$t.out"
    case $t in xaml*) timeout 120 "${HEADLESS[@]}" timeout 60 wine $t.exe > "$out" 2>&1 ;;
               *) timeout 60 wine $t.exe > "$out" 2>&1 ;; esac
    grep -E "^(ok|FAIL|runtime) |check|err:" "$out" | grep -v "err:setupapi" | sed 's/^/  /'
    grep -q "^all checks passed" "$out" || { RC=1; info "$t FAILED (output in $out)"; }
    wineserver -w
done
# the same app as a player's Windows 8.1 app: a package (tests/clr/package81) set up with setup-prefix.sh and started
# with run-app.sh, in a data folder of its own (its own prefix, store and logs; nothing of the player's is touched)
info "package81 (setup-prefix.sh and run-app.sh)"
PKG="$TMP/package81" && mkdir -p "$PKG"
cp "$REPO/tests/clr/package81/AppxManifest.xml" "$BUILD/tests/clr/xamlapp32.exe" "$PKG/"
python3 -I -c 'import base64,sys; open(sys.argv[1],"wb").write(base64.b64decode(
"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="))' "$PKG/Logo.png"
export UWP_DATA_DIR="$TMP/data"
mkdir -p "$UWP_DATA_DIR/frameworks" && cp -rl "$BUILD/clr/store/clr" "$UWP_DATA_DIR/frameworks/" 2>/dev/null   # no download again
if "$REPO/scripts/setup-prefix.sh" "$PKG" --no-shortcut > "$BUILD/clr/package81-setup.out" 2>&1; then
    "${HEADLESS[@]}" timeout 60 "$REPO/scripts/run-app.sh" WinePogue.ClrTest81 40 > "$BUILD/clr/package81.out" 2>&1
    log="$(ls -t "$UWP_DATA_DIR"/logs/run-WinePogue.ClrTest81-*.log 2>/dev/null | head -1)"
    grep -E "^(ok|FAIL|runtime) |checks" "$log" 2>/dev/null | sed 's/^/  /'
    grep -q "^all checks passed" "$log" 2>/dev/null || { RC=1; info "package81 FAILED (log in ${log:-$BUILD/clr/package81.out})"; }
else
    RC=1; info "package81: setup-prefix.sh FAILED (output in $BUILD/clr/package81-setup.out)"
fi
unset UWP_DATA_DIR

[ $RC = 0 ] && info "all CLR tests passed" || info "some CLR tests FAILED"
if [ -z "${1:-}" ]; then cd / && rm -rf "${TMP:?}"; fi
exit $RC
