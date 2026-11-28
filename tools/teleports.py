#!/usr/bin/env python3
"""Build data/homepoints.json or data/survival-guides.json: where each teleport crystal or guide stands,
keyed by the bit the server's access mask uses, so the map can draw the ones a character has unlocked.

The 0x063 Homepoints reply is nothing but three bitmasks, so the client needs a position per bit.
Sources, both in the server's scripts:
  homepoint  scripts/globals/homepoint.lua, homepointData[index] = { dest = { x, y, z, rot, zone } };
             the index IS the bit (access[index / 32] bit index % 32).
  survival   scripts/globals/teleports/survival_guide_map.lua, survivalGuides[id] = { zoneId, group,
             groupIndex, posX/Y/Z }; the bit is (group - 1) * 32 + (groupIndex - 1), which is what
             survival_guide.lua passes to addTeleport.

Usage: tools/teleports.py <server checkout> homepoint|survival
"""
import json
import re
import sys
from pathlib import Path

HOME_ROW = re.compile(r"\[\s*(\d+)\]\s*=\s*\{[^}]*dest\s*=\s*\{\s*([-\d.]+)\s*,\s*([-\d.]+)\s*,\s*([-\d.]+)\s*,"
                      r"\s*[-\d.]+\s*,\s*xi\.zone\.([A-Z0-9_]+)\s*\}\s*\}\s*,\s*--\s*(.*)$")
ZONE = re.compile(r"^\s*([A-Z0-9_]+)\s*=\s*(\d+)\s*,")
SURV_ID = re.compile(r"^\s{4}\[\s*(\d+)\]\s*=\s*$")
SURV_FIELD = re.compile(r"^\s*(zoneId|group|groupIndex|posX|posY|posZ)\s*=\s*(?:xi\.zone\.([A-Z0-9_]+)|([-\d.]+))")


def zones(root: Path) -> dict[str, int]:
    out = {}
    for line in (root / "scripts/enum/zone.lua").read_text(encoding="utf-8").splitlines():
        m = ZONE.match(line)
        if m:
            out[m.group(1)] = int(m.group(2))
    return out


def homepoints(root: Path, zone: dict[str, int]) -> dict[str, dict]:
    out = {}
    for line in (root / "scripts/globals/homepoint.lua").read_text(encoding="utf-8").splitlines():
        m = HOME_ROW.search(line)
        if m and m.group(5) in zone:
            out[m.group(1)] = {"zone": zone[m.group(5)], "x": float(m.group(2)), "y": float(m.group(3)),
                               "z": float(m.group(4)), "name": m.group(6).strip()}
    return out


def survival(root: Path, zone: dict[str, int]) -> dict[str, dict]:
    out, cur = {}, None
    for line in (root / "scripts/globals/teleports/survival_guide_map.lua").read_text(encoding="utf-8").splitlines():
        if SURV_ID.match(line):
            cur = {}
            continue
        if cur is None:
            continue
        m = SURV_FIELD.match(line)
        if m:
            cur[m.group(1)] = zone.get(m.group(2), -1) if m.group(2) else float(m.group(3))
        if line.strip().startswith("}") and cur:
            need = ("zoneId", "group", "groupIndex", "posX", "posY", "posZ")
            if all(k in cur for k in need) and cur["zoneId"] >= 0:
                bit = int((cur["group"] - 1) * 32 + (cur["groupIndex"] - 1))
                out[str(bit)] = {"zone": int(cur["zoneId"]), "x": cur["posX"], "y": cur["posY"],
                                 "z": cur["posZ"], "name": "Survival Guide"}
            cur = None
    return out


WAY_ROW = re.compile(r"^\s*\[\s*\d+\]\s*=\s*\{\s*\d+\s*,\s*\d+\s*,\s*\d+\s*,\s*\{\s*([-\d.]+)\s*,"
                     r"\s*([-\d.]+)\s*,\s*([-\d.]+)\s*,\s*[-\d.]+\s*,\s*xi\.zone\.([A-Z0-9_]+)\s*\}\s*,"
                     r"\s*(\d+)\s*\}\s*,\s*--\s*(.*)$")


def waypoint(root: Path, zone: dict[str, int]) -> dict[str, dict]:
    """waypointInfo[n] = { offset, group, eventId, { x, y, z, rot, zone }, unlockTablePos }. The last field
    is the access bit (the server's addTeleport WAYPOINT branch splits it into access[bit / 32] bit % 32),
    and the trailing comment is the place's name."""
    out = {}
    for line in (root / "scripts/globals/waypoint.lua").read_text(encoding="utf-8").splitlines():
        m = WAY_ROW.match(line)
        if m and m.group(4) in zone:
            out[m.group(5)] = {"zone": zone[m.group(4)], "x": float(m.group(1)), "y": float(m.group(2)),
                               "z": float(m.group(3)), "name": m.group(6).strip()}
    return out


KINDS = {"homepoint": (homepoints, "homepoints.json", 100), "survival": (survival, "survival-guides.json", 40),
         "waypoint": (waypoint, "waypoints.json", 20)}


def main() -> int:
    if len(sys.argv) != 3 or sys.argv[2] not in KINDS:
        print(__doc__.strip().splitlines()[-1], file=sys.stderr)
        return 2
    root, kind = Path(sys.argv[1]), sys.argv[2]
    build, outName, least = KINDS[kind]
    points = build(root, zones(root))
    if len(points) < least:
        print(f"only {len(points)} {kind} points parsed; refusing to write a partial table", file=sys.stderr)
        return 1
    dest = Path(__file__).resolve().parent.parent / "data" / outName
    dest.write_text(json.dumps(points, indent=0) + "\n", encoding="utf-8")
    print(f"wrote {len(points)} {kind} points to {dest}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
