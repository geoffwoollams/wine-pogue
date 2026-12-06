#!/bin/bash
# Puts wine-pogue's glass (.github/wine-pogue.svg) in place of Wine's logo in build/src/wine: the icon sheets that are
# all logo are drawn afresh (makelogo.py), the program icons that carry the small glass get the new one in its place
# (rebadge.py), then every .ico is built from its SVG with Wine's tools/buildimage. The originals are read from
# build/src/wine-patched, so run it with the baseline before patches/wine/0469-wine-pogue-logo.patch (to remake that
# patch after a Wine upgrade changed the icons).
set -euo pipefail
source "$(dirname "$0")/../common.sh"
WHOLE="dlls/user32/resources/oic_winlogo programs/winecfg/logo"
BADGED="dlls/appwiz.cpl/appwiz dlls/desk.cpl/desk dlls/inetcpl.cpl/inetcpl dlls/joy.cpl/joy dlls/shell32/resources/control
programs/cmd/wcmd programs/hh/winhelp programs/iexplore/iexplore programs/msiexec/msiexec programs/notepad/notepad
programs/regedit/regedit programs/taskmgr/taskmgr programs/winecfg/winecfg programs/winefile/winefile
programs/winemine/winemine programs/winetest/winetest programs/winhlp32/winhelp programs/wordpad/wordpad"
docker build -q -t wine-pogue-icons -f "$REPO/docker/Dockerfile.icons" "$REPO/docker" >/dev/null
TMP="$(mktemp -d "$BUILD/wine-icons.XXXXXX")"
trap 'rm -rf "$TMP"' EXIT
docker run --rm -u "$(id -u):$(id -g)" -v "$BUILD/src/wine:/w" -v "$BUILD/src/wine-patched:/orig:ro" -v "$TMP:/s" \
    -v "$REPO/scripts/wine-icons:/t:ro" -v "$REPO/.github:/g:ro" wine-pogue-icons bash -c "
set -e
for f in $WHOLE; do TMPD=/s python3 -I /t/makelogo.py /orig/\$f.svg /w/\$f.svg /g/wine-pogue.svg; done
for f in $(echo $BADGED); do TMPD=/s python3 -I /t/rebadge.py /orig/\$f.svg /w/\$f.svg /g/wine-pogue.svg >/dev/null; done
for f in $WHOLE $(echo $BADGED); do
    cp /w/\$f.svg /s/x.svg
    (cd /s && CONVERT=/t/convert-depth.sh SOURCE_DATE_EPOCH=0 perl /w/tools/buildimage x.svg x.ico)
    cp /s/x.ico /w/\$f.ico
done"
python3 -I - "$REPO/.github/wine-pogue.svg" "$BUILD/src/wine/dlls/wineandroid.drv/wine.svg" <<'EOT'
import sys
s = open(sys.argv[1]).read().replace('width="256" height="256" viewBox="0 0 256 256"', 'width="48" height="48" viewBox="28 28 200 200"')
open(sys.argv[2], 'w').write('<?xml version="1.0" encoding="UTF-8"?>\n' + s)
EOT
info "Icons rebuilt in $BUILD/src/wine"
