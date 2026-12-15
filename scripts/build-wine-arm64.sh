#!/bin/bash
# build-wine-arm64.sh [-j jobs]: wine-pogue's Wine for aarch64 Linux hosts (a spike: not packaged or released yet).
# Cross-compiles build/arm64/src/wine (a copy of build/src/wine-patched: the tag and every patch) in
# docker/Dockerfile.wine-arm64: the Unix side for aarch64 Linux, the PE side with llvm-mingw (build/arm64/llvm-mingw)
# for aarch64 and ARM64EC (x64 apps, with FEX), i386 (x86 apps, with FEX) and arm (32-bit ARM apps, with wowarmhw's
# JIT, scripts/build-dynarmic-arm64.sh). Wine's build tools come from the x86-64 build (build/obj/wine,
# scripts/build-wine.sh). Installs into build/arm64/wine-root, then puts the runner together in
# build/arm64/runner/wine-pogue-arm64 with FEX from GE-Proton's aarch64 build (GE_ARM64, default
# build/arm64/ge/GE-Proton<version>-aarch64). No FFmpeg yet (winedmo has no decoders); no DXVK or vkd3d-proton yet.
set -euo pipefail
source "$(dirname "$0")/common.sh"
JOBS="$(nproc)"
[ "${1:-}" = "-j" ] && JOBS="$2"
A="$BUILD/arm64"
[ -x "$A/llvm-mingw/bin/aarch64-w64-mingw32-clang" ] || die "llvm-mingw is missing: unpack it into $A/llvm-mingw"
[ -x "$BUILD/obj/wine/tools/winebuild/winebuild" ] || die "the x86-64 build's tools are missing: run scripts/build-wine.sh"
# the patched source, without timestamps: only what changed is built again
mkdir -p "$A/src/wine"
rsync -rlc --exclude .git --exclude /dlls/wowarmhw/Makefile.in --exclude /dlls/winedmo/Makefile.in \
    "$BUILD/src/wine-patched/" "$A/src/wine/"
# Wine's version (wine-<tag>-pogue<N>) comes from the x86-64 source tree's git tag (build-wine.sh sets it)
ln -sfn ../../../src/wine/.git "$A/src/wine/.git"
# what differs on aarch64: wowarmhw for aarch64 with the aarch64 JIT; winedmo without FFmpeg's libraries
replace_if_changed() { if ! cmp -s "$1" "$2"; then cp "$1" "$2"; fi; }
sed -e 's/^ENABLE_ARCHS = x86_64$/ENABLE_ARCHS = aarch64/' -e 's|-L/build/obj/dynarmic|-L/build/arm64/obj/dynarmic|' \
    "$BUILD/src/wine-patched/dlls/wowarmhw/Makefile.in" > "$A/wowarmhw.Makefile.in"
replace_if_changed "$A/wowarmhw.Makefile.in" "$A/src/wine/dlls/wowarmhw/Makefile.in"
sed -e 's/ -lswscale -lswresample//' "$BUILD/src/wine-patched/dlls/winedmo/Makefile.in" > "$A/winedmo.Makefile.in"
replace_if_changed "$A/winedmo.Makefile.in" "$A/src/wine/dlls/winedmo/Makefile.in"
[ -f "$A/obj/dynarmic/libwowarmjit.a" ] || die "the aarch64 ARM JIT is missing: run scripts/build-dynarmic-arm64.sh"
# the JIT is a library outside Wine's tree: link wowarmhw again when it changed
W="$A/obj/wine/dlls/wowarmhw/aarch64-windows/wowarmhw.dll"
[ ! -f "$W" ] || [ "$A/obj/dynarmic/libwowarmjit.a" -ot "$W" ] || rm -f "$W"
docker build -q -t wine-pogue-build-arm64 -f "$REPO/docker/Dockerfile.wine-arm64" "$REPO/docker" >/dev/null
mkdir -p "$A/obj/wine" "$A/obj/quickjs"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" -v "$A/llvm-mingw:/opt/llvm-mingw:ro" -w /build/arm64/obj/wine \
    -e PATH=/opt/llvm-mingw/bin:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin wine-pogue-build-arm64 bash -c "
    set -e
    Q=/build/arm64/obj/quickjs
    if [ ! -f \$Q/libqjs.a ]; then
        for f in dtoa libregexp libunicode quickjs; do
            aarch64-linux-gnu-gcc -O2 -fPIC -fvisibility=hidden -D_GNU_SOURCE -c /build/src/quickjs/\$f.c -o \$Q/\$f.o
        done
        aarch64-linux-gnu-ar rcs \$Q/libqjs.a \$Q/*.o
    fi
    if [ ! -f Makefile ] || [ /build/arm64/src/wine/configure -nt config.status ]; then
        /build/arm64/src/wine/configure --host=aarch64-linux-gnu --with-wine-tools=/build/obj/wine \
            --enable-archs=arm64ec,aarch64,i386,arm arm_CFLAGS='-O2 -mfpu=neon-fp16' \
            --without-oss --without-gstreamer --without-ffmpeg > configure.log 2>&1 || { tail -30 configure.log; exit 1; }
        touch /build/arm64/src/wine/dlls/uwpweb/Makefile.in
    fi
    make -j$JOBS QUICKJS_CFLAGS=-I/build/src/quickjs QUICKJS_LIBS=\$Q/libqjs.a > make.log 2>&1 || { grep -E 'error|Error' make.log | head -40; exit 1; }
    make install DESTDIR=/build/arm64/wine-root QUICKJS_CFLAGS=-I/build/src/quickjs QUICKJS_LIBS=\$Q/libqjs.a > install.log 2>&1"
info "aarch64 Wine installed in $A/wine-root"

GE_ARM64="${GE_ARM64:-$A/ge/$GE_PROTON_VERSION-aarch64}"
[ -d "$GE_ARM64/files/lib/wine/aarch64-windows" ] || die "GE-Proton's aarch64 build is missing: unpack $GE_PROTON_VERSION-aarch64.tar.gz into $A/ge"
R="$A/runner/wine-pogue-arm64"
rm -rf "$R" && mkdir -p "$R"
cp -a "$A/wine-root/usr/local/." "$R/"
# FEX: x64 code through ARM64EC, 32-bit x86 code through WoW64 (patch 0972 names them in wine.inf)
cp "$GE_ARM64/files/lib/wine/aarch64-windows/libarm64ecfex.dll" "$GE_ARM64/files/lib/wine/aarch64-windows/libwow64fex.dll" \
    "$R/lib/wine/aarch64-windows/"
# licences, as scripts/make-runner.sh adds them (licences/README.md)
mkdir -p "$R/licenses"
cp "$REPO"/licences/*.txt "$R/licenses/"
cp "$REPO/NOTICE" "$R/licenses/wine-pogue-NOTICE.txt"
cp "$REPO/LICENCE" "$R/licenses/LGPL-3.0.txt"
cp "$REPO/COPYING" "$R/licenses/GPL-3.0.txt"
info "aarch64 runner in $R"
