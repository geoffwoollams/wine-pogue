#!/bin/bash
# Builds FFmpeg and dav1d (FFMPEG_COMMIT and DAV1D_COMMIT in common.sh) as static, position-independent libraries in a
# container and installs them to build/obj/ffmpeg-<commits>; build-wine.sh links them into winedmo.so. Only the
# 64-bit Unix side is built: Wine runs 32-bit apps through WoW64, with 64-bit Unix libraries.
# The H.264 encoders (NVENC, VA-API, OpenH264) are built in but load their libraries only when used: libwinedmo_dl.a
# (written by ffmpeg-dlshim.py) stands in for libva and libopenh264, NVENC loads NVIDIA's driver library itself.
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
fetch_pinned "$NV_CODEC_HEADERS_URL" "$BUILD/web-tools/nv-codec-headers-$NV_CODEC_HEADERS_TAG.tar.gz" "$NV_CODEC_HEADERS_SHA256"
rm -rf "$BUILD/src/nv-codec-headers" && mkdir -p "$BUILD/src/nv-codec-headers"
tar -C "$BUILD/src/nv-codec-headers" --strip-components=1 -xzf "$BUILD/web-tools/nv-codec-headers-$NV_CODEC_HEADERS_TAG.tar.gz"
mkdir -p "$BUILD/web-tools/openh264-$OPENH264_COMMIT"
while IFS=: read -r h sum; do
    fetch_pinned "https://raw.githubusercontent.com/cisco/openh264/$OPENH264_COMMIT/codec/api/wels/$h" \
        "$BUILD/web-tools/openh264-$OPENH264_COMMIT/$h" "$sum"
done <<< "$OPENH264_HEADERS"

info "Building the FFmpeg build container"
docker build -q -t wine-pogue-ffmpeg -f "$REPO/docker/Dockerfile.ffmpeg" "$REPO/docker" >/dev/null
out="/build/obj/$(basename "$FFMPEG_ROOT")"
rm -rf "$FFMPEG_ROOT" "$BUILD/obj/ffmpeg-build"
info "Building dav1d and FFmpeg ($JOBS jobs)"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" -v "$REPO/scripts:/scripts:ro" wine-pogue-ffmpeg bash -c "
    set -e
    dlshim() {   # libwinedmo_dl.a for these functions
        mkdir -p /build/obj/ffmpeg-build/dlshim && cd /build/obj/ffmpeg-build/dlshim && rm -f *.o
        python3 -I /scripts/ffmpeg-dlshim.py . \"\$@\"
        gcc -O2 -fPIC -fvisibility=hidden -c dlshim.c -o loader.o && gcc -c dlshim.S -o jumps.o
        rm -f $out/lib/libwinedmo_dl.a && ar rcs $out/lib/libwinedmo_dl.a loader.o jumps.o
    }
    mkdir -p $out/lib/pkgconfig $out/include/wels
    make -C /build/src/nv-codec-headers PREFIX=$out install > /dev/null
    cp /build/web-tools/openh264-$OPENH264_COMMIT/*.h $out/include/wels/
    printf 'Name: openh264\nDescription: OpenH264, loaded at run time\nVersion: 2.7.0\nCflags: -I%s/include\nLibs: -L%s/lib -lwinedmo_dl -ldl -lpthread\n' $out $out > $out/lib/pkgconfig/openh264.pc
    dlshim WelsCreateSVCEncoder WelsDestroySVCEncoder WelsGetCodecVersion WelsGetCodecVersionEx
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
        --disable-decoder=vvc --extra-cflags=-fvisibility=hidden \
        --enable-ffnvcodec --enable-nvenc --enable-vaapi --enable-libopenh264 --disable-hwaccels --disable-cuvid \
        --disable-nvdec --disable-decoder=libopenh264 > configure.log || { tail -20 configure.log; exit 1; }
    grep -q 'define CONFIG_H264_NVENC_ENCODER 1' config_components.h && grep -q 'define CONFIG_H264_VAAPI_ENCODER 1' config_components.h &&
        grep -q 'define CONFIG_LIBOPENH264_ENCODER 1' config_components.h || { echo 'an H.264 encoder is missing'; exit 1; }
    make -j$JOBS > make.log 2>&1 || { tail -30 make.log; exit 1; }
    make install > install.log 2>&1
    dlshim \$(nm -u $out/lib/libavcodec.a $out/lib/libavutil.a | sed -n 's/^ *U \\(va[A-Z][A-Za-z]*\\|Wels[A-Za-z]*\\)\$/\\1/p' | sort -u)"
[ -f "$FFMPEG_ROOT/lib/libavcodec.a" ] || die "FFmpeg build finished but $FFMPEG_ROOT/lib/libavcodec.a is missing"
rm -rf "$BUILD/obj/ffmpeg-build"
info "FFmpeg installed in $FFMPEG_ROOT"
