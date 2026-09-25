#!/bin/bash
# Ground-hole check. Renders a zone with the magenta background diagnostic (VELLICHOR_MAGENTA), which
# makes "sky" an unambiguous colour, then reports the largest connected magenta blob in the lower half of
# the frame. That blob is a place you can see straight through the world.
#
#   bash tools/ground-holes.sh 117 Tahrongi "0,0,0" "200,0,200"
#
# Baseline on a good build: 43-257 px out of ~1.27M (0.003-0.02%), and those are HUD text, not ground.
# Anything in the thousands means the ground has real holes in it.
# Jason's criterion: no LARGE blotch of sky colour where the ground should be.
# Magenta background makes "sky" unambiguous; we report the biggest connected magenta blob
# in the lower half of the frame.
ZONE="$1"; NAME="$2"; shift 2
for AT in "$@"; do
  T=$(echo "${ZONE}_$AT" | tr ',.-' '___')
  timeout 200 env VELLICHOR_ZONE=$ZONE VELLICHOR_PLAYER_AT="$AT" VELLICHOR_MAGENTA=1 \
    VELLICHOR_SHOT=/tmp/sb_$T.png VELLICHOR_SHOT_FRAME=200 \
    /Applications/Godot_mono.app/Contents/MacOS/Godot --path . > /dev/null 2>&1
  read BIG TOT < <(magick /tmp/sb_$T.png -crop 100%x50%+0+50% +repage -fuzz 14% \
      -fill white -opaque magenta -fill black +opaque white \
      -define connected-components:verbose=true -define connected-components:area-threshold=20 \
      -connected-components 8 null: 2>/dev/null \
    | awk 'NR>1{a=$4+0; c=$5; if (c ~ /srgb\(9[0-9]|srgb\(100/) { if (a>m) m=a } ; t+=a} END{printf "%d %d", m+0, t+0}')
  printf "  %-18s %-16s biggest sky blob on ground: %5d px  (%.4f%% of lower frame)\n" \
    "$NAME" "$AT" "$BIG" "$(awk -v b=$BIG -v t=$TOT 'BEGIN{print (t?b*100/t:0)}')"
done
