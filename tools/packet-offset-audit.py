#!/usr/bin/env python3
"""Check every outgoing packet this client builds against the server's own c2s layout.

Live testing cannot catch this class of bug. The map server validates a packet before any zone script
sees it, so a field in the wrong place is rejected in silence: the 0x05B event id sat in EventNum instead
of EventPara for a long time and the only symptom was a character stuck in an event.

Run from the repo root:
    python3 tools/packet-offset-audit.py [path-to-xiserver]

It parses GP_CLI_PACKET(...) out of the server headers, walks every SubPacket.WriteHeader(p, 0xNNN) in the
C# and the writes that follow it, and reports any write that does not land on a field start of the right
size. Bitfields, unions and enum-typed fields are all handled, since all three appear in real layouts and
mis-sizing any of them shifts every offset after it.

What it does NOT catch, stated plainly: writing the right size to the wrong FIELD. The 0x05B bug that
prompted this tool put the event id at offset 16, a real two-byte field start, just the wrong one. Only
reading the two layouts side by side finds that. This tool covers the mechanical half.
"""
import os
import re
import sys

SERVER = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser(
    "~/Code/Lua/Personal/xiserver")
C2S = os.path.join(SERVER, "src/map/packets/c2s")

SIZE = {"uint8_t": 1, "int8_t": 1, "uint16_t": 2, "int16_t": 2,
        "uint32_t": 4, "int32_t": 4, "char": 1, "float": 4}
# A field typed by an enum is the size of that enum's underlying type, which the header states
# ("enum class X : uint16_t"). Getting this wrong shifts every offset after it, so the enums are read out
# of the same header rather than assumed. Anything still unknown falls back to one byte.
ENUM_DEFAULT = 1


def enum_sizes(text):
    out = {}
    for m in re.finditer(r"enum\s+class\s+(\w+)\s*:\s*(\w+)", text):
        out[m.group(1)] = SIZE.get(m.group(2), ENUM_DEFAULT)
    return out


def server_layouts():
    out = {}
    for name in sorted(os.listdir(C2S)):
        if not (name.startswith("0x") and name.endswith(".h")):
            continue
        op = name.split("_")[0].lower()
        text = open(os.path.join(C2S, name), encoding="utf-8", errors="replace").read()
        m = re.search(r"GP_CLI_PACKET\(\s*\w+\s*,(.*?)\n\);", text, re.S)
        if not m:
            continue
        enums = enum_sizes(text)
        width_of = dict(SIZE)
        width_of.update(enums)
        off, fields, bitbase, bitsleft = 4, [], None, 0
        in_union, union_width = False, 0
        for line in m.group(1).splitlines():
            # A union is one slot the size of its largest member, and its members are alternative reads of
            # the same bytes rather than consecutive fields.
            if in_union:
                if "}" in line:
                    fields.append(("union", off, max(union_width, 4), "union[]"))
                    off += max(union_width, 4)
                    in_union = False
                    continue
                um = re.match(r"\s*(\w+)\s+(\w+)(?:\[(\d+)\])?\s*;", line)
                if um and um.group(1) in width_of:
                    union_width = max(union_width,
                                      width_of[um.group(1)] * (int(um.group(3)) if um.group(3) else 1))
                continue
            if re.match(r"\s*union\s*\{", line):
                in_union, union_width = True, 0
                continue
            fm = re.match(r"\s*(\w+)\s+(\w+)\s*:\s*(\d+)\s*;", line)
            if fm:                       # bitfield: the whole group shares one storage unit
                ty, nm, bits = fm.group(1), fm.group(2), int(fm.group(3))
                unit = width_of.get(ty, ENUM_DEFAULT)
                if bitbase is None or bitsleft < bits:
                    bitbase, bitsleft = off, unit * 8
                    fields.append((f"{nm}(bitfield)", off, unit, ty))
                    off += unit
                bitsleft -= bits
                continue
            bitbase, bitsleft = None, 0
            fm = re.match(r"\s*(\w+)\s+(\w+)(?:\[(\d+)\])?\s*;", line)
            if not fm:
                continue
            ty, nm, arr = fm.group(1), fm.group(2), fm.group(3)
            n = int(arr) if arr else 1
            width = width_of.get(ty, ENUM_DEFAULT) * n
            fields.append((nm, off, width, ty + (f"[{arr}]" if arr else "")))
            off += width
        out[op] = fields
    return out


def client_writes(root):
    found = []
    for dirpath, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in ("obj", "bin", ".godot", ".git")]
        for f in files:
            if not f.endswith(".cs"):
                continue
            path = os.path.join(dirpath, f)
            src = open(path, encoding="utf-8", errors="replace").read()
            for m in re.finditer(
                    r"SubPacket\.WriteHeader\(\s*(\w+)\s*,\s*(0x[0-9A-Fa-f]+)\s*\)", src):
                var, op = m.group(1), m.group(2)
                seg = src[m.end():m.end() + 2600]
                nxt = seg.find("SubPacket.WriteHeader")
                if nxt > 0:
                    seg = seg[:nxt]
                writes = set()
                for w in re.finditer(
                        r"Write(UInt16|Int16|UInt32|Int32|Single)LittleEndian\(\s*"
                        + var + r"\.AsSpan\((\d+)\)", seg):
                    writes.add((int(w.group(2)), 2 if "16" in w.group(1) else 4))
                for w in re.finditer(r"\b" + var + r"\[(\d+)\]\s*=", seg):
                    writes.add((int(w.group(1)), 1))
                for w in re.finditer(r"CopyTo\(\s*" + var + r"\.AsSpan\((\d+)\)", seg):
                    writes.add((int(w.group(1)), 0))   # blob: offset only
                if writes:
                    found.append((path, op, sorted(writes)))
    return found


def main():
    layouts = server_layouts()
    problems = []
    builders = client_writes(".")
    for path, op, writes in builders:
        fields = layouts.get("0x%03x" % int(op, 16))
        if fields is None:
            problems.append(f"{op} has no c2s layout in the server tree   [{path}]")
            continue
        starts = {f[1]: f for f in fields}
        end = fields[-1][1] + fields[-1][2] if fields else 4
        for off, sz in writes:
            if off in starts:
                nm, _, width, ty = starts[off]
                if sz and width != sz and not (width > sz and width % sz == 0):
                    problems.append(
                        f"{op} offset {off} is {nm} ({width}B on the server) written as {sz}B   [{path}]")
                continue
            inside = [f for f in fields if f[1] <= off < f[1] + f[2]]
            if inside and not inside[0][3].endswith("]"):
                f = inside[0]
                problems.append(
                    f"{op} offset {off} lands inside {f[3]} {f[0]}@{f[1]}, not at a field start   [{path}]")
            elif not inside:
                problems.append(
                    f"{op} offset {off} is past the end of the server struct ({end})   [{path}]"
                    if off >= end else f"{op} offset {off} matches no field   [{path}]")
    print(f"{len(layouts)} server layouts, {len(builders)} packet builders checked")
    for p in sorted(set(problems)):
        print("  " + p)
    print("clean" if not problems else f"{len(set(problems))} finding(s)")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
