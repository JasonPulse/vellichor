#!/usr/bin/env python3
"""Refine data/map-scales.json for dungeon maps the wiki never measured.

tools/map-scales.py gives every unmeasured non-city, non-field map the dungeon scale 2.5. Against the
wiki-measured dungeon maps that rule is right only 31 times in 56: many dungeon floors are drawn at 1.25.
This script picks between 1.25 and 2.5 from the map art itself.

Dungeon maps are line art: the walls are dark strokes on parchment. Monster spawn points stand in the
corridors, so at the right scale they land next to strokes, and at the wrong one they scatter over empty
parchment. For each image and scale the score is how much more often the spawns land on the stroke mask
than a random point would (hits over mask density, the image border ignored). A scale is taken only when
it beats the other by 1.5 times with at least 20 spawns on the image; otherwise the entry is left alone.
On the 56 measured dungeon maps this decides 40, 39 of them correctly (the miss is zone 191's index 14
overview), and abstains on 16. Blank NO MAP parchments (corners 0..512) are skipped.

Inputs, all produced locally:
  spawns.tsv  zone, x, y, z per spawn point, from the server:
      select (mobid>>12)&4095, pos_x, pos_y, pos_z from mob_spawn_points
  masks dir   one PGM per map image, named m_<zone>_<index>_<fileId>.pgm, made from the BMPs that
              `probe mapimg <zone> <dir>` writes:
      magick IN.bmp -colorspace gray \\( +clone -blur 0x3 \\) +swap -compose minus -composite \\
             -threshold 5% -morphology Dilate Disk:4 -depth 8 OUT.pgm

Usage:
    python3 -I tools/map-scale-fit.py data/map-images.json data/map-scales.json spawns.tsv masks/
"""

import collections
import json
import os
import sys

MIN_SPAWNS = 20
RATIO = 1.5
BORDER = 40   # the parchment's torn edge, grid letters and frame


def load_spawns(path):
    out = collections.defaultdict(list)
    for line in open(path):
        z, x, _y, wz = line.split()
        x, wz = float(x), float(wz)
        if abs(x - 1) < 0.01 and abs(wz - 1) < 0.01:   # the server's placeholder position
            continue
        out[int(z)].append((x, wz))
    return out


def read_pgm(path):
    data = open(path, "rb").read()
    parts = data.split(maxsplit=4)
    w, h = int(parts[1]), int(parts[2])
    return w, h, parts[4][-w * h:]


def lift(mask, corners, spawns, scale):
    """(hits over chance, spawns on the image) for one map image at one scale."""
    w, h, px = mask
    x0 = min(c[0] for c in corners)
    y0 = min(c[1] for c in corners)
    inner = [px[y * w + x] for y in range(BORDER, h - BORDER, 4) for x in range(BORDER, w - BORDER, 4)]
    density = sum(1 for v in inner if v > 127) / len(inner)
    hits = n = 0
    for x, wz in spawns:
        u, v = int(x / scale - x0), int(-wz / scale - y0)   # px = x / s - x0, py = -z / s - y0
        if BORDER <= u < w - BORDER and BORDER <= v < h - BORDER:
            n += 1
            hits += px[v * w + u] > 127
    if n == 0 or density == 0:
        return 0.0, n
    return hits / n / density, n


def is_placeholder(corners):
    """The blank "NO MAP" parchment some zones carry, placed at 0..512: nothing to fit against."""
    return sorted(map(tuple, corners)) == [(0, 0), (0, 512), (512, 0), (512, 512)]


def decide(near, far):
    (a, na), (b, nb) = near, far
    if a >= RATIO * max(b, 0.01) and na >= MIN_SPAWNS:
        return 1.25
    if b >= RATIO * max(a, 0.01) and nb >= MIN_SPAWNS:
        return 2.5
    return None


def main():
    images_path, scales_path, spawns_path, masks_dir = sys.argv[1:5]
    images = json.load(open(images_path))
    scales = json.load(open(scales_path))
    spawns = load_spawns(spawns_path)
    masks = {}
    for f in os.listdir(masks_dir):
        parts = f[:-4].split("_")
        if len(parts) == 4:
            masks[(int(parts[1]), int(parts[2]), int(parts[3]))] = os.path.join(masks_dir, f)

    changed = kept = 0
    for zone, entries in images.items():
        z = int(zone)
        for e in entries:
            cur = scales.get(zone, {}).get(str(e["index"]))
            if not cur or not cur["source"].startswith("zone type") or cur["scale"] != 2.5:
                continue
            if is_placeholder(e["corners"]):
                continue
            key = (z, e["index"], e.get("fileId", -1))
            if key not in masks or not spawns[z]:
                continue
            mask = read_pgm(masks[key])
            pick = decide(lift(mask, e["corners"], spawns[z], 1.25), lift(mask, e["corners"], spawns[z], 2.5))
            if pick is None:
                kept += 1
                continue
            if pick != cur["scale"]:
                changed += 1
            cur["scale"] = pick
            cur["source"] = "spawn fit (map strokes)"
    json.dump(scales, open(scales_path, "w"), indent=1)
    print(f"{changed} scale(s) changed, {kept} left on the zone-type rule")


if __name__ == "__main__":
    main()
