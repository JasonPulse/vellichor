#!/usr/bin/env python3
"""Turn a VELLICHOR_FRAMELOG capture into the numbers that show lag and broken animation.

The client writes one row per animated character per frame (Render/FrameProbe.cs):
    t, dt_ms, who, clip, clock, playing, x, y, z

Reported:
  frames       fps and frame-time percentiles, and every hitch (a frame over twice the median and over 33 ms),
               with the time it happened so it can be lined up with the session log.
  per character
    switches   how often the clip changed, and flicker: a change back to the previous clip within 0.25 s.
    under      frames more than 0.1 yalm below the floor under the character (it cuts through the ground).
    frozen     frames where a looping clip is not playing or its clock stands still: a held pose.
    mid-start  a clip change whose first frame is already more than 0.1 s into the clip. Locomotion keeps
               its clock on purpose; a one-shot (swing, emote, hit) starting mid-clip is broken.
    glide      moving faster than 1 yalm/s while the clip is an idle (sliding feet).
    in place   a run or walk clip held for 0.3 s or more while not moving.
    stalls     moving, then a frame that stops, then moving again: the stop-start of a character that only
               moves when a server update lands.
    jumps      a frame faster than 15 yalms/s (a teleport or a snap to a late update).

Usage:
    python3 -I tools/frame-report.py /tmp/vel-frames.csv [--who NAME]
"""

import collections
import csv
import statistics
import sys

LOCOMOTION = ("idl", "run", "wlk", "mov", "btl", "si", "ce0", "cm")


def pct(sorted_vals, p):
    if not sorted_vals:
        return 0.0
    return sorted_vals[min(len(sorted_vals) - 1, int(p / 100 * len(sorted_vals)))]


def main():
    path = sys.argv[1]
    only = sys.argv[sys.argv.index("--who") + 1] if "--who" in sys.argv else None
    rows = list(csv.DictReader(open(path)))
    if not rows:
        print("no rows")
        return
    frames = {}
    for r in rows:
        frames.setdefault(r["t"], float(r["dt_ms"]))
    dts = sorted(frames.values())
    med = statistics.median(dts)
    hitches = [(float(t), dt) for t, dt in frames.items() if dt > max(2 * med, 33.0)]
    total = float(rows[-1]["t"]) - float(rows[0]["t"])
    print(f"frames: {len(dts)} over {total:.1f} s, {len(dts) / max(total, 1e-6):.1f} fps; frame ms p50 {med:.1f} "
          f"p95 {pct(dts, 95):.1f} p99 {pct(dts, 99):.1f} max {dts[-1]:.1f}; hitches {len(hitches)}")
    for t, dt in sorted(hitches)[:12]:
        print(f"  hitch at t={t:.2f}s: {dt:.0f} ms")

    by_who = collections.defaultdict(list)
    for r in rows:
        by_who[r["who"]].append(r)
    for who, rs in sorted(by_who.items()):
        if only and only not in who:
            continue
        switches, flicker, mid = 0, 0, collections.Counter()
        glide = inplace_frames = stalls = jumps = frozen = under = 0
        transitions = collections.Counter()
        prev_clip, prev_prev, last_switch_t = None, None, -1.0
        speeds = []
        inplace_run = 0.0
        prev = None
        for r in rs:
            t, clip, clock = float(r["t"]), r["clip"], float(r["clock"])
            # Under the floor: more than a tenth of a yalm below the ground the probe's ray found under it.
            if r.get("ground") and float(r["y"]) < float(r["ground"]) - 0.1:
                under += 1
            # A looping clip that is not playing, or whose clock stands still, is a frozen pose.
            if clip.startswith(LOCOMOTION) and (r["playing"] == "0" or (prev is not None and prev["clip"] == clip
                                                                      and prev["clock"] == r["clock"])):
                frozen += 1
            if prev_clip is not None and clip != prev_clip:
                switches += 1
                transitions[f"{prev_clip} -> {clip}"] += 1
                if clip == prev_prev and t - last_switch_t < 0.25:
                    flicker += 1
                if clock > 0.1 and not clip.startswith(LOCOMOTION):
                    mid[clip] += 1
                prev_prev, last_switch_t = prev_clip, t
            prev_clip = clip
            if prev is not None:
                dt = t - float(prev["t"])
                if dt > 0:
                    d = ((float(r["x"]) - float(prev["x"])) ** 2 + (float(r["z"]) - float(prev["z"])) ** 2) ** 0.5
                    v = d / dt
                    speeds.append(v)
                    if v > 15:
                        jumps += 1
                    if v > 1 and clip.startswith("idl"):
                        glide += 1
                    if v < 0.1 and clip.startswith(("run", "wlk", "mov")):
                        inplace_run += dt
                    else:
                        if inplace_run >= 0.3:
                            inplace_frames += 1
                        inplace_run = 0.0
            prev = r
        for i in range(1, len(speeds) - 1):
            if speeds[i] < 0.1 and speeds[i - 1] > 1 and speeds[i + 1] > 1:
                stalls += 1
        moving = [v for v in speeds if v > 1]
        smooth = f"{statistics.pstdev(moving) / statistics.mean(moving):.2f}" if len(moving) > 2 else "-"
        print(f"{who}: {len(rs)} frames, {switches} clip switches ({flicker} flicker), mid-start one-shots "
              f"{sum(mid.values())}, frozen {frozen}, under floor {under}, glide {glide}, run in place {inplace_frames}, stalls {stalls}, jumps {jumps}, "
              f"moving-speed variation {smooth}")
        for k, v in mid.most_common(6):
            print(f"    mid-start {k} x{v}")
        for k, v in transitions.most_common(6):
            print(f"    {k} x{v}")


if __name__ == "__main__":
    main()
