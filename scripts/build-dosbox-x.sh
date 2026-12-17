#!/bin/bash
# Builds wine-pogue's own DOSBox-X (DOSBOX_X_COMMIT in common.sh) inside a Debian container, for DOS games: a build that
# runs on any distribution, unlike the distributions' own, so every player has the same DOSBox-X with the same
# settings. Writes build/dosbox-x/ (the folder players get in ~/.local/share/wine-pogue/dosbox-x) and
# dist/wine-pogue-dosbox-x-x86_64.tar.xz (+ .sha256), which win16rt downloads.
#
#   bin/dosbox-x            DOSBox-X, with DOSBox-X's own SDL2, FluidSynth (MIDI music) and SDL_net (IPX games) built in
#   share/dosbox-x/         its shaders (CRT looks), languages and drive Z files: winevdm points XDG_DATA_HOME at share/
#   soundfonts/             GeneralUser GS, the General MIDI sounds for FluidSynth
#   LICENSES/               DOSBox-X's, FluidSynth's and GeneralUser GS's licences
#   FEATURES                what wine-pogue's patches (patches/dosbox-x/) add, which winevdm looks for
#
# Usage: scripts/build-dosbox-x.sh
set -euo pipefail
source "$(dirname "$0")/common.sh"
command -v docker >/dev/null || die "docker is required"
command -v patch >/dev/null || die "patch is required"

SRC="$BUILD/src"
OUT="$BUILD/dosbox-x"
mkdir -p "$SRC/dl" "$REPO/dist"

fetch() {   # url file sha256: downloads into build/src/dl once and checks it
    local url=$1 file=$SRC/dl/$2 sha=$3
    [ -f "$file" ] && [ "$(sha256sum < "$file" | cut -d' ' -f1)" = "$sha" ] && return
    info "Downloading $2"
    curl -sSfL --retry 2 -o "$file.part" "$url" || die "cannot download $url"
    [ "$(sha256sum < "$file.part" | cut -d' ' -f1)" = "$sha" ] || die "$url does not match its checksum"
    mv "$file.part" "$file"
}

if [ ! -d "$SRC/dosbox-x/.git" ]; then
    info "Cloning DOSBox-X"
    git clone -q "$DOSBOX_X_GIT" "$SRC/dosbox-x"
fi
if [ "$(git -C "$SRC/dosbox-x" rev-parse HEAD)" != "$DOSBOX_X_COMMIT" ]; then
    info "Switching the DOSBox-X source to $DOSBOX_X_COMMIT"
    git -C "$SRC/dosbox-x" cat-file -e "$DOSBOX_X_COMMIT^{commit}" 2>/dev/null || git -C "$SRC/dosbox-x" fetch -q origin "$DOSBOX_X_COMMIT"
    git -C "$SRC/dosbox-x" reset -q --hard && git -C "$SRC/dosbox-x" clean -fdxq && git -C "$SRC/dosbox-x" checkout -q "$DOSBOX_X_COMMIT"
    rm -rf "$BUILD/obj/dosbox-x"
fi

fetch "$FLUIDSYNTH_URL" "fluidsynth-$FLUIDSYNTH_VERSION.tar.gz" "$FLUIDSYNTH_SHA256"
if [ ! -f "$SRC/fluidsynth-$FLUIDSYNTH_VERSION/CMakeLists.txt" ]; then
    rm -rf "$SRC/fluidsynth-$FLUIDSYNTH_VERSION" && mkdir -p "$SRC/fluidsynth-$FLUIDSYNTH_VERSION"
    tar -xzf "$SRC/dl/fluidsynth-$FLUIDSYNTH_VERSION.tar.gz" -C "$SRC/fluidsynth-$FLUIDSYNTH_VERSION" --strip-components=1
fi
fetch "$SOUNDFONT_URL" "$SOUNDFONT_FILE" "$SOUNDFONT_SHA256"
fetch "$SOUNDFONT_LICENSE_URL" "$SOUNDFONT_FILE.LICENSE.txt" "$SOUNDFONT_LICENSE_SHA256"

# made in another build container (another distribution or glibc): FluidSynth, SDL2 and DOSBox-X are built again
BUILD_ENV=$(sha256sum < "$REPO/docker/Dockerfile.dosbox-x" | cut -c1-16)
if [ "$(cat "$BUILD/obj/dosbox-x/.build-env" 2>/dev/null)" != "$BUILD_ENV" ]; then
    [ ! -d "$BUILD/obj/dosbox-x" ] || info "The build container changed: building DOSBox-X from the start"
    rm -rf "$BUILD/obj/dosbox-x" && mkdir -p "$BUILD/obj/dosbox-x"
    echo "$BUILD_ENV" > "$BUILD/obj/dosbox-x/.build-env"
fi

# wine-pogue's changes (patches/dosbox-x/*.patch, applied in order) go on a copy of the source, which the build
# runs in, so the clone stays clean; new or changed patches start the build over
PATCH_SUM=$(cat "$REPO"/patches/dosbox-x/*.patch 2>/dev/null | sha256sum | cut -d' ' -f1)
if [ ! -f "$BUILD/obj/dosbox-x/tree/configure.ac" ] || [ "$(cat "$BUILD/obj/dosbox-x/patches.sha256" 2>/dev/null)" != "$PATCH_SUM" ]; then
    info "Copying the DOSBox-X source and applying wine-pogue's patches"
    rm -rf "$BUILD/obj/dosbox-x/tree" && mkdir -p "$BUILD/obj/dosbox-x/tree"
    cp -a "$SRC/dosbox-x/." "$BUILD/obj/dosbox-x/tree/" && rm -rf "$BUILD/obj/dosbox-x/tree/.git"
    for p in "$REPO"/patches/dosbox-x/*.patch; do
        [ -f "$p" ] || continue
        patch -s -p1 -N -d "$BUILD/obj/dosbox-x/tree" < "$p" || die "$(basename "$p") does not apply to DOSBox-X $DOSBOX_X_COMMIT"
    done
    echo "$PATCH_SUM" > "$BUILD/obj/dosbox-x/patches.sha256"
fi

info "Building the build container"
docker build -q -t wine-pogue-dosbox-x-build -f "$REPO/docker/Dockerfile.dosbox-x" "$REPO/docker" >/dev/null

info "Building DOSBox-X (log: build/obj/dosbox-x.log)"
mkdir -p "$BUILD/obj"
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD:/build" -e FLUIDSYNTH_VERSION="$FLUIDSYNTH_VERSION" wine-pogue-dosbox-x-build \
    bash -c '
    set -e
    exec > /build/obj/dosbox-x.log 2>&1
    obj=/build/obj/dosbox-x deps=/build/obj/dosbox-x/deps
    mkdir -p $obj $deps
    jobs=$(nproc)

    # FluidSynth: the synthesizer only (DOSBox-X plays its output through its own mixer), no glib, no audio drivers
    if [ ! -f $deps/lib/libfluidsynth.a ]; then
        cmake -S /build/src/fluidsynth-$FLUIDSYNTH_VERSION -B $obj/fluidsynth -DCMAKE_BUILD_TYPE=Release \
            -DCMAKE_INSTALL_PREFIX=$deps -DCMAKE_INSTALL_LIBDIR=lib -DBUILD_SHARED_LIBS=OFF -DCMAKE_POSITION_INDEPENDENT_CODE=ON \
            -Dosal=cpp11 -Denable-alsa=OFF -Denable-aufile=OFF -Denable-dbus=OFF -Denable-jack=OFF -Denable-ladspa=OFF \
            -Denable-libsndfile=OFF -Denable-midishare=OFF -Denable-network=OFF -Denable-oss=OFF -Denable-sdl3=OFF \
            -Denable-pulseaudio=OFF -Denable-pipewire=OFF -Denable-readline=OFF -Denable-openmp=OFF -Denable-systemd=OFF \
            -Denable-signalsmith=OFF -Denable-libinstpatch=OFF -Denable-portaudio=OFF
        cmake --build $obj/fluidsynth -j$jobs
        cmake --install $obj/fluidsynth
    fi
    # libpng and zlib linked in too: found here, where there is no shared copy to prefer
    ln -sf /usr/lib/x86_64-linux-gnu/libpng16.a $deps/lib/libpng.a
    ln -sf /usr/lib/x86_64-linux-gnu/libz.a $deps/lib/libz.a

    # DOSBox-X builds in its source tree: the patched copy made above
    cd $obj/tree
    [ -x configure ] || ./autogen.sh

    # its own SDL2 (it carries DOSBox-X changes), static; X11, Wayland and the sound servers are opened at run time
    if [ ! -f vs/sdl2/linux-host/lib/libSDL2.a ]; then
        (cd vs/sdl2 && chmod +x configure && rm -rf linux-build linux-host && mkdir -p linux-build linux-host && cd linux-build &&
         ac_cv_header_iconv_h=no ac_cv_func_iconv=no ac_cv_lib_iconv_libiconv_open=no ../configure --srcdir=.. \
             --prefix=$PWD/../linux-host --enable-static --disable-shared --disable-video-x11-xv --disable-video-vulkan \
             --disable-libsamplerate --disable-jack --disable-sndio --disable-esd --disable-arts --disable-nas &&
         make -j$jobs && make install)
    fi
    # its own SDL_net, for IPX network games
    [ -f vs/sdlnet/linux-host/lib/libSDL2_net.a ] || [ -f vs/sdlnet/linux-host/lib/libSDL_net.a ] ||
        (cd vs/sdlnet && PATH=$obj/tree/vs/sdl2/linux-host/bin:$PATH ./build-dosbox.sh)

    export PATH=$obj/tree/vs/sdl2/linux-host/bin:$PATH
    if [ ! -f Makefile ]; then
        chmod +x configure
        # the C++ runtime linked in (and its symbols kept inside), so players need no particular libstdc++
        CPPFLAGS="-I$deps/include" LDFLAGS="-L$deps/lib -Wl,-rpath,\$ORIGIN/../lib -static-libstdc++ -static-libgcc -Wl,--exclude-libs,ALL" \
            LIBS="-lm -lpthread" \
            ./configure --prefix=/usr --enable-sdl2 --disable-avcodec --disable-libslirp --disable-alsa-midi \
            --disable-freetype --disable-debug --disable-printer
    fi
    make -j$jobs
    rm -rf $obj/install && make install DESTDIR=$obj/install
    strip --strip-unneeded $obj/install/usr/bin/dosbox-x
    '
grep -q -E 'C_FLUIDSYNTH 1' "$BUILD/obj/dosbox-x/tree/config.h" || die "DOSBox-X was built without FluidSynth (build/obj/dosbox-x.log)"

info "Collecting build/dosbox-x"
rm -rf "$OUT" && mkdir -p "$OUT/bin" "$OUT/share" "$OUT/soundfonts" "$OUT/LICENSES"
cp "$BUILD/obj/dosbox-x/install/usr/bin/dosbox-x" "$OUT/bin/"
cp -a "$BUILD/obj/dosbox-x/install/usr/share/dosbox-x" "$OUT/share/"
# crt-lottes-flat, wine-pogue's default look: crt-lottes-fast (public domain) without its screen curve and rounded,
# darkened corners, which hid text at the edges of the screen; its scanlines, shadow mask and glow are kept
sed -e '/^#define CRTS_WARP 1$/d' -e '1a // crt-lottes-flat: crt-lottes-fast without the screen warp (CRTS_WARP), for wine-pogue' \
    "$OUT/share/dosbox-x/glshaders/crt-lottes-fast.glsl" > "$OUT/share/dosbox-x/glshaders/crt-lottes-flat.glsl"
grep -q 'CRTS_WARP 1' "$OUT/share/dosbox-x/glshaders/crt-lottes-flat.glsl" && die "crt-lottes-flat still warps"
# left out: the fonts for TrueType output (not built) and for Japanese and Chinese DOS (PC-98, DOS/V: wine-pogue
# runs an S3 VGA PC), the menu translations (the menu is hidden full screen) and the reference documents
(cd "$OUT/share/dosbox-x" && rm -rf SarasaGothicFixed.ttf Nouveau_IBM.ttf wqy_*.bdf FREECG98.BMP languages CHANGELOG \
    dosbox-x.reference.conf dosbox-x.reference.full.conf)
cp "$SRC/dl/$SOUNDFONT_FILE" "$OUT/soundfonts/"
# what wine-pogue's patches add, for winevdm: "embed", drawing inside winevdm's window (patches/dosbox-x/0001), and
# "keys", pressing the keys it asks for (0014: the shut down keys of a Windows the PC boots)
echo embed keys nt > "$OUT/FEATURES"
cp "$SRC/dosbox-x/COPYING" "$OUT/LICENSES/DOSBox-X.txt"
cp "$SRC/fluidsynth-$FLUIDSYNTH_VERSION/LICENSE" "$OUT/LICENSES/FluidSynth.txt"
cp "$SRC/dl/$SOUNDFONT_FILE.LICENSE.txt" "$OUT/LICENSES/GeneralUser-GS.txt"
printf 'DOSBox-X %s (%s)\nFluidSynth %s\nGeneralUser GS %s\n' "${DOSBOX_X_TAG#dosbox-x-v}" "$DOSBOX_X_COMMIT" \
    "$FLUIDSYNTH_VERSION" "$SOUNDFONT_VERSION" > "$OUT/VERSION"

# only libraries every desktop has, and Wine needs too, may be left to the system
bad=$(ldd "$OUT/bin/dosbox-x" | awk '{print $1}' | grep -v -E '^(linux-vdso|/lib64/ld-linux-x86-64|libc|libm|libpthread|libdl|librt|libX11|libxcb|libXau|libXdmcp|libXext|libXrandr|libXrender|libGL|libGLX|libGLdispatch|libOpenGL|libEGL|libasound)\.so' || true)
[ -z "$bad" ] || die "dosbox-x needs libraries players may not have: $bad"

info "Packing dist/$DOSBOX_X_ASSET"
tar -C "$BUILD" --sort=name --owner=0 --group=0 --numeric-owner --mtime=@0 -cf - dosbox-x | xz -T0 -9e > "$REPO/dist/$DOSBOX_X_ASSET"
(cd "$REPO/dist" && sha256sum "$DOSBOX_X_ASSET" > "$DOSBOX_X_ASSET.sha256")
info "Built $OUT ($(du -sh "$OUT" | cut -f1)) and dist/$DOSBOX_X_ASSET ($(du -h "$REPO/dist/$DOSBOX_X_ASSET" | cut -f1)): sha256 $(cut -d' ' -f1 "$REPO/dist/$DOSBOX_X_ASSET.sha256")"

# on this (the developer's) machine the build is installed at once, as win16rt would unpack it, so DOS games try it
# before it is published: win16rt keeps an installed build newer than the one downloads.txt names
DATA="${XDG_DATA_HOME:-$HOME/.local/share}/wine-pogue"
info "Installing it into $DATA/dosbox-x"
mkdir -p "$DATA"
rm -rf "$DATA/dosbox-x.new" "$DATA/dosbox-x.old"
cp -a "$OUT" "$DATA/dosbox-x.new"
printf '%s' "$DOSBOX_X_RELEASE" > "$DATA/dosbox-x.new/.release"
[ ! -d "$DATA/dosbox-x" ] || mv "$DATA/dosbox-x" "$DATA/dosbox-x.old"
mv "$DATA/dosbox-x.new" "$DATA/dosbox-x" && rm -rf "$DATA/dosbox-x.old"
