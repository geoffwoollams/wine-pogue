#!/bin/bash
# Lists the apps set up, with their display names, versions and version slots.
# Usage: scripts/list-apps.sh [--json]
#        scripts/list-apps.sh --list-dlc <package name> [--json] [--market CC]
# --json prints a JSON array for front ends such as Pogue: for each app its package name, display name,
# publisher, version, description, colours and images (icon, wide and square tiles, splash screen), executable, package
# family, the frameworks it depends on, its prefix (and whether it is its own), the package folder it was set up from,
# its version slot and the slots kept (each with its package folder, version and data folder), its folder in the prefix,
# its saves folder, its launcher (or null) and its per-user settings file (see run-app.sh).
# --list-dlc lists an app's add-ons (DLC) from the Microsoft Store's public catalogue: Store ID, in-app offer token,
# kind, price and title of each (uwptool.py list-dlc). Its free ones can go in WINE_APP_STORE_PACKAGES; paid ones can't
# be turned on, as Wine has no Store client to check a purchase.
set -euo pipefail
source "$(dirname "$0")/common.sh"
JSON=0
case "${1:-}" in
    --json) JSON=1 ;;
    --list-dlc)
        [ -n "${2:-}" ] || die "usage: $0 --list-dlc <package name> [--json] [--market CC]"
        NAME="$2"; shift 2
        dir="$(app_prefix "$NAME")/drive_c/$APPS_DIR_NAME/$NAME"
        [ -f "$dir/AppxManifest.xml" ] || die "$NAME isn't set up (scripts/list-apps.sh lists the apps)"
        # the Store ID wine-pogue knows for the app, else the catalogue looks the package up by its family name
        id=""
        for f in "$REPO/apps/$NAME.conf" "$REPO/apps/$NAME.defaults"; do
            [ -z "$id" ] && [ -f "$f" ] && id="$(sed -n 's/^\(export \)\?WINE_APP_STORE_ID=["'"'"']\?\([0-9A-Z]\{12\}\).*/\2/p' "$f" | head -n1)"
        done
        exec python3 -I "$REPO/scripts/uwptool.py" list-dlc "${id:-$dir}" "$@" ;;
    "") ;;
    *) die "usage: $0 [--json] | --list-dlc <package name> [--json] [--market CC]" ;;
esac
DESKTOP_LAUNCHERS="$APPLICATIONS"
lines() {
    local name prefix src slot own launcher
    while read -r name; do
        prefix="$(app_prefix "$name")" src="" slot="" own=0
        [ -f "$SOURCES/$name.source" ] && { src="$(sed -n 1p "$SOURCES/$name.source")"; slot="$(app_slot "$name")"; }
        [ "$prefix" != "$PREFIX" ] && own=1
        launcher="$DESKTOP_LAUNCHERS/wine-pogue-$name.desktop"
        [ -f "$launcher" ] || launcher=""
        printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "$name" "$prefix" "$src" "$slot" \
            "$prefix/drive_c/$APPS_DIR_NAME/$name" "$launcher" "$(app_settings_file "$name")" "$own"
    done < <(list_apps | sort -u)
}
if [ "$JSON" = 1 ]; then
    lines | UWP_VERSIONS="$VERSIONS" python3 -I "$REPO/scripts/uwptool.py" apps-json "$(prefix_user)"
else
    lines | UWP_VERSIONS="$VERSIONS" python3 -I "$REPO/scripts/uwptool.py" apps-json "$(prefix_user)" |
        python3 -I -c '
import json, sys
apps = json.load(sys.stdin)
if not apps:
    print("No apps set up yet: scripts/setup-prefix.sh /path/to/package-folder-or.appx")
for a in apps:
    line = "%s (%s) %s" % (a.get("display_name"), a["name"], a.get("version") or "?")
    if a.get("slot"):
        line += ", data slot %s" % a["slot"]
    others = [v["slot"] for v in a.get("versions", []) if not v["active"]]
    if others:
        line += "; other versions: %s" % ", ".join(others)
    print(line)'
fi
