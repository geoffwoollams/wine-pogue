#!/bin/bash
# Builds FFmpeg and dav1d (FFMPEG_COMMIT and DAV1D_COMMIT in common.sh) as static, position-independent libraries in a
# container and installs them to build/obj/ffmpeg-<commits>; build-wine.sh links them into winedmo.so. Only the
# 64-bit Unix side is built: Wine runs 32-bit apps through WoW64, with 64-bit Unix libraries.
# Usage: scripts/build-ffmpeg.sh [-j jobs]
set -euo pipefail
source "$(dirname "$0")/common.sh"
JOBS="$(nproc)"
[ "${1:-}" = "-j" ] && JOBS="$2"
command -v docker >/dev/null || die "docker is required"
[ -f "$FFMPEG_ROOT/lib/libavcodec.a" ] && { info "FFmpeg already built in $FFMPEG_ROOT"; exit 0; }

mkdir -p "$BUILD/web-tools" "$BUILD/src"
fetch_pinned "$FFMPEG_URL" "$BUILD/web-tools/ffmpeg-$FFMPEG_COMMIT.tar.gz" "$FFMPEG_SHA256"
fetch_pinned "$DAV1D_URL" "$BUILD/web-tools/dav1d-$DAV1D_COMMIT.tar.gz" "$DAV1D_SHA256"
for p in ffmpeg:$FFMPEG_COMMIT dav1d:$DAV1D_COMMIT; do
    name=${p%%:*} commit=${p#*:}
    if [ ! -f "$BUILD/src/$name/.commit-$commit" ]; then
        rm -rf "$BUILD/src/$name" && mkdir -p "$BUILD/src/$name"
        tar -C "$BUILD/src/$name" --strip-components=1 -xzf "$BUILD/web-tools/$name-$commit.tar.gz"
        touch "$BUILD/src/$name/.commit-$commit"
    fi
done

info "Building the FFmpeg build container"
docker build -q -t wine-pogue-ffmpeg -f "$REPO/docker/Dockerfile.ffmpeg" "$REPO/docker" >/dev/null
out="/build/obj/$(basename "$FFMPEG_ROOT")"
rm -rf "$FFMPEG_ROOT" "$BUILD/obj/ffmpeg-build"
info "Building dav1d and FFmpeg ($JOBS jobs)"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" wine-pogue-ffmpeg bash -c "
    set -e
    meson setup /build/obj/ffmpeg-build/dav1d /build/src/dav1d --prefix=$out --libdir=lib --buildtype=release \
        --default-library=static -Db_staticpic=true -Denable_tools=false -Denable_tests=false > /dev/null
    ninja -C /build/obj/ffmpeg-build/dav1d -j$JOBS install > /dev/null
    mkdir -p /build/obj/ffmpeg-build/ffmpeg && cd /build/obj/ffmpeg-build/ffmpeg
    # LGPL only (no --enable-gpl). No libraries found by chance (--disable-autodetect): what winedmo.so needs on a
    # player's machine stays libc, libm and zlib. Network: plain http for streamed playlists (no TLS library).
    PKG_CONFIG_PATH=$out/lib/pkgconfig /build/src/ffmpeg/configure --prefix=$out --enable-static --disable-shared --enable-pic \
        --pkg-config-flags=--static --disable-autodetect --disable-programs --disable-doc --disable-avdevice --disable-avfilter \
        --disable-everything --enable-demuxers --enable-muxers --enable-decoders --enable-encoders --enable-parsers \
        --enable-bsfs --enable-protocol=file,http,tcp,hls,crypto,data --enable-zlib --enable-libdav1d \
        --disable-decoder=vvc --extra-cflags=-fvisibility=hidden > configure.log || { tail -20 configure.log; exit 1; }
    make -j$JOBS > make.log 2>&1 || { tail -30 make.log; exit 1; }
    make install > install.log 2>&1"
[ -f "$FFMPEG_ROOT/lib/libavcodec.a" ] || die "FFmpeg build finished but $FFMPEG_ROOT/lib/libavcodec.a is missing"
rm -rf "$BUILD/obj/ffmpeg-build"
info "FFmpeg installed in $FFMPEG_ROOT"
