#!/bin/bash
# Checks that everything wine-pogue downloads on players' machines can still be downloaded and still matches its
# SHA-256: the Windows 3.x runtimes win16rt.exe fetches (their addresses and checksums are read from its patch) and the
# framework packages uwptool.py fetches (FRAMEWORK_DOWNLOADS). Run before each release; exits non-zero on any failure.
# Usage: scripts/check-downloads.sh
set -uo pipefail
source "$(dirname "$0")/common.sh"
command -v curl >/dev/null || die "curl is required"
TMP=$(mktemp -d)
trap 'rm -rf "$TMP"' EXIT
fail=0

# win16rt's sources table: L"<url>", L"<cache name>", "<sha256>"
patch=$(ls "$REPO"/patches/wine/*-win16rt-*.patch 2>/dev/null | head -1)
[ -n "$patch" ] || die "no win16rt patch in patches/wine"
python3 -I - "$patch" > "$TMP/win16" <<'EOF' || die "could not read the win16rt sources from $patch"
import re, sys
text = "".join(l[1:] for l in open(sys.argv[1]) if l.startswith("+") and not l.startswith("+++"))
found = re.findall(r'L"(https://[^"]+)",\s*L"([^"]+)",\s*"([0-9a-f]{64})"', text)
if not found:
    sys.exit(1)
for url, name, sha in found:
    print(url, name, sha)
EOF
while read -r url name sha; do
    if ! curl -sSfL --retry 2 --max-time 300 -o "$TMP/$name" "$url"; then
        echo "FAIL  $name: cannot be downloaded from $url"; fail=1
    elif [ "$(sha256sum < "$TMP/$name" | cut -d' ' -f1)" != "$sha" ]; then
        echo "FAIL  $name: $url no longer matches its checksum"; fail=1
    else
        echo "ok    $name ($url)"
    fi
    rm -f "$TMP/$name"
done < "$TMP/win16"

# uwptool.py's framework packages, each downloaded and checked by uwptool itself
python3 -I -c '
import sys
sys.path.insert(0, sys.argv[1])
import uwptool
for name, archs in uwptool.FRAMEWORK_DOWNLOADS.items():
    for arch in archs:
        print(name, arch)
' "$REPO/scripts" > "$TMP/frameworks" || die "could not read FRAMEWORK_DOWNLOADS from uwptool.py"
while read -r name arch; do
    mkdir -p "$TMP/store"
    if out=$(python3 -I "$REPO/scripts/uwptool.py" download-framework "$name" "$TMP/store" "$arch" 2>&1); then
        echo "ok    $name ($arch)"
    else
        echo "FAIL  $name ($arch): $out"; fail=1
    fi
    rm -rf "$TMP/store"
done < "$TMP/frameworks"

[ $fail = 0 ] && echo "All downloads are available and match their checksums." || echo "Some downloads failed: fix their addresses or checksums before releasing." >&2
exit $fail
