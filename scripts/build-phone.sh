#!/bin/bash
# Builds wine-pogue's Windows Phone 7 / 8.0 runtime for Silverlight and XNA apps (.xap) from phone/: our own
# Microsoft.Xna.Framework (with the other XNA assembly names as type-forwarding facades) and the host that starts an
# app, WinePogue.XapHost.exe (copied beside each app by uwptool.py). It runs on the .NET Core 3.1 runtime wine-pogue
# installs for IL-only Store apps; mscoree adds share/wine/phone to its trusted assemblies for the host.
# Needs the .NET SDK (dotnet, for its C# compiler). Output: $WINE_ROOT/share/wine/phone (or the folder given).
# Usage: scripts/build-phone.sh [DEST]
set -euo pipefail
source "$(dirname "$0")/common.sh"
DEST="${1:-$WINE_ROOT/share/wine/phone}"
CLR="$BUILD/clr" OUT="$BUILD/phone/out"
python3 -I - "$REPO/scripts" "$CLR/store" <<'PY' >/dev/null || die "could not download the .NET Core runtime or the WinRT metadata"
import sys
sys.path.insert(0, sys.argv[1])
import uwptool
for key in ("Microsoft.NETCore.App/x64", "WinMetadata/any"):
    print(uwptool.fetch_clr(key, sys.argv[2]))
PY
mkdir -p "$CLR/ref" "$CLR/refasm" "$OUT"
for p in "$CLR"/store/clr/*.nupkg; do
    [ -f "$CLR/ref/$(basename "$p").done" ] && continue
    unzip -qo "$p" 'runtimes/win-x64/*' 'ref/netstandard2.0/*' -d "$CLR/ref" 2>/dev/null || true; touch "$CLR/ref/$(basename "$p").done"
done
LIB="$CLR/ref/runtimes/win-x64/lib/netcoreapp3.1" NATIVE="$CLR/ref/runtimes/win-x64/native" WINMD="$CLR/ref/ref/netstandard2.0"
CSC="$(ls -d /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll "$HOME"/.dotnet/sdk/*/Roslyn/bincore/csc.dll 2>/dev/null | tail -1 || true)"
[ -n "$CSC" ] || die "the .NET SDK (dotnet, for its C# compiler) is needed"
CECIL="$(ls "$HOME"/.nuget/packages/microsoft.net.illink.tasks/*/tools/net8.0/Mono.Cecil.dll 2>/dev/null | tail -1 || true)"
[ -n "$CECIL" ] || die "Mono.Cecil not found (it comes with the .NET SDK's ILLink tasks package in ~/.nuget/packages)"
# the WinRT reference fixer tests/clr uses: System.Runtime.WindowsRuntime refers to the SDK's union Windows.winmd
if [ ! -f "$CLR/winrefs-tool/winrefs.dll" ]; then
    CECIL="$CECIL" dotnet build "$REPO/tests/clr/winrefs" -nologo -v q -o "$CLR/winrefs-tool" \
        -p:BaseIntermediateOutputPath="$CLR/winrefs-obj/" >/dev/null
fi
dotnet "$CLR/winrefs-tool/winrefs.dll" "$CLR/refasm" "$WINMD"/*.winmd -- \
    "$LIB/System.Runtime.WindowsRuntime.dll" "$LIB/System.Runtime.WindowsRuntime.UI.Xaml.dll" >/dev/null
refs=()
for f in "$LIB"/*.dll "$NATIVE/System.Private.CoreLib.dll" "$WINMD"/*.winmd; do
    case "$f" in */System.Runtime.WindowsRuntime.dll|*/System.Runtime.WindowsRuntime.UI.Xaml.dll) f="$CLR/refasm/$(basename "$f")";; esac
    refs+=("-r:$f")
done
P="$REPO/phone"
# phoneapi: the developer tool that writes each assembly's Stubs.g.cs (PHONE_STUBS=1, needs the reference set below)
if [ ! -f "$BUILD/phone/phoneapi/phoneapi.dll" ] || [ -n "$(find "$P/tools/phoneapi" -newer "$BUILD/phone/phoneapi/phoneapi.dll" -name '*.cs')" ]; then
    CECIL="$CECIL" dotnet build "$P/tools/phoneapi" -nologo -v q -o "$BUILD/phone/phoneapi" \
        -p:BaseIntermediateOutputPath="$BUILD/phone/phoneapi-obj/" > "$BUILD/phone/phoneapi.log" 2>&1 \
        || { grep error "$BUILD/phone/phoneapi.log" >&2; die "could not build phoneapi"; }
fi
PHONEAPI="$BUILD/phone/phoneapi/phoneapi.dll"
# the Windows Phone 8.0 assemblies the stubs are written from (names and signatures only; never shipped)
REAL="${PHONE_REFERENCE:-$BUILD/phone-sdk/wp80-emulator/system/Windows/System32}"
real() { local a; for a; do [ -f "$REAL/$a.ni.dll" ] && echo "$REAL/$a.ni.dll" || { [ -f "$REAL/$a.dll" ] && echo "$REAL/$a.dll"; }; done; }

compile() {   # compile OUT KEYNAME VERSION [csc args...]: delay-signed with the public key of the assembly it stands in for
    local out="$1" key="$2" ver="$3"; shift 3
    local k=() v=()
    [ -n "$key" ] && k=(-delaysign+ -keyfile:"$P/keys/$key.pub")
    if [ -n "$ver" ]; then
        echo "[assembly: System.Reflection.AssemblyVersion(\"$ver\")] [assembly: System.Reflection.AssemblyFileVersion(\"$ver\")]" > "$OUT/$(basename "$out").version.cs"
        v=("$OUT/$(basename "$out").version.cs")
    fi
    dotnet "$CSC" -nologo -noconfig -nostdlib -unsafe+ -optimize+ -deterministic -langversion:latest \
        -nowarn:1701,1702,CS8981,CS0436,CS0108,CS0114 -platform:anycpu "${k[@]}" -out:"$out" "${refs[@]}" "$@" "${v[@]}"
}

build_asm() {   # build_asm NAME VERSION DIR "EXTRA CSC ARGS" REAL-ASSEMBLY...: one phone runtime assembly
    local name="$1" ver="$2" dir="$3" extra="$4"; shift 4
    local out="$OUT/$name.dll" stubs="$P/$dir/Stubs.g.cs" log="$OUT/$name.log" n
    local srcs=($(find "$P/$dir" -name '*.cs' ! -name Stubs.g.cs | sort) "$P/common/Stub.cs")
    if [ "${PHONE_STUBS:-}" = 1 ] && [ ! -f "$stubs" ] && [ $# -gt 0 ]; then   # first time: everything, then less what we wrote
        dotnet "$PHONEAPI" stubs "$stubs" - "$LIB:$NATIVE:$WINMD" "$OUT" $(real "$@") || die "could not write the stubs of $name"
    fi
    [ -f "$stubs" ] && srcs+=("$stubs")
    # PHONE_STUBS=1: a member now written by hand is taken out of the stubs (the compiler names its stub's line), and
    # the stubs are written again for what is still missing
    for n in 1 2 3 4 5 6 7 8; do
        if compile "$out" "$name" "$ver" -target:library $extra "${srcs[@]}" > "$log" 2>&1; then break; fi
        if [ "${PHONE_STUBS:-}" != 1 ] || ! python3 -I "$P/tools/stubfix.py" "$log" "$stubs"; then
            grep -E 'error' "$log" | head -40 >&2; die "could not compile $name.dll (all errors in $log)"
        fi
    done
    if [ "${PHONE_STUBS:-}" = 1 ] && [ $# -gt 0 ]; then
        dotnet "$PHONEAPI" stubs "$stubs" "$out" "$LIB:$NATIVE:$WINMD" "$OUT" $(real "$@") || die "could not write the stubs of $name"
        [ -f "$stubs" ] && case " ${srcs[*]} " in *" $stubs "*) ;; *) srcs+=("$stubs");; esac
        compile "$out" "$name" "$ver" -target:library $extra "${srcs[@]}" > "$log" 2>&1 \
            || { grep -E 'error' "$log" | head -40 >&2; die "could not compile $name.dll with its new stubs (all errors in $log)"; }
    fi
    dotnet "$CLR/winrefs-tool/winrefs.dll" --windows "$out" >/dev/null
    info "  $name.dll"
}

info "Compiling the phone runtime"
build_asm System.Windows 2.0.6.0 windows "" System.Windows
XNA_ALL="Microsoft.Xna.Framework Microsoft.Xna.Framework.Game Microsoft.Xna.Framework.Graphics Microsoft.Xna.Framework.Input.Touch
    Microsoft.Xna.Framework.GamerServices Microsoft.Xna.Framework.Avatar Microsoft.Xna.Framework.Interop
    Microsoft.Xna.Framework.GamerServicesExtensions Microsoft.Xna.Framework.AvatarExtensions Microsoft.Xna.Framework.MediaLibraryExtensions"
build_asm Microsoft.Xna.Framework 4.0.0.0 xna "-r:$OUT/System.Windows.dll" $XNA_ALL
build_asm System.Device 2.0.5.0 device "" System.Device
build_asm Microsoft.Phone 8.0.0.0 phone "-r:$OUT/System.Windows.dll -r:$OUT/Microsoft.Xna.Framework.dll -r:$OUT/System.Device.dll" Microsoft.Phone
build_asm Microsoft.Devices.Sensors 8.0.0.0 sensors "-r:$OUT/System.Windows.dll -r:$OUT/Microsoft.Xna.Framework.dll -r:$OUT/Microsoft.Phone.dll -r:$OUT/System.Device.dll" Microsoft.Devices.Sensors
# Windows Phone 7's ComBridge, for apps with Windows CE native code (coredll.dll loads it)
build_asm Microsoft.Phone.InteropServices 7.0.0.0 interop ""
# XNA's other assemblies: their types live in Microsoft.Xna.Framework.dll, forwarded there
dotnet "$PHONEAPI" types "$OUT/Microsoft.Xna.Framework.dll" | sort > "$OUT/have.types"
for n in $XNA_ALL; do
    [ "$n" = Microsoft.Xna.Framework ] && continue
    f="$P/facades/$n.types" src="$OUT/$n.facade.cs"
    [ -f "$f" ] || { [ -n "$(real "$n")" ] && dotnet "$PHONEAPI" types "$(real "$n")" > "$f"; }
    grep -v '^#' "$f" | grep . | sort > "$OUT/$n.want"
    missing=$(comm -23 "$OUT/$n.want" "$OUT/have.types")
    [ -z "$missing" ] || die "$n: types missing from Microsoft.Xna.Framework.dll: $missing"
    { echo "using System.Runtime.CompilerServices;"
      while read -r t; do
          case "$t" in *'`'*) a="${t##*\`}"; t="${t%\`*}<$(printf '%*s' $((a - 1)) '' | tr ' ' ',')>";; esac
          echo "[assembly: TypeForwardedTo(typeof($t))]"
      done < "$OUT/$n.want"; } > "$src"
    compile "$OUT/$n.dll" "$n" 4.0.0.0 -target:library -r:"$OUT/Microsoft.Xna.Framework.dll" "$src" > "$OUT/$n.log" 2>&1 \
        || { cat "$OUT/$n.log" >&2; die "could not compile $n.dll"; }
done
info "Compiling the app host (a windowed program: a console one would open a console window beside the game)"
compile "$OUT/WinePogue.XapHost.exe" "" "" -target:winexe $(for a in System.Windows Microsoft.Xna.Framework Microsoft.Phone; do echo "-r:$OUT/$a.dll"; done) \
    $(find "$P/host" -name '*.cs' | sort) > "$OUT/host.log" 2>&1 || { grep error "$OUT/host.log" >&2; die "could not compile the host"; }
dotnet "$CLR/winrefs-tool/winrefs.dll" --windows "$OUT/WinePogue.XapHost.exe" >/dev/null
# the game runs on the main thread, whose stack is the exe's: 1 MB, as on the phone, overflows in games that recurse
# deeply (PAC-MAN, Earthworm Jim), as x64 code needs more stack than the phone's ARM code did. 16 MB, as Windows gives
# a .NET Framework game's own threads at most
python3 -I - "$OUT/WinePogue.XapHost.exe" <<'PY'
import struct, sys
p = sys.argv[1]; b = bytearray(open(p, "rb").read())
o = struct.unpack_from("<I", b, 0x3c)[0] + 24
fmt = "<I" if struct.unpack_from("<H", b, o)[0] == 0x10b else "<Q"
struct.pack_into(fmt, b, o + 72, 16 << 20)
open(p, "wb").write(b)
PY
mkdir -p "$DEST"
rm -f "$DEST"/*.dll "$DEST"/*.exe
cp "$OUT"/*.dll "$OUT"/WinePogue.XapHost.exe "$DEST/"
info "Phone runtime in $DEST"
