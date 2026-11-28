#!/usr/bin/env python3
"""Build data/quest-names.json or data/mission-names.json: every entry's name, by log area and id.

The server sends quest and mission state as numbers only (0x056), so the client needs a name per
(area, id). Both tables have the same shape in the server's scripts: an area-keyed block of NAME = n rows,
with the area numbers in an enum beside it. One reader covers both.

Usage: tools/log-names.py <server checkout> quest|mission
"""
import json
import re
import sys
from pathlib import Path

ROW = re.compile(r"^\s{8}([A-Z][A-Z0-9_]*)\s*=\s*(\d+)\s*,")
LOGNUM = re.compile(r"^\s*([A-Z_]+)\s*=\s*(-?\d+)\s*,")

# kind -> (table file, area-key pattern, enum file, the line that opens the area enum, rows that prove it parsed).
# The enum has to be read from its own block only: missions.lua defines WINDURST twice, and reading the
# whole file let the second one (a nation id, 1) overwrite the log id (2), which quietly filed every
# Windurst mission under Bastok.
KINDS = {
    "quest": ("scripts/globals/quests.lua", r"\[xi\.quest\.area\[xi\.questLog\.([A-Z_]+)\]\]",
              "scripts/enum/quest_log.lua", "xi.questLog =", 400),
    "mission": ("scripts/globals/missions.lua", r"\[xi\.mission\.area\[xi\.mission\.log_id\.([A-Z_]+)\]\]",
                "scripts/globals/missions.lua", "xi.mission.log_id =", 150),
}


def title(name: str) -> str:
    """ROSEL_THE_ARMORER -> Rosel the Armorer. Small words stay lowercase unless they lead."""
    small = {"the", "of", "a", "an", "and", "to", "in", "for", "on", "at", "or", "from", "with"}
    roman = re.compile(r"^[IVX]+$")
    out = []
    for i, w in enumerate(name.split("_")):
        if roman.match(w):
            out.append(w)                      # a sequel number stays in capitals: II, not Ii
        elif i == 0 or w.lower() not in small:
            out.append(w.capitalize())
        else:
            out.append(w.lower())
    return " ".join(out)


def main() -> int:
    if len(sys.argv) != 3 or sys.argv[2] not in KINDS:
        print(__doc__.strip().splitlines()[-1], file=sys.stderr)
        return 2
    root, kind = Path(sys.argv[1]), sys.argv[2]
    table, areaPat, enumFile, enumHead, least = KINDS[kind]
    AREA = re.compile(areaPat)
    areas = {}
    inEnum = False
    for line in (root / enumFile).read_text(encoding="utf-8").splitlines():
        if not inEnum:
            inEnum = line.strip().startswith(enumHead)
            continue
        if line.strip().startswith("}"):
            break
        m = LOGNUM.match(line)
        if m and int(m.group(2)) >= 0:
            areas[m.group(1)] = int(m.group(2))
    out: dict[str, dict[str, str]] = {}
    current = None
    for line in (root / table).read_text(encoding="utf-8").splitlines():
        a = AREA.search(line)
        if a:
            current = str(areas.get(a.group(1), -1))
            out.setdefault(current, {})
            continue
        m = ROW.match(line)
        if m and current is not None and current != "-1":
            out[current][m.group(2)] = title(m.group(1))
    # Assault (log area 7) has no block in missions.lua; its missions are the xi.assault.mission enum in
    # scripts/enum/assault.lua, NAME = id rows at four spaces' indent.
    if kind == "mission" and "ASSAULT" in areas:
        assault, inBlock = {}, False
        for line in (root / "scripts/enum/assault.lua").read_text(encoding="utf-8").splitlines():
            if not inBlock:
                inBlock = line.strip().startswith("xi.assault.mission =")
                continue
            if line.strip().startswith("}"):
                break
            m = re.match(r"^\s+([A-Z][A-Z0-9_]*)\s*=\s*(\d+)\s*,", line)
            if m:
                assault[m.group(2)] = title(m.group(1))
        if len(assault) >= 40:
            out[str(areas["ASSAULT"])] = assault
    total = sum(len(v) for v in out.values())
    if total < least:
        print(f"only {total} {kind}s parsed; refusing to write a partial table", file=sys.stderr)
        return 1
    dest = Path(__file__).resolve().parent.parent / "data" / f"{kind}-names.json"
    dest.write_text(json.dumps(out, sort_keys=False) + "\n", encoding="utf-8")
    print(f"wrote {total} {kind} names across {len(out)} areas to {dest}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
