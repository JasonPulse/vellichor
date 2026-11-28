#!/usr/bin/env python3
"""Build data/map-scales.json: how many yalms one pixel of each zone's map covers.

A map image (see tools/map-images.py) always spans 512 by 512 map units, one unit to a pixel, and
its 0x31 chunk places that square. The transform from a world position to a pixel is

    px = x / s - x0        py = -z / s - y0

where (x0, y0) is the image's top-left corner from the 0x31 chunk, x and z are the world's two
horizontal axes (z grows north, so it is negated to run down the image), and s is the zone's scale.
Proved against Windurst Woods and East Sarutabaruta by plotting the zone-line arrival points from
the server's zonelines table: each lands on the exit arrow painted on the map.

The scale is not in the map DATs. It is always one of three values: 1.25 (a town, 640 yalms across),
2.5 (a dungeon, 1280) or 5 (a field, 2560). Two sources, in order:

1. Measured. The HorizonXI wiki's interactive map carries hand-calibrated world bounds for about a
   hundred maps; their width divided by 512 is the scale. Their centres agree with the 0x31 offsets
   to within the wiki's own calibration slack (under 10 yalms everywhere checked), which is also how
   a wiki map is matched to one of a zone's images.
2. Rule. Everything else takes the scale its zone type predicts, from the server's zone_settings:
   city 1.25, outdoors 5, anything else 2.5. Against the measured maps the rule is right for all but
   one (Behemoth's Dominion, a small field drawn at dungeon scale), so measured wins when present.

Usage:
    python3 -I tools/map-scales.py data/map-images.json data/map-scales.json \
        --zone-settings ~/Code/Lua/Personal/xiserver/sql/zone_settings.sql [--wiki-bundle FILE]

Without --wiki-bundle the script downloads the wiki's map module itself.
"""

import argparse
import json
import re
import sys
import urllib.request

WIKI_BUNDLE = ("https://horizonffxi.wiki/w/load.php?lang=en&modules=ext.FFXIMap"
               "&only=scripts&skin=timeless&debug=1")
SCALES = (1.25, 2.5, 5.0)
BY_ZONE_TYPE = {1: 1.25, 2: 5.0}   # city, outdoors; everything else is drawn at dungeon scale
MATCH_YALMS = 12.0                  # wiki centre vs 0x31 centre, beyond the wiki's calibration slack


def wiki_maps(bundle_text):
    """The wiki's per-map JSON objects, keyed by its own map id."""
    out = {}
    for m in re.finditer(r'"mapdata/json/maps/(\d+)\.json":\{', bundle_text):
        start = m.end() - 1
        depth = 0
        for j in range(start, len(bundle_text)):
            c = bundle_text[j]
            if c == "{":
                depth += 1
            elif c == "}":
                depth -= 1
                if depth == 0:
                    break
        try:
            out[int(m.group(1))] = json.loads(bundle_text[start : j + 1])
        except json.JSONDecodeError:
            continue
    return out


def zone_types(sql_path):
    """zone id -> zonetype, read straight out of the server's zone_settings.sql."""
    types = {}
    with open(sql_path, encoding="utf-8", errors="replace") as f:
        for line in f:
            m = re.match(r"INSERT INTO `zone_settings` VALUES \((\d+),(\d+),", line)
            if m:
                types[int(m.group(1))] = int(m.group(2))
    return types


def zone_names(path):
    """zone id -> name from the client's ZoneCatalog table ("241=Windurst Woods|...")."""
    text = open(path, encoding="utf-8").read()
    return {int(z): n.strip() for z, n in re.findall(r"(\d+)=([^|\"]+)", text)}


def norm(name):
    """A zone name reduced to letters and digits, so "Ru'Lude Gardens" matches "RuLude Gardens"."""
    return re.sub(r"[^a-z0-9]", "", name.lower())


def centre_of(corners):
    xs = [p[0] for p in corners]
    ys = [p[1] for p in corners]
    return (min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("images")
    ap.add_argument("out")
    ap.add_argument("--zone-settings", required=True)
    ap.add_argument("--wiki-bundle")
    ap.add_argument("--zone-names", default="Render/ZoneCatalog.cs",
                    help="the client's zone id=name table, to pair wiki maps with zones by name")
    a = ap.parse_args()

    images = json.load(open(a.images))
    if a.wiki_bundle:
        bundle = open(a.wiki_bundle, encoding="utf-8", errors="replace").read()
    else:
        req = urllib.request.Request(WIKI_BUNDLE, headers={"User-Agent": "Mozilla/5.0"})
        bundle = urllib.request.urlopen(req, timeout=120).read().decode("utf-8", "replace")
    wiki = wiki_maps(bundle)
    types = zone_types(a.zone_settings)
    names = zone_names(a.zone_names)

    # Every wiki map with bounds becomes a measured (centre, scale) to match against our images.
    measured = []
    for wid, m in wiki.items():
        b = m.get("bounds")
        if not b:
            continue
        (p0, q0), (p1, q1) = b
        width = abs(q1 - q0)
        scale = min(SCALES, key=lambda s: abs(512 * s - width))
        # The wiki stores [lat, lng]; by the matches below that is world x then world z.
        name = m.get("name", "")
        measured.append((wid, name, norm(name.split(":")[0]), (p0 + p1) / 2, (q0 + q1) / 2, scale))

    out = {}
    stats = {"measured": 0, "rule": 0, "unknown": 0}
    for zone, entries in images.items():
        z = int(zone)
        for e in entries:
            if not e.get("corners"):
                continue
            cx, cy = centre_of(e["corners"])
            best = None
            zname = norm(names.get(z, ""))
            for wid, name, wzone, wx, wz, s in measured:
                # Only a wiki map of this same zone can describe this image: many maps sit on round
                # centres like (0, 0), so matching across zones pairs strangers.
                if not zname or wzone != zname:
                    continue
                # Where this image's centre lands in the world at that scale.
                px, pz = cx * s, -cy * s
                d = ((px - wx) ** 2 + (pz - wz) ** 2) ** 0.5
                if d <= MATCH_YALMS and (best is None or d < best[0]):
                    best = (d, wid, name, s)
            if best:
                scale, source = best[3], f"wiki map {best[1]} ({best[2]}), {best[0]:.1f}y off"
                stats["measured"] += 1
            elif z in types:
                scale = BY_ZONE_TYPE.get(types[z], 2.5)
                source = f"zone type {types[z]}"
                stats["rule"] += 1
            else:
                scale, source = 2.5, "no zone type; dungeon scale"
                stats["unknown"] += 1
            out.setdefault(zone, {})[str(e["index"])] = {"scale": scale, "source": source}

    with open(a.out, "w") as f:
        json.dump(out, f, indent=1)
    print(f"{sum(len(v) for v in out.values())} map images -> {a.out}: "
          f"{stats['measured']} measured, {stats['rule']} by zone type, {stats['unknown']} guessed")

    # How often the rule would have been wrong where we can check it.
    wrong = []
    for zone, maps in out.items():
        for idx, v in maps.items():
            if v["source"].startswith("wiki") and int(zone) in types:
                rule = BY_ZONE_TYPE.get(types[int(zone)], 2.5)
                if rule != v["scale"]:
                    wrong.append(f"{zone}/{idx} rule {rule} measured {v['scale']}")
    print(f"  rule disagrees with the measurement on {len(wrong)}: {', '.join(wrong[:10])}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
