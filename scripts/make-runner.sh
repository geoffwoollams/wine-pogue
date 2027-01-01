#!/bin/bash
# Stages wine-pogue as a Wine runner for other launchers (Lutris, Heroic, Bottles, or plain "wine"): one folder with
# bin/wine, lib/wine/<arch>-windows (the patched Wine with DXVK's dxgi/d3d11/d3d10core and vkd3d-proton's d3d12/d3d12core
# in place of Wine's own, for 64-bit and 32-bit apps) and share/wine (with share/wine/uwp: the apps' defaults and the
# helper Wine runs to fetch frameworks). No set-up script is needed: Wine reads each app's AppxManifest.xml as it starts.
# Everything is in it: 64-bit, 32-bit and ARM apps, and Electron for web pages.
# Usage: scripts/make-runner.sh [--arm64] OUTPUT_DIR [name]
#        name: the folder made in OUTPUT_DIR, default RUNNER_NAME (wine-<version>; --arm64: RUNNER_ARM64_NAME).
#        --arm64: the runner for ARM64 Linux, from build/arm64 (scripts/build-wine-arm64.sh).
# package-release.sh packs both: dist/wine-pogue-x86_64.tar.xz and dist/wine-pogue-aarch64.tar.xz.
set -euo pipefail
source "$(dirname "$0")/common.sh"
HOST=x86_64
[ "${1:-}" = "--arm64" ] && { HOST=aarch64; shift; }
case "${1:-}" in -*) die "unknown option $1" ;; esac
[ $# -ge 1 ] || die "usage: $0 [--arm64] OUTPUT_DIR [name]"
read -r VKD3D32_DIR WINEDLL32_DIR < <(find_components32) || die "32-bit component DLLs not found: install $GE_PROTON_VERSION or set GE_PROTON"
if [ "$HOST" = aarch64 ]; then
    OUT="$(realpath -m "$1")/${2:-$RUNNER_ARM64_NAME}"
    WINE_ROOT="$ARM64/wine-root/usr/local" DXVK_DIR="$ARM64/dxvk" OPENAL64="$ARM64/openal" STRIP="$LLVM_MINGW/bin/llvm-strip"
    VKD3D_DIR="$GE_ARM64/files/lib/wine/vkd3d-proton/aarch64-windows" WINEDLL_DIR="$GE_ARM64/files/lib/wine/aarch64-windows"
    how="scripts/build-wine-arm64.sh"
    [ -x "$STRIP" ] || die "llvm-mingw is missing: unpack it into $LLVM_MINGW"
    [ -f "$VKD3D_DIR/d3d12.dll" ] && [ -f "$WINEDLL_DIR/libarm64ecfex.dll" ] && [ -f "$WINEDLL_DIR/libwow64fex.dll" ] ||
        die "GE-Proton's aarch64 build is missing: unpack $GE_ARM64_VERSION-aarch64.tar.gz into $ARM64/ge"
else
    OUT="$(realpath -m "$1")/${2:-$RUNNER_NAME}"
    DXVK_DIR="$BUILD/dxvk" STRIP=strip how="scripts/build-wine.sh"
    read -r VKD3D_DIR WINEDLL_DIR < <(find_components) || die "component DLLs not found: install $GE_PROTON_VERSION or set GE_PROTON"
fi
[ -x "$WINE_ROOT/bin/wine" ] || die "no Wine build in $WINE_ROOT: run $how"
for f in "$HOST-unix/pogueweb.so" "$HOST-windows/pogueweb.dll" i386-windows/pogueweb.dll; do
    [ -f "$WINE_ROOT/lib/wine/$f" ] || die "the Wine build has no $f (web pages in apps): it is older than the web engine, run $how"
done
for d in "$DXVK_DIR" "$DXVK32"; do
    [ -f "$d/dxgi.dll" ] && [ -f "$d/d3d11.dll" ] && [ -f "$d/d3d10core.dll" ] || die "no DXVK in $d: run scripts/build-dxvk.sh"
done
[ -f "$OPENAL64/openal32.dll" ] && [ -f "$OPENAL32/openal32.dll" ] || die "no OpenAL Soft in $OPENAL64 and $OPENAL32: run scripts/build-openal.sh"

# (a build made before it was part of the build, or before the pin was raised)
if [ "$HOST" = aarch64 ]; then install_electron arm64 "$WINE_ROOT/share/wine/electron"; else install_electron x64 "$WINE_ROOT/share/wine/electron"; fi

rm -rf "$OUT"
mkdir -p "$OUT"
info "Staging the runner in $OUT"
cp -a --reflink=auto "$WINE_ROOT/bin" "$WINE_ROOT/lib" "$WINE_ROOT/share" "$OUT/"
remove_old_web "$OUT"
install_webengine "$OUT/share/wine"   # the checkout's, which may be newer than the build
# what only building programs needs
rm -rf "$OUT/share/man" "$OUT/share/applications"
rm -f "$OUT"/lib/*.a "$OUT"/lib/wine/*/*.a
for tool in function_grep.pl widl winebuild winecpp winedump wineg++ winegcc winemaker wmc wrc; do rm -f "$OUT/bin/$tool"; done
rm -f "$OUT/share/wine/electron/.pinned"

info "Building bin/wine-pogue (its update)"
image=wine-pogue-build dockerfile=Dockerfile.wine cc=gcc
[ "$HOST" = aarch64 ] && { image=wine-pogue-build-arm64 dockerfile=Dockerfile.wine-arm64 cc=aarch64-linux-gnu-gcc; }
docker build -q -t "$image" -f "$REPO/docker/$dockerfile" "$REPO/docker" >/dev/null
docker run --rm --network none -u "$(id -u):$(id -g)" -v "$REPO:/src:ro" -v "$OUT/bin:/out" -w /src "$image" \
    "$cc" -std=c11 -O2 -Wall -DWINE_POGUE_VERSION="\"$RELEASE_VERSION\"" -Ithird_party/pogue-overlay \
    -o /out/wine-pogue scripts/wine-pogue.c third_party/pogue-overlay/pogue_update.c || die "bin/wine-pogue did not build"

# the graphics DLLs in place of Wine's own: Wine loads them as its builtin ones, and uwp.c keeps a launcher's DXVK
# or vkd3d (no CoreWindow swap chain) from replacing them for a UWP app
place() {   # place SRC DEST_DIR NAME
    cp --no-preserve=mode "$1" "$2/$3"
    chmod 644 "$2/$3"
}
W64="$OUT/lib/wine/$HOST-windows" W32="$OUT/lib/wine/i386-windows"
for dll in dxgi d3d11 d3d10core; do
    place "$DXVK_DIR/$dll.dll" "$W64" "$dll.dll"
    place "$DXVK32/$dll.dll" "$W32" "$dll.dll"
done
for dll in d3d12 d3d12core; do
    place "$VKD3D_DIR/$dll.dll" "$W64" "$dll.dll"
    place "$VKD3D32_DIR/$dll.dll" "$W32" "$dll.dll"
done
# OpenAL Soft (LGPL) as the openal32.dll games import (Creative's OpenAL isn't in Wine), and as soft_oal.dll, the name
# OpenAL Soft's own Windows builds are called when a game asks for it by that name
for name in openal32 soft_oal; do
    place "$OPENAL64/openal32.dll" "$W64" "$name.dll"
    place "$OPENAL32/openal32.dll" "$W32" "$name.dll"
done
# GE-Proton's windows.storage serves in place of ours, ours staying as uwp-storage.dll for the classes GE-Proton's has
# as stubs (uwptool.py WINE_CLASSES); its wintypes only for its DataReader, under another name
cp "$W64/windows.storage.dll" "$W64/uwp-storage.dll"
place "$WINEDLL_DIR/windows.storage.dll" "$W64" windows.storage.dll
place "$WINEDLL_DIR/wintypes.dll" "$W64" uwp-wintypes.dll
cp "$W32/windows.storage.dll" "$W32/uwp-storage.dll"
place "$WINEDLL32_DIR/windows.storage.dll" "$W32" windows.storage.dll
place "$WINEDLL32_DIR/wintypes.dll" "$W32" uwp-wintypes.dll
if [ "$HOST" = aarch64 ]; then
    # FEX: x64 code through ARM64EC, 32-bit x86 code through WoW64 (patch 0972 names them in wine.inf)
    place "$WINEDLL_DIR/libarm64ecfex.dll" "$W64" libarm64ecfex.dll
    place "$WINEDLL_DIR/libwow64fex.dll" "$W64" libwow64fex.dll
    # their Linux halves: the kernel's and processor's x86 memory ordering and unaligned atomics, where there are any (faster)
    for so in libarm64ecfex.so libwow64fex.so; do place "$GE_ARM64/files/lib/wine/aarch64-unix/$so" "$OUT/lib/wine/aarch64-unix" "$so"; done
fi
# DLLs without Wine's builtin marker (DXVK, vkd3d-proton) are loaded from Wine's folder only with it: add it, as
# winebuild does, in the DOS stub (64 bytes in, which nothing reads)
python3 -I - "$W64" "$W32" <<'PY'
import sys, os
MARK = b"Wine builtin DLL\0"
for d in sys.argv[1:]:
    for n in ("dxgi.dll", "d3d11.dll", "d3d10core.dll", "d3d12.dll", "d3d12core.dll", "openal32.dll", "soft_oal.dll"):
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
    # Wine loads a builtin DLL by the name inside it: uwp-storage.dll, a copy of windows.storage.dll, needs its own
    p = os.path.join(d, "uwp-storage.dll")
    with open(p, "rb") as f:
        data = f.read()
    old, new = b"windows.storage.dll\0", b"uwp-storage.dll\0"
    if old in data:
        with open(p, "wb") as f:
            f.write(data.replace(old, new.ljust(len(old), b"\0")))
    elif new not in data:
        sys.exit("%s: its own name isn't in it" % p)
PY

# for resolving crash reports later, while they still have their symbols: ours, not Electron or GE-Proton's ready-made ones
if [ -n "${KEEP_UNSTRIPPED:-}" ]; then
    openal=()   # OpenAL Soft is stripped where it is built (build-openal.sh), which keeps a copy from before
    if [ "$HOST" = x86_64 ]; then
        [ ! -f "$OPENAL64/openal32-unstripped.dll" ] || openal+=("$OPENAL64/openal32-unstripped.dll=openal/x86_64/openal32.dll")
        [ ! -f "$OPENAL32/openal32-unstripped.dll" ] || openal+=("$OPENAL32/openal32-unstripped.dll=openal/i386/openal32.dll")
    fi
    "$REPO/scripts/keep-unstripped.sh" -x 'share/wine/electron/*' -x '*-windows/d3d12.dll' -x '*-windows/d3d12core.dll' \
        -x '*-windows/windows.storage.dll' -x '*-windows/uwp-wintypes.dll' -x '*/libarm64ecfex.*' -x '*/libwow64fex.*' \
        "$KEEP_UNSTRIPPED" "$OUT=." ${openal[@]+"${openal[@]}"}
fi
info "Stripping (Linux libraries: unneeded symbols; Windows DLLs: debug information; Electron stays as its makers built it)"
find "$OUT" -path "$OUT/share/wine/electron" -prune -o -type f \( -name '*.so' -o -name '*.so.*' \) -exec "$STRIP" --strip-unneeded {} + 2>/dev/null || true
find "$OUT/bin" -type f -exec sh -c 'file -b "$2" | grep -q ELF && "$1" --strip-unneeded "$2"' _ "$STRIP" {} \; 2>/dev/null || true
find "$OUT/lib/wine" -path '*-windows/*' -type f \( -iname '*.dll' -o -iname '*.exe' -o -iname '*.sys' -o -iname '*.drv' \
    -o -iname '*.acm' -o -iname '*.ocx' -o -iname '*.cpl' -o -iname '*.tlb' -o -iname '*.ax' -o -iname '*.ds' \) \
    -exec "$STRIP" --strip-debug {} + 2>/dev/null || true
# llvm-strip refuses the 32-bit DLLs of our own that GNU ld linked
[ "$HOST" = aarch64 ] && for dll in dxgi d3d11 d3d10core openal32 soft_oal; do strip --strip-debug "$W32/$dll.dll"; done

info "Adding the UWP helper, the apps' defaults and the licences"
mkdir -p "$OUT/share/wine/uwp/apps" "$OUT/licenses"
cp "$REPO/scripts/uwptool.py" "$REPO/scripts/winmd2idl.py" "$OUT/share/wine/uwp/"
cp "$REPO"/apps/*.defaults "$REPO"/apps/*.conf "$OUT/share/wine/uwp/apps/"   # Wine reads the .defaults and runs the .conf
cat > "$OUT/share/wine/uwp/runner" <<EOT
wine-pogue $RELEASE_VERSION runner: Wine uses its own dxgi, d3d11, d3d10core, d3d12, d3d12core and windows.storage for UWP apps
web electron $(cat "$OUT/share/wine/electron/version")
net lan
net remote
controllers
EOT
[ "$HOST" = aarch64 ] && WHAT="for ARM64 (aarch64) Linux: ARM64, 64-bit and 32-bit x86, and 32-bit ARM apps" || WHAT="for 64-bit, 32-bit and ARM apps"
[ -f "$BUILD/src/wine/COPYING.LIB" ] && cp "$BUILD/src/wine/COPYING.LIB" "$OUT/licenses/LGPL-2.1.txt"
[ -f "$BUILD/src/wine/LICENSE" ] && cp "$BUILD/src/wine/LICENSE" "$OUT/licenses/Wine-LICENSE.txt"
[ -f "$BUILD/src/dxvk/LICENSE" ] && cp "$BUILD/src/dxvk/LICENSE" "$OUT/licenses/DXVK-zlib.txt"
[ -f "$BUILD/openal/COPYING-OpenAL-Soft.txt" ] && cp "$BUILD/openal/COPYING-OpenAL-Soft.txt" "$OUT/licenses/OpenAL-Soft-LGPL-2.0.txt"
cp "$REPO"/licences/*.txt "$OUT/licenses/"   # every third-party component's licence or notice (licences/README.md)
cp "$REPO/NOTICE" "$OUT/licenses/wine-pogue-NOTICE.txt"
cp "$REPO/LICENCE" "$OUT/licenses/LGPL-3.0.txt"
cp "$REPO/COPYING" "$OUT/licenses/GPL-3.0.txt"
cat > "$OUT/README.txt" <<EOT
wine-pogue $RELEASE_VERSION as a Wine runner for Lutris, Heroic and other launchers,
$WHAT, with Electron for the web pages in them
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
C:\\Program Files\\WindowsApps, and fetches the public ones there itself the first time (with python3). A newer Electron than
share/wine/electron, when wine-pogue's list of downloads names one, goes into ~/.local/share/wine-pogue/electron.
WINE_NO_RUNTIME_DOWNLOADS=1 turns that off, and the downloads of the Windows 3.x runtimes, drivers and DOSBox-X.

To update it: bin/wine-pogue update, in this folder, with no game running. It gets the newest release and puts it in place of this
one. The folder keeps its name, so the games that use it go on doing so; bin/wine-pogue version says which release is in it.

Everything here is free software: Wine $WINE_TAG (LGPL 2.1 or later) with wine-pogue's patches (LGPL 3 or later, so the
build is under the LGPL 3 or later), DXVK (zlib), OpenAL Soft (LGPL 2 or later), vkd3d-proton and GE-Proton's windows.storage and wintypes (LGPL 2.1 or
later), Electron with Chromium (MIT, BSD and others: share/wine/electron/LICENSE and LICENSES.chromium.html). The source of each is listed in the release's SOURCE.txt. Licence texts are in licenses/.

Based on wine-pogue by Geoff Woollams, https://github.com/geoffwoollams/wine-pogue
(an attribution that must be kept: see licenses/wine-pogue-NOTICE.txt). No Microsoft software and no game or app files are included.
EOT
info "Runner ready: $OUT ($(du -sh "$OUT" | cut -f1))"
