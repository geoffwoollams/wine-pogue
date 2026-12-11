#!/bin/bash
# Refreshes third_party/dynarmic, the pristine copy of the ARM JIT wowarmhw.dll uses, from DYNARMIC_COMMIT (common.sh)
# and the externals it builds with (fmt, mcl, robin-map, xbyak: dynarmic's own submodules at that commit, which must
# match DYNARMIC_EXTERNALS). Only what is built is kept: sources, build files and licences, no tests or docs.
# --boost-only refreshes only third_party/boost.
# Updating dynarmic: set DYNARMIC_COMMIT (and DYNARMIC_EXTERNALS to the submodules it names), run this, then check that
# patches/dynarmic/ still applies (scripts/build-dynarmic.sh) and fix only the patches that don't.
set -euo pipefail
source "$(dirname "$0")/common.sh"
SRC="$BUILD/src/dynarmic-upstream"
DEST="$REPO/third_party/dynarmic"
if [ "${1:-}" != --boost-only ]; then
if [ ! -d "$SRC/.git" ]; then
    git clone -q --no-checkout "$DYNARMIC_GIT" "$SRC"
fi
git -C "$SRC" fetch -q origin "$DYNARMIC_COMMIT" 2>/dev/null || git -C "$SRC" fetch -q origin
git -C "$SRC" checkout -q --detach "$DYNARMIC_COMMIT"
for pair in $DYNARMIC_EXTERNALS; do
    name="${pair%%:*}" want="${pair#*:}"
    have="$(git -C "$SRC" ls-tree HEAD "externals/$name" | awk '{print $3}')"
    [ "$have" = "$want" ] || die "dynarmic $DYNARMIC_COMMIT names $name $have, DYNARMIC_EXTERNALS says $want"
    git -C "$SRC" submodule -q update --init "externals/$name"
done
rm -rf "$DEST" && mkdir -p "$DEST/externals"
cp -a "$SRC/LICENSE.txt" "$SRC/CMakeLists.txt" "$SRC/CMakeModules" "$SRC/src" "$DEST/"
cp -a "$SRC/externals/CMakeLists.txt" "$DEST/externals/"
copy() {   # copy <external> <paths...>
    local e="$1"; shift
    mkdir -p "$DEST/externals/$e"
    for p in "$@"; do cp -a "$SRC/externals/$e/$p" "$DEST/externals/$e/"; done
}
copy fmt CMakeLists.txt LICENSE README.md ChangeLog.md include src support
copy mcl CMakeLists.txt LICENSE CMakeModules include src
copy robin-map CMakeLists.txt LICENSE cmake include
copy xbyak CMakeLists.txt COPYRIGHT cmake xbyak
rm -rf "$DEST/externals/fmt/support/"{bazel,docopt.py,python,rtd,manage.py,mkdocs,printable.py,check-commits,build.gradle,AndroidManifest.xml,C++.sublime-syntax,README} 2>/dev/null || true
{
    echo "dynarmic $DYNARMIC_COMMIT ($DYNARMIC_GIT)"
    for pair in $DYNARMIC_EXTERNALS; do echo "externals/${pair%%:*} ${pair#*:}"; done
} > "$DEST/UPSTREAM"
info "third_party/dynarmic: $(du -sh "$DEST" | cut -f1)"
fi

# Boost: only the headers dynarmic's A32 x64 build includes (and the headers they include), taken from the build
# image's Boost (docker/Dockerfile.dynarmic), so building needs no Boost from anywhere else
BOOST_DEST="$REPO/third_party/boost"
docker build -q -t wine-pogue-dynarmic -f "$REPO/docker/Dockerfile.dynarmic" "$REPO/docker" >/dev/null
rm -rf "$BOOST_DEST" && mkdir -p "$BOOST_DEST"
docker run --rm -u "$(id -u):$(id -g)" -v "$DEST:/src:ro" -v "$BOOST_DEST:/out" wine-pogue-dynarmic bash -c '
    set -e
    mkdir -p /tmp/b && ln -s /usr/include/boost /tmp/b/boost   # Boost alone, without the rest of /usr/include
    cd /src
    for f in $(grep -rl "include <boost" src | grep -v "arm64\|riscv\|/a64_\|frontend/A64"); do
        x86_64-w64-mingw32-g++-win32 -std=c++20 -I src -I externals/mcl/include -I externals/fmt/include \
            -I externals/robin-map/include -I externals/xbyak -I /tmp/b -M -MG "$f"
    done | tr " \\\\" "\n\n" | grep "^/tmp/b/boost/" | sort -u > /tmp/list
    echo /tmp/b/boost/version.hpp >> /tmp/list
    sort -u /tmp/list | sed "s|^/tmp/b/||" | (cd /usr/include && xargs cp --parents -t /out)
    cp /usr/share/doc/libboost1.*-dev/copyright /out/LICENSE
    sed -n "s/#define BOOST_LIB_VERSION \"\(.*\)\"/Boost \1 (headers only, from the build image)/p" /usr/include/boost/version.hpp > /out/UPSTREAM
'
info "third_party/boost: $(find "$BOOST_DEST/boost" -type f | wc -l) headers, $(du -sh "$BOOST_DEST" | cut -f1)"
