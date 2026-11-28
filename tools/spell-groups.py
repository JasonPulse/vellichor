#!/usr/bin/env python3
"""Build data/spell-groups.json: each spell id's magic group, which the Magic menu sorts spells into.

Source: the server's sql/spell_list.sql, `group` column (SPELLGROUP in src/map/spell.h: 1 song, 2 black,
3 blue, 4 ninjutsu, 5 summoning, 6 white, 7 geomancy, 8 trust).

Usage: tools/spell-groups.py <path to spell_list.sql>
"""
import json
import re
import sys
from pathlib import Path

# INSERT INTO `spell_list` VALUES (id,'name',0x...jobs,group,...
ROW = re.compile(r"INSERT INTO `spell_list` VALUES \((\d+),'[^']*',0x[0-9A-Fa-f]+,(\d+),")


def main() -> int:
    if len(sys.argv) != 2:
        print(__doc__.strip().splitlines()[-1], file=sys.stderr)
        return 2
    groups = {}
    for line in Path(sys.argv[1]).read_text(encoding="utf-8").splitlines():
        m = ROW.match(line.strip())
        if m and int(m.group(2)) != 0:
            groups[m.group(1)] = int(m.group(2))
    if len(groups) < 500:
        print(f"only {len(groups)} spells parsed; refusing to write a partial table", file=sys.stderr)
        return 1
    dest = Path(__file__).resolve().parent.parent / "data" / "spell-groups.json"
    dest.write_text(json.dumps(groups, sort_keys=False) + "\n", encoding="utf-8")
    print(f"wrote {len(groups)} spell groups to {dest}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
