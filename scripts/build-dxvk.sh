#!/bin/bash
# Builds DXVK's dxgi.dll with the CoreWindow swapchain patch (patches/dxvk/) inside a Debian container.
# Only dxgi.dll is used: vkd3d-proton (from GE-Proton or a release) provides D3D12 and needs DXVK's DXGI.
set -euo pipefail
source "$(dirname "$0")/common.sh"
command -v docker >/dev/null || die "docker is required"

mkdir -p "$BUILD/src" "$BUILD/dxvk"
if [ ! -d "$BUILD/src/dxvk/.git" ]; then
    info "Cloning DXVK"
    git clone "$DXVK_GIT" "$BUILD/src/dxvk"
    git -C "$BUILD/src/dxvk" checkout -q "$DXVK_COMMIT"
    git -C "$BUILD/src/dxvk" submodule update -q --init --recursive
fi
cd "$BUILD/src/dxvk"
# A tree at another DXVK_COMMIT (wine-uwp moved to a newer DXVK): fetch and start again from it, unpatched
if [ "$(git rev-parse HEAD)" != "$DXVK_COMMIT" ]; then
    info "Switching the DXVK source to $DXVK_COMMIT"
    git cat-file -e "$DXVK_COMMIT^{commit}" 2>/dev/null || git fetch -q origin
    git reset -q --hard && git clean -fdq && git checkout -q "$DXVK_COMMIT"
    git submodule update -q --init --recursive
fi
if [ -z "$(git status --porcelain --ignore-submodules)" ]; then
    info "Applying DXVK patch"
    for p in "$REPO"/patches/dxvk/*.patch; do git apply "$p" || die "patch failed: $p"; done
fi

info "Building the build container"
docker build -q -t wine-uwp-dxvk-build -f "$REPO/docker/Dockerfile.dxvk" "$REPO/docker" >/dev/null

info "Building dxgi.dll, d3d11.dll and d3d10core.dll"
cp "$REPO/docker/cross-mingw64.txt" "$BUILD/obj-cross-mingw64.txt"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" wine-uwp-dxvk-build bash -c "
    set -e
    [ -f /build/obj/dxvk/build.ninja ] || meson setup --cross-file /build/obj-cross-mingw64.txt --buildtype release \
        -Denable_d3d8=false -Denable_d3d9=false -Denable_d3d10=true -Denable_d3d11=true \
        /build/obj/dxvk /build/src/dxvk > /build/obj-dxvk-setup.log
    meson configure -Denable_d3d10=true -Denable_d3d11=true /build/obj/dxvk > /dev/null   # a build dir made before d3d11 was built
    ninja -C /build/obj/dxvk src/dxgi/dxgi.dll src/d3d11/d3d11.dll src/d3d10/d3d10core.dll > /build/obj-dxvk-ninja.log 2>&1 || { tail -30 /build/obj-dxvk-ninja.log; exit 1; }
    cp /build/obj/dxvk/src/dxgi/dxgi.dll /build/dxvk/dxgi.dll
    cp /build/obj/dxvk/src/d3d11/d3d11.dll /build/dxvk/d3d11.dll
    cp /build/obj/dxvk/src/d3d10/d3d10core.dll /build/dxvk/d3d10core.dll"
info "Built $DXVK_DXGI, $DXVK_D3D11 and $DXVK_D3D10CORE"
