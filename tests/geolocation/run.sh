#!/bin/bash
# Runs geo.exe with a location (as Pogue gives it) and without one.
#   PREFIX=...   the prefix (the shared one unless given)
TEST_PREFIX="${PREFIX:-}"
source "$(dirname "$0")/../../scripts/common.sh"
HERE="$(cd "$(dirname "$0")" && pwd)"
PREFIX="${TEST_PREFIX:-$PREFIX}"
export WINEPREFIX="$PREFIX" PATH="$WINE_ROOT/bin:$PATH" WINEDEBUG="${WINEDEBUG:--all}"
WINE_UWP_LOCATION="-41.2866,174.7756,40,wifi" wine "$HERE/geo.exe" on -41.2866 174.7756 || exit 1
env -u WINE_UWP_LOCATION wine "$HERE/geo.exe" off
