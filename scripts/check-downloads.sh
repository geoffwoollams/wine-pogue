#!/bin/bash
# Checks that everything wine-pogue downloads on players' machines can still be downloaded and still matches its
# SHA-256: every source of every entry of downloads.txt (which players fetch from the main branch of
# wine-pogue-downloads, and releases before pogue17 from this repository's: both copies are compared with this one), the Windows 3.x
# runtimes and DOSBox-X built into win16rt.exe (read from its patches), and the framework packages and CoreCLR
# downloads built into uwptool.py (FRAMEWORK_DOWNLOADS, CLR_DOWNLOADS, CODEC_DOWNLOADS). Run before each release and after changing downloads.txt; exits non-zero on any
# failure.
# Usage: scripts/check-downloads.sh
set -uo pipefail
source "$(dirname "$0")/common.sh"
command -v curl >/dev/null || die "curl is required"
TMP=$(mktemp -d)
trap 'rm -rf "$TMP"' EXIT
fail=0

# downloads.txt: each source of each entry, a ZIP member read out the way uwptool.py does it
python3 -I - "$REPO/scripts" "$REPO/downloads.txt" "$TMP" <<'EOF' || fail=1
import hashlib, os, sys
sys.path.insert(0, sys.argv[1])
import uwptool
entries = uwptool.parse_downloads(open(sys.argv[2]).read())
if not entries:
    sys.exit("FAIL  downloads.txt has no entries")
bad = 0
for e in entries:
    for url, member in e["sources"]:
        out = os.path.join(sys.argv[3], "download")
        try:
            uwptool.fetch_source(url, member, out)
            with open(out, "rb") as f:
                digest = hashlib.sha256(f.read()).hexdigest()
        except Exception as ex:
            print("FAIL  %s: cannot be downloaded from %s%s (%s)" % (e["name"], url, "#" + member if member else "", ex))
            bad = 1
            continue
        finally:
            if os.path.exists(out):
                os.remove(out)
        if digest != e["sha256"]:
            print("FAIL  %s: %s no longer matches its checksum" % (e["name"], url))
            bad = 1
        else:
            print("ok    %s %s (%s)" % (e["name"], e["version"], url))
sys.exit(bad)
EOF

# win16rt's built-in sources table: L"<url>", L"<cache name>", "<sha256>", the last of each name in the patches
python3 -I - "$REPO"/patches/wine/*-win16rt-*.patch > "$TMP/win16" <<'EOF' || die "could not read the win16rt sources from its patches"
import re, sys
found = {}
for patch in sys.argv[1:]:
    text = "".join(l[1:] for l in open(patch) if l.startswith("+") and not l.startswith("+++"))
    for url, name, sha in re.findall(r'L"(https://[^"]+)",\s*L"([^"]+)",\s*"([0-9a-f]{64})"', text):
        found["dosbox-x" if name.startswith("wine-pogue-dosbox-x") else name] = (url, name, sha)
found = list(found.values())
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

# uwptool.py's CoreCLR runtimes and WinRT metadata (CLR_DOWNLOADS), each downloaded and checked by uwptool itself
python3 -I - "$REPO/scripts" "$TMP/clr" <<'EOF' || fail=1
import shutil, sys
sys.path.insert(0, sys.argv[1])
import uwptool
uwptool.load_downloads = lambda: []   # the built-in entries only: downloads.txt's were checked above
bad = 0
for key in uwptool.CLR_DOWNLOADS:
    try:
        version, _ = uwptool.fetch_clr(key, sys.argv[2])
        print("ok    clr/%s %s" % (key, version))
    except Exception as e:
        print("FAIL  clr/%s: %s" % (key, e))
        bad = 1
    shutil.rmtree(sys.argv[2], ignore_errors=True)
sys.exit(bad)
EOF

# uwptool.py's codecs (CODEC_DOWNLOADS: OpenH264), downloaded, checked and unpacked by uwptool itself
python3 -I - "$REPO/scripts" "$TMP/codecs" <<'EOF' || fail=1
import shutil, sys
sys.path.insert(0, sys.argv[1])
import uwptool
uwptool.load_downloads = lambda: []   # the built-in entries only: downloads.txt's were checked above
bad = 0
for name in uwptool.CODEC_DOWNLOADS:
    try:
        version, _, _ = uwptool.fetch_codec(name, sys.argv[2])
        print("ok    codec/%s %s" % (name, version))
    except Exception as e:
        print("FAIL  codec/%s: %s" % (name, e))
        bad = 1
    shutil.rmtree(sys.argv[2], ignore_errors=True)
sys.exit(bad)
EOF

# the copy players fetch first (wine-pogue-downloads' main branch) and the one releases before pogue17 fetch (this
# repository's main branch) must say the same: both are this file once pushed
for url in https://raw.githubusercontent.com/geoffwoollams/wine-pogue-downloads/main/downloads.txt \
           https://raw.githubusercontent.com/geoffwoollams/wine-pogue/main/downloads.txt; do
    if ! curl -fsSL "$url?check=$(date +%s)" -o "$TMP/published.txt"; then
        echo "FAIL  $url can't be downloaded"
        fail=1
    elif ! cmp -s "$TMP/published.txt" "$REPO/downloads.txt"; then
        echo "WARN  $url differs from downloads.txt here: push it (to both repositories)"
    else
        echo "ok    $url"
    fi
done

[ $fail = 0 ] && echo "All downloads are available and match their checksums." || echo "Some downloads failed: fix their addresses or checksums before releasing." >&2
exit $fail
