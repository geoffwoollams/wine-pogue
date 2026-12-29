#!/bin/bash
# What an app reaches with WINE_UWP_NET=remote, 64- and 32-bit, in a network made for it (net.sh) and a throwaway Wine
# prefix: the internet, but not this computer's other programs nor its networks, also with VPNs of both kinds, and beside
# apps of the prefix that reach other things. Exit status 0 means every check passed.
set -uo pipefail
source "$(dirname "$0")/../../scripts/common.sh"
HERE="$(cd "$(dirname "$0")" && pwd)"
if [ "${1:-}" != --in ]; then
    [ -x "$WINE_ROOT/bin/wine" ] || die "patched Wine not found in $WINE_ROOT"
    [ -f "$BUILD/tests/network/lan64.exe" ] || die "build the test first: tests/network/build.sh"
    TMP="$(mktemp -d)"
    trap 'cd /; rm -rf "${TMP:?}"' EXIT
    env -u DISPLAY -u WAYLAND_DISPLAY -u WINE_UWP_BLOCK_NET -u WINE_UWP_NET -u WINE_UWP_OFFLINE TMP="$TMP" DNS=1 "$HERE/net.sh" "$TMP/log" "$HERE/remote.sh" --in
    exit
fi
export WINEPREFIX="$TMP/prefix" PATH="$WINE_ROOT/bin:$PATH" WINEDEBUG="${WINEDEBUG:--all}" WINEDLLOVERRIDES="mscoree,mshtml=d;winemenubuilder.exe=d" WINE_NO_RUNTIME_DOWNLOADS=1
RC=0; other=
trap 'wineserver -k 2>/dev/null; [ -z "$other" ] || kill $other 2>/dev/null' EXIT
test() { local net="$1" bits="$2"; shift 2; [ "$net" = open ] && local -x WINE_UWP_NET= || local -x WINE_UWP_NET="$net"; timeout 180 wine "$BUILD/tests/network/lan$bits.exe" "$net" "$@"; }
vpn() { echo "$1:"; shift; for bits in 64 32; do test remote $bits routes "$@" || RC=1; done; }
# another program of this computer: has port 7100, and tries the app's 7300 again and again
python3 -I -c '
import socket,threading,time
def tcp():
    s=socket.socket(); s.setsockopt(1,2,1); s.bind(("",7100)); s.listen(50)
    while True: s.accept()[0].close()
threading.Thread(target=tcp,daemon=True).start()
u=socket.socket(socket.AF_INET,socket.SOCK_DGRAM); u.bind(("",7100))
while True:
    time.sleep(.5); u.sendto(b"foreign",("127.0.0.1",7300))
    try: socket.create_connection(("127.0.0.1",7300),1).close()
    except OSError: pass
' & other=$!
wineboot -i >/dev/null 2>&1; wineserver -w; : > "$TMP/log"
for bits in 64 32; do echo "the internet only, $bits-bit:"; test remote $bits || RC=1; done
grep NEAR "$TMP/log" && { echo "FAIL something was sent to the local network"; RC=1; }
grep -E '^ORDER' "$TMP/log" | sort | uniq -c
grep -q OUTSIDE "$TMP/log" && grep -q DNS "$TMP/log" || { echo "FAIL the far side saw nothing"; RC=1; }

ip route add 0.0.0.0/1 via 192.168.50.9; ip route add 128.0.0.0/1 via 192.168.50.9; ip -6 route add ::/1 via fd00:50::9; ip -6 route add 8000::/1 via fd00:50::9
vpn "a VPN to the internet, two halves" 203.0.113.5 2001:db8:1::9 not 192.168.50.9 26.9.9.9 25.9.9.9 100.64.7.7 2001:db8:77::9
ip route del 0.0.0.0/1; ip route del 128.0.0.0/1; ip -6 route del ::/1; ip -6 route del 8000::/1
for v in -4 -6; do ip $v rule add not fwmark 51820 table 51820; ip $v rule add table main suppress_prefixlength 0; done
ip route add default via 192.168.50.9 table 51820; ip -6 route add default via fd00:50::9 table 51820; ip route del default; ip -6 route del default
vpn "a VPN to the internet, by a rule" 203.0.113.5 2001:db8:1::9 not 192.168.50.9 26.9.9.9 25.9.9.9 100.64.7.7 2001:db8:77::9
for v in -4 -6; do ip $v rule del table 51820; ip $v rule del table main suppress_prefixlength 0; done
vpn "no internet" not 203.0.113.5 2001:db8:1::9
ip route add default via 192.168.50.9; ip -6 route add default via fd00:50::9
ip rule add pref 5270 table 52; ip route add 100.64.7.7/32 via 192.168.50.9 table 52; ip route add 203.0.113.5/32 via 192.168.50.9 table 52
vpn "a VPN that links computers, in a table of its own" not 100.64.7.7 203.0.113.5 192.168.50.9
ip rule del table 52
vpn "without it" 203.0.113.5

echo "with other apps at once:"
WINE_UWP_NET_FAIL_MS=0
test lan 64 one & a=$!; test open 32 one & b=$!; test remote 64 one || RC=1; wait $a || RC=1; wait $b || RC=1
test open 64 listen 6000 & a=$!; sleep 2; test remote 64 port 0 || RC=1; test lan 32 port 1 || RC=1; test open 32 port 1 || RC=1; wait $a
test remote 64 listen 6000 & a=$!; sleep 2; test remote 32 port 1 || RC=1; wait $a
[ $RC = 0 ] && echo "all passed"
exit $RC
