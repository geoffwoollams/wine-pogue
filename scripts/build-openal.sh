#!/bin/bash
# Builds OpenAL Soft (OPENAL_VERSION in common.sh, LGPL) as openal32.dll for 64-bit apps (build/openal) and 32-bit apps
# (build/openal32), inside a Debian container, so a game that imports openal32.dll (Creative's OpenAL, which games
# expect to find in Windows) and doesn't ship it works: make-runner.sh puts the DLL in the runner as soft_oal.dll too,
# the name OpenAL Soft's own Windows builds and many games' launchers know. Its Windows backends (WASAPI, DirectSound,
# WinMM) run on Wine's own audio.
# --arm64: for the aarch64 runner instead, as an ARM64X DLL (build/arm64/openal), with llvm-mingw; its 32-bit apps use build/openal32.
# Usage: scripts/build-openal.sh [--arm64]
set -euo pipefail
source "$(dirname "$0")/common.sh"
command -v docker >/dev/null || die "docker is required"

SRC="$BUILD/src"
mkdir -p "$SRC/dl" "$OPENAL64" "$OPENAL32"
TARBALL="$SRC/dl/openal-soft-$OPENAL_VERSION.tar.bz2"
if [ ! -f "$TARBALL" ] || [ "$(sha256sum < "$TARBALL" | cut -d' ' -f1)" != "$OPENAL_SHA256" ]; then
    info "Downloading OpenAL Soft $OPENAL_VERSION"
    curl -sSfL --retry 2 -o "$TARBALL.part" "$OPENAL_URL" || die "cannot download $OPENAL_URL"
    [ "$(sha256sum < "$TARBALL.part" | cut -d' ' -f1)" = "$OPENAL_SHA256" ] || die "$OPENAL_URL does not match OPENAL_SHA256"
    mv "$TARBALL.part" "$TARBALL"
fi
if [ ! -f "$SRC/openal-soft-$OPENAL_VERSION/CMakeLists.txt" ]; then
    info "Unpacking OpenAL Soft $OPENAL_VERSION"
    tar -xjf "$TARBALL" -C "$SRC"
fi

info "Building the build container"
docker build -q -t wine-pogue-openal-build -f "$REPO/docker/Dockerfile.openal" "$REPO/docker" >/dev/null

if [ "${1:-}" = "--arm64" ]; then
    [ -x "$LLVM_MINGW/bin/arm64ec-w64-mingw32-clang" ] || die "llvm-mingw is missing: unpack it into $LLVM_MINGW"
    info "Building openal32.dll (ARM64X)"
    mkdir -p "$ARM64/openal" "$ARM64/obj" "$ARM64/src"
    rm -rf "$ARM64/src/openal-soft"
    cp -a "$SRC/openal-soft-$OPENAL_VERSION" "$ARM64/src/openal-soft"
    for p in "$REPO"/patches/openal/*.patch; do patch -s -d "$ARM64/src/openal-soft" -p1 < "$p" || die "patch failed: $p"; done
    docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" -v "$LLVM_MINGW:/opt/llvm-mingw:ro" -v "$REPO/scripts:/scripts:ro" \
        -e PATH=/opt/llvm-mingw/bin:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin wine-pogue-openal-build bash -c "
        set -e
        # its C++ modules can't be compiled for two processors at a time: compiled for each, then linked into one DLL
        for host in aarch64 arm64ec; do
            dir=/build/arm64/obj/openal-\$host log=/build/arm64/obj/openal-\$host.log
            rm -rf \$dir
            { cmake -S /build/arm64/src/openal-soft -B \$dir -G Ninja -DCMAKE_BUILD_TYPE=Release \\
                -DCMAKE_SYSTEM_NAME=Windows -DCMAKE_SYSTEM_PROCESSOR=aarch64 \\
                -DCMAKE_C_COMPILER=\$host-w64-mingw32-clang -DCMAKE_CXX_COMPILER=\$host-w64-mingw32-clang++ \\
                -DCMAKE_RC_COMPILER=\$host-w64-mingw32-windres -DCMAKE_FIND_ROOT_PATH_MODE_PROGRAM=NEVER \\
                -DLIBTYPE=SHARED -DALSOFT_UTILS=OFF -DALSOFT_EXAMPLES=OFF -DALSOFT_TESTS=OFF -DALSOFT_INSTALL=OFF \\
                -DALSOFT_NO_CONFIG_UTIL=ON -DALSOFT_REQUIRE_WASAPI=ON -DALSOFT_REQUIRE_WINMM=ON -DALSOFT_REQUIRE_DSOUND=ON \\
                -DCMAKE_SHARED_LINKER_FLAGS=-static && ninja -C \$dir ${JOBS:+-j $JOBS}; } > \$log 2>&1 || { tail -n 30 \$log; exit 1; }
        done
        cd /build/arm64/obj
        objects=\$(find openal-aarch64 openal-arm64ec -name '*.obj' ! -path '*CMakeFiles/[0-9]*' ! -path '*CMakeTmp*' ! -path 'openal-aarch64/*.rc.obj')
        libs=\$(sed -n 's/^  LINK_LIBRARIES = //p' openal-arm64ec/build.ninja | tail -n 1 | tr ' ' '\\n' | grep '^-l' | sort -u)
        mkdir -p openal
        arm64ec-w64-mingw32-clang -O2 -c -o openal/thunks.o /scripts/arm64ec-thunks.c
        arm64ec-w64-mingw32-clang++ -marm64x -shared -static -o openal/OpenAL32.dll openal/thunks.o \$objects \$libs
    "
    python3 -I "$REPO/scripts/check-arm64ec-thunks.py" "$LLVM_MINGW/bin/llvm-objdump" "$ARM64/obj/openal/OpenAL32.dll" || die "x64 programs can't call this DLL's functions"
    "$LLVM_MINGW/bin/llvm-strip" --strip-debug -o "$ARM64/openal/openal32.dll" "$ARM64/obj/openal/OpenAL32.dll"
    echo "$OPENAL_VERSION" > "$ARM64/openal/.version"
    info "Built $ARM64/openal/openal32.dll"
    exit 0
fi
# without libstdc++'s assertions: one fails when a program ends without closing its context (its threads are gone already), and
# the abort can hang the program
info "Building openal32.dll (64-bit and 32-bit)"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" wine-pogue-openal-build bash -c "
    set -e
    for bits in 64 32; do
        if [ \$bits = 64 ]; then host=x86_64-w64-mingw32; proc=x86_64; out=/build/openal; else host=i686-w64-mingw32; proc=i686; out=/build/openal32; fi
        dir=/build/obj/openal\$bits
        rm -rf \$dir
        cmake -S /build/src/openal-soft-$OPENAL_VERSION -B \$dir -G Ninja -DCMAKE_BUILD_TYPE=Release \\
            -DCMAKE_SYSTEM_NAME=Windows -DCMAKE_SYSTEM_PROCESSOR=\$proc \\
            -DCMAKE_C_COMPILER=\$host-gcc-posix -DCMAKE_CXX_COMPILER=\$host-g++-posix -DCMAKE_RC_COMPILER=\$host-windres \\
            -DCMAKE_FIND_ROOT_PATH=/usr/\$host -DCMAKE_FIND_ROOT_PATH_MODE_PROGRAM=NEVER \\
            -DLIBTYPE=SHARED -DALSOFT_UTILS=OFF -DALSOFT_EXAMPLES=OFF -DALSOFT_TESTS=OFF -DALSOFT_INSTALL=OFF \\
            -DALSOFT_INSTALL_CONFIG=OFF -DALSOFT_INSTALL_HRTF_DATA=OFF -DALSOFT_INSTALL_AMBDEC_PRESETS=OFF \\
            -DALSOFT_INSTALL_EXAMPLES=OFF -DALSOFT_INSTALL_UTILS=OFF -DALSOFT_NO_CONFIG_UTIL=ON \\
            -DALSOFT_REQUIRE_WASAPI=ON -DALSOFT_REQUIRE_WINMM=ON -DALSOFT_REQUIRE_DSOUND=ON -DALSOFT_STL_HARDENING=None \\
            -DCMAKE_SHARED_LINKER_FLAGS='-static-libgcc -static-libstdc++ -static -Wl,-Bstatic,--whole-archive -lwinpthread -Wl,--no-whole-archive' \\
            > /build/obj-openal-cmake\$bits.log 2>&1 || { tail -30 /build/obj-openal-cmake\$bits.log; exit 1; }
        ninja -C \$dir > /build/obj-openal-ninja\$bits.log 2>&1 || { tail -30 /build/obj-openal-ninja\$bits.log; exit 1; }
        mkdir -p \$out
        cp \$dir/OpenAL32.dll \$out/openal32-unstripped.dll   # (for make-runner.sh to keep, to resolve crash reports)
        \$host-strip --strip-unneeded \$dir/OpenAL32.dll
        cp \$dir/OpenAL32.dll \$out/openal32.dll
    done"
cp "$SRC/openal-soft-$OPENAL_VERSION/COPYING" "$OPENAL64/COPYING-OpenAL-Soft.txt"
info "Built $OPENAL64/openal32.dll and $OPENAL32/openal32.dll (OpenAL Soft $OPENAL_VERSION)"
