#!/usr/bin/env python3
"""Build data/battle-message-refs.json: what a combat message's action reference names.

A combat line names its spell, item, ability or weapon skill through a reference to slot 0 (d_msg code
0x10 0x00). For 0x028 lines the action category says which table to read it from; 0x029 lines carry no
category, so "Zutu cannot cast ." printed no spell. LandSandBoat's scripts/enum/msg.lua comments every
xi.msg.basic id with its text, placeholders included ("<caster> cannot cast <spell>."), so the first of
<spell>, <item>, <ability> or <weapon_skill> in that comment gives the category: 4, 5, 6 or 3, the 0x028
numbering the client already uses.

Usage:
    python3 -I tools/battle-message-refs.py msg.lua data/battle-message-refs.json
    (msg.lua: gh api repos/LandSandBoat/server/contents/scripts/enum/msg.lua -H "Accept: application/vnd.github.raw")
"""

import json
import re
import sys

CATEGORY = {"<spell>": 4, "<item>": 5, "<ability>": 6, "<weapon_skill>": 3}


def main():
    src, out_path = sys.argv[1:3]
    text = open(src, encoding="utf-8").read()
    block = text[text.index("xi.msg.basic ="):]
    block = block[: block.index("\n}")]
    refs = {}
    for m in re.finditer(r"^\s*\w+\s*=\s*(\d+),\s*--\s*(.*)$", block, re.M):
        found = [(m.group(2).find(p), c) for p, c in CATEGORY.items() if p in m.group(2)]
        if found:
            refs[m.group(1)] = min(found)[1]
    out = {
        "_source": "LandSandBoat scripts/enum/msg.lua (xi.msg.basic comments)",
        "values": dict(sorted(refs.items(), key=lambda kv: int(kv[0]))),
    }
    json.dump(out, open(out_path, "w"), indent=0)
    print(f"{len(refs)} messages name an action")


if __name__ == "__main__":
    main()
