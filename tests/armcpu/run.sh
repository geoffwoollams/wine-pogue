#!/bin/sh
# Builds the ARM (Thumb-2 + VFP) interpreter's test runner and compares it with a user-mode ARM emulator on random
# test programs: run.sh [difftest.py options], e.g. run.sh --runs 20 --cases 5000
set -e
here=$(cd "$(dirname "$0")" && pwd)
out="$here/../../build/armcpu"
mkdir -p "$out"
gcc -O2 -frounding-math -Wall -o "$out/armrun" "$here/armrun.c" "$here/armcpu.c" -lm
exec python3 -I "$here/difftest.py" --armrun "$out/armrun" "$@"
