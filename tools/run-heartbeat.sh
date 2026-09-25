#!/bin/bash
# Stall detector for the unattended run.
#
# Each fire records that it happened and reports the gap since the previous one. A cron whose fires get
# silently skipped otherwise looks identical to a cron that is working: the only evidence is that nothing
# changed for an hour, and nobody is watching. This makes the gap self-reporting.
#
# Usage: tools/run-heartbeat.sh [expected-minutes]
set -u
BEAT="$(dirname "$0")/../.run-heartbeat"
EXPECT="${1:-10}"
NOW=$(date +%s)
if [ -f "$BEAT" ]; then
    PREV=$(cat "$BEAT" 2>/dev/null || echo "$NOW")
    GAP=$(( (NOW - PREV) / 60 ))
    if [ "$GAP" -gt $((EXPECT * 3)) ]; then
        echo "[heartbeat] STALLED: ${GAP} min since the last fire, expected every ${EXPECT} min"
    else
        echo "[heartbeat] ok: ${GAP} min since the last fire"
    fi
else
    echo "[heartbeat] first fire"
fi
echo "$NOW" > "$BEAT"
