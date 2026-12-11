#!/bin/bash
# Packs a built tree (build-wine.sh, build-dxvk.sh and GE-Proton, or an unpacked release) into dist/ for a GitHub release:
#   dist/wine-pogue-x86_64.tar.xz         patched Wine, dxgi.dll and the other DLLs (for 64-bit, 32-bit and 32-bit ARM apps),
#                                         licences, source information
#   dist/wine-pogue-x86_64.tar.xz.sha256
#   dist/wine-pogue-runner-x86_64.tar.xz         the same Wine as a runner for Lutris, Heroic and other launchers
#                                                (scripts/make-runner.sh): the normal one, without Wine Gecko
#   dist/wine-pogue-runner-gecko-x86_64.tar.xz   the runner with Wine Gecko (web views)
#   dist/wine-pogue-runner-64only-x86_64.tar.xz  the runner for 64-bit apps only (no x86 or ARM DLLs), without Wine Gecko
#   and a .sha256 next to each archive, and dist/NOTES.md for the release notes
#   While OLD_ASSET_NAMES=1 (common.sh), each archive also as dist/wine-uwp-..., its name before the rename (a hard
#   link of the same file, with its own .sha256), for wine-uwp's scripts and Pogue 0.4 and older to update from
# Usage: scripts/package-release.sh [version]     (default: RELEASE_VERSION from common.sh, e.g. 12.0-rc1-pogue13)
# Then: gh release create <version> --title wine-<version> dist/*.tar.xz dist/*.tar.xz.sha256 --notes-file <notes>
set -euo pipefail
source "$(dirname "$0")/common.sh"
VERSION="${1:-$RELEASE_VERSION}"
built="$("$WINE_ROOT/bin/wine" --version 2>/dev/null || true)"
[ "$built" = "wine-$RELEASE_VERSION" ] || die "the Wine build says it is $built, not wine-$RELEASE_VERSION: rebuild with scripts/build-wine.sh after changing POGUE_VERSION"
[ -x "$WINE_ROOT/bin/wine" ] || die "no Wine build in $WINE_ROOT: run scripts/build-wine.sh"
[ -f "$DXVK_DXGI" ] && [ -f "$DXVK_D3D11" ] && [ -f "$DXVK_D3D10CORE" ] || die "no dxgi.dll / d3d11.dll in $BUILD/dxvk: run scripts/build-dxvk.sh"
[ -f "$DXVK32/dxgi.dll" ] && [ -f "$DXVK32/d3d11.dll" ] && [ -f "$DXVK32/d3d10core.dll" ] || die "no 32-bit DXVK in $DXVK32: run scripts/build-dxvk.sh"
[ -z "$(git -C "$REPO" status --porcelain patches docker scripts 2>/dev/null)" ] || die "uncommitted changes in patches/, docker/ or scripts/: the release's source must match a commit"
[ -f "$WINE_ROOT/share/wine/uwp-web/babel.min.js" ] || die "Babel and the web polyfills missing from the build: run scripts/build-wine.sh"
[ -d "$WINE_ROOT/share/wine/gecko/wine-gecko-$GECKO_VERSION-x86_64" ] && [ -d "$WINE_ROOT/share/wine/gecko/wine-gecko-$GECKO_VERSION-x86" ] || die "Wine Gecko $GECKO_VERSION missing from the build: run scripts/build-wine.sh"
[ -f "$BUILD/src/wine/COPYING.LIB" ] && [ -f "$BUILD/src/dxvk/LICENSE" ] || die "Wine and DXVK sources not found in $BUILD/src (their licence texts are packaged): build with build-wine.sh and build-dxvk.sh"
read -r VKD3D_DIR WINEDLL_DIR < <(find_components) || die "component DLLs not found: install $GE_PROTON_VERSION or set GE_PROTON"
read -r VKD3D32_DIR WINEDLL32_DIR < <(find_components32) || die "32-bit component DLLs not found: install $GE_PROTON_VERSION or set GE_PROTON"

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$STAGE/wine-root" "$STAGE/dxvk" "$STAGE/dxvk32" "$STAGE/components/i386" "$STAGE/licenses" "$STAGE/source"

info "Collecting Wine (without headers, man pages and static libs)"
cp -a "$BUILD/wine-root/usr" "$STAGE/wine-root/"
rm -rf "$STAGE/wine-root/usr/local/include" "$STAGE/wine-root/usr/local/share/man" "$STAGE/wine-root/usr/local/lib/"*.a
find "$STAGE/wine-root" -type f \( -name '*.so' -o -name '*.so.*' \) -exec strip --strip-unneeded {} + 2>/dev/null || true
# the Windows DLLs and programs lose their debug information (half their size; exports and the builtin marker stay)
find "$STAGE/wine-root" -path '*-windows/*' -type f \( -iname '*.dll' -o -iname '*.exe' -o -iname '*.sys' -o -iname '*.drv' \
    -o -iname '*.acm' -o -iname '*.ocx' -o -iname '*.cpl' -o -iname '*.tlb' -o -iname '*.ax' -o -iname '*.ds' \) \
    -exec strip --strip-debug {} + 2>/dev/null || true
if find "$STAGE/wine-root" -path '*-windows/*' -name '*.dll' -exec objdump -h {} + 2>/dev/null | grep -q '\.debug_'; then
    die "PE DLLs still have debug sections after stripping"
fi
cp "$DXVK_DXGI" "$STAGE/dxvk/dxgi.dll"
cp "$DXVK_D3D11" "$STAGE/dxvk/d3d11.dll"
cp "$DXVK_D3D10CORE" "$STAGE/dxvk/d3d10core.dll"
cp "$DXVK32/dxgi.dll" "$DXVK32/d3d11.dll" "$DXVK32/d3d10core.dll" "$STAGE/dxvk32/"
for dll in $COMPONENT_DLLS; do
    if [ -f "$VKD3D_DIR/$dll" ]; then cp "$VKD3D_DIR/$dll" "$STAGE/components/$dll"; else cp "$WINEDLL_DIR/$dll" "$STAGE/components/$dll"; fi
    if [ -f "$VKD3D32_DIR/$dll" ]; then cp "$VKD3D32_DIR/$dll" "$STAGE/components/i386/$dll"; else cp "$WINEDLL32_DIR/$dll" "$STAGE/components/i386/$dll"; fi
done

info "Adding licences and source information"
cp "$BUILD/src/wine/COPYING.LIB" "$STAGE/licenses/LGPL-2.1.txt"
cp "$BUILD/src/wine/LICENSE" "$STAGE/licenses/Wine-LICENSE.txt"
cp "$BUILD/src/dxvk/LICENSE" "$STAGE/licenses/DXVK-zlib.txt"
cp "$BUILD/src/ffmpeg/COPYING.LGPLv2.1" "$STAGE/licenses/FFmpeg-LGPL-2.1.txt"
cp "$BUILD/src/ffmpeg/LICENSE.md" "$STAGE/licenses/FFmpeg-LICENSE.md"
cp "$BUILD/src/dav1d/COPYING" "$STAGE/licenses/dav1d-BSD-2-Clause.txt"
cp "$REPO/third_party/dynarmic/LICENSE.txt" "$STAGE/licenses/dynarmic-0BSD.txt"   # the ARM JIT in wowarmhw.dll
cp "$REPO/third_party/dynarmic/externals/xbyak/COPYRIGHT" "$STAGE/licenses/xbyak-BSD-3-Clause.txt"
cp "$REPO/third_party/dynarmic/externals/mcl/LICENSE" "$STAGE/licenses/mcl-MIT.txt"
cp "$REPO/third_party/dynarmic/externals/fmt/LICENSE" "$STAGE/licenses/fmt-MIT.txt"
cp "$REPO/third_party/dynarmic/externals/robin-map/LICENSE" "$STAGE/licenses/robin-map-MIT.txt"
cp "$REPO/third_party/boost/LICENSE" "$STAGE/licenses/Boost-BSL-1.0.txt"
cp "$REPO/NOTICE" "$STAGE/licenses/wine-pogue-NOTICE.txt"
cp "$REPO/LICENCE" "$STAGE/licenses/LGPL-3.0.txt"
cp "$REPO/COPYING" "$STAGE/licenses/GPL-3.0.txt"
cp -r "$REPO/patches" "$REPO/docker" "$REPO/scripts" "$REPO/third_party" "$STAGE/source/"
FFMPEG_VER="$(sed -n 's/^FFMPEG_COMMIT=.*# *FFmpeg \([^ ]*\).*/\1/p' "$REPO/scripts/common.sh")"
cat > "$STAGE/SOURCE.txt" <<EOT
wine-pogue release $VERSION

Everything in this archive is free software. The source for each part:

* Wine ($WINE_TAG, LGPL 2.1 or later): the unmodified tag from $WINE_GIT plus patches/wine/ in source/ (LGPL 3 or later,
  with the attribution term in licenses/wine-pogue-NOTICE.txt; apply in order with git apply). The patched build is under the
  LGPL 3 or later. source/scripts/build-wine.sh and source/docker/ are the exact build recipe.
* dxvk/ and dxvk32/ dxgi.dll, d3d11.dll and d3d10core.dll, for 64-bit and 32-bit apps (DXVK, zlib licence): commit $DXVK_COMMIT of $DXVK_GIT plus patches/dxvk/ in source/.
  Build recipe: source/scripts/build-dxvk.sh.
* components/ and components/i386/ d3d12.dll, d3d12core.dll (vkd3d-proton, LGPL 2.1 or later) and wintypes.dll, windows.storage.dll
  (Wine, LGPL 2.1 or later) are unmodified copies from $GE_PROTON_VERSION by GloriousEggroll, https://github.com/GloriousEggroll/proton-ge-custom
  (tag $GE_PROTON_VERSION; its vkd3d-proton and wine sources are the submodules at that tag). Wine's own source is at
  https://gitlab.winehq.org/wine/wine and vkd3d-proton's at https://github.com/HansKristian-Work/vkd3d-proton.
* wine-root/usr/local/lib/wine/x86_64-windows/wowarmhw.dll (ARM apps) contains the ARM JIT dynarmic (0BSD) with xbyak
  (BSD 3-clause), mcl, fmt and robin-map (MIT) and Boost headers (Boost Software License 1.0), linked in statically:
  source/third_party/ holds them as built (dynarmic $DYNARMIC_COMMIT of $DYNARMIC_GIT; source/third_party/dynarmic/UPSTREAM
  names the rest) and patches/dynarmic/ our changes. Build recipe: source/scripts/build-dynarmic.sh and
  source/docker/Dockerfile.dynarmic. Their licences are in licenses/.
* wine-root/usr/local/lib/wine/x86_64-unix/winedmo.so (audio and video decoding) contains FFmpeg $FFMPEG_VER (LGPL 2.1 or later,
  configured without its GPL parts) and dav1d (BSD 2-clause), linked in statically: commit $FFMPEG_COMMIT of
  https://github.com/FFmpeg/FFmpeg and commit $DAV1D_COMMIT of https://code.videolan.org/videolan/dav1d, unmodified.
  Build recipe: source/scripts/build-ffmpeg.sh and source/docker/Dockerfile.ffmpeg.
* wine-root/usr/local/share/wine/gecko/: Wine Gecko $GECKO_VERSION for 64-bit and 32-bit apps (Mozilla Public License 2.0),
  the unmodified builds from $GECKO_URL; its source is wine-gecko-$GECKO_VERSION-src.tar.xz there.
* wine-root/usr/local/lib/wine/x86_64-unix/uwpweb.so contains QuickJS-ng $QUICKJS_VERSION (MIT, $QUICKJS_URL).
  wine-root/usr/local/share/wine/uwp-web/ holds Babel's standalone build (babel.min.js) and polyfills.js (core-js,
  whatwg-fetch and abortcontroller-polyfill; the last two made into ES5 by scripts/js-to-es5.js), all MIT-licensed and
  unmodified from npm (versions in source/scripts/common.sh, WEB_PACKAGES); their licences are in uwp-web/licenses/.

If you cannot get any of the source from these places, ask in an issue at https://github.com/$RELEASE_REPO and it will be provided.
No Microsoft software and no game or app files are included.
EOT
echo "$VERSION" > "$STAGE/VERSION"

mkdir -p "$REPO/dist"
OUT="$REPO/dist/$RELEASE_ASSET"
info "Compressing (xz -T0)"
tar -C "$STAGE" -cf - . | xz -T0 -6 > "$OUT"
(cd "$REPO/dist" && sha256sum "$RELEASE_ASSET" > "$RELEASE_ASSET.sha256")
RUNNER_STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE" "$RUNNER_STAGE"' EXIT
pack_runner() {   # pack_runner ASSET FOLDER [make-runner.sh options]
    local asset="$1" folder="$2"
    shift 2
    info "Making the runner $asset ($folder)"
    rm -rf "${RUNNER_STAGE:?}/$folder"
    "$REPO/scripts/make-runner.sh" "$@" "$RUNNER_STAGE" "$folder"
    cp "$STAGE/SOURCE.txt" "$RUNNER_STAGE/$folder/"
    if find "$RUNNER_STAGE/$folder" -path '*-windows/*' -name '*.dll' -exec objdump -h {} + 2>/dev/null | grep -q '\.debug_'; then
        die "the runner's PE DLLs still have debug sections after stripping"
    fi
    tar -C "$RUNNER_STAGE" -cf - "$folder" | xz -T0 -6 > "$REPO/dist/$asset"
    (cd "$REPO/dist" && sha256sum "$asset" > "$asset.sha256")
    rm -rf "${RUNNER_STAGE:?}/$folder"
    info "Wrote $REPO/dist/$asset ($(du -h "$REPO/dist/$asset" | cut -f1))"
}
pack_runner "$RUNNER_ASSET" "wine-$VERSION" --no-gecko
pack_runner "$RUNNER_GECKO_ASSET" "wine-$VERSION-gecko"
pack_runner "$RUNNER_64_ASSET" "wine-$VERSION-64only" --64only
size() { du -h "$REPO/dist/$1" | cut -f1; }
OLD_ASSETS=""
if [ "$OLD_ASSET_NAMES" = 1 ]; then
    for asset in "$RELEASE_ASSET" "$RUNNER_ASSET" "$RUNNER_GECKO_ASSET" "$RUNNER_64_ASSET"; do
        old="${asset/wine-pogue-/wine-uwp-}"
        ln -f "$REPO/dist/$asset" "$REPO/dist/$old"
        (cd "$REPO/dist" && sha256sum "$old" > "$old.sha256")
        OLD_ASSETS="$OLD_ASSETS $old"
    done
    info "Also under the old names:$OLD_ASSETS"
fi
OLD_NOTE=""
[ -n "$OLD_ASSETS" ] && OLD_NOTE="

The \`wine-uwp-*\` files are the same archives under their names from before wine-uwp became wine-pogue, so older copies of Pogue find their update."

# the versions of what the release contains, for the notes
DXVK_VER="$(sed -n 's/^DXVK_COMMIT=.*# *DXVK \(v[^ ]*\).*/\1/p' "$REPO/scripts/common.sh")"
read -r VKD3D_DIR _ < <(find_components 2>/dev/null) || VKD3D_DIR=""
VKD3D_VER="$( [ -n "$VKD3D_DIR" ] && strings "$VKD3D_DIR/d3d12core.dll" 2>/dev/null | grep -E '^[0-9]+\.[0-9]+\.[0-9]+$' | head -n1 || true )"
cat > "$REPO/dist/NOTES.md" <<EOT
Prebuilt Wine $WINE_TAG with UWP/WinRT support, a CoreWindow-capable DXVK (64-bit and 32-bit), and the D3D12/WinRT DLLs they need. Runs 64-bit (x64) apps and 32-bit (x86) Windows 8.1 apps.

**[Pogue](https://github.com/geoffwoollams/pogue)** (recommended) downloads and updates this release's runner for you: get \`pogue-x86_64\` from its releases and run it.

**Lutris, Heroic and other launchers:** the same Wine as a runner, three ways. Unpack one into \`~/.local/share/lutris/runners/wine/\` (Lutris) or \`~/.config/heroic/tools/wine/\` (Heroic), choose its folder as the game's Wine version, and point the game at the executable in the unpacked app folder. Nothing else needs setting up.

| Archive | Folder | For | Size |
| --- | --- | --- | --- |
| **\`$RUNNER_ASSET\`** (recommended) | \`wine-$VERSION\` | 64-bit, 32-bit and ARM apps; web views (WebView, WebView2, some games' ads) stay empty | $(size "$RUNNER_ASSET") |
| \`$RUNNER_GECKO_ASSET\` | \`wine-$VERSION-gecko\` | the same with Wine Gecko, for apps that show web pages | $(size "$RUNNER_GECKO_ASSET") |
| \`$RUNNER_64_ASSET\` | \`wine-$VERSION-64only\` | 64-bit apps only (no 32-bit x86 or ARM apps), no web views: the smallest | $(size "$RUNNER_64_ASSET") |

\`$RUNNER_ASSET\` is the one to choose unless an app needs web pages or you only play 64-bit games. \`$RELEASE_ASSET\` is the whole build, with its sources, for developers.$OLD_NOTE

**Included:**

* Wine ${WINE_TAG#wine-} with the wine-pogue patches (wine-$VERSION)
* DXVK ${DXVK_VER:-$DXVK_COMMIT} (D3D10/11 over Vulkan, with CoreWindow swap chains), 64-bit and 32-bit
* vkd3d-proton ${VKD3D_VER:-from $GE_PROTON_VERSION} (D3D12 over Vulkan), from $GE_PROTON_VERSION
* wintypes and windows.storage from $GE_PROTON_VERSION's Wine
* FFmpeg ${FFMPEG_VER:-$FFMPEG_COMMIT} with dav1d (audio and video decoding: H.264, HEVC, AV1, VP9, WMV, WMA, AAC, MP3, Ogg, WebM, ...), built in
* Wine Gecko $GECKO_VERSION (the HTML engine behind WebView and WebView2), 64-bit and 32-bit (in \`$RELEASE_ASSET\` and \`$RUNNER_GECKO_ASSET\`)
* QuickJS-ng $QUICKJS_VERSION with Babel 7.29.17, core-js 3.51.0, whatwg-fetch 3.6.20 and abortcontroller-polyfill 1.7.8 (current JavaScript for web views, made into what Wine's script engine runs)

Licences and source information are in \`SOURCE.txt\` and \`licenses/\` inside the archive. It contains no Microsoft software and no app files.
EOT
info "Wrote $OUT ($(du -h "$OUT" | cut -f1))"
cat "$REPO/dist/$RELEASE_ASSET.sha256"
