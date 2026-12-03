#!/bin/bash
# Saves an app's data (its LocalState, RoamingState, Settings ... under AppData\Local\Packages\<family>) under a name,
# and puts it back, so a test can start an app at a known point (a game's end screen that crashes, say).
# Usage: tests/apps/app-state.sh save    PACKAGE NAME
#        tests/apps/app-state.sh restore PACKAGE NAME   (the app's current data is replaced)
#        tests/apps/app-state.sh list
# Saves are kept in build/app-states/<package>/<name> (not in git: they hold the player's IDs and progress).
set -euo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
STATES="$BUILD/app-states"
cmd="${1:-}"
if [ "$cmd" = list ]; then
    find "$STATES" -mindepth 2 -maxdepth 2 -type d 2>/dev/null | sed "s|$STATES/||" | sort
    exit 0
fi
[ $# -eq 3 ] || die "usage: $0 save|restore PACKAGE NAME, or $0 list"
pkg="$2" name="$3"
prefix="$(app_prefix "$pkg")"
data="$(ls -d "$prefix"/drive_c/users/*/AppData/Local/Packages/"$pkg"_* 2>/dev/null | head -1)"
[ -n "$data" ] || die "no data for $pkg in $prefix (start it once first)"
dest="$STATES/$pkg/$name"
case "$cmd" in
save)
    mkdir -p "$dest"
    rsync -a --delete --exclude=/LocalState/Logs "$data/" "$dest/"
    info "saved $data as $pkg/$name ($(du -sh "$dest" | cut -f1))" ;;
restore)
    [ -d "$dest" ] || die "no saved state $pkg/$name (tests/apps/app-state.sh list)"
    rsync -a --delete --exclude=/LocalState/Logs "$dest/" "$data/"
    info "restored $pkg/$name" ;;
*) die "usage: $0 save|restore PACKAGE NAME, or $0 list" ;;
esac
