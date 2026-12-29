#!/bin/bash
# Runs a command in a network of its own, with nothing of the real one in it: this computer is 192.168.50.2 in a LAN, and in
# networks as VPNs have them. The far side (peer.py) answers on addresses of these (192.168.50.9, 25.9.9.9, 100.64.7.7, ...)
# and as an internet (203.0.113.5, 2001:db8:1::9), and writes what was sent to that into LOG.
# Names: lan.test, outside.test, and mixed.test, which has an address in both.
# usage: net.sh LOG COMMAND...    (MEDIA: a film the far side gives out as anything.mp4;
#                                  DNS=1: the far side is a name server too, and does what is asked of it on port 7001;
#                                  networks as a VPN that links computers has them: 26.0.0.0/8 and 2001:db8:77::/48;
#                                  ATTACH=1: after 7 seconds 26.1.2.3/8 is there too, for 3 seconds)
if [ "${1:-}" != --in ]; then
    [ $# -ge 2 ] || { echo "usage: $0 LOG COMMAND..." >&2; exit 2; }
    exec unshare --map-current-user --keep-caps -n -m "$0" --in "$@"
fi
HERE="$(cd "$(dirname "$0")" && pwd)"; LOG="$2"; shift 2
own=$(mktemp -d) far=
trap '[ -z "$far" ] || kill $far; rm -rf "$own"' EXIT
printf '%s\n' '127.0.0.1 localhost' '::1 localhost' '203.0.113.5 outside.test' '192.168.50.9 lan.test' '203.0.113.5 mixed.test' '192.168.50.9 mixed.test' > "$own/hosts"
echo 'nameserver 192.168.50.9' > "$own/resolv.conf"   # which doesn't answer, but its questions are in LOG
mount --bind "$own/hosts" /etc/hosts && mount --bind "$own/resolv.conf" /etc/resolv.conf && ip link set lo up || exit 125
echo "$(id -g) $(id -g)" > /proc/sys/net/ipv4/ping_group_range
mkfifo "$own/go"; : > "$LOG"
unshare -n bash -c 'read < "$1/go"; ip link set lo up; ip link set far up
    all4="192.168.50.9/24 25.9.9.9/8 100.64.7.7/10 203.0.113.5/32 ${DNS:+26.9.9.9/32 192.168.50.10/24}"
    for a in $all4; do ip addr add $a dev far; done
    all6="fd00:50::9/64 2001:db8:50::9/64 2001:db8:1::9/128 ${DNS:+2001:db8:77::9/128}"
    for a in $all6; do ip addr add $a dev far nodad; done
    ip route add default via 192.168.50.2; ip -6 route add default via fd00:50::2
    exec python3 -I "$2/peer.py" "$3" "$4" "$(printf "%s " $all4 $all6 | sed "s,/[0-9]*,,g")"' _ "$own" "$HERE" "$LOG" "${MEDIA:-}" & far=$!
for i in {1..50}; do [ "$(readlink /proc/$far/ns/net)" != "$(readlink /proc/self/ns/net)" ] && break; sleep 0.1; done
ip link add near type veth peer name far netns $far || exit 125
for a in 192.168.50.2/24 25.1.2.3/8; do ip addr add $a brd + dev near; done
for a in fd00:50::2/64 2001:db8:50::2/64; do ip addr add $a dev near nodad; done
ip link set near up; ip route add default via 192.168.50.9; ip -6 route add default via fd00:50::9
if [ -n "${DNS:-}" ]; then ip route add 26.0.0.0/8 via 192.168.50.9; ip -6 route add 2001:db8:77::/48 via fd00:50::9; fi
echo > "$own/go"
for i in {1..50}; do grep -q ready "$LOG" && break; sleep 0.1; done
[ -z "${ATTACH:-}" ] || (sleep 7; ip addr add 26.1.2.3/8 dev near; sleep 3; ip addr del 26.1.2.3/8 dev near) &
"$@"
