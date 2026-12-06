#!/bin/sh
# convert for buildimage: a vector frame cropped at -depth 4 or 8 also gets at most 16 or 256 colours, so icotool
# stores it at that depth (ImageMagick's -depth alone sets bits per channel, not the colour count)
extra=""
prev=""
for a in "$@"; do
  [ "$prev" = "-depth" ] && [ "$a" = 4 ] && extra="-channel A -threshold 50% +channel -background black -alpha background -dither None -colors 15"
  [ "$prev" = "-depth" ] && [ "$a" = 8 ] && extra="-channel A -threshold 50% +channel -background black -alpha background -dither None -colors 255"
  prev="$a"
done
# the output file is the last argument
n=$#; i=0; set -- "$@"
out=$(eval echo \${$n})
args=""
i=0
for a in "$@"; do i=$((i+1)); [ $i -lt $n ] && args="$args '$a'"; done
eval exec convert $args $extra "'$out'"
