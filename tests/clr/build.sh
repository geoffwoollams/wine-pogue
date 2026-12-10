#!/bin/bash
# Compiles the IL-only WinRT test apps (what Windows 8.1 / Windows Phone 8.1 / non-.NET Native UWP C# apps are) with the
# .NET SDK's C# compiler against .NET Core 3.1 and the Windows SDK's WinRT metadata: the packages uwptool.py install-clr
# installs for players (CLR_DOWNLOADS), fetched into build/clr. Needs the .NET SDK (dotnet).
# Output: build/tests/clr/*.exe
set -euo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
CLR="$BUILD/clr"
# the packages players get, checked against their pinned checksums, unpacked for compiling
python3 -I - "$REPO/scripts" "$CLR/store" <<'PY' >/dev/null || die "could not download the .NET Core runtime or the WinRT metadata"
import sys
sys.path.insert(0, sys.argv[1])
import uwptool
for key in ("Microsoft.NETCore.App/x64", "WinMetadata/any"):
    print(uwptool.fetch_clr(key, sys.argv[2]))
PY
mkdir -p "$CLR/ref"
for p in "$CLR"/store/clr/*.nupkg; do
    [ -f "$CLR/ref/$(basename "$p").done" ] && continue
    unzip -qo "$p" 'runtimes/win-x64/*' 'ref/netstandard2.0/*' -d "$CLR/ref" 2>/dev/null || true; touch "$CLR/ref/$(basename "$p").done"
done
LIB="$CLR/ref/runtimes/win-x64/lib/netcoreapp3.1" NATIVE="$CLR/ref/runtimes/win-x64/native"
WINMD="$CLR/ref/ref/netstandard2.0"
CSC="$(ls -d /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll "$HOME"/.dotnet/sdk/*/Roslyn/bincore/csc.dll 2>/dev/null | tail -1 || true)"
[ -n "$CSC" ] || die "the .NET SDK (dotnet, for its C# compiler) is needed"
mkdir -p "$BUILD/tests/clr" "$CLR/refasm"
# System.Runtime.WindowsRuntime(.UI.Xaml) refer to the SDK's union Windows.winmd; point them at the contract files
CECIL="$(ls "$HOME"/.nuget/packages/microsoft.net.illink.tasks/*/tools/net8.0/Mono.Cecil.dll 2>/dev/null | tail -1 || true)"
[ -n "$CECIL" ] || die "Mono.Cecil not found (it comes with the .NET SDK's ILLink tasks package in ~/.nuget/packages)"
CECIL="$CECIL" dotnet build "$REPO/tests/clr/winrefs" -nologo -v q -o "$CLR/winrefs-tool" \
    -p:BaseIntermediateOutputPath="$CLR/winrefs-obj/" >/dev/null
dotnet "$CLR/winrefs-tool/winrefs.dll" "$CLR/refasm" "$WINMD"/*.winmd -- \
    "$LIB/System.Runtime.WindowsRuntime.dll" "$LIB/System.Runtime.WindowsRuntime.UI.Xaml.dll" >/dev/null
refs=()
for f in "$LIB"/*.dll "$NATIVE/System.Private.CoreLib.dll" "$WINMD"/*.winmd; do
    case "$f" in */System.Runtime.WindowsRuntime.dll|*/System.Runtime.WindowsRuntime.UI.Xaml.dll) f="$CLR/refasm/$(basename "$f")";; esac
    refs+=("-r:$f")
done
# each app twice: Any CPU (runs as 64-bit) and Any CPU preferring 32-bit (the Windows 8.x default: runs as 32-bit)
# phoneapp also refers to Wine's own Windows Phone metadata (windows.phone.winmd, installed in each prefix's WinMetaData;
# its references pointed at the contract files like the ones above)
for t in winrtcore xamlapp phoneapp mobileapp audiograph; do
    extra=()
    if [ $t = phoneapp ] || [ $t = mobileapp ]; then
        dotnet "$CLR/winrefs-tool/winrefs.dll" "$CLR/refasm" "$WINMD"/*.winmd -- "$WINE_ROOT/share/wine/winmd/windows.phone.winmd" >/dev/null
        extra=("-r:$CLR/refasm/windows.phone.winmd")
    fi
    for platform in anycpu:$t anycpu32bitpreferred:${t}32; do
        dotnet "$CSC" -nologo -noconfig -nostdlib -platform:"${platform%%:*}" -target:exe \
            -out:"$BUILD/tests/clr/${platform#*:}.exe" "${refs[@]}" "${extra[@]}" "$REPO/tests/clr/$t.cs"
        dotnet "$CLR/winrefs-tool/winrefs.dll" --windows "$BUILD/tests/clr/${platform#*:}.exe" >/dev/null
    done
    # the phone app built for ARM, as most Windows Phone 8.1 apps were (tests/clr/packagearm)
    if [ $t = phoneapp ]; then
        dotnet "$CSC" -nologo -noconfig -nostdlib -platform:arm -target:exe -out:"$BUILD/tests/clr/phoneapparm.exe" \
            "${refs[@]}" "${extra[@]}" "$REPO/tests/clr/$t.cs"
        dotnet "$CLR/winrefs-tool/winrefs.dll" --windows "$BUILD/tests/clr/phoneapparm.exe" >/dev/null
    fi
done
info "test apps in $BUILD/tests/clr"
