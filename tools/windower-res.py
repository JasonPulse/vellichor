#!/usr/bin/env python3
"""Extract one column of a Windower generated resource file into data/<name>.json.

Some per-id facts the client needs are not in anything else we read: the chat-log mode of each combat
message (action_messages.lua, `color`), and title names (titles.lua, `en`). Windower generates these
resource files from the game; this keeps the one column we use, with its source and licence alongside.

Source: Windower Resources (https://github.com/Windower/Resources), resources_data/*.lua,
BSD 3-clause, Copyright Windower.

Usage: tools/windower-res.py <resource .lua> <column> <output name>
  tools/windower-res.py .../action_messages.lua color battle-message-modes
  tools/windower-res.py .../titles.lua en title-names
"""
import json
import re
import sys
from pathlib import Path


def main() -> int:
    if len(sys.argv) != 4:
        print(__doc__.strip().splitlines()[-3], file=sys.stderr)
        return 2
    src, column, name = Path(sys.argv[1]), sys.argv[2], sys.argv[3]
    # [id] = {id=1,en="text",color="D",...}: the column is either a quoted string or a bare number.
    row = re.compile(r'\[(\d+)\]\s*=\s*\{id=\d+,.*?\b' + re.escape(column) + r'=(?:"((?:[^"\\]|\\.)*)"|(-?\d+))')
    values: dict[str, object] = {}
    for line in src.read_text(encoding="utf-8").splitlines():
        m = row.search(line)
        if m:
            values[m.group(1)] = m.group(2) if m.group(2) is not None else int(m.group(3))
    if len(values) < 100:
        print(f"only {len(values)} rows parsed; refusing to write a partial table", file=sys.stderr)
        return 1
    out = {
        "_source": f"Windower Resources, resources_data/{src.name} ({column} column)",
        "_license": "BSD 3-clause, Copyright Windower",
        "values": values,
    }
    dest = Path(__file__).resolve().parent.parent / "data" / f"{name}.json"
    dest.write_text(json.dumps(out, indent=0, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"wrote {len(values)} {column} values to {dest}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
