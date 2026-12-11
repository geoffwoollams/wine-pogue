#!/bin/bash
# build-atomics.sh: builds tests/armcpu/atomics.c for 32-bit ARM Windows (build/armcpu/atomics.exe) with the Wine
# build's clang and ARM import libraries (scripts/build-wine.sh must have run). Run it with Wine: wine atomics.exe
set -e
REPO=$(cd "$(dirname "$0")/../.." && pwd); mkdir -p "$REPO/build/armcpu"
docker run --rm -u "$(id -u):$(id -g)" -v "$REPO/build:/build" -v "$REPO/tests/armcpu:/t:ro" wine-pogue-build \
    clang -target armv7-windows-gnu -fuse-ld=lld --no-default-config -O2 -mfpu=neon-fp16 -nostdlib \
    -I/build/obj/wine/include -I/build/src/wine/include -I/build/src/wine/include/msvcrt -D_UCRT -D__WINESRC__ -Wl,-e,start -Wl,--subsystem,console \
    -o /build/armcpu/atomics.exe /t/atomics.c \
    /build/obj/wine/dlls/kernel32/arm-windows/libkernel32.a /build/obj/wine/dlls/ntdll/arm-windows/libntdll.a
