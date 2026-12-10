#!/bin/bash
# Cross-compiles resprobe.exe (the app's resources as ResourceManager gives them) with the Wine build's winegcc.
# Output: build/tests/resources/resprobe.exe. tests/resources/run.sh uses it on an unpacked bundle.
set -euo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
[ -x "$BUILD/obj/wine/tools/winegcc/winegcc" ] || die "build Wine first (scripts/build-wine.sh)"
mkdir -p "$BUILD/tests/resources"
cp "$REPO/tests/resources/resprobe.c" "$BUILD/tests/resources/"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" -w /build/obj/wine wine-pogue-build bash -c '
    set -e
    x86_64-w64-mingw32-gcc -c -o /build/tests/resources/resprobe.o /build/tests/resources/resprobe.c -Iinclude \
        -I/build/src/wine/include -I/build/src/wine/include/msvcrt -D_MSVCR_VER=0 -D__WINE_PE_BUILD -D_UCRT -municode \
        -Wall -O1 -fno-strict-aliasing
    tools/winegcc/winegcc -o /build/tests/resources/resprobe.exe --wine-objdir . -b x86_64-w64-mingw32 -mconsole -municode \
        /build/tests/resources/resprobe.o dlls/combase/x86_64-windows/libcombase.a libs/uuid/x86_64-windows/libuuid.a \
        libs/winecrt0/x86_64-windows/libwinecrt0.a dlls/ucrtbase/x86_64-windows/libucrtbase.a \
        dlls/kernel32/x86_64-windows/libkernel32.a dlls/ntdll/x86_64-windows/libntdll.a'
info "built $BUILD/tests/resources/resprobe.exe"
