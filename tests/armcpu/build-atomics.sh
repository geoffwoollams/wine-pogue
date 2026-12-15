#!/bin/bash
# build-atomics.sh [name]: builds tests/armcpu/<name>.c (atomics, threadctx; atomics by default) for 32-bit ARM Windows
# (build/armcpu/<name>.exe) with the Wine build's clang and ARM import libraries (scripts/build-wine.sh must have run).
# Run it with Wine: wine atomics.exe
set -e
NAME="${1:-atomics}"
REPO=$(cd "$(dirname "$0")/../.." && pwd); mkdir -p "$REPO/build/armcpu"
docker run --rm -u "$(id -u):$(id -g)" -v "$REPO/build:/build" -v "$REPO/tests/armcpu:/t:ro" wine-pogue-build \
    clang -target armv7-windows-gnu -fuse-ld=lld --no-default-config -O2 -mfpu=neon-fp16 -nostdlib \
    -I/build/obj/wine/include -I/build/src/wine/include -I/build/src/wine/include/msvcrt -D_UCRT -D__WINESRC__ -Wl,-e,start -Wl,--subsystem,console \
    -o /build/armcpu/$NAME.exe /t/$NAME.c \
    /build/obj/wine/dlls/kernel32/arm-windows/libkernel32.a /build/obj/wine/dlls/user32/arm-windows/libuser32.a /build/obj/wine/dlls/ntdll/arm-windows/libntdll.a
