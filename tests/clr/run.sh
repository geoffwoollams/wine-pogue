#!/bin/bash
# Runs the IL-only WinRT test apps (tests/clr/build.sh) on CoreCLR in a throwaway Wine prefix (never the shared one),
# set up as for a player's app: uwptool.py install-clr puts the .NET Core runtime (x64 and x86) and the WinRT metadata
# in it. The XAML app runs in a headless gamescope (Xvfb when there is no gamescope). Each app runs as 64-bit and as
# 32-bit (*32.exe: Any CPU preferring 32-bit), then once more as a Windows 8.1 and a Windows Phone 8.1 app package set
# up by setup-prefix.sh.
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
# the clips the media checks read (media/clip.mp4: H.264 640x360 + AAC 44.1 kHz mono, as the transcoder and encoding
# profile checks expect; media/test.flac), made with ffmpeg; without ffmpeg those checks say so and pass
if command -v ffmpeg >/dev/null && [ ! -f media/clip.mp4 ]; then
    mkdir -p media
    ffmpeg -nostdin -loglevel error -y -f lavfi -i testsrc=size=640x360:rate=30:duration=5 \
        -f lavfi -i sine=frequency=440:sample_rate=44100:duration=5 -c:v libx264 -pix_fmt yuv420p \
        -c:a aac -ac 1 -shortest media/clip.mp4 &&
    ffmpeg -nostdin -loglevel error -y -f lavfi -i sine=frequency=660:sample_rate=44100:duration=2 \
        -c:a flac media/test.flac || info "could not make the media clips"
fi
if command -v gamescope >/dev/null; then HEADLESS=(gamescope --backend headless -W 1280 -H 720 -w 1280 -h 720 --)
else HEADLESS=(xvfb-run -a -s "-screen 0 1280x720x24"); fi
RC=0
# xamlphone: the XAML app in phone mode (a portrait window the app turns sideways)
for t in winrtcore winrtcore32 phoneapp phoneapp32 audiograph audiograph32 xamlapp xamlapp32 xamlphone; do
    info "$t"
    out="$BUILD/clr/$t.out"
    case $t in xamlphone) WINE_UWP_PHONE=1 timeout 120 "${HEADLESS[@]}" timeout 60 wine xamlapp.exe > "$out" 2>&1 ;;
               xaml*) timeout 120 "${HEADLESS[@]}" timeout 60 wine $t.exe > "$out" 2>&1 ;;
               *) timeout 60 wine $t.exe > "$out" 2>&1 ;; esac
    grep -E "^(ok|FAIL|runtime) |check|err:" "$out" | grep -v "err:setupapi" | sed 's/^/  /'
    grep -q "^all checks passed" "$out" || { RC=1; info "$t FAILED (output in $out)"; }
    wineserver -w
done
# the same apps as a player's: packages (tests/clr/package81: the XAML app as a Windows 8.1 app; tests/clr/packagephone:
# the Phone app as a Windows Phone 8.1 app; tests/clr/packagemobile: as a Windows 10 Mobile app; tests/clr/packagearm:
# built for ARM, as a Windows Phone 8.1 .appx for ARM phones; tests/clr/packagemobile10: a Windows 10 Mobile XAML app
# with the status bar and the hardware buttons; all in phone mode)
# set up with setup-prefix.sh and started with run-app.sh, in a data folder of their own (their own prefix, store and
# logs; nothing of the player's is touched)
export UWP_DATA_DIR="$TMP/data"
mkdir -p "$UWP_DATA_DIR/frameworks" && cp -rl "$BUILD/clr/store/clr" "$UWP_DATA_DIR/frameworks/" 2>/dev/null   # no download again
for pkg in package81:WinePogue.ClrTest81:xamlapp32.exe packagephone:WinePogue.ClrTestPhone:phoneapp32.exe \
           packagemobile:WinePogue.ClrTestMobile:phoneapp32.exe packagearm:WinePogue.ClrTestArm:phoneapparm.exe \
           packagemobile10:WinePogue.ClrTestMobile10:mobileapp32.exe; do
    IFS=: read -r t name exe <<< "$pkg"
    info "$t (setup-prefix.sh and run-app.sh)"
    PKG="$TMP/$t" && mkdir -p "$PKG"
    cp "$REPO/tests/clr/$t/AppxManifest.xml" "$BUILD/tests/clr/$exe" "$PKG/"
    python3 -I -c 'import base64,sys; open(sys.argv[1],"wb").write(base64.b64decode(
"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="))' "$PKG/Logo.png"
    # packagearm: an ARM .appx file, unpacked by setup-prefix.sh as a player's would be
    if [ $t = packagearm ]; then
        (cd "$PKG" && python3 -I -c 'import sys, zipfile; z = zipfile.ZipFile(sys.argv[1], "w")
for f in sys.argv[2:]: z.write(f)' "$TMP/$t.appx" AppxManifest.xml "$exe" Logo.png) && PKG="$TMP/$t.appx"
    fi
    if "$REPO/scripts/setup-prefix.sh" "$PKG" --no-shortcut > "$BUILD/clr/$t-setup.out" 2>&1; then
        "${HEADLESS[@]}" timeout 60 "$REPO/scripts/run-app.sh" "$name" 40 > "$BUILD/clr/$t.out" 2>&1
        log="$(ls -t "$UWP_DATA_DIR"/logs/run-"$name"-*.log 2>/dev/null | head -1)"
        grep -E "^(ok|FAIL|runtime) |checks" "$log" 2>/dev/null | sed 's/^/  /'
        grep -q "^all checks passed" "$log" 2>/dev/null || { RC=1; info "$t FAILED (log in ${log:-$BUILD/clr/$t.out})"; }
    else
        RC=1; info "$t: setup-prefix.sh FAILED (output in $BUILD/clr/$t-setup.out)"
    fi
done
unset UWP_DATA_DIR

[ $RC = 0 ] && info "all CLR tests passed" || info "some CLR tests FAILED"
if [ -z "${1:-}" ]; then cd / && rm -rf "${TMP:?}"; fi
exit $RC
