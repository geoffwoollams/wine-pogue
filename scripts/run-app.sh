#!/bin/bash
# Starts a UWP app set up with setup-prefix.sh, or sets one up first.
# Usage: scripts/run-app.sh [package-name | package-folder | package.appx] [seconds]
#        Without a name, the only app set up starts, or a numbered list of them asks which. Given a package folder or
#        an .appx/.msix (or bundle), the app is set up with setup-prefix.sh the first time (a package file is unpacked
#        into ~/.local/share/wine-pogue/packages/), then started. seconds is an optional time limit, for testing.
# Each run is logged to $LOGS/run-<package>[@<slot>]-<time>.log (the last 8 of each app version are kept); a crash
# backtrace is saved next to it.
# Environment: WINE_CORE_WINDOWED=1 keeps the app in a window; WINEDEBUG overrides the logging channels;
# UWP_WRAPPER is a command to start Wine through ("mangohud", "gamemoderun", "mangohud gamemoderun").
# UWP_OPEN_FILE=/path/to/file starts the app to open that file, as a file type association does on Windows: the app's
# Activated event gets Kind File with the file as a StorageFile, or Kind Protocol with a Uri when it is a link such as
# minecraft://?addExternalServer=... (patches 0141, 0142). Several paths, one per line, open together as a selection
# does (Media Player makes them a play queue). Pogue sets it for the file types an app's manifest declares.
# Per-user settings: ~/.local/share/wine-pogue/apps/<package>.env (or <package>@<slot>.env for a version kept apart with
# setup-prefix.sh --data-slot) is sourced after the repository's apps/<package>.conf, so what it sets wins.
set -uo pipefail
source "$(dirname "$0")/common.sh"
[ -x "$WINE_ROOT/bin/wine" ] || die "patched Wine not found in $WINE_ROOT: run scripts/fetch-release.sh or scripts/build-wine.sh"
shopt -s nullglob
NAME="${1:-}"
# a package folder or file: set it up unless it already is, from that same folder
if [ -n "$NAME" ] && { [ -f "$NAME" ] || [ -f "$NAME/AppxManifest.xml" ] || [ -f "$NAME/AppxMetadata/AppxBundleManifest.xml" ] || [ -f "$NAME/WMAppManifest.xml" ]; }; then
    PKG_DIR="$(cd "$(dirname "$NAME")" && pwd)/$(basename "$NAME")"
    if [ -f "$PKG_DIR" ] || [ ! -f "$PKG_DIR/AppxManifest.xml" ]; then   # a package file, or an unpacked bundle
        PKG_DIR="$(python3 -I "$REPO/scripts/uwptool.py" extract-package "$PKG_DIR" "$PACKAGES")" || die "could not unpack $NAME"
    fi
    PKG_DIR="$(cd "$PKG_DIR" && pwd)"
    IFS=$'\t' read -r PKG_NAME _ < <(python3 -I "$REPO/scripts/uwptool.py" info "$PKG_DIR") || die "$NAME is not a UWP package"
    if [ "$(head -1 "$SOURCES/$PKG_NAME.source" 2>/dev/null)" != "$PKG_DIR" ] ||
       [ ! -d "$(app_prefix "$PKG_NAME")/drive_c/$APPS_DIR_NAME/$PKG_NAME" ]; then
        info "Setting up $PKG_NAME from $PKG_DIR"
        "$REPO/scripts/setup-prefix.sh" "$PKG_DIR" || die "setting up $PKG_NAME failed"
    fi
    shift
    set -- "$PKG_NAME" "$@"
    NAME="$PKG_NAME"
fi
mapfile -t apps < <(list_apps | sort -u)
[ ${#apps[@]} -gt 0 ] || die "no app set up: run scripts/run-app.sh /path/to/package-folder-or.appx"
if [ -z "$NAME" ] && [ ${#apps[@]} -eq 1 ]; then
    NAME="${apps[0]}"
elif [ -z "$NAME" ]; then
    # several apps: number them with their display names and ask which to start
    for i in "${!apps[@]}"; do
        nice="$(python3 -I "$REPO/scripts/uwptool.py" appinfo "$(app_prefix "${apps[i]}")/drive_c/$APPS_DIR_NAME/${apps[i]}" 2>/dev/null | cut -f1)"
        if [ -n "$nice" ] && [ "$nice" != "${apps[i]}" ]; then printf '%3d) %s (%s)\n' $((i + 1)) "$nice" "${apps[i]}" >&2
        else printf '%3d) %s\n' $((i + 1)) "${apps[i]}" >&2; fi
    done
    [ -t 0 ] || die "several apps are set up: name one (scripts/run-app.sh <package-name>)"
    read -r -p "Start which app? [1-${#apps[@]}] " choice || exit 1
    [[ "$choice" =~ ^[0-9]+$ ]] && [ "$choice" -ge 1 ] && [ "$choice" -le ${#apps[@]} ] || die "no app numbered '$choice'"
    NAME="${apps[choice - 1]}"
else
    shift
fi
PREFIX="$(app_prefix "$NAME")"
APP="$PREFIX/drive_c/$APPS_DIR_NAME/$NAME"
[ -d "$APP" ] || die "app $NAME is not set up in $PREFIX"
IFS=$'\t' read -r _ EXE < <(python3 -I "$REPO/scripts/uwptool.py" info "$APP")

# An app set up before this build, or with an older uwptool.py, may lack registrations or the description of its managed
# WinRT components (made when an app is set up): register it again now, once
SRC_DIR="$(sed -n 1p "$SOURCES/$NAME.source" 2>/dev/null || true)"
if [ -f "$SRC_DIR/AppxManifest.xml" ] && { [ ! -f "$PREFIX/drive_c/uwp-$NAME.reg" ] || [ "$REPO/scripts/uwptool.py" -nt "$PREFIX/drive_c/uwp-$NAME.reg" ]; }; then
    (PREFIX="$PREFIX"; wine_env; register_app "$NAME" "$SRC_DIR") || echo "warning: could not register $NAME again" >&2
fi

# frameworks installed since the app was set up (downloaded when it first started) are linked into its folder now
[ -f "$SRC_DIR/AppxManifest.xml" ] && python3 -I "$REPO/scripts/uwptool.py" link-frameworks "$SRC_DIR" "$FRAMEWORKS" "$APP" >/dev/null 2>&1

# An IL-only .NET app (Windows 8.x or Windows Phone 8.1 C#/VB, UWP built without .NET Native) runs on CoreCLR, which
# Wine's mscoree starts for it: the runtime and the WinRT metadata go into the prefix (downloaded once into the store)
CLR_ARCH="$(python3 -I "$REPO/scripts/uwptool.py" clr-arch "$APP" 2>/dev/null || true)"
if [ -n "$CLR_ARCH" ]; then
    while IFS=$'\t' read -r state what detail; do
        case "$state" in
            INSTALLED) info "Installed $what $detail (.NET for this app)" ;;
            FAILED) echo "warning: could not install $what, which this .NET app needs: $detail" >&2 ;;
        esac
    done < <(python3 -I "$REPO/scripts/uwptool.py" install-clr "$PREFIX/drive_c" "$FRAMEWORKS" "$CLR_ARCH")
fi

wine_env
# A prefix set up by an older version has GE-Proton's wintypes as a native wintypes.dll: keep it for its DataReader only,
# under the name setup-prefix.sh now uses, and put ours back (ours boxes values the way .NET apps need)
SYS32="$PREFIX/drive_c/windows/system32"
if [ ! -f "$SYS32/uwp-wintypes.dll" ] && [ -f "$SYS32/wintypes.dll" ] && ! head -c 96 "$SYS32/wintypes.dll" | grep -qa "Wine builtin DLL"; then
    mv "$SYS32/wintypes.dll" "$SYS32/uwp-wintypes.dll"
    cp -f --no-preserve=mode "$WINE_ROOT/lib/wine/x86_64-windows/wintypes.dll" "$SYS32/wintypes.dll"
    WINEDEBUG=-all wine reg add 'HKLM\Software\Microsoft\WindowsRuntime\ActivatableClassId\Windows.Storage.Streams.DataReader' \
        /v DllPath /d 'C:\windows\system32\uwp-wintypes.dll' /f >/dev/null 2>&1
fi
# our windows.storage, beside GE-Proton's as uwp-storage.dll (setup-prefix.sh): a newer build replaces the copy
for pair in "x86_64-windows:system32" "i386-windows:syswow64"; do
    ours="$WINE_ROOT/lib/wine/${pair%%:*}/windows.storage.dll" installed="$PREFIX/drive_c/windows/${pair#*:}/uwp-storage.dll"
    [ -f "$ours" ] && [ -f "$installed" ] && [ "$ours" -nt "$installed" ] && python3 -I "$REPO/scripts/uwptool.py" native-copy "$ours" "$installed"
done
strip_timezone_mui   # a Wine update of the prefix puts the MUI time zone names back, which breaks IL2CPP apps
# Our patched DXVK (the CoreWindow swap chains UWP apps use) and vkd3d-proton must stay in the prefix: a launcher that
# manages DXVK or VKD3D (Lutris, for instance, run on this prefix) links its own releases over them, and Unity games
# then crash at start. Put ours back. (The runner build doesn't need this: Wine itself loads its own copies for UWP apps.)
VKD3D64="" VKD3D32_DIR=""
read -r VKD3D64 _ < <(find_components 2>/dev/null) || true
read -r VKD3D32_DIR _ < <(find_components32 2>/dev/null) || true
for pair in "$DXVK_DXGI:system32/dxgi.dll" "$DXVK_D3D11:system32/d3d11.dll" "$DXVK_D3D10CORE:system32/d3d10core.dll" \
            "$DXVK32/dxgi.dll:syswow64/dxgi.dll" "$DXVK32/d3d11.dll:syswow64/d3d11.dll" "$DXVK32/d3d10core.dll:syswow64/d3d10core.dll" \
            ${VKD3D64:+"$VKD3D64/d3d12.dll:system32/d3d12.dll" "$VKD3D64/d3d12core.dll:system32/d3d12core.dll"} \
            ${VKD3D32_DIR:+"$VKD3D32_DIR/d3d12.dll:syswow64/d3d12.dll" "$VKD3D32_DIR/d3d12core.dll:syswow64/d3d12core.dll"}; do
    ours="${pair%%:*}" installed="$PREFIX/drive_c/windows/${pair#*:}"
    [ -f "$ours" ] && [ -e "$installed" ] || continue
    [ "${pair#*:}" != "${pair#*:syswow64}" ] && [ ! -L "$installed" ] && head -c 96 "$installed" | grep -qa "Wine builtin DLL" && continue
    if [ -L "$installed" ] || ! cmp -s "$ours" "$installed"; then
        echo "warning: ${pair#*:} was replaced (by $(readlink "$installed" || echo "another DXVK")): putting wine-pogue's own back" >&2
        rm -f "$installed" && cp --no-preserve=mode "$ours" "$installed"
    fi
done
# mscoree (Wine's .NET loader) is off, so nothing offers to install Wine Mono, except for the .NET apps it starts on CoreCLR
MSCOREE="mscoree=d;"
[ -n "$CLR_ARCH" ] && MSCOREE=""
# riched20 native first: an app that ships Microsoft's RichEdit (Notepad's, with its msptls.dll) needs its text
# services; anything else still gets Wine's, the only riched20 in system32
# An ARM app (wowarmhw) has no ARM DXVK, vkd3d-proton or windows.storage of GE-Proton: Wine's own (sysarm32) serve it
D3D="n"
if grep -qs '<Identity[^>]*ProcessorArchitecture="arm"' "$SRC_DIR/AppxManifest.xml"; then
    D3D="n,b"
    # the classes registered to uwp-storage.dll (uwptool.py WINE_CLASSES) load it from sysarm32 for an ARM app:
    # Wine's own ARM windows.storage under that name
    ours="$WINE_ROOT/lib/wine/arm-windows/windows.storage.dll" installed="$PREFIX/drive_c/windows/sysarm32/uwp-storage.dll"
    if [ -f "$ours" ] && [ -d "${installed%/*}" ] && { [ ! -f "$installed" ] || [ "$ours" -nt "$installed" ]; }; then
        python3 -I "$REPO/scripts/uwptool.py" native-copy "$ours" "$installed"
    fi
fi
# an ARM app's C++/CX runtime (vccorlib) is Microsoft's own from its VCLibs framework, run by the JIT: Wine's stubs
# most of it (Windows 8 games such as Fruit Ninja call into it from the start)
VCCORLIB=""
[ "$D3D" = "n,b" ] && VCCORLIB="vccorlib110=n,b;vccorlib120=n,b;"
export WINEDLLOVERRIDES="${UWP_DLLOVERRIDES:-${MSCOREE}${VCCORLIB}dxgi=$D3D;d3d11=$D3D;d3d10core=$D3D;d3d12=$D3D;d3d12core=$D3D;windows.storage=$D3D;riched20=n,b}"
# A build from source logs for development (fixmes and the CoreWindow's traces, which grow by megabytes a minute); a
# release logs only errors. WINEDEBUG set by the user wins either way.
if [ -f "$BUILD/obj/wine/Makefile" ]; then export WINEDEBUG="${WINEDEBUG:-err+all,fixme+all,+twinapi}"
else export WINEDEBUG="${WINEDEBUG:-err+all,fixme-all}"; fi
# Wine reads the app's apps/<package>.defaults itself, and finds its frameworks in the store (they are linked into the
# app's folder too); a Wine from a release has its own copies in share/wine/uwp, a build from source uses the repository's
export WINE_UWP_APPS_DIR="$REPO/apps" WINE_UWP_TOOL="$REPO/scripts/uwptool.py" WINE_UWP_FRAMEWORKS="$FRAMEWORKS"
export DXVK_LOG_LEVEL="${DXVK_LOG_LEVEL:-warn}" DXVK_LOG_PATH="$LOGS"
[ -f "$REPO/apps/$NAME.conf" ] && source "$REPO/apps/$NAME.conf"
SLOT="$(app_slot "$NAME")"
SETTINGS="$(app_settings_file "$NAME")"
[ -f "$SETTINGS" ] && source "$SETTINGS"
WRAPPER=()
[ -n "${UWP_WRAPPER:-}" ] && read -ra WRAPPER <<< "$UWP_WRAPPER"
mkdir -p "$LOGS"
cd "$APP" || exit 1
rm -f "$PREFIX/drive_c/crash.txt"
LOG_NAME="run-$NAME${SLOT:+@$SLOT}"
LOG="$LOGS/$LOG_NAME-$(date +%Y%m%d-%H%M%S).log"
ln -sf "$LOG" "$LOGS/latest.log"
echo "Logging to $LOG"
# Everything appends: wineserver inherits this handle and keeps writing after the app exits (a development build of
# Wine lists its remaining objects when it shuts down), which would otherwise overwrite the lines after its position.
: > "$LOG"
if [ -n "${1:-}" ]; then timeout "$1" "${WRAPPER[@]}" wine "$EXE" >> "$LOG" 2>&1; else "${WRAPPER[@]}" wine "$EXE" >> "$LOG" 2>&1; fi
RC=$?
wineserver -w   # let the prefix shut down first, so the exit line is the log's last
echo "=== process exited with status $RC at $(date +%T) ===" >> "$LOG"
if [ -f "$PREFIX/drive_c/crash.txt" ]; then
    cp "$PREFIX/drive_c/crash.txt" "${LOG%.log}.crash.txt"
    echo "Crash backtrace saved to ${LOG%.log}.crash.txt"
fi
echo "Exited with status $RC"
# keep the newest 8 logs and backtraces of this app (version). Not "ls -1t pattern": with nullglob (set above), a pattern matching nothing
# leaves a bare ls of the current directory, the app's folder, and that removed its package links.
prune() { find "$LOGS" -maxdepth 1 -type f -name "$1" -printf '%T@ %p\n' | sort -rn | tail -n +9 | cut -d' ' -f2- | xargs -r -d '\n' rm -f --; }
prune "$LOG_NAME-[0-9]*.log"
prune "$LOG_NAME-[0-9]*.crash.txt"
exit $RC
