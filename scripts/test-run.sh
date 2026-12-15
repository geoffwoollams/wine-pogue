#!/bin/bash
# For development and tests: starts an app with the build as a runner, the way Pogue, Lutris and Heroic start it (Wine
# reads the app's AppxManifest.xml as it starts; nothing is set up first). The runner is staged from the build with
# scripts/make-runner.sh into build/runner/wine-dev, again whenever the build, uwptool.py or apps/ are newer.
# Usage: scripts/test-run.sh PACKAGE-FOLDER | PACKAGE-FILE | PACKAGE-NAME [seconds]
#        A package file (.appx, .msix, bundles) is unpacked into ~/.local/share/wine-pogue/packages/ first. A package
#        name is an app set up by Pogue: it starts from the folder Pogue set it up from, in Pogue's prefix for it.
#        seconds is an optional time limit.
# Environment: WINEPREFIX (default: the app's prefix, else ~/.local/share/wine-pogue/prefix); UWP_DATA_DIR moves the
# whole data folder (prefix, frameworks, logs); UWP_WRAPPER is a command to start Wine through ("mangohud");
# UWP_OPEN_FILE, WINE_CORE_WINDOWED and WINEDEBUG pass through to Wine. apps/<package>.conf and the per-user
# ~/.local/share/wine-pogue/apps/<package>.env are sourced before the start.
# Each run is logged to $LOGS/run-<package>-<time>.log (latest.log links the newest; the last 8 of each app are kept),
# with a crash backtrace next to it.
set -uo pipefail
source "$(dirname "$0")/common.sh"
[ $# -ge 1 ] || die "usage: $0 PACKAGE-FOLDER|PACKAGE-FILE|PACKAGE-NAME [seconds]"
NAME="$1" SECS="${2:-}"

RUNNER="$BUILD/runner/wine-dev"
stale() {   # the staged runner is missing or older than the build, the helper or the apps' defaults
    [ -x "$RUNNER/bin/wine" ] && [ -f "$RUNNER/.staged" ] || return 0   # (staged elsewhere, by Pogue: no mark)
    [ -n "$(find "$WINE_ROOT" "$REPO/scripts/uwptool.py" "$REPO/apps" -newer "$RUNNER/.staged" -print -quit 2>/dev/null)" ]
}
if stale; then
    info "Staging the build as a runner in $RUNNER"
    ( exec 9>"$BUILD/runner.lock"; flock 9; stale || exit 0
      "$REPO/scripts/make-runner.sh" "$BUILD/runner" wine-dev > "$BUILD/runner/make-runner.log" 2>&1 && touch "$RUNNER/.staged" ) ||
        die "staging the runner failed (see $BUILD/runner/make-runner.log)"
fi

# the package folder: given, unpacked from a file, or the one Pogue set the app up from
if [ -f "$NAME" ] || [ -f "$NAME/AppxMetadata/AppxBundleManifest.xml" ]; then
    PKG_DIR="$(python3 -I "$REPO/scripts/uwptool.py" extract-package "$(realpath "$NAME")" "$PACKAGES")" || die "could not unpack $NAME"
elif [ -f "$NAME/AppxManifest.xml" ] || [ -f "$NAME/WMAppManifest.xml" ] ||
     { [ -d "$NAME" ] && ls -A "$NAME" | grep -qix 'appxmanifest\.xml'; }; then   # appxmanifest.xml: a GDK game copied from Windows
    PKG_DIR="$NAME"
elif [ -f "$SOURCES/$NAME.source" ]; then
    PKG_DIR="$(sed -n 1p "$SOURCES/$NAME.source")"
    export WINEPREFIX="${WINEPREFIX:-$(app_prefix "$NAME")}"
else
    die "$NAME is neither a package folder or file nor an app set up by Pogue"
fi
PKG_DIR="$(cd "$PKG_DIR" && pwd)" || die "package folder not found: $PKG_DIR"
IFS=$'\t' read -r PKG_NAME EXE < <(python3 -I "$REPO/scripts/uwptool.py" info "$PKG_DIR") || die "$PKG_DIR is not an app package"
export WINEPREFIX="${WINEPREFIX:-$PREFIX}"
mkdir -p "$WINEPREFIX" "$LOGS"

# like Pogue: the repository's defaults and helper (a release runner uses its own copies), the shared framework store
export WINE_UWP_APPS_DIR="$REPO/apps" WINE_UWP_TOOL="$REPO/scripts/uwptool.py" WINE_UWP_FRAMEWORKS="$FRAMEWORKS"
export DXVK_LOG_LEVEL="${DXVK_LOG_LEVEL:-warn}" DXVK_LOG_PATH="$LOGS"
export WINEDEBUG="${WINEDEBUG:-err+all,fixme+all,+twinapi}"
# the app's defaults see its prefix as $PREFIX, as Pogue gives it them (a test's prefix, not the player's)
[ -f "$REPO/apps/$PKG_NAME.conf" ] && PREFIX="$WINEPREFIX" && source "$REPO/apps/$PKG_NAME.conf"
SETTINGS="$(app_settings_file "$PKG_NAME")"
[ -f "$SETTINGS" ] && source "$SETTINGS"
WRAPPER=()
[ -n "${UWP_WRAPPER:-}" ] && read -ra WRAPPER <<< "$UWP_WRAPPER"

cd "$PKG_DIR" || exit 1
rm -f "$WINEPREFIX/drive_c/crash.txt"
LOG_NAME="run-$PKG_NAME"
LOG="$LOGS/$LOG_NAME-$(date +%Y%m%d-%H%M%S).log"
ln -sf "$LOG" "$LOGS/latest.log"
echo "Logging to $LOG"
: > "$LOG"   # everything appends: wineserver keeps the handle after the app exits
if [ -n "$SECS" ]; then timeout "$SECS" "${WRAPPER[@]}" "$RUNNER/bin/wine" "$EXE" >> "$LOG" 2>&1
else "${WRAPPER[@]}" "$RUNNER/bin/wine" "$EXE" >> "$LOG" 2>&1; fi
RC=$?
"$RUNNER/bin/wineserver" -w
echo "=== process exited with status $RC at $(date +%T) ===" >> "$LOG"
if [ -f "$WINEPREFIX/drive_c/crash.txt" ]; then
    cp "$WINEPREFIX/drive_c/crash.txt" "${LOG%.log}.crash.txt"
    echo "Crash backtrace saved to ${LOG%.log}.crash.txt"
fi
echo "Exited with status $RC"
prune() { find "$LOGS" -maxdepth 1 -type f -name "$1" -printf '%T@ %p\n' | sort -rn | tail -n +9 | cut -d' ' -f2- | xargs -r -d '\n' rm -f --; }
prune "$LOG_NAME-[0-9]*.log"
prune "$LOG_NAME-[0-9]*.crash.txt"
exit $RC
