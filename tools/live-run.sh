#!/bin/bash
# Run one timed live session and capture EVERYTHING to a log.
#
# Exists because piping a live run through grep loses the output: grep block-buffers on a pipe, so a
# session that logs in, runs and logs out can finish with an empty transcript and no way to tell what
# happened. Raw output goes to a file first; filtering happens afterwards, on the file.
#
# Usage: tools/live-run.sh <account> <password> <seconds> [extra VELLICHOR_* assignments...]
# Honours the live-session protocol: /logout is ~30s in game plus ~10s session clear, so the script waits
# for the process to end on its own and never sends SIGKILL.
set -u
ACCT="${1:?account}"; PASS="${2:?password}"; SECS="${3:-25}"; shift 3 || true
LOG="/tmp/vellichor-live-$(date +%Y%m%d-%H%M%S).log"
GODOT="${GODOT:-/Applications/Godot_mono.app/Contents/MacOS/Godot}"
cd "$(dirname "$0")/.." || exit 1

echo "[live-run] account=$ACCT seconds=$SECS log=$LOG"
env VELLICHOR_AUTOLOGIN=1 VELLICHOR_ACCOUNT="$ACCT" VELLICHOR_PASSWORD="$PASS" \
    VELLICHOR_LIVE_SECS="$SECS" VELLICHOR_SHOT_FRAME=99999 "$@" \
    "$GODOT" --path . > "$LOG" 2>&1 &
PID=$!

# Budget: the session itself, plus the ~40s logout, plus slack for startup and zone load.
# Login and zone load alone have taken over 90s on a busy evening, so the slack is generous.
BUDGET=$(( SECS + 180 ))
WAITED=0
while kill -0 "$PID" 2>/dev/null && [ "$WAITED" -lt "$BUDGET" ]; do
    sleep 2
    WAITED=$(( WAITED + 2 ))
done

if kill -0 "$PID" 2>/dev/null; then
    echo "[live-run] over budget at ${WAITED}s, sending SIGTERM (graceful logout, never SIGKILL)"
    kill -TERM "$PID" 2>/dev/null
    for _ in $(seq 1 30); do kill -0 "$PID" 2>/dev/null || break; sleep 2; done
fi

echo "[live-run] finished after ${WAITED}s; $(wc -l < "$LOG") lines captured"
echo "--- login and session ---"
grep -aiE "\[chars\]|IN ZONE|logged out|login failed|no characters|enter world failed|zoning in" "$LOG" | head -20
echo "--- errors ---"
grep -aiE "exception|SIGSEGV|FAIL" "$LOG" | head -10
echo "[live-run] full log: $LOG"
