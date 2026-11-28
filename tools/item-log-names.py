#!/usr/bin/env python3
"""Build data/item-log-names.json: how the game names an item inside a sentence.

The chat log does not use an item's display name. "Herb Seeds" is the display name; the log says
"Your moogle plants the bag of herb seeds", "You find a bag of herb seeds", "You don't have any bags
of herb seeds". Those forms live in the client's item DATs, one 0xC00-byte record per item, every
byte rotated right by five bits. Each record carries a small string table:

    count u32, then count x (offset u32, kind u32); kind 0 is a string, kind 1 an integer.
    Strings sit 0x1C bytes past their offset (the bytes before are their own header).
    English entries, in order: display name, article (integer), log singular, log plural, description.

The table starts at a different place in each item category's record (general items have a short
header, equipment a long one), so it is found by shape rather than by a fixed offset.

The d_msg typed references then read (see Main.MessageNames): 0x23 display name, 0x26 log singular,
0x27 article plus log singular, 0x28 log plural.

Usage: python3 -I tools/item-log-names.py <installRoot> data/item-log-names.json
"""

import json
import os
import struct
import sys

RECORD = 0xC00
# Item DAT file ids: general, usable, weapons, armour, puppet, and the later extension files.
ITEM_FILES = (73, 74, 75, 76, 77, 91, 55667, 55668, 55669, 55670, 55671, 55672)
ARTICLES = {0: "a", 1: "an"}


def rom_sets(root):
    out = []
    for i in range(1, 20):
        suffix = "" if i == 1 else str(i)
        folder = os.path.join(root, "ROM" + suffix)
        tdir = root if i == 1 else folder
        v = os.path.join(tdir, f"VTABLE{suffix}.DAT")
        f = os.path.join(tdir, f"FTABLE{suffix}.DAT")
        if os.path.exists(v) and os.path.exists(f) and os.path.isdir(folder):
            out.append((i, folder, open(v, "rb").read(), open(f, "rb").read()))
    return out


def resolve(sets, fid):
    for i, folder, vt, ft in sets:
        if fid < len(vt) and vt[fid] == i and fid * 2 + 2 <= len(ft):
            val = struct.unpack_from("<H", ft, fid * 2)[0]
            return os.path.join(folder, str(val >> 7), f"{val & 0x7F}.DAT")
    return None


def unrotate(block):
    return bytes(((b >> 5) | (b << 3)) & 0xFF for b in block)


def cstring(rec, at):
    end = rec.find(b"\x00", at)
    if end < 0:
        end = len(rec)
    return rec[at:end].decode("latin1")


def find_table(rec):
    """Offset of the string table: a count of 3..12 followed by that many (offset, kind) pairs whose
    kinds are 0 or 1 and whose offsets climb and stay inside the record."""
    for start in range(0x08, 0x80, 4):
        count = struct.unpack_from("<I", rec, start)[0]
        if not 3 <= count <= 12:
            continue
        ok = True
        last = -1
        for k in range(count):
            off, kind = struct.unpack_from("<II", rec, start + 4 + k * 8)
            if kind not in (0, 1) or off <= last or start + off + 0x1C >= RECORD:
                ok = False
                break
            last = off
        if not ok:
            continue
        # The first entry must be readable text.
        first = struct.unpack_from("<I", rec, start + 4)[0]
        name = cstring(rec, start + first + 0x1C)
        if name and all(32 <= ord(c) < 127 for c in name):
            return start, count
    return None


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        return 2
    root, out_path = sys.argv[1], sys.argv[2]
    sets = rom_sets(root)
    names = {}
    for fid in ITEM_FILES:
        path = resolve(sets, fid)
        if not path or not os.path.exists(path):
            continue
        data = open(path, "rb").read()
        for r in range(len(data) // RECORD):
            rec = unrotate(data[r * RECORD : (r + 1) * RECORD])
            item_id = struct.unpack_from("<I", rec, 0)[0]
            if item_id == 0 or item_id > 0xFFFF:
                continue
            table = find_table(rec)
            if table is None:
                continue
            start, count = table
            fields = []
            for k in range(count):
                off, kind = struct.unpack_from("<II", rec, start + 4 + k * 8)
                if kind == 1:
                    fields.append(struct.unpack_from("<I", rec, start + off)[0])
                else:
                    fields.append(cstring(rec, start + off + 0x1C))
            if count < 4 or not isinstance(fields[2], str) or not fields[2]:
                continue
            article = fields[1] if isinstance(fields[1], int) else 0
            names[str(item_id)] = [fields[2], fields[3] if isinstance(fields[3], str) else "",
                                   ARTICLES.get(article, "a")]
    with open(out_path, "w") as f:
        json.dump(names, f, separators=(",", ":"), sort_keys=True)
    print(f"{len(names)} items -> {out_path}")
    for probe in ("572", "16535", "12576", "4096"):
        if probe in names:
            print(f"  {probe}: {names[probe]}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
