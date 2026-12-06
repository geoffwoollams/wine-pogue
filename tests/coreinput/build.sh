#!/bin/bash
# Cross-compiles coreinput.exe with the Wine build's winegcc and WinRT headers (needs scripts/build-wine.sh first).
set -euo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
[ -x "$BUILD/obj/wine/tools/winegcc/winegcc" ] || die "build Wine first (scripts/build-wine.sh)"
mkdir -p "$BUILD/tests/coreinput"
cp "$REPO/tests/coreinput/coreinput.c" "$BUILD/tests/coreinput/"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" -w /build/obj/wine wine-pogue-build bash -c '
    set -e
    x86_64-w64-mingw32-gcc -c -o /build/tests/coreinput/coreinput.o /build/tests/coreinput/coreinput.c -Iinclude -I/build/src/wine/include \
        -I/build/src/wine/include/msvcrt -D_MSVCR_VER=0 -D__WINE_PE_BUILD -D_UCRT -Wall -O1 -fno-strict-aliasing
    tools/winegcc/winegcc -o /build/tests/coreinput/coreinput.exe --wine-objdir . -b x86_64-w64-mingw32 -mconsole \
        /build/tests/coreinput/coreinput.o dlls/combase/x86_64-windows/libcombase.a dlls/user32/x86_64-windows/libuser32.a \
        libs/uuid/x86_64-windows/libuuid.a libs/winecrt0/x86_64-windows/libwinecrt0.a \
        dlls/ucrtbase/x86_64-windows/libucrtbase.a dlls/kernel32/x86_64-windows/libkernel32.a dlls/ntdll/x86_64-windows/libntdll.a'
info "built $BUILD/tests/coreinput/coreinput.exe"
