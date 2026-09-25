#!/usr/bin/env python3
"""Check that every INBOUND test fixture is built to the server's layout, not to the parser's.

This exists because of a bug it would have caught. A fixture for 0x10A wrote the item id at offset 6 and
the name at 8, which is where the parser had them; the parser was wrong, the fixture agreed with it, and
the test passed while the quantity decoded as 268,435,459. A fixture that mirrors the parser proves
nothing. The only thing that makes one worth writing is that it is built from the SERVER's struct.

So: find every ServerPacketHeader(buf, 0xNNN) in the self tests, collect the writes that follow, and check
each one lands on a field of that server packet, at the right width. Reuses the s2c layout reader from
tools/packet-read-audit.py rather than parsing the headers a second time.

    python3 tools/fixture-audit.py [path-to-xiserver] [path-to-file-with-fixtures]
"""
import importlib.util
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("read_audit", os.path.join(HERE, "packet-read-audit.py"))
read_audit = importlib.util.module_from_spec(spec)
sys.argv = sys.argv[:1] + sys.argv[1:]          # the sibling reads argv for the server path too
spec.loader.exec_module(read_audit)


def fixtures(path):
    """(opcode, [(offset, width)]) for every fixture in the file."""
    src = open(path, encoding="utf-8", errors="replace").read()
    out = []
    for m in re.finditer(r"ServerPacketHeader\(\s*(\w+)\s*,\s*(0x[0-9A-Fa-f]+)\s*\)", src):
        var, op = m.group(1), m.group(2)
        seg = src[m.end():m.end() + 2400]
        nxt = seg.find("ServerPacketHeader(")
        if nxt > 0:
            seg = seg[:nxt]
        writes = set()
        for w in re.finditer(
                r"Write(UInt16|Int16|UInt32|Int32|UInt64|Int64|Single)LittleEndian\(\s*new System\.Span<byte>\(\s*"
                + var + r"\s*,\s*(\d+)\s*,", seg):
            kind = w.group(1)
            width = 2 if "16" in kind else 8 if "64" in kind else 4
            writes.add((int(w.group(2)), width))
        for w in re.finditer(r"\b" + var + r"\[(\d+)\]\s*(?:\|)?=", seg):
            writes.add((int(w.group(1)), 1))
        for w in re.finditer(r"CopyTo\(\s*" + var + r"\s*,\s*(\d+)\s*\)", seg):
            writes.add((int(w.group(1)), 0))    # a string blob: offset only
        if writes:
            out.append((op, sorted(writes)))
    return out


def main():
    width_of = dict(read_audit.SIZE)
    width_of.update(read_audit.tree_enum_sizes())
    layouts, skipped = read_audit.server_layouts(width_of, keep_all=True)

    problems, checked, unchecked = [], 0, []
    target = sys.argv[2] if len(sys.argv) > 2 else os.path.join(HERE, "..", "Main.cs")
    for op, writes in fixtures(target):
        key = "0x%03x" % int(op, 16)
        variants = layouts.get(key)
        if not variants:
            unchecked.append(f"{op}: {skipped.get(key, 'no readable layout')}")
            continue
        checked += 1

        def fits(off, width):
            """True if the offset is a legitimate field in ANY variant of this opcode. A tagged union
            (0x063 MISCDATA has a file per variant) is one opcode with several layouts, and a fixture for
            one variant must not be judged against another."""
            for fields in variants:
                starts = {f[1]: f for f in fields}
                if off in starts:
                    fw, region = starts[off][2], starts[off][4]
                    if not width or fw == width or region or (fw > width and fw % width == 0):
                        return True
                    continue
                hit = [f for f in fields if f[1] <= off < f[1] + f[2]]
                if hit and (hit[0][4] or "bitfield" in hit[0][0]):
                    return True
            return False

        for off, width in writes:
            if fits(off, width):
                continue
            fields = max(variants, key=lambda f: f[-1][1] + f[-1][2])
            end = fields[-1][1] + fields[-1][2]
            inside = [f for f in fields if f[1] <= off < f[1] + f[2]]
            if inside:
                f = inside[0]
                problems.append(
                    f"{op} writes {width}B at {off}, inside {f[3]} {f[0]}@{f[1]} rather than at a field start")
            else:
                problems.append(f"{op} writes at {off}, past the end of the server struct ({end})"
                                if off >= end else f"{op} writes at {off}, which matches no field")

    print(f"{checked} fixtures checked against the server layout, {len(unchecked)} not checkable")
    for u in sorted(set(unchecked)):
        print("  skip  " + u)
    for p in sorted(set(problems)):
        print("  FIND  " + p)
    print("clean" if not problems else f"{len(set(problems))} finding(s)")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
