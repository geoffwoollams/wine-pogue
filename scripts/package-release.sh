#!/bin/bash
# Packs the builds (build-wine.sh and build-wine-arm64.sh, build-dxvk.sh and GE-Proton) into dist/ for a GitHub release:
# the runners (scripts/make-runner.sh), which Pogue, Lutris and Heroic use, one for each kind of computer.
#   dist/wine-pogue-x86_64.tar.xz    64-bit, 32-bit and ARM apps, with Electron for web pages
#   dist/wine-pogue-aarch64.tar.xz   the same for ARM64 Linux
#   and a .sha256 next to each archive, and dist/NOTES.md for the release notes
#   dist/wine-pogue-x86_64.from-<tag>.delta    what changed since the release before (the newest on GitHub), and dist/SHA256SUMS
#   With OLD_RUNNER_NAME=1 (common.sh) the x86_64 one also as dist/wine-pogue-runner-gecko-x86_64.tar.xz, for Pogue 0.8
#   and older (a hard link of the same file, with its own .sha256)
# Usage: scripts/package-release.sh [--no-arm64] [version]   (default: RELEASE_VERSION from common.sh, e.g. 12.0-rc3-pogue22)
# It ends with the gh release create command for exactly the files it wrote. DIST_DIR writes them elsewhere (to try it out).
set -euo pipefail
source "$(dirname "$0")/common.sh"
DIST="${DIST_DIR:-$REPO/dist}"
WITH_ARM64=1
[ "${1:-}" = "--no-arm64" ] && { WITH_ARM64=0; shift; }
case "${1:-}" in -*) die "unknown option $1" ;; esac
VERSION="${1:-$RELEASE_VERSION}"
[ -x "$REPO/third_party/pogue-overlay/release_deltas.py" ] || die "third_party/pogue-overlay is too old: it has no release_deltas.py"
"$REPO/third_party/pogue-overlay/release_deltas.py" --check || exit 1
built="$("$WINE_ROOT/bin/wine" --version 2>/dev/null || true)"
[ "$built" = "wine-$RELEASE_VERSION" ] || die "the Wine build says it is $built, not wine-$RELEASE_VERSION: rebuild with scripts/build-wine.sh after changing POGUE_VERSION"
[ -x "$WINE_ROOT/bin/wine" ] || die "no Wine build in $WINE_ROOT: run scripts/build-wine.sh"
[ -f "$DXVK_DXGI" ] && [ -f "$DXVK_D3D11" ] && [ -f "$DXVK_D3D10CORE" ] || die "no dxgi.dll / d3d11.dll in $BUILD/dxvk: run scripts/build-dxvk.sh"
[ -f "$DXVK32/dxgi.dll" ] && [ -f "$DXVK32/d3d11.dll" ] && [ -f "$DXVK32/d3d10core.dll" ] || die "no 32-bit DXVK in $DXVK32: run scripts/build-dxvk.sh"
[ -z "$(git -C "$REPO" status --porcelain patches docker scripts webengine 2>/dev/null)" ] || die "uncommitted changes in patches/, docker/, scripts/ or webengine/: the release's source must match a commit"
[ -f "$WINE_ROOT/share/wine/phone/WinePogue.XapHost.exe" ] || die "the Windows Phone runtime missing from the build: run scripts/build-wine.sh"
[ -f "$BUILD/src/wine/COPYING.LIB" ] && [ -f "$BUILD/src/dxvk/LICENSE" ] || die "Wine and DXVK sources not found in $BUILD/src (their licence texts are packaged): build with build-wine.sh and build-dxvk.sh"
[ -f "$OPENAL64/openal32.dll" ] && [ -f "$OPENAL32/openal32.dll" ] || die "no OpenAL Soft in $OPENAL64 and $OPENAL32: run scripts/build-openal.sh"
if [ "$WITH_ARM64" = 1 ]; then
    # an aarch64 Wine can't be asked here: its version is in ntdll.so
    ntdll="$ARM64/wine-root/usr/local/lib/wine/aarch64-unix/ntdll.so"
    [ -f "$ntdll" ] || die "no aarch64 build in $ARM64/wine-root: run scripts/build-wine-arm64.sh (or leave it out with --no-arm64)"
    grep -qaF "wine-$RELEASE_VERSION" "$ntdll" || die "the aarch64 build is not wine-$RELEASE_VERSION: run scripts/build-wine-arm64.sh after scripts/build-wine.sh"
fi
# webengine/ and the DLLs that start it belong together: the build puts it in as it ends, so other scripts now mean older DLLs
same_webengine() {   # same_webengine USR_LOCAL SCRIPT
    cmp -s <(cd "$REPO/webengine" && sha256sum -- *.js) <(cd "$1/share/wine/webengine" 2>/dev/null && sha256sum -- *.js) ||
        die "webengine/ has changed since the build in $1: run $2"
}
same_webengine "$WINE_ROOT" scripts/build-wine.sh
[ "$WITH_ARM64" = 0 ] || same_webengine "$ARM64/wine-root/usr/local" scripts/build-wine-arm64.sh
# built from these patches: build-wine.sh builds a source edited by hand as it is, which may lack some of them
same_patches() {   # same_patches WINE_ROOT_FOLDER SCRIPT
    [ "$(cat "$1/patches" 2>/dev/null)" = "$(patches_hash)" ] || die "the build in $1 is not made from the patches in patches/wine: run $2 and read the end of its output"
}
same_patches "${WINE_ROOT%/usr/local}" scripts/build-wine.sh
[ "$WITH_ARM64" = 0 ] || same_patches "$ARM64/wine-root" scripts/build-wine-arm64.sh
read -r VKD3D_DIR WINEDLL_DIR < <(find_components) || die "component DLLs not found: install $GE_PROTON_VERSION or set GE_PROTON"
read -r VKD3D32_DIR WINEDLL32_DIR < <(find_components32) || die "32-bit component DLLs not found: install $GE_PROTON_VERSION or set GE_PROTON"

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$DIST"

info "Writing the source information"
FFMPEG_VER="$(sed -n 's/^FFMPEG_COMMIT=.*# *FFmpeg \([^ ]*\).*/\1/p' "$REPO/scripts/common.sh")"
cat > "$STAGE/SOURCE.txt" <<EOT
wine-pogue release $VERSION

Everything in this runner is free software. The paths patches/, scripts/, docker/ and third_party/ below are in
wine-pogue's source at the release tag: https://github.com/$RELEASE_REPO/archive/refs/tags/$VERSION.tar.gz (the
release's "Source code" archive). The source for each part:

* Wine ($WINE_TAG, LGPL 2.1 or later): the unmodified tag from $WINE_GIT plus patches/wine/ (LGPL 3 or later,
  with the attribution term in licenses/wine-pogue-NOTICE.txt; apply in order with git apply). The patched build is under the
  LGPL 3 or later. scripts/build-wine.sh and docker/ are the exact build recipe.
* dxgi.dll, d3d11.dll and d3d10core.dll in lib/wine/x86_64-windows and i386-windows (DXVK, zlib licence): commit $DXVK_COMMIT of $DXVK_GIT plus patches/dxvk/.
  Build recipe: scripts/build-dxvk.sh.
* openal32.dll and soft_oal.dll in lib/wine/x86_64-windows and i386-windows (OpenAL Soft $OPENAL_VERSION, LGPL 2 or later, unmodified): the
  source tarball $OPENAL_URL (SHA-256 $OPENAL_SHA256). Build recipe: scripts/build-openal.sh and docker/Dockerfile.openal.
* d3d12.dll, d3d12core.dll (vkd3d-proton, LGPL 2.1 or later), windows.storage.dll and uwp-wintypes.dll (GE-Proton's wintypes.dll)
  (Wine, LGPL 2.1 or later) in lib/wine/x86_64-windows and i386-windows are unmodified copies from $GE_PROTON_VERSION by GloriousEggroll, https://github.com/GloriousEggroll/proton-ge-custom
  (tag $GE_PROTON_VERSION; its vkd3d-proton and wine sources are the submodules at that tag). Wine's own source is at
  https://gitlab.winehq.org/wine/wine and vkd3d-proton's at https://github.com/HansKristian-Work/vkd3d-proton.
* lib/wine/x86_64-windows/wowarmhw.dll (ARM apps) contains the ARM JIT dynarmic (0BSD) with xbyak
  (BSD 3-clause), mcl, fmt and robin-map (MIT) and Boost headers (Boost Software License 1.0), linked in statically:
  third_party/ holds them as built (dynarmic $DYNARMIC_COMMIT of $DYNARMIC_GIT; third_party/dynarmic/UPSTREAM
  names the rest) and patches/dynarmic/ our changes. Build recipe: scripts/build-dynarmic.sh and
  docker/Dockerfile.dynarmic. Their licences are in licenses/.
* lib/wine/x86_64-unix/winedmo.so (audio and video decoding) contains FFmpeg $FFMPEG_VER (LGPL 2.1 or later,
  configured without its GPL parts) and dav1d (BSD 2-clause), linked in statically: commit $FFMPEG_COMMIT of
  https://github.com/FFmpeg/FFmpeg and commit $DAV1D_COMMIT of https://code.videolan.org/videolan/dav1d, unmodified.
  Build recipe: scripts/build-ffmpeg.sh and docker/Dockerfile.ffmpeg.
* bin/wine-pogue: scripts/wine-pogue.c with third_party/pogue-overlay (LGPL 3 or later) and, in it, the decoder of
  Zstandard 1.5.7 (BSD 3-clause) and TweetNaCl 20140427 (public domain), built by scripts/make-runner.sh.
* share/wine/electron/: Electron $ELECTRON_VERSION with Chromium (MIT, BSD and others: its LICENSE and LICENSES.chromium.html are there), the
  unmodified build from $ELECTRON_URL/v$ELECTRON_VERSION; its libffmpeg.so is FFmpeg (LGPL 2.1 or later).
  Source: tag v$ELECTRON_VERSION of https://github.com/electron/electron, whose DEPS file names every other part's.
* The aarch64 runner: the same Wine source, built with llvm-mingw by scripts/build-wine-arm64.sh and docker/Dockerfile.wine-arm64; its
  DXVK, OpenAL Soft (with patches/openal/), FFmpeg and dav1d from the sources above (--arm64 of their build scripts). Its
  d3d12.dll, d3d12core.dll, windows.storage.dll, uwp-wintypes.dll, libarm64ecfex.dll and libwow64fex.dll (FEX, MIT:
  https://github.com/FEX-Emu/FEX) in lib/wine/aarch64-windows (FEX's .so files in aarch64-unix) are unmodified copies from $GE_ARM64_VERSION's aarch64 build.

If you cannot get any of the source from these places, ask in an issue at https://github.com/$RELEASE_REPO and it will be provided.
No Microsoft software and no game or app files are included.
EOT
RUNNER_STAGE="$(mktemp -d "$BUILD/package.XXXXXX")"   # not /tmp: about 2 GB a runner
trap 'rm -rf "$STAGE" "$RUNNER_STAGE"' EXIT
pack_runner() {   # pack_runner ASSET FOLDER OBJDUMP [make-runner.sh options]
    local asset="$1" folder="$2" objdump="$3"
    shift 3
    info "Making the runner $asset ($folder)"
    # the unstripped files are kept by make-runner.sh (DIST_DIR, a try-out, keeps them there too)
    local symbols="${DIST_DIR:+$DIST/unstripped}"
    symbols="${symbols:-$REPO/unstripped}"
    [ "$asset" != "$RUNNER_ARM64_ASSET" ] || symbols+=/aarch64
    KEEP_UNSTRIPPED="$VERSION" UNSTRIPPED_DIR="${UNSTRIPPED_DIR:-$symbols}" "$REPO/scripts/make-runner.sh" "$@" "$RUNNER_STAGE" "$folder"
    cp "$STAGE/SOURCE.txt" "$RUNNER_STAGE/$folder/"
    if [ "$OLD_RUNNER_NAME" = 1 ] && [ "$asset" = "$RUNNER_ASSET" ]; then
        mkdir "$RUNNER_STAGE/$folder/share/wine/gecko"
        echo "Empty: Pogue 0.8 and older look for this folder to tell that web pages work. Electron shows them." > "$RUNNER_STAGE/$folder/share/wine/gecko/README.txt"
    fi
    # bin/wine-pogue update tells by it which files are the release's, and which the player's
    : > "$RUNNER_STAGE/$folder/share/wine/uwp/files"
    (cd "$RUNNER_STAGE/$folder" && find . ! -type d -printf '%P\n' | LC_ALL=C sort) > "$STAGE/files"
    cp "$STAGE/files" "$RUNNER_STAGE/$folder/share/wine/uwp/files"
    if find "$RUNNER_STAGE/$folder" -path '*-windows/*' -name '*.dll' -exec "$objdump" -h {} + 2>/dev/null | grep '\.debug_' > /dev/null; then   # (not -q: stopping early fails the pipe, and hides the sections)
        die "the runner's PE DLLs still have debug sections after stripping"
    fi
    # removed first, never written through: dist/<tag>/ keeps earlier releases' files, which may be links to these
    rm -f "$DIST/$asset" "$DIST/$asset.sha256"
    tar -C "$RUNNER_STAGE" -cf - "$folder" | xz -T0 -6 > "$DIST/$asset"
    (cd "$DIST" && sha256sum "$asset" > "$asset.sha256")
    rm -rf "${RUNNER_STAGE:?}/$folder"
    info "Wrote $DIST/$asset ($(du -h "$DIST/$asset" | cut -f1))"
}
ASSETS=("$RUNNER_ASSET")
pack_runner "$RUNNER_ASSET" "wine-$VERSION" objdump
if [ "$WITH_ARM64" = 1 ]; then
    pack_runner "$RUNNER_ARM64_ASSET" "wine-$VERSION-aarch64" "$LLVM_MINGW/bin/llvm-objdump" --arm64
    ASSETS+=("$RUNNER_ARM64_ASSET")
fi
size() { du -h "$DIST/$1" | cut -f1; }
OLD_NOTE=""
rm -f "$DIST/$OLD_RUNNER_ASSET" "$DIST/$OLD_RUNNER_ASSET.sha256"   # never an earlier release's beside these
if [ "$OLD_RUNNER_NAME" = 1 ]; then
    ln "$DIST/$RUNNER_ASSET" "$DIST/$OLD_RUNNER_ASSET"
    (cd "$DIST" && sha256sum "$OLD_RUNNER_ASSET" > "$OLD_RUNNER_ASSET.sha256")
    ASSETS+=("$OLD_RUNNER_ASSET")
    OLD_NOTE="

\`$OLD_RUNNER_ASSET\` is the same archive as \`$RUNNER_ASSET\`, under the name Pogue 0.8 and older look for."
fi
info "Making the deltas from the release before"
"$REPO/third_party/pogue-overlay/release_deltas.py" "${RELEASE_REPO#*/}" "$VERSION" "$DIST" "$RUNNER_ASSET" $([ "$WITH_ARM64" = 0 ] || echo "$RUNNER_ARM64_ASSET") \
    --only $([ "$OLD_RUNNER_NAME" != 1 ] || echo "$OLD_RUNNER_ASSET")
ARM64_ROW="" ARM64_LIST=""
if [ "$WITH_ARM64" = 1 ]; then
    ARM64_ROW="
| \`$RUNNER_ARM64_ASSET\` | \`wine-$VERSION-aarch64\` | ARM64 (aarch64) computers: the same apps, x86 ones through FEX | $(size "$RUNNER_ARM64_ASSET") |"
    ARM64_LIST="
* In the aarch64 runner, FEX, vkd3d-proton, wintypes and windows.storage from $GE_ARM64_VERSION's aarch64 build"
fi

# the versions of what the release contains, for the notes
DXVK_VER="$(sed -n 's/^DXVK_COMMIT=.*# *DXVK \(v[^ ]*\).*/\1/p' "$REPO/scripts/common.sh")"
read -r VKD3D_DIR _ < <(find_components 2>/dev/null) || VKD3D_DIR=""
VKD3D_VER="$( [ -n "$VKD3D_DIR" ] && strings "$VKD3D_DIR/d3d12core.dll" 2>/dev/null | grep -E '^[0-9]+\.[0-9]+\.[0-9]+$' | head -n1 || true )"
rm -f "$DIST/NOTES.md"
cat > "$DIST/NOTES.md" <<EOT
Prebuilt Wine $WINE_TAG with UWP/WinRT support, a CoreWindow-capable DXVK (64-bit and 32-bit), and the D3D12/WinRT DLLs they need. Runs 64-bit (x64) apps and 32-bit (x86) Windows 8.1 apps.

**[Pogue](https://github.com/geoffwoollams/pogue)** (recommended) downloads and updates this release's runner for you: get \`pogue-x86_64\` from its releases and run it.

**Lutris, Heroic and other launchers:** the same Wine as a runner. Unpack the one for your computer into \`~/.local/share/lutris/runners/wine/\` (Lutris) or \`~/.config/heroic/tools/wine/\` (Heroic), choose its folder as the game's Wine version, and point the game at the executable in the unpacked app folder. Nothing else needs setting up.

| Archive | Folder | For | Size |
| --- | --- | --- | --- |
| **\`$RUNNER_ASSET\`** | \`wine-$VERSION\` | x86-64 computers: 64-bit, 32-bit and ARM apps, with web pages in them (WebView, WebView2, some games' ads) | $(size "$RUNNER_ASSET") |$ARM64_ROW

Everything is in the runner; what an app needs besides (Microsoft's frameworks and runtimes) is downloaded when it is needed. A packed \`.appx\`/\`.msix\` or bundle is unpacked with Pogue, or with \`python3 <runner>/share/wine/uwp/uwptool.py extract-package Game.msixbundle ~/Games/UWP\`. The source of each part is listed in the runner's \`SOURCE.txt\`; wine-pogue's own is this release's source code archive.$OLD_NOTE

**Included:**

* Wine ${WINE_TAG#wine-} with the wine-pogue patches (wine-$VERSION)
* DXVK ${DXVK_VER:-$DXVK_COMMIT} (D3D10/11 over Vulkan, with CoreWindow swap chains), 64-bit and 32-bit
* OpenAL Soft $OPENAL_VERSION (openal32.dll for games that expect Creative's OpenAL), 64-bit and 32-bit
* vkd3d-proton ${VKD3D_VER:-from $GE_PROTON_VERSION} (D3D12 over Vulkan), from $GE_PROTON_VERSION
* wintypes and windows.storage from $GE_PROTON_VERSION's Wine
* FFmpeg ${FFMPEG_VER:-$FFMPEG_COMMIT} with dav1d (audio and video decoding: H.264, HEVC, AV1, VP9, WMV, WMA, AAC, MP3, Ogg, WebM, ...), built in
* Electron $ELECTRON_VERSION with Chromium (web pages in apps: WebView, WebView2, WebBrowser, Internet Explorer's control)$ARM64_LIST

Licences and source information are in \`SOURCE.txt\` and \`licenses/\` inside each runner. They contain no Microsoft software and no app files.
EOT
files=""
for asset in "${ASSETS[@]}"; do cat "$DIST/$asset.sha256"; files+=" $DIST/$asset $DIST/$asset.sha256"; done
for delta in $(sed -n 's/^[0-9a-f]*  \(.*\.delta\)$/\1/p' "$DIST/SHA256SUMS") SHA256SUMS; do files+=" $DIST/$delta"; done
info "To publish it: gh release create $VERSION --title wine-$VERSION$files --notes-file <notes>"
