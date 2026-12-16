#!/bin/bash
# Stages wine-pogue as a Wine runner for other launchers (Lutris, Heroic, Bottles, or plain "wine"): one folder with
# bin/wine, lib/wine/<arch>-windows (the patched Wine with DXVK's dxgi/d3d11/d3d10core and vkd3d-proton's d3d12/d3d12core
# in place of Wine's own, for 64-bit and 32-bit apps) and share/wine (with share/wine/uwp: the apps' defaults and the
# helper Wine runs to fetch frameworks). No set-up script is needed: Wine reads each app's AppxManifest.xml as it starts.
# Usage: scripts/make-runner.sh [--no-gecko] [--64only] OUTPUT_DIR [name]
#        name: the folder made in OUTPUT_DIR, default RUNNER_NAME (wine-<version>).
#        --no-gecko leaves out Wine Gecko and the web views' JavaScript (share/wine/gecko, share/wine/uwp-web): web views
#        (WebView, WebView2, casual games' ads) stay empty, and the runner is about 210 MB smaller.
#        --64only also leaves out the 32-bit Windows DLLs (lib/wine/i386-windows and the ARM ones, lib/wine/arm-windows):
#        64-bit apps only, half the size again.
# package-release.sh packs it three ways: dist/wine-pogue-runner-x86_64.tar.xz (--no-gecko, the normal one),
# dist/wine-pogue-runner-gecko-x86_64.tar.xz (everything) and dist/wine-pogue-runner-64only-x86_64.tar.xz (both options).
set -euo pipefail
source "$(dirname "$0")/common.sh"
GECKO=1 WIN32=1
while [ $# -gt 0 ]; do
    case "$1" in
        --no-gecko) GECKO=0; shift ;;
        --64only) WIN32=0 GECKO=0; shift ;;
        -*) die "unknown option $1" ;;
        *) break ;;
    esac
done
[ $# -ge 1 ] || die "usage: $0 [--no-gecko] [--64only] OUTPUT_DIR [name]"
OUT="$(realpath -m "$1")/${2:-$RUNNER_NAME}"
[ -x "$WINE_ROOT/bin/wine" ] || die "no Wine build in $WINE_ROOT: run scripts/build-wine.sh"
[ -f "$DXVK_DXGI" ] && [ -f "$DXVK_D3D11" ] && [ -f "$DXVK_D3D10CORE" ] || die "no DXVK in $BUILD/dxvk: run scripts/build-dxvk.sh"
[ -f "$DXVK32/dxgi.dll" ] && [ -f "$DXVK32/d3d11.dll" ] && [ -f "$DXVK32/d3d10core.dll" ] || die "no 32-bit DXVK in $DXVK32: run scripts/build-dxvk.sh"
read -r VKD3D_DIR WINEDLL_DIR < <(find_components) || die "component DLLs not found: install $GE_PROTON_VERSION or set GE_PROTON"
read -r VKD3D32_DIR WINEDLL32_DIR < <(find_components32) || die "32-bit component DLLs not found: install $GE_PROTON_VERSION or set GE_PROTON"

rm -rf "$OUT"
mkdir -p "$OUT"
info "Staging the runner in $OUT"
cp -a "$WINE_ROOT/bin" "$WINE_ROOT/lib" "$WINE_ROOT/share" "$OUT/"
# what only building programs needs
rm -rf "$OUT/share/man" "$OUT/share/applications"
rm -f "$OUT"/lib/*.a "$OUT"/lib/wine/*/*.a
for tool in function_grep.pl widl winebuild winecpp winedump wineg++ winegcc winemaker wmc wrc; do rm -f "$OUT/bin/$tool"; done
if [ "$GECKO" = 0 ]; then
    info "Leaving out Wine Gecko and the web views' JavaScript"
    rm -rf "$OUT/share/wine/gecko" "$OUT/share/wine/uwp-web"
fi
if [ "$WIN32" = 0 ]; then
    info "Leaving out the 32-bit Windows DLLs (x86 and ARM)"
    rm -rf "$OUT/lib/wine/i386-windows" "$OUT/lib/wine/arm-windows"
fi

# the graphics DLLs in place of Wine's own: Wine loads them as its builtin ones, and uwp.c keeps a launcher's DXVK
# or vkd3d (no CoreWindow swap chain) from replacing them for a UWP app
place() {   # place SRC DEST_DIR NAME
    cp --no-preserve=mode "$1" "$2/$3"
    chmod 644 "$2/$3"
}
W64="$OUT/lib/wine/x86_64-windows" W32="$OUT/lib/wine/i386-windows"
for dll in dxgi d3d11 d3d10core; do
    place "$BUILD/dxvk/$dll.dll" "$W64" "$dll.dll"
    if [ "$WIN32" = 1 ]; then place "$DXVK32/$dll.dll" "$W32" "$dll.dll"; fi
done
for dll in d3d12 d3d12core; do
    place "$VKD3D_DIR/$dll.dll" "$W64" "$dll.dll"
    if [ "$WIN32" = 1 ]; then place "$VKD3D32_DIR/$dll.dll" "$W32" "$dll.dll"; fi
done
# GE-Proton's windows.storage serves in place of ours, ours staying as uwp-storage.dll for the classes GE-Proton's has
# as stubs (uwptool.py WINE_CLASSES); its wintypes only for its DataReader, under another name
cp "$W64/windows.storage.dll" "$W64/uwp-storage.dll"
place "$WINEDLL_DIR/windows.storage.dll" "$W64" windows.storage.dll
place "$WINEDLL_DIR/wintypes.dll" "$W64" uwp-wintypes.dll
if [ "$WIN32" = 1 ]; then
    cp "$W32/windows.storage.dll" "$W32/uwp-storage.dll"
    place "$WINEDLL32_DIR/windows.storage.dll" "$W32" windows.storage.dll
    place "$WINEDLL32_DIR/wintypes.dll" "$W32" uwp-wintypes.dll
else
    W32=""
fi
# DLLs without Wine's builtin marker (DXVK, vkd3d-proton) are loaded from Wine's folder only with it: add it, as
# winebuild does, in the DOS stub (64 bytes in, which nothing reads)
python3 -I - "$W64" "$W32" <<'PY'
import sys, os
MARK = b"Wine builtin DLL\0"
for d in [a for a in sys.argv[1:] if a]:
    for n in ("dxgi.dll", "d3d11.dll", "d3d10core.dll", "d3d12.dll", "d3d12core.dll"):
        p = os.path.join(d, n)
        with open(p, "r+b") as f:
            head = f.read(0x40 + len(MARK))
            pe = int.from_bytes(head[0x3c:0x40], "little")
            if head[0x40:0x40 + len(MARK)] == MARK:
                continue
            if pe < 0x40 + len(MARK):
                sys.exit("%s: no room in the DOS stub for the builtin marker" % p)
            f.seek(0x40)
            f.write(MARK)
PY

info "Stripping (Linux libraries: unneeded symbols; Windows DLLs: debug information)"
find "$OUT" -type f \( -name '*.so' -o -name '*.so.*' \) -exec strip --strip-unneeded {} + 2>/dev/null || true
find "$OUT/bin" -type f -exec sh -c 'file -b "$1" | grep -q ELF && strip --strip-unneeded "$1"' _ {} \; 2>/dev/null || true
find "$OUT/lib/wine" -path '*-windows/*' -type f \( -iname '*.dll' -o -iname '*.exe' -o -iname '*.sys' -o -iname '*.drv' \
    -o -iname '*.acm' -o -iname '*.ocx' -o -iname '*.cpl' -o -iname '*.tlb' -o -iname '*.ax' -o -iname '*.ds' \) \
    -exec strip --strip-debug {} + 2>/dev/null || true

info "Adding the UWP helper, the apps' defaults and the licences"
mkdir -p "$OUT/share/wine/uwp/apps" "$OUT/licenses"
cp "$REPO/scripts/uwptool.py" "$REPO/scripts/winmd2idl.py" "$OUT/share/wine/uwp/"
cp "$REPO"/apps/*.defaults "$REPO"/apps/*.conf "$OUT/share/wine/uwp/apps/"   # Wine reads the .defaults and runs the .conf
cat > "$OUT/share/wine/uwp/runner" <<EOT
wine-pogue $RELEASE_VERSION runner: Wine uses its own dxgi, d3d11, d3d10core, d3d12, d3d12core and windows.storage for UWP apps
EOT
[ "$GECKO" = 1 ] && WHAT="with Wine Gecko (web views)" || WHAT="without Wine Gecko (web views stay empty)"
[ "$WIN32" = 1 ] && WHAT="$WHAT, for 64-bit, 32-bit and ARM apps" || WHAT="$WHAT, for 64-bit apps only"
[ -f "$BUILD/src/wine/COPYING.LIB" ] && cp "$BUILD/src/wine/COPYING.LIB" "$OUT/licenses/LGPL-2.1.txt"
[ -f "$BUILD/src/wine/LICENSE" ] && cp "$BUILD/src/wine/LICENSE" "$OUT/licenses/Wine-LICENSE.txt"
[ -f "$BUILD/src/dxvk/LICENSE" ] && cp "$BUILD/src/dxvk/LICENSE" "$OUT/licenses/DXVK-zlib.txt"
cp "$REPO"/licences/*.txt "$OUT/licenses/"   # every third-party component's licence or notice (licences/README.md)
cp "$REPO/NOTICE" "$OUT/licenses/wine-pogue-NOTICE.txt"
cp "$REPO/LICENCE" "$OUT/licenses/LGPL-3.0.txt"
cp "$REPO/COPYING" "$OUT/licenses/GPL-3.0.txt"
cat > "$OUT/README.txt" <<EOT
wine-pogue $RELEASE_VERSION as a Wine runner for Lutris, Heroic and other launchers, $WHAT
https://github.com/$RELEASE_REPO

Lutris: unpack this folder into ~/.local/share/lutris/runners/wine/ and choose "$(basename "$OUT")" as the game's
Wine version. Heroic: unpack it into ~/.config/heroic/tools/wine/ (Flatpak:
~/.var/app/com.heroicgameslauncher.hgl/config/heroic/tools/wine/) and choose it as the game's Wine version.
The game's executable is the one in the unpacked app package (the folder with AppxManifest.xml), for example
GearGame/Binaries/UWP64/GearGame.exe. A packed .appx/.msix or bundle is unpacked with
  python3 share/wine/uwp/uwptool.py extract-package Game.msixbundle ~/Games/UWP
which prints the folder to use. Leave the launcher's DXVK and VKD3D options as they are: this Wine uses its own
for UWP apps (theirs can't draw into a UWP window).

Frameworks (Microsoft.VCLibs, .NET Native, WinUI) are not included: Wine looks for them in
~/.local/share/wine-pogue/frameworks (shared with Pogue) and the prefix's
C:\\Program Files\\WindowsApps, and fetches the public ones there itself the first time (with python3).

Everything here is free software: Wine $WINE_TAG (LGPL 2.1 or later) with wine-pogue's patches (LGPL 3 or later, so the
build is under the LGPL 3 or later), DXVK (zlib), vkd3d-proton and GE-Proton's windows.storage and wintypes (LGPL 2.1 or
later). The source of each is listed in the release's SOURCE.txt. Licence texts are in licenses/.

Based on wine-pogue by Geoff Woollams, https://github.com/geoffwoollams/wine-pogue
(an attribution that must be kept: see licenses/wine-pogue-NOTICE.txt). No Microsoft software and no game or app files are included.
EOT
info "Runner ready: $OUT ($(du -sh "$OUT" | cut -f1))"
