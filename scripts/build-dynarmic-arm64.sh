#!/bin/bash
# build-dynarmic-arm64.sh [-j jobs]: the ARM JIT for the aarch64 build's wowarmhw.dll (a spike, with build-wine-arm64.sh):
# dynarmic's A32 frontend with its arm64 backend, and scripts/wowarmjit, as static libraries for aarch64 Windows
# (llvm-mingw's clang and libc++, build/arm64/llvm-mingw), into build/arm64/obj/dynarmic. Uses build/src/dynarmic (made by
# scripts/build-dynarmic.sh: third_party/dynarmic and patches/dynarmic) and oaknut, dynarmic's arm64 assembler
# (build/arm64/oaknut, at the commit dynarmic's externals pin).
set -euo pipefail
source "$(dirname "$0")/common.sh"
JOBS="$(nproc)"
[ "${1:-}" = "-j" ] && JOBS="$2"
A="$BUILD/arm64"
"$REPO/scripts/build-dynarmic.sh" --source-only
[ -d "$A/oaknut/include" ] || die "oaknut is missing: clone it into $A/oaknut"
# dynarmic's externals/CMakeLists.txt adds it from externals/oaknut
rm -rf "$BUILD/src/dynarmic/externals/oaknut" && cp -a "$A/oaknut" "$BUILD/src/dynarmic/externals/oaknut"
docker build -q -t wine-pogue-dynarmic -f "$REPO/docker/Dockerfile.dynarmic" "$REPO/docker" >/dev/null
mkdir -p "$A/obj/dynarmic"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" -v "$REPO/scripts/wowarmjit:/wowarmjit:ro" \
    -v "$REPO/tests/armcpu:/armcpu:ro" -v "$A/llvm-mingw:/opt/llvm-mingw:ro" \
    -e PATH=/opt/llvm-mingw/bin:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin wine-pogue-dynarmic bash -c "
    set -e
    O=/build/arm64/obj/dynarmic
    # the image's whole Boost (third_party/boost is the part libstdc++ and GCC need), apart from the other Linux headers
    mkdir -p /tmp/boost && ln -sf /usr/include/boost /tmp/boost/boost
    cat > \$O/mingw.cmake <<'T'
set(CMAKE_SYSTEM_NAME Windows)
set(CMAKE_SYSTEM_PROCESSOR aarch64)
set(CMAKE_C_COMPILER aarch64-w64-mingw32-clang)
set(CMAKE_CXX_COMPILER aarch64-w64-mingw32-clang++)
set(CMAKE_FIND_ROOT_PATH_MODE_INCLUDE BOTH)
T
    cmake -S /build/src/dynarmic -B \$O/build -G Ninja -DCMAKE_TOOLCHAIN_FILE=\$O/mingw.cmake \
        -DCMAKE_BUILD_TYPE=Release -DCMAKE_CXX_FLAGS='-DBOOST_NO_CXX98_FUNCTION_BASE -D_LIBCPP_ENABLE_CXX17_REMOVED_UNARY_BINARY_FUNCTION -include /wowarmjit/compat.h -D_WIN32_WINNT=0x0601' \
        -DDYNARMIC_FRONTENDS=A32 -DDYNARMIC_TESTS=OFF -DDYNARMIC_USE_BUNDLED_EXTERNALS=ON -DDYNARMIC_NO_X64_DISASSEMBLER=ON \
        -DDYNARMIC_WARNINGS_AS_ERRORS=OFF -DDYNARMIC_USE_PRECOMPILED_HEADERS=OFF -DBoost_INCLUDE_DIR=/tmp/boost > \$O/configure.log
    ninja -C \$O/build -j $JOBS dynarmic > \$O/build.log 2>&1 || { grep -m20 -B2 'error' \$O/build.log; exit 1; }
    cd \$O
    aarch64-w64-mingw32-clang++ -std=c++20 -O2 -include /wowarmjit/compat.h -D_WIN32_WINNT=0x0601 -I/armcpu -I/wowarmjit \
        -I/build/src/dynarmic/src -I/build/src/dynarmic/externals/mcl/include -c /wowarmjit/jit.cpp -o jit.o
    aarch64-w64-mingw32-clang -O2 -c /wowarmjit/crt.c -o crt.o
    rm -f libwowarmjit.a
    printf 'CREATE libwowarmjit.a\nADDLIB build/src/dynarmic/libdynarmic.a\nADDLIB build/externals/fmt/libfmt.a\nADDLIB build/externals/mcl/src/libmcl.a\nADDMOD jit.o\nADDMOD crt.o\nSAVE\nEND\n' | llvm-ar -M
    # the C++ runtime and compiler-rt, under the names wowarmhw's Makefile.in links (-lstdc++ -lgcc_eh -lgcc)
    L=/opt/llvm-mingw/aarch64-w64-mingw32/lib
    printf 'CREATE libstdc++.a\nADDLIB '\$L'/libc++.a\nADDLIB '\$L'/libc++abi.a\nSAVE\nEND\n' | llvm-ar -M
    cp \$L/libunwind.a libgcc_eh.a
    cp \$(aarch64-w64-mingw32-clang -print-libgcc-file-name) libgcc.a
"
info "ARM JIT for aarch64 built in $A/obj/dynarmic"
