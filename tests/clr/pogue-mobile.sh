#!/bin/bash
# The Windows 10 Mobile test app (tests/clr/mobileapp.cs, packaged as tests/clr/packagemobile10) through Pogue, end to
# end as a player gets it: an x86 .appx for the Windows.Mobile device family installed as Pogue's Install does
# (pogue --test-setup), started as Pogue's Play does (pogue --run), in a headless gamescope, with a screenshot of the
# phone window, then removed again (pogue --test-remove). Everything lives in a folder of its own (Pogue's data and
# settings, wine-pogue's prefix and logs): the player's library is never touched.
# Usage: tests/clr/pogue-mobile.sh [POGUE] [RUNNER]
#        POGUE: Pogue's binary (default ~/src/wine-uwp-gui/app/pogue-x86_64)
#        RUNNER: a runner folder or this checkout (default: Pogue's staged runner of this checkout,
#                ~/.local/share/pogue/runners/dev, made by `pogue --test-stage-dev`, else this checkout)
#        BUNDLE=1: as a Store .appxbundle instead (x86 and ARM app packages, scale-200, German and French resource
#                packages), installed by a player with a German locale: the x86 package runs, and the scale and
#                German resources are unpacked with it, the French ones not.
# Needs tests/clr/build.sh first. Exit status 0 means every check passed.
set -uo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
POGUE="${1:-$HOME/src/wine-uwp-gui/app/pogue-x86_64}"
RUNNER="${2:-$HOME/.local/share/pogue/runners/dev}"
[ -x "$RUNNER/bin/wine" ] || RUNNER="$REPO"
[ -x "$POGUE" ] || die "Pogue not found: $POGUE"
[ -f "$BUILD/tests/clr/mobileapp32.exe" ] || die "build the tests first: tests/clr/build.sh"
# a gamescope whose headless backend takes screenshots (build/rb: rebuilt for that), else the system's
GAMESCOPE="${GAMESCOPE:-$BUILD/rb/bin/gscope-rb}"
[ -x "$GAMESCOPE" ] || GAMESCOPE=gamescope
command -v "$GAMESCOPE" >/dev/null || die "gamescope is needed (headless)"
NAME=WinePogue.ClrTestMobile10
T="$BUILD/clr/pogue-mobile"
rm -rf "$T" && mkdir -p "$T/pkg" "$T/home"
# Pogue's and wine-pogue's folders, all inside $T
export XDG_DATA_HOME="$T/home/data" XDG_CONFIG_HOME="$T/home/config" XDG_CACHE_HOME="$T/home/cache"
export WINE_UWP_DIR="$RUNNER" WINEDEBUG="${WINEDEBUG:-err+all,fixme-all}" CLRTEST_LINGER=1
unset UWP_DATA_DIR UWP_LOGS
# the frameworks and the .NET runtime already fetched by build.sh: no download again
mkdir -p "$XDG_DATA_HOME/wine-pogue/frameworks" && cp -rl "$BUILD/clr/store/clr" "$XDG_DATA_HOME/wine-pogue/frameworks/" 2>/dev/null

# the package a player downloads: one .appx file
cp "$REPO/tests/clr/packagemobile10/AppxManifest.xml" "$BUILD/tests/clr/mobileapp32.exe" "$T/pkg/"
python3 -I -c 'import base64,sys; open(sys.argv[1],"wb").write(base64.b64decode(
"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="))' "$T/pkg/Logo.png"
(cd "$T/pkg" && python3 -I -c 'import sys, zipfile; z = zipfile.ZipFile(sys.argv[1], "w", zipfile.ZIP_DEFLATED)
for f in sys.argv[2:]: z.write(f)' "$T/PhoneTest.appx" AppxManifest.xml mobileapp32.exe Logo.png)
PACKAGE="$T/PhoneTest.appx"
if [ "${BUNDLE:-0}" = 1 ]; then
    PACKAGE="$T/PhoneTest.appxbundle"
    python3 -I - "$T/PhoneTest.appx" "$PACKAGE" <<'PY'
import io, re, sys, zipfile
app = zipfile.ZipFile(sys.argv[1])
manifest = app.read("AppxManifest.xml").decode()
ident = dict(re.findall(r'(\w+)="([^"]*)"', re.search(r"<Identity\b([^>]*)>", manifest).group(1)))
name, version, publisher = ident["Name"], ident["Version"], ident["Publisher"]

def package(files):
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as z:
        for n, data in files.items():
            z.writestr(n, data)
    return buf.getvalue()

def resource_manifest(rid):
    return ('<?xml version="1.0" encoding="utf-8"?><Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/'
            'windows10"><Identity Name="%s" Publisher="%s" Version="%s" ResourceId="%s"/><Properties>'
            '<ResourcePackage>true</ResourcePackage></Properties></Package>' % (name, publisher, version, rid))

files = {n: app.read(n) for n in app.namelist()}
arm = dict(files, **{"AppxManifest.xml": manifest.replace('ProcessorArchitecture="x86"', 'ProcessorArchitecture="arm"')})
packages = [  # file name, type, architecture, resource id, resources, content
    ("PhoneTest_%s_arm.appx" % version, "application", "arm", None, "", package(arm)),
    ("PhoneTest_%s_x86.appx" % version, "application", "x86", None, "", package(files)),
    ("PhoneTest_%s_scale-200.appx" % version, "resource", None, "split.scale-200", '<Resource Scale="200"/>',
     package({"AppxManifest.xml": resource_manifest("split.scale-200"), "Logo.scale-200.png": files["Logo.png"]})),
    ("PhoneTest_%s_language-de.appx" % version, "resource", None, "split.language-de", '<Resource Language="de-de"/>',
     package({"AppxManifest.xml": resource_manifest("split.language-de"), "de-DE/Strings.txt": b"Hallo"})),
    ("PhoneTest_%s_language-fr.appx" % version, "resource", None, "split.language-fr", '<Resource Language="fr-fr"/>',
     package({"AppxManifest.xml": resource_manifest("split.language-fr"), "fr-FR/Strings.txt": b"Bonjour"})),
]
entries = ""
for fn, typ, arch, rid, res, _ in packages:
    entries += '<Package Type="%s" Version="%s"%s%s FileName="%s" Offset="0" Size="0"><Resources>%s</Resources></Package>' % (
        typ, version, ' Architecture="%s"' % arch if arch else "", ' ResourceId="%s"' % rid if rid else "", fn,
        res or '<Resource Language="en-us"/>')
bundle_manifest = ('<?xml version="1.0" encoding="UTF-8"?><Bundle SchemaVersion="5.0" xmlns="http://schemas.microsoft.com/'
                   'appx/2013/bundle"><Identity Name="%s" Publisher="%s" Version="%s"/><Packages>%s</Packages></Bundle>'
                   % (name, publisher, version, entries))
with zipfile.ZipFile(sys.argv[2], "w", zipfile.ZIP_STORED) as z:
    for fn, *_, data in packages:
        z.writestr(fn, data)
    z.writestr("AppxMetadata/AppxBundleManifest.xml", bundle_manifest)
PY
fi

info "Pogue installs $PACKAGE"
if [ "${BUNDLE:-0}" = 1 ]; then
    LANGUAGE= LC_ALL= LANG=de_DE.UTF-8 "$POGUE" --test-setup "$PACKAGE" > "$T/setup.out" 2>&1
else
    "$POGUE" --test-setup "$PACKAGE" > "$T/setup.out" 2>&1
fi || { tail -20 "$T/setup.out"; die "pogue --test-setup failed"; }
tail -2 "$T/setup.out" | sed 's/^/  /'
BUNDLE_RC=0
if [ "${BUNDLE:-0}" = 1 ]; then
    dir="$(dirname "$(find "$T/home" -name AppxManifest.xml -path "*$NAME*" | head -1)")"
    for f in mobileapp32.exe Logo.scale-200.png de-DE/Strings.txt; do
        [ -f "$dir/$f" ] && echo "  ok   bundle: $f unpacked" || { echo "  FAIL bundle: no $f in $dir"; BUNDLE_RC=1; }
    done
    [ -e "$dir/fr-FR" ] && { echo "  FAIL bundle: the French resource package was unpacked"; BUNDLE_RC=1; } \
        || echo "  ok   bundle: the French resource package was left out"
    grep -q 'ProcessorArchitecture="x86"' "$dir/AppxManifest.xml" && echo "  ok   bundle: the x86 package was chosen" \
        || { echo "  FAIL bundle: not the x86 package"; BUNDLE_RC=1; }
fi

info "Pogue plays it (headless gamescope, phone mode chosen by Pogue/wine-pogue for a Windows 10 Mobile app)"
# the screenshot is taken from inside gamescope (gamescopectl finds it there) while the app lingers on its results
export T NAME
timeout -s KILL 150 "$GAMESCOPE" --backend headless -W 1280 -H 1024 -w 1280 -h 1024 -- bash -c '
    (for i in $(seq 1 60); do
         sleep 1
         log="$(ls -t "$XDG_DATA_HOME"/wine-pogue/logs/run-"$NAME"-*.log 2>/dev/null | head -1)"
         [ -n "$log" ] && grep -q "StatusBar.HideAsync" "$log" 2>/dev/null && break
     done
     sleep 1; gamescopectl screenshot "$T/phone.png" >/dev/null 2>&1) &
    exec "$0" --run "$NAME" --from-gui' "$POGUE" > "$T/run.out" 2>&1
log="$(ls -t "$XDG_DATA_HOME"/wine-pogue/logs/run-"$NAME"-*.log 2>/dev/null | head -1)"
grep -E "^(ok|FAIL|runtime) |checks" "$log" 2>/dev/null | sed 's/^/  /'
RC=$BUNDLE_RC
grep -q "^all checks passed" "$log" 2>/dev/null || { RC=1; info "FAILED (log in ${log:-$T/run.out})"; }
[ -f "$T/phone.png" ] && info "screenshot: $T/phone.png"

info "Pogue removes it"
"$POGUE" --test-remove "$NAME" --data > "$T/remove.out" 2>&1 || { RC=1; tail -5 "$T/remove.out"; info "pogue --test-remove failed"; }
tail -1 "$T/remove.out" | sed 's/^/  /'
[ $RC = 0 ] && info "the Windows 10 Mobile app passed through Pogue" || info "the Windows 10 Mobile app FAILED through Pogue"
exit $RC
