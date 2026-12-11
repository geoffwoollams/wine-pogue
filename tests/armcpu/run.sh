#!/bin/sh
# Builds the ARM test runner (armrun.c on the JIT wowarmhw.dll uses: jitrun.cpp, dynarmic with patches/dynarmic, built
# for Linux in the dynarmic build image) and compares it with a user-mode ARM emulator on random test programs:
# run.sh [difftest.py options], e.g. run.sh --runs 20 --cases 5000. Also builds armpe (ARM PE images, run-pe.sh).
set -e
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
out="$repo/build/armcpu"
mkdir -p "$out"
"$repo/scripts/build-dynarmic.sh" --source-only
docker build -q -t wine-pogue-dynarmic -f "$repo/docker/Dockerfile.dynarmic" "$repo/docker" >/dev/null
docker run --rm -u "$(id -u):$(id -g)" -v "$repo/build:/build" -v "$here:/armcpu:ro" \
    -v "$repo/third_party/boost:/opt/boost:ro" wine-pogue-dynarmic sh -c '
    set -e
    B=/build/armcpu/dynarmic-linux
    [ -f $B/build.ninja ] || cmake -S /build/src/dynarmic -B $B -G Ninja -DCMAKE_BUILD_TYPE=Release \
        -DDYNARMIC_FRONTENDS=A32 -DDYNARMIC_TESTS=OFF -DDYNARMIC_USE_BUNDLED_EXTERNALS=ON \
        -DDYNARMIC_NO_X64_DISASSEMBLER=ON -DDYNARMIC_WARNINGS_AS_ERRORS=OFF -DDYNARMIC_USE_PRECOMPILED_HEADERS=OFF \
        -DBoost_INCLUDE_DIR=/opt/boost > $B.configure.log
    ninja -C $B dynarmic > $B.log 2>&1 || { grep -m20 -B2 error $B.log; exit 1; }
    g++ -O2 -std=c++20 -c /armcpu/jitrun.cpp -I/armcpu -I/build/src/dynarmic/src -I$B/src \
        -I/build/src/dynarmic/externals/mcl/include -o /build/armcpu/jitrun.o
    LIBS="/build/armcpu/jitrun.o $B/src/dynarmic/libdynarmic.a $B/externals/fmt/libfmt.a $B/externals/mcl/src/libmcl.a"
    gcc -O2 -Wall -c /armcpu/armrun.c -o /build/armcpu/armrun.o
    g++ -o /build/armcpu/armrun /build/armcpu/armrun.o $LIBS
    gcc -O2 -Wall -c /armcpu/armpe.c -o /build/armcpu/armpe.o
    g++ -o /build/armcpu/armpe /build/armcpu/armpe.o $LIBS -lm
'
exec python3 -I "$here/difftest.py" --armrun "$out/armrun" "$@"
