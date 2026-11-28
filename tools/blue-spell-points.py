#!/usr/bin/env python3
"""Build data/blue-spell-points.json: the set points each blue magic spell costs, which the Set Spells page totals.

Source: the server's sql/blue_spell_list.sql, `set_points` column. A spell learned from several monster skills
has one row per skill, all with the same cost.

Usage: tools/blue-spell-points.py <path to blue_spell_list.sql>
"""
import json
import re
import sys
from pathlib import Path

# INSERT INTO `blue_spell_list` VALUES (spellid,mob_skill_id,set_points,...
ROW = re.compile(r"INSERT INTO `blue_spell_list` VALUES \((\d+),\d+,(\d+),")


def main() -> int:
    if len(sys.argv) != 2:
        print(__doc__.strip().splitlines()[-1], file=sys.stderr)
        return 2
    points = {}
    for line in Path(sys.argv[1]).read_text(encoding="utf-8").splitlines():
        m = ROW.match(line.strip())
        if m:
            points[m.group(1)] = int(m.group(2))
    if len(points) < 100:
        print(f"only {len(points)} spells parsed; refusing to write a partial table", file=sys.stderr)
        return 1
    dest = Path(__file__).resolve().parent.parent / "data" / "blue-spell-points.json"
    dest.write_text(json.dumps(points, sort_keys=False) + "\n", encoding="utf-8")
    print(f"wrote {len(points)} blue spell costs to {dest}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
