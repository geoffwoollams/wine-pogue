#!/bin/bash
# Creates the shared Wine prefix (once) and links one unpacked UWP package into it. The package folder is never modified.
# An .appx/.msix file (or .appxbundle/.msixbundle) is first unpacked into ~/.local/share/wine-pogue/packages/<package name>.
# Usage: scripts/setup-prefix.sh /path/to/package-folder|package.appx [--frameworks DIR] [--vclibs /path/to/Microsoft.VCLibs...appx|folder]
#        [--verify] [--shortcut | --no-shortcut] [--prefix DIR] [--no-download] [--data-slot NAME]
#        scripts/setup-prefix.sh --switch PACKAGE-NAME SLOT
#        scripts/setup-prefix.sh --update-all
# 32-bit (x86) apps, such as Windows 8.1 games, get the 32-bit DXVK, WinRT and D3D12 DLLs in the prefix's syswow64 too.
# Run it again for each app; they share the prefix. It offers to add a launcher (a .desktop file with the app's icon) to
# the applications menu and the desktop; --shortcut adds it without asking, --no-shortcut skips it.
# --prefix DIR uses another Wine prefix for this app instead of the shared one (it is remembered for later runs).
# --frameworks DIR imports the framework packages an app may depend on (Microsoft.VCLibs, Microsoft.NET.Native.*,
# Microsoft.UI.Xaml ...) into the shared store ~/.local/share/wine-pogue/frameworks, once: DIR is an unpacked package folder,
# an .appx/.msix, or a folder of them (copied from C:\Program Files\WindowsApps on Windows). --vclibs does the same for
# one package, and framework .appx files in the app's redist folder are imported too. Each app gets the newest stored
# version of every framework its manifest depends on, linked into its folder. Frameworks it needs that the store lacks are
# downloaded from Microsoft when there is a public copy (VC++ runtimes, .NET Native 2.2, WinUI 2.8; see uwptool.py
# FRAMEWORK_DOWNLOADS, each checked against its SHA-256); --no-download turns that off.
# --data-slot NAME keeps this version of the app apart from the others set up the same way: its saves and settings
# (AppData\Local\Packages\<family>, linked to ~/.local/share/wine-pogue/versions/<package>/NAME/data), its per-user
# settings file and its logs. NAME is usually the version ("1.21.114.1"). The first time, the saves made until then go to
# a slot named after the version set up until then, so nothing is lost. A package file set up with a slot is unpacked
# into that slot's folder, so versions don't replace each other. The slot is remembered: setting the app up again (or
# --update-all) keeps it. --switch PACKAGE-NAME SLOT sets the app up again from the folder that slot was set up from.
# --update-all sets up every app already in the prefix again, from the folders they were set up from (without the file
# check or the launcher question): what an upgraded Wine build needs, and what fetch-release.sh runs.
set -Eeuo pipefail
source "$(dirname "$0")/common.sh"
# A step that fails without a message of its own would otherwise leave whatever was printed last as the only clue (often
# a graphics driver's start-up notice, "MESA-INTEL: warning: Ivy Bridge Vulkan support is incomplete"): name it instead
# (a function's "return 1" has said why already)
trap 'rc=$?; case "$BASH_COMMAND" in return*) ;; *) echo "error: setup-prefix.sh stopped at line $LINENO: \"$BASH_COMMAND\" failed (exit status $rc)" >&2 ;; esac' ERR

PKG_DIR="" VCLIBS="" FRAMEWORK_SRC=() VERIFY=0 SHORTCUT=ask UPDATE_ALL=0 OWN_PREFIX="" DOWNLOAD=1 SLOT="" SWITCH=""
while [ $# -gt 0 ]; do
    case "$1" in
        --vclibs) VCLIBS="$2"; shift 2 ;;
        --frameworks) FRAMEWORK_SRC+=("$2"); shift 2 ;;
        --verify) VERIFY=1; shift ;;      # check every file against AppxBlockMap.xml first
        --skip-verify) VERIFY=0; shift ;; # the default now; still accepted
        --shortcut) SHORTCUT=yes; shift ;;
        --no-shortcut) SHORTCUT=no; shift ;;
        --update-all) UPDATE_ALL=1; shift ;;
        --no-download) DOWNLOAD=0; shift ;;
        --prefix) mkdir -p "$2"; OWN_PREFIX="$(cd "$2" && pwd)"; shift 2 ;;
        --data-slot) SLOT="$2"; shift 2 ;;
        --switch) SWITCH="$2"; SLOT="$3"; shift 3 ;;
        -*) die "unknown option $1" ;;
        *) if [ -f "$1" ]; then PKG_DIR="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"; else PKG_DIR="$(cd "$1" && pwd)"; fi; shift ;;
    esac
done
if [ -n "$SLOT" ] && ! [[ "$SLOT" =~ ^[A-Za-z0-9][A-Za-z0-9._-]*$ ]]; then
    die "a data slot name is letters, digits, dots, dashes and underscores (got '$SLOT')"
fi
if [ -n "$SWITCH" ]; then
    [ -f "$VERSIONS/$SWITCH/$SLOT/source" ] || die "$SWITCH has no version slot $SLOT (see scripts/list-apps.sh)"
    PKG_DIR="$(head -1 "$VERSIONS/$SWITCH/$SLOT/source")"
    [ -f "$PKG_DIR/AppxManifest.xml" ] || die "the package folder of $SWITCH $SLOT is gone: $PKG_DIR"
fi
if [ "$UPDATE_ALL" = 1 ]; then
    mapfile -t names < <(list_apps | sort -u)
    [ ${#names[@]} -gt 0 ] || { info "No apps set up yet"; exit 0; }
    failed=0
    for name in "${names[@]}"; do
        app="$(app_prefix "$name")/drive_c/$APPS_DIR_NAME/$name" src="" vcl=""
        if [ -f "$SOURCES/$name.source" ]; then
            { read -r src; read -r vcl || true; } < "$SOURCES/$name.source"
        elif [ -L "$app/AppxManifest.xml" ]; then
            src="$(dirname "$(readlink "$app/AppxManifest.xml")")"   # set up before the folder was recorded
        fi
        if [ -z "$src" ] || [ ! -f "$src/AppxManifest.xml" ]; then
            echo "warning: can't find the package folder $name was set up from${src:+ ($src)}; run scripts/setup-prefix.sh /path/to/it" >&2
            failed=1
            continue
        fi
        info "Updating $name from $src"
        args=("$src" --no-shortcut)
        [ -n "$vcl" ] && [ -e "$vcl" ] && args+=(--vclibs "$vcl")
        "$0" "${args[@]}" || { echo "warning: updating $name failed" >&2; failed=1; }
    done
    exit $failed
fi
[ -n "$PKG_DIR" ] || die "usage: $0 /path/to/package-folder [--vclibs path] [--verify] [--shortcut | --no-shortcut], or $0 --update-all"
# a framework package (the VC++ runtime from a game's redist folder, say) isn't an app: it goes into the framework store,
# where every app that depends on it finds it
if python3 -I "$REPO/scripts/uwptool.py" is-framework "$PKG_DIR" 2>/dev/null; then
    info "$(basename "$PKG_DIR") is a framework package (a runtime apps depend on), not an app: importing it into $FRAMEWORKS"
    python3 -I "$REPO/scripts/uwptool.py" import-frameworks "$PKG_DIR" "$FRAMEWORKS" | sed 's/^/  /'
    info "Done. Apps that depend on it get it when they are set up."
    exit 0
fi
[ -x "$WINE_ROOT/bin/wine" ] || die "patched Wine not found in $WINE_ROOT: run scripts/fetch-release.sh or scripts/build-wine.sh first"
[ -f "$DXVK_DXGI" ] || die "patched dxgi.dll not found at $DXVK_DXGI: run scripts/fetch-release.sh or scripts/build-dxvk.sh first"
if [ -f "$PKG_DIR" ] || [ -f "$PKG_DIR/AppxMetadata/AppxBundleManifest.xml" -a ! -f "$PKG_DIR/AppxManifest.xml" ]; then
    # a package file (or a bundle unpacked into a folder): unpack it once into the packages folder (again when it is a different version), and set up from
    # there; with a version slot, into the slot's own folder, so it doesn't replace another version's files
    IFS=$'\t' read -r file_name _ < <(python3 -I "$REPO/scripts/uwptool.py" package-identity "$PKG_DIR") || die "could not read the package"
    [ -z "$SLOT" ] && SLOT="$(app_slot "$file_name")"
    root="$PACKAGES"
    [ -n "$SLOT" ] && root="$VERSIONS/$file_name/$SLOT"
    PKG_DIR="$(python3 -I "$REPO/scripts/uwptool.py" extract-package "$PKG_DIR" "$root")" || die "could not unpack the package"
fi
IFS=$'\t' read -r PKG_NAME PKG_EXE < <(python3 -I "$REPO/scripts/uwptool.py" info "$PKG_DIR")
# the manifest's Executable is a Windows path ("GearGame\Binaries\UWP64\GearGame.exe"), and its case need not match the
# file's (Forza Motorsport 7 names ForzaMotorsport7.exe, the file is forzamotorsport7.exe): Windows and Wine ignore it
python3 -I "$REPO/scripts/uwptool.py" resolve "$PKG_DIR" "$PKG_EXE" >/dev/null || die "$PKG_EXE (from AppxManifest.xml) not found in $PKG_DIR"
read -r VKD3D_DIR WINEDLL_DIR < <(find_components) || die "d3d12/wintypes DLLs not found: run scripts/fetch-release.sh, or install $GE_PROTON_VERSION (see README) or set GE_PROTON=/path/to/$GE_PROTON_VERSION"
info "Package $PKG_NAME ($PKG_EXE); components from $VKD3D_DIR"
MSIL_NOTE="$(python3 -I "$REPO/scripts/uwptool.py" msil-check "$PKG_DIR")"
[ -n "$MSIL_NOTE" ] && echo "warning: $MSIL_NOTE" >&2

# its own prefix: the one given now, or the one recorded when it was set up before
[ -z "$OWN_PREFIX" ] && [ -f "$SOURCES/$PKG_NAME.source" ] && OWN_PREFIX="$(sed -n 3p "$SOURCES/$PKG_NAME.source")"
if [ -n "$OWN_PREFIX" ]; then
    PREFIX="$OWN_PREFIX"
    info "Using the prefix $PREFIX for this app"
    if [ -f "$PREFIX/system.reg" ] && [ ! -f "$PREFIX/.wine-pogue" ] && [ ! -f "$PREFIX/.wine-uwp" ]; then
        echo "warning: $PREFIX was made by another Wine. wine-pogue's Wine upgrades it on first use and this replaces the" \
             "dxgi, d3d12 and WinRT DLLs in its system32, so the tool that made it may not run it properly afterwards." >&2
    fi
fi

# framework packages into the shared store: given ones, and any the package carries in redist/
[ -n "$VCLIBS" ] && FRAMEWORK_SRC+=("$VCLIBS")
[ -d "$PKG_DIR/redist" ] && FRAMEWORK_SRC+=("$PKG_DIR/redist")
for src in "${FRAMEWORK_SRC[@]}"; do
    [ -e "$src" ] || die "framework source $src not found"
    info "Importing framework packages from $src"
    python3 -I "$REPO/scripts/uwptool.py" import-frameworks "$src" "$FRAMEWORKS" | sed 's/^/  /'
done

if [ "$VERIFY" = 1 ]; then
    info "Verifying files against AppxBlockMap.xml (a few minutes for a large app)"
    python3 -I "$REPO/scripts/uwptool.py" verify "$PKG_DIR" || die "package files do not match the package's hash list"
fi

wine_env
export WINEDEBUG=-all WINEDLLOVERRIDES="mscoree=d"   # mshtml stays: Wine Gecko (share/wine/gecko) draws web views
if [ ! -f "$PREFIX/system.reg" ]; then
    info "Creating Wine prefix in $PREFIX"
    mkdir -p "$PREFIX"
    wineboot -i >/dev/null 2>&1 || die "Wine could not create the prefix in $PREFIX (run WINEPREFIX=\"$PREFIX\" $WINE_ROOT/bin/wineboot -i to see why)"
    wineserver -w
    touch "$PREFIX/.wine-pogue"   # made by wine-pogue (.wine-uwp in prefixes made before the rename)
fi
SYS32="$PREFIX/drive_c/windows/system32"

info "Installing vkd3d-proton (D3D12), DXVK dxgi and the WinRT DLLs"
cp -f --no-preserve=mode "$VKD3D_DIR/d3d12.dll" "$VKD3D_DIR/d3d12core.dll" "$SYS32/"
# Wine PE builds from GE-Proton: windows.storage overrides ours as a native DLL. GE-Proton's wintypes, copied as
# uwp-wintypes.dll, served DataReader in older setups; ours serves everything now (uwptool.py WINE_CLASSES)
python3 -I "$REPO/scripts/uwptool.py" native-copy "$WINEDLL_DIR/windows.storage.dll" "$SYS32/windows.storage.dll"
# ours, under another name, for the classes GE-Proton's leaves as stubs (uwptool.py WINE_CLASSES)
python3 -I "$REPO/scripts/uwptool.py" native-copy "$WINE_ROOT/lib/wine/x86_64-windows/windows.storage.dll" "$SYS32/uwp-storage.dll"
python3 -I "$REPO/scripts/uwptool.py" native-copy "$WINEDLL_DIR/wintypes.dll" "$SYS32/uwp-wintypes.dll"
cp -f --no-preserve=mode "$WINE_ROOT/lib/wine/x86_64-windows/wintypes.dll" "$SYS32/wintypes.dll"   # replaces the native copy older setups made
cp -f --no-preserve=mode "$DXVK_DXGI" "$SYS32/dxgi.dll"
# D3D11 (Unity) and Direct2D (XAML) need DXVK's d3d11 and d3d10core with its dxgi; older releases don't have them
for dll in "$DXVK_D3D11" "$DXVK_D3D10CORE"; do
    if [ -f "$dll" ]; then cp -f --no-preserve=mode "$dll" "$SYS32/"; else echo "warning: no $dll: D3D11 and XAML apps will fail (run scripts/build-dxvk.sh)" >&2; fi
done
# a prefix made by an older build lacks classes our patches register (msxml6: FreeThreadedXMLHTTP60, for Xbox Live)
wine regsvr32 /s msxml6.dll >/dev/null 2>&1 || echo "warning: could not register msxml6.dll" >&2
# 32-bit (x86) apps run in WoW64 and load the DLLs of syswow64: the same components, built for i386
if [ "$(python3 -I "$REPO/scripts/uwptool.py" arch "$PKG_DIR")" = x86 ]; then
    info "Installing the 32-bit DLLs (DXVK, vkd3d-proton and the WinRT DLLs) for this x86 app"
    SYSWOW="$PREFIX/drive_c/windows/syswow64"
    read -r VKD3D32 WINEDLL32 < <(find_components32) ||
        die "the 32-bit d3d12/wintypes/windows.storage DLLs were not found: run scripts/fetch-release.sh (11.23-uwp10 or newer), or install $GE_PROTON_VERSION (see README) or set GE_PROTON"
    for dll in "$DXVK32/dxgi.dll" "$DXVK32/d3d11.dll" "$DXVK32/d3d10core.dll" "$WINE_ROOT/lib/wine/i386-windows/wintypes.dll"; do
        [ -f "$dll" ] || die "$dll not found: run scripts/fetch-release.sh or scripts/build-dxvk.sh and scripts/build-wine.sh (x86 apps need the 32-bit DXVK)"
    done
    cp -f --no-preserve=mode "$VKD3D32/d3d12.dll" "$VKD3D32/d3d12core.dll" "$SYSWOW/"
    python3 -I "$REPO/scripts/uwptool.py" native-copy "$WINEDLL32/windows.storage.dll" "$SYSWOW/windows.storage.dll"
    python3 -I "$REPO/scripts/uwptool.py" native-copy "$WINE_ROOT/lib/wine/i386-windows/windows.storage.dll" "$SYSWOW/uwp-storage.dll"
    python3 -I "$REPO/scripts/uwptool.py" native-copy "$WINEDLL32/wintypes.dll" "$SYSWOW/uwp-wintypes.dll"
    cp -f --no-preserve=mode "$WINE_ROOT/lib/wine/i386-windows/wintypes.dll" "$SYSWOW/wintypes.dll"
    cp -f --no-preserve=mode "$DXVK32/dxgi.dll" "$DXVK32/d3d11.dll" "$DXVK32/d3d10core.dll" "$SYSWOW/"
fi

# Controllers: games see a pad only if it is an XInput (Xbox-style) gamepad. Wine's SDL backend presents every
# controller SDL knows that way, but takes Sony (054C: DualShock 4, DualSense) and Nintendo (057E: Switch Pro,
# Joy-Con) pads through raw hidraw instead, where they stay plain HID devices. Send them through SDL too, unless the
# prefix already says otherwise (set Hidraw to 1 there to get the raw device back).
for vid in 054C 057E; do
    key="HKLM\\System\\CurrentControlSet\\Services\\WineBus\\Devices\\$vid"
    wine reg query "$key" /v Hidraw >/dev/null 2>&1 || wine reg add "$key" /v Hidraw /t REG_DWORD /d 0 /f >/dev/null 2>&1 ||
        echo "warning: could not set up $vid controllers (WineBus\\Devices\\$vid)" >&2
done

# Before 11.23-uwp10 every package family name of another publisher than Microsoft ended in thirteen zeros; it now has
# the publisher id Windows makes, so saves made until then (or copied from a Windows install) are found. Move them.
FAMILY="$(python3 -I "$REPO/scripts/uwptool.py" family "$PKG_DIR")"
FAMILIES_DIR="$PREFIX/drive_c/users/$(prefix_user)/AppData/Local/Packages"
OLD_FAMILY="${FAMILY%_*}_0000000000000"
if [ "$OLD_FAMILY" != "$FAMILY" ] && [ -e "$FAMILIES_DIR/$OLD_FAMILY" ]; then
    if [ -L "$FAMILIES_DIR/$OLD_FAMILY" ]; then
        rm "$FAMILIES_DIR/$OLD_FAMILY"      # a version slot's link: made again below under the new name
    elif [ ! -e "$FAMILIES_DIR/$FAMILY" ]; then
        mv "$FAMILIES_DIR/$OLD_FAMILY" "$FAMILIES_DIR/$FAMILY"
        info "Moved its saves and settings from $OLD_FAMILY to $FAMILY"
    else
        echo "warning: both $OLD_FAMILY and $FAMILY exist in $FAMILIES_DIR: the app uses $FAMILY; move saves over by hand" >&2
    fi
fi

# Version slots: the app's saves folder becomes a link to the slot's data folder, so each version has its own
OLD_SRC="" OLD_SLOT=""
if [ -f "$SOURCES/$PKG_NAME.source" ]; then
    OLD_SRC="$(sed -n 1p "$SOURCES/$PKG_NAME.source")" OLD_SLOT="$(sed -n 4p "$SOURCES/$PKG_NAME.source")"
fi
[ -z "$SLOT" ] && SLOT="$OLD_SLOT"
if [ -n "$SLOT" ]; then
    FAMILY="$(python3 -I "$REPO/scripts/uwptool.py" family "$PKG_DIR")"
    PKG_DATA="$PREFIX/drive_c/users/$(prefix_user)/AppData/Local/Packages/$FAMILY"
    if [ -z "$OLD_SLOT" ] && [ -n "$OLD_SRC" ]; then
        # the first version kept apart: the one set up until now becomes a slot of its own, named after its version,
        # and keeps the saves made so far
        keep="default"
        [ -f "$OLD_SRC/AppxManifest.xml" ] && keep="$(python3 -I "$REPO/scripts/uwptool.py" version "$OLD_SRC")"
        if [ "$keep" != "$SLOT" ]; then
            mkdir -p "$VERSIONS/$PKG_NAME/$keep"
            src="$OLD_SRC"
            if [ "$src" = "$PACKAGES/$PKG_NAME" ] && [ -d "$src" ]; then
                # unpacked from a package file: move it with its slot, so a later package file can't replace it
                [ -e "$VERSIONS/$PKG_NAME/$keep/$PKG_NAME" ] || mv "$src" "$VERSIONS/$PKG_NAME/$keep/$PKG_NAME"
                src="$VERSIONS/$PKG_NAME/$keep/$PKG_NAME"
            fi
            printf '%s\n' "$src" > "$VERSIONS/$PKG_NAME/$keep/source"
            info "Kept the version set up until now as the data slot $keep"
        fi
        if [ -d "$PKG_DATA" ] && [ ! -L "$PKG_DATA" ]; then
            [ -e "$VERSIONS/$PKG_NAME/$keep/data" ] && die "both $PKG_DATA and $VERSIONS/$PKG_NAME/$keep/data exist: move one aside"
            mkdir -p "$VERSIONS/$PKG_NAME/$keep"
            mv "$PKG_DATA" "$VERSIONS/$PKG_NAME/$keep/data"
            info "Moved its saves and settings to $VERSIONS/$PKG_NAME/$keep/data"
        fi
        # its per-user settings go with it
        [ -f "$SOURCES/$PKG_NAME.env" ] && [ ! -e "$SOURCES/$PKG_NAME@$keep.env" ] && mv "$SOURCES/$PKG_NAME.env" "$SOURCES/$PKG_NAME@$keep.env"
    elif [ -d "$PKG_DATA" ] && [ ! -L "$PKG_DATA" ]; then
        # a saves folder made while the app wasn't linked (set up again by hand): it belongs to the slot in use
        if [ -e "$VERSIONS/$PKG_NAME/$OLD_SLOT/data" ]; then
            die "$PKG_DATA is a folder, not a link to $VERSIONS/$PKG_NAME/$OLD_SLOT/data: move one aside"
        fi
        mkdir -p "$VERSIONS/$PKG_NAME/$OLD_SLOT"
        mv "$PKG_DATA" "$VERSIONS/$PKG_NAME/$OLD_SLOT/data"
    fi
    mkdir -p "$VERSIONS/$PKG_NAME/$SLOT/data" "$(dirname "$PKG_DATA")"
    [ -L "$PKG_DATA" ] && rm "$PKG_DATA"
    ln -s "$VERSIONS/$PKG_NAME/$SLOT/data" "$PKG_DATA"
    printf '%s\n' "$PKG_DIR" > "$VERSIONS/$PKG_NAME/$SLOT/source"
    info "Data slot $SLOT: saves and settings in $VERSIONS/$PKG_NAME/$SLOT/data"
fi

APP="$PREFIX/drive_c/$APPS_DIR_NAME/$PKG_NAME"
info "Linking the package into C:\\$APPS_DIR_NAME\\$PKG_NAME"
mkdir -p "$APP"
find "$APP" -maxdepth 1 -type f -iname '*_app.dll' -delete   # the VC++ runtime an earlier version copied in
python3 -I "$REPO/scripts/uwptool.py" link-package "$PKG_DIR" "$APP" | sed 's/^/  /'
# frameworks it needs that the store lacks, from Microsoft's public downloads
if [ "$DOWNLOAD" = 1 ]; then
    while IFS=$'\t' read -r state name detail; do
        case "$state" in
            DOWNLOADED) info "Downloaded the framework package $name $detail" ;;
            FAILED) echo "warning: couldn't download the framework package $name: $detail" >&2 ;;
        esac
    done < <(python3 -I "$REPO/scripts/uwptool.py" download-frameworks "$PKG_DIR" "$FRAMEWORKS")
fi
# the frameworks it depends on, from the store
while IFS=$'\t' read -r state name version; do
    case "$state" in
        LINKED) info "Framework $name" ;;
        MISSING) case "$name" in
                     *) echo "warning: $PKG_NAME needs the framework package $name (version $version or later), which isn't" \
                             "imported: copy it from C:\\Program Files\\WindowsApps on a Windows PC and pass it with" \
                             "--frameworks (see README)" >&2 ;;
                 esac
                 ;;
    esac
done < <(python3 -I "$REPO/scripts/uwptool.py" link-frameworks "$PKG_DIR" "$FRAMEWORKS" "$APP")
# an IL-only .NET app runs on CoreCLR: the runtime and the WinRT metadata (see run-app.sh, which checks them each start)
CLR_ARCH="$(python3 -I "$REPO/scripts/uwptool.py" clr-arch "$PKG_DIR" || true)"
if [ -n "$CLR_ARCH" ] && [ "$DOWNLOAD" = 1 ]; then
    info "$PKG_NAME is a .NET app for the Windows Runtime ($CLR_ARCH): it runs on Microsoft's .NET Core runtime"
    while IFS=$'\t' read -r state what detail; do
        case "$state" in
            INSTALLED) info "Installed $what $detail" ;;
            FAILED) echo "warning: could not install $what, which this app needs: $detail" >&2 ;;
        esac
    done < <(python3 -I "$REPO/scripts/uwptool.py" install-clr "$PREFIX/drive_c" "$FRAMEWORKS" "$CLR_ARCH")
fi
mkdir -p "$SOURCES"
printf '%s\n%s\n%s\n%s\n' "$PKG_DIR" "" "$OWN_PREFIX" "$SLOT" > "$SOURCES/$PKG_NAME.source"

info "Registering WinRT classes"
register_app "$PKG_NAME" "$PKG_DIR"
strip_timezone_mui || echo "warning: could not take the MUI names out of the time zones: some Unity (IL2CPP) apps may stay black" >&2

# A launcher: ~/.local/share/applications/wine-pogue-<package>.desktop (the menu) and a copy on the desktop, with the app's
# own icon. StartupWMClass is the name Wine gives the window (the lowercased executable, the X11 class and the Wayland
# app id), so the desktop puts the running window under the launcher's icon.
if [ "$SHORTCUT" = ask ]; then
    if [ -t 0 ] && [ -t 1 ]; then
        read -r -p "Add a launcher for this app to the applications menu and the desktop? [Y/n] " answer || answer=n
        case "${answer,,}" in n|no) SHORTCUT=no ;; *) SHORTCUT=yes ;; esac
    else
        SHORTCUT=no
    fi
fi
if [ "$SHORTCUT" = yes ]; then
    IFS=$'\t' read -r APP_TITLE APP_ICON < <(python3 -I "$REPO/scripts/uwptool.py" appinfo "$PKG_DIR")
    DESKTOP_DIR="$(xdg-user-dir DESKTOP 2>/dev/null || echo "$HOME/Desktop")"
    ID="wine-pogue-$PKG_NAME"
    mkdir -p "$APPLICATIONS" "$DATA/icons"
    ICON_LINE=""
    if [ -n "$APP_ICON" ]; then cp "$APP_ICON" "$DATA/icons/$PKG_NAME.png" && ICON_LINE="Icon=$DATA/icons/$PKG_NAME.png"; fi
    exe_name="${PKG_EXE//\\//}"; exe_name="${exe_name##*/}"
    # Exec: quoted per the desktop entry spec; settings that move the prefix or data are passed on
    quote() { local v="${1//\\/\\\\}"; v="${v//\"/\\\"}"; v="${v//\$/\\\$}"; v="${v//\`/\\\`}"; printf '"%s"' "$v"; }
    if [ -n "${UWP_LAUNCHER_EXEC:-}" ]; then
        # a front end that starts apps itself (Pogue: pogue --run): its command, then the package name
        EXEC="$UWP_LAUNCHER_EXEC $(quote "$PKG_NAME")"
    else
        EXEC="$(quote "$REPO/scripts/run-app.sh") $(quote "$PKG_NAME")"
    fi
    for var in UWP_PREFIX UWP_DATA_DIR UWP_LOGS UWP_BUILD_DIR; do
        [ -n "${!var:-}" ] && EXEC="env $var=$(quote "${!var}") ${EXEC#env }"
    done
    cat > "$APPLICATIONS/$ID.desktop" <<EOT
[Desktop Entry]
Type=Application
Name=$APP_TITLE
Comment=$APP_TITLE (UWP app, run with wine-pogue)
Exec=$EXEC
${ICON_LINE}
Terminal=false
Categories=Game;
StartupWMClass=${exe_name,,}
EOT
    chmod +x "$APPLICATIONS/$ID.desktop"
    command -v update-desktop-database >/dev/null && update-desktop-database "$APPLICATIONS" >/dev/null 2>&1 || true
    if [ -d "$DESKTOP_DIR" ]; then
        cp "$APPLICATIONS/$ID.desktop" "$DESKTOP_DIR/$ID.desktop"
        chmod +x "$DESKTOP_DIR/$ID.desktop"
        # GNOME only starts desktop launchers marked as trusted
        command -v gio >/dev/null && gio set "$DESKTOP_DIR/$ID.desktop" metadata::trusted true 2>/dev/null || true   # not every desktop keeps metadata
    fi
    info "Added a launcher for $APP_TITLE: $APPLICATIONS/$ID.desktop$([ -d "$DESKTOP_DIR" ] && echo " and $DESKTOP_DIR/$ID.desktop")"
fi
info "Done. Start it with scripts/run-app.sh $PKG_NAME$([ "$SHORTCUT" = yes ] && echo ", or from the launcher")"
