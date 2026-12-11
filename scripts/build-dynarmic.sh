#!/bin/bash
# Builds the ARM JIT for wowarmhw.dll: third_party/dynarmic (pristine, DYNARMIC_COMMIT) with patches/dynarmic/ applied,
# and wowarmhw's side of it (scripts/wowarmjit), as static libraries for x86-64 Windows (MinGW g++, in
# docker/Dockerfile.dynarmic), into build/obj/dynarmic/lib, which wowarmhw.dll links. scripts/build-wine.sh runs it.
# Usage: scripts/build-dynarmic.sh [-j jobs] | --source-only (only build/src/dynarmic, for tests/armcpu/run.sh)
set -euo pipefail
source "$(dirname "$0")/common.sh"
JOBS="$(nproc)"
[ "${1:-}" = "-j" ] && JOBS="$2"
SOURCE_ONLY=; [ "${1:-}" = "--source-only" ] && SOURCE_ONLY=1
SRC="$BUILD/src/dynarmic"
OBJ="$BUILD/obj/dynarmic"

# the source: the pristine copy and our patches, made again when either changed
want="$( (cd "$REPO" && find third_party/dynarmic patches/dynarmic -type f -print0 | sort -z | xargs -0 sha256sum) | sha256sum | cut -c1-16)"
if [ "$(cat "$SRC/.wine-pogue-source" 2>/dev/null)" != "$want" ]; then
    info "Preparing the ARM JIT source (dynarmic ${DYNARMIC_COMMIT:0:12} and patches/dynarmic)"
    rm -rf "$SRC" && mkdir -p "$SRC"
    cp -a "$REPO/third_party/dynarmic/." "$SRC/"
    for p in "$REPO"/patches/dynarmic/*.patch; do
        [ -e "$p" ] || continue
        patch -d "$SRC" -p1 -s -N --no-backup-if-mismatch < "$p" || die "patch failed: $p"
    done
    echo "$want" > "$SRC/.wine-pogue-source"
    rm -rf "$BUILD/armcpu/dynarmic-linux"   # the test bench's build of it
fi
[ -n "$SOURCE_ONLY" ] && exit 0

docker build -q -t wine-pogue-dynarmic -f "$REPO/docker/Dockerfile.dynarmic" "$REPO/docker" >/dev/null
mkdir -p "$OBJ"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" -v "$REPO/scripts/wowarmjit:/wowarmjit:ro" -v "$REPO/third_party/boost:/opt/boost:ro" \
    -v "$REPO/tests/armcpu:/armcpu:ro" wine-pogue-dynarmic bash -c "
    set -e
    cat > /build/obj/dynarmic/mingw.cmake <<'T'
set(CMAKE_SYSTEM_NAME Windows)
set(CMAKE_SYSTEM_PROCESSOR x86_64)
set(CMAKE_C_COMPILER x86_64-w64-mingw32-gcc)
set(CMAKE_CXX_COMPILER x86_64-w64-mingw32-g++)
set(CMAKE_FIND_ROOT_PATH_MODE_INCLUDE BOTH)
T
    cmake -S /build/src/dynarmic -B /build/obj/dynarmic/build -G Ninja -DCMAKE_TOOLCHAIN_FILE=/build/obj/dynarmic/mingw.cmake \
        -DCMAKE_BUILD_TYPE=Release -DCMAKE_CXX_FLAGS='-include /wowarmjit/compat.h -D_WIN32_WINNT=0x0601' \
        -DDYNARMIC_FRONTENDS=A32 -DDYNARMIC_TESTS=OFF -DDYNARMIC_USE_BUNDLED_EXTERNALS=ON -DDYNARMIC_NO_X64_DISASSEMBLER=ON \
        -DDYNARMIC_WARNINGS_AS_ERRORS=OFF -DDYNARMIC_USE_PRECOMPILED_HEADERS=OFF -DBoost_INCLUDE_DIR=/opt/boost \
        > /build/obj/dynarmic/configure.log
    ninja -C /build/obj/dynarmic/build -j $JOBS dynarmic > /build/obj/dynarmic/build.log 2>&1 || { grep -m20 -B2 'error' /build/obj/dynarmic/build.log; exit 1; }
    # wowarmhw's side: the adapter, and the C runtime functions the C++ code needs, over ntdll
    cd /build/obj/dynarmic
    x86_64-w64-mingw32-g++ -std=c++20 -O2 -include /wowarmjit/compat.h -D_WIN32_WINNT=0x0601 -I/armcpu -I/wowarmjit \
        -I/build/src/dynarmic/src -I/build/src/dynarmic/externals/mcl/include -c /wowarmjit/jit.cpp -o jit.o
    x86_64-w64-mingw32-gcc -O2 -c /wowarmjit/crt.c -o crt.o
    rm -f libwowarmjit.a
    printf 'CREATE libwowarmjit.a\nADDLIB build/src/dynarmic/libdynarmic.a\nADDLIB build/externals/fmt/libfmt.a\nADDLIB build/externals/mcl/src/libmcl.a\nADDMOD jit.o\nADDMOD crt.o\nSAVE\nEND\n' | x86_64-w64-mingw32-ar -M
    gcc_dir=\$(dirname \$(x86_64-w64-mingw32-g++-win32 -print-libgcc-file-name))
    cp \$gcc_dir/libstdc++.a \$gcc_dir/libgcc.a \$gcc_dir/libgcc_eh.a /build/obj/dynarmic/
"
info "ARM JIT built"
