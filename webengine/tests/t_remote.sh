#!/bin/bash
# A web page in an app with WINE_UWP_NET=remote: the app is asked about each address, so it has the internet and the app's own server on this
# computer, but not the network's pages nor other programs'; in tests/network's network
H="$(cd "$(dirname "$0")" && pwd)"; R="$H/../.."; source "$R/scripts/common.sh" >/dev/null
if [ "$1" != --in ]; then
  bash "$H/programs.sh" wc || exit; [ -f "$BUILD/tests/network/lan64.exe" ] || "$R/tests/network/build.sh" >/dev/null 2>&1 || exit 77
  DNS=1 exec "$R/tests/network/net.sh" "$WEB_TEST_DIR/log" "$H/t_remote.sh" --in
fi
export WINE_UWP_BLOCK_NET=; source "$H/wine.sh"
pages() { # NET, then each address and whether it loads: shown or refused
  local net=$1 want= urls=(); shift; while [ $# -gt 0 ]; do urls+=("$1"); want+="$1 $2"$'\n'; shift 2; done
  WINE_UWP_NET=$net timeout -k 3 60 "$WEB_TEST_WINE/bin/wine" wc-$a.exe n "${urls[@]}" 2>/dev/null | tr -d '\r' | grep -E ' (shown|refused)$' > out.txt
  diff <(printf %s "$want") out.txt || { echo "FAIL $a, ${net:-open}"; bad=1; }; }
app() { WINE_UWP_NET=$1 "$WEB_TEST_WINE/bin/wine" "$BUILD/tests/network/lan64.exe" "${1:-open}" listen 200000 >/dev/null & app=$!; sleep 3; }
gone() { kill $app; wait $app 2>/dev/null; }
O=http://outside.test:8000/ L=http://lan.test:8000/ N=http://192.168.50.9:8000/ H1=http://127.0.0.1:7400/ H2=http://localhost:7400/
for a in x86_64 i686; do
  app remote; pages remote $O shown $L refused $N refused $H1 shown $H2 shown; pages lan $O refused $L shown; gone
  app ""; pages remote $H1 refused $H2 refused $O shown; pages lan $H1 shown; gone
done
# an HTML application's page, by what the far side saw of it
export WINEDLLOVERRIDES="mscoree=d;winedbg.exe=d"; cp "$H/mshtml/pictures.hta" "$WINEPREFIX/drive_c/"
pictures() { # NET, whether the outside and the network are reached
  sleep 2; : > log; WINE_UWP_NET=$1 timeout -k 3 60 "$WEB_TEST_WINE/bin/wine" 'C:\windows\'$dir'\mshta.exe' 'C:\pictures.hta' 2>/dev/null || { echo "FAIL $dir, ${1:-open}: ended with $?"; bad=1; }
  sleep 1; local got="$(grep -c 'OUTSIDE v4 proto 6' log | sed 's/^[1-9].*/1/')$(grep -c 'NEAR .* proto 6' log | sed 's/^[1-9].*/1/')"
  [ "$got" = "$2" ] || { echo "FAIL $dir, ${1:-open}: $got, not $2"; bad=1; }; }
for dir in system32 syswow64; do pictures "" 11; pictures lan 01; pictures remote 10; done
[ $bad = 0 ] && echo "all passed"; exit $bad
