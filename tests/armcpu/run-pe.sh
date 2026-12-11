#!/bin/bash
# run-pe.sh: builds the ARM test package (tests/armcpu/package: armtest.exe from mkarmexe.py, an ARM Windows program
# of our own) and runs it, as its manifest says, on the ARM JIT (armpe.c + jitrun.cpp) with the ARM Visual C++
# 2013 runtime from its framework dependency, Microsoft.VCLibs.120.00 for ARM (ARM_VCLIBS: that framework's .appx).
# Prints the program's line and the JIT's speed (JIT_CYCLES=1 counts instructions); exit status 0 when every check passed.
set -euo pipefail
HERE=$(cd "$(dirname "$0")" && pwd); REPO=$(cd "$HERE/../.." && pwd); OUT=$REPO/build/armcpu
ARM_VCLIBS=${ARM_VCLIBS:-"$HOME/Games/UWP/Despicable Me Minion Rush/Dependencies/Microsoft.VCLibs.120.00_12.0.21005.1_arm__8wekyb3d8bbwe.Appx"}
[ -f "$ARM_VCLIBS" ] || { echo "run-pe.sh: set ARM_VCLIBS to Microsoft.VCLibs.120.00 for ARM (.appx)" >&2; exit 2; }
mkdir -p "$OUT/pkg" "$OUT/framework"
[ -x "$OUT/armpe" ] && [ "$OUT/armpe" -nt "$HERE/armpe.c" ] || "$HERE/run.sh" --runs 0 >/dev/null   # builds armpe on the JIT
python3 -I "$HERE/mkarmexe.py" "$OUT/pkg/armtest.exe" >/dev/null
cp "$HERE/package/AppxManifest.xml" "$OUT/pkg/"
(cd "$OUT/pkg" && rm -f ../ArmCpuTest.appx && python3 -I -m zipfile -c ../ArmCpuTest.appx AppxManifest.xml armtest.exe)
# what the package says: its executable, an ARM package, the framework it needs
read -r arch exe < <(python3 -I - "$OUT/pkg/AppxManifest.xml" <<'PY'
import sys, xml.etree.ElementTree as ET
r = ET.parse(sys.argv[1]).getroot(); ns = {'m': r.tag[1:].split('}')[0]}
print(r.find('m:Identity', ns).get('ProcessorArchitecture'), r.find('m:Applications/m:Application', ns).get('Executable'))
PY
)
[ "$arch" = arm ] || { echo "run-pe.sh: not an ARM package" >&2; exit 1; }
python3 -I -m zipfile -e "$ARM_VCLIBS" "$OUT/framework"
echo "==> $exe (ARM) with the ARM msvcr120_app.dll of Microsoft.VCLibs.120.00"
"$OUT/armpe" -t "$OUT/pkg/$exe" "$OUT/framework/msvcr120_app.dll" 2>&1 | tee "$OUT/run-pe.out"
grep -q "^initterm 42, qsort 20000 values, 0 out of order, 148933 primes below 2000000 (7.447%)" "$OUT/run-pe.out" &&
    grep -q "ExitProcess(0)" "$OUT/run-pe.out" && echo "==> all checks passed" || { echo "==> FAILED"; exit 1; }
