#!/bin/bash
# Builds sockets.exe (x86_64) with the container's MinGW and the headers of the Wine build tree.
set -e
cd "$(dirname "$0")"
REPO="$(cd ../.. && pwd)"
docker run --rm -u "$(id -u):$(id -g)" -v "$REPO/build:/build" -v "$PWD:/t" wine-pogue-build \
    x86_64-w64-mingw32-gcc -o /t/sockets.exe /t/sockets.c -I/build/obj/wine/include -I/build/src/wine/include \
    -I/build/src/wine/include/msvcrt -D__WINESRC__ -D_UCRT -Wall -Wno-unknown-pragmas -L/build/obj/wine/dlls/combase/x86_64-windows \
    -lcombase -lole32 -lws2_32 -lucrt -lucrtbase 2>&1 | tail -30
