#!/bin/bash
# Builds the test, 64- and 32-bit, into build/tests/network with the container's MinGW.
set -e
source "$(dirname "$0")/../../scripts/common.sh"
HERE="$(cd "$(dirname "$0")" && pwd)"; mkdir -p "$BUILD/tests/network"
for arch in x86_64:64 i686:32; do
    docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD/tests/network:/out" -v "$HERE:/t:ro" wine-pogue-build \
        "${arch%:*}-w64-mingw32-gcc" -O2 -Wall -Wno-unknown-pragmas -o "/out/lan${arch#*:}.exe" /t/lan.c -lws2_32 -ldnsapi -lwinhttp -lhttpapi -liphlpapi -lole32 -luuid
done
