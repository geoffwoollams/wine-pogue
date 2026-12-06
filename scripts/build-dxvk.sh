#!/bin/bash
# Builds DXVK's dxgi.dll with the CoreWindow swapchain patch (patches/dxvk/) inside a Debian container, for 64-bit apps
# (build/dxvk) and for 32-bit x86 apps (build/dxvk32).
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
# A tree at another DXVK_COMMIT (wine-pogue moved to a newer DXVK): fetch and start again from it, unpatched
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
docker build -q -t wine-pogue-dxvk-build -f "$REPO/docker/Dockerfile.dxvk" "$REPO/docker" >/dev/null

info "Building dxgi.dll, d3d11.dll and d3d10core.dll (64-bit and 32-bit)"
cp "$REPO/docker/cross-mingw64.txt" "$BUILD/obj-cross-mingw64.txt"
cp "$REPO/docker/cross-mingw32.txt" "$BUILD/obj-cross-mingw32.txt"
mkdir -p "$DXVK32"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" wine-pogue-dxvk-build bash -c "
    set -e
    for bits in 64 32; do
        dir=/build/obj/dxvk; out=/build/dxvk
        [ \$bits = 32 ] && dir=/build/obj/dxvk32 && out=/build/dxvk32
        [ -f \$dir/build.ninja ] || meson setup --cross-file /build/obj-cross-mingw\$bits.txt --buildtype release \\
            -Denable_d3d8=false -Denable_d3d9=false -Denable_d3d10=true -Denable_d3d11=true \\
            \$dir /build/src/dxvk > /build/obj-dxvk-setup\$bits.log
        meson configure -Denable_d3d10=true -Denable_d3d11=true \$dir > /dev/null   # a build dir made before d3d11 was built
        ninja -C \$dir src/dxgi/dxgi.dll src/d3d11/d3d11.dll src/d3d10/d3d10core.dll > /build/obj-dxvk-ninja\$bits.log 2>&1 || { tail -30 /build/obj-dxvk-ninja\$bits.log; exit 1; }
        mkdir -p \$out
        cp \$dir/src/dxgi/dxgi.dll \$dir/src/d3d11/d3d11.dll \$dir/src/d3d10/d3d10core.dll \$out/
    done"
info "Built $DXVK_DXGI, $DXVK_D3D11 and $DXVK_D3D10CORE, and the 32-bit ones in $DXVK32"
