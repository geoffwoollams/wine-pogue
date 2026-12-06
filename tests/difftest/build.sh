#!/bin/bash
# Cross-compiles tests/difftest/difftest.c (used by scripts/winrt-difftest.py) with the Wine build's headers.
set -euo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
mkdir -p "$BUILD/tests/difftest"
cp "$REPO/tests/difftest/difftest.c" "$BUILD/tests/difftest/"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" -w /build/obj/wine wine-pogue-build bash -c '
    x86_64-w64-mingw32-gcc -O1 -Wall -o /build/tests/difftest/difftest.exe /build/tests/difftest/difftest.c \
        -Iinclude -I/build/src/wine/include dlls/combase/x86_64-windows/libcombase.a'
echo "built $BUILD/tests/difftest/difftest.exe"
