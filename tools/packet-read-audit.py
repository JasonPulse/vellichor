#!/usr/bin/env python3
"""Check every INCOMING packet field this client reads against the server's own s2c layout.

The outgoing audit (tools/packet-offset-audit.py) catches packets the server would reject. This is the
mirror, and its failure mode is worse: a read at the wrong offset is never rejected, it quietly shows the
player a wrong number. Reading the two layouts side by side is the only way to find it while live testing
is unavailable.

Run from the repo root:
    python3 tools/packet-read-audit.py [path-to-xiserver]

It maps each opcode to its parser through the switch in PacketParsers.DispatchInner, scans that method for
U16/U32/F32/Str reads and raw indexing, and reports any read that does not land on a field of the right
size. Coverage is reported honestly: layouts built from nested structs the tool cannot size are skipped
and counted rather than guessed at.
"""
import json
import os
import re
import sys

SERVER = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser("~/Code/Lua/Personal/xiserver")
S2C = os.path.join(SERVER, "src/map/packets/s2c")
MAP = os.path.join(SERVER, "src/map")

SIZE = {"uint8_t": 1, "int8_t": 1, "uint16_t": 2, "int16_t": 2, "uint32_t": 4,
        "int32_t": 4, "uint64_t": 8, "int64_t": 8, "char": 1, "float": 4, "double": 8,
        # the server's own short aliases, used interchangeably with the _t names
        "uint8": 1, "int8": 1, "uint16": 2, "int16": 2, "uint32": 4, "int32": 4,
        "uint64": 8, "int64": 8, "bool": 1}


def tree_enum_sizes():
    """Enum underlying types, collected across the whole map source, since an s2c header freely uses an
    enum declared somewhere else and mis-sizing one shifts every field after it."""
    out = {}
    for dirpath, _, files in os.walk(MAP):
        for f in files:
            if not f.endswith((".h", ".hpp")):
                continue
            try:
                t = open(os.path.join(dirpath, f), encoding="utf-8", errors="replace").read()
            except OSError:
                continue
            # Plain "enum NAME : uint8" is as common here as "enum class", and both fix the width.
            for m in re.finditer(r"enum\s+(?:class\s+)?(\w+)\s*:\s*(\w+)", t):
                if m.group(2) in SIZE:
                    out[m.group(1)] = SIZE[m.group(2)]
    return out


def hand_layouts():
    """Layouts for the packets the server builds by hand instead of declaring a struct, read out of its
    own builder code. Without these the four packets that matter most (0x00D, 0x00E, 0x037 and the
    single-field ones) are simply skipped, which is the largest blind spot either audit has."""
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "hand-layouts.json")
    try:
        raw = json.load(open(path))
    except (OSError, ValueError):
        return {}
    out = {}
    for op, spec in raw.items():
        if op.startswith("_"):
            continue
        fields = [(n, o, w, "byhand", False) for n, o, w in spec.get("f", [])]
        for n, start, end in spec.get("regions", []):
            fields.append((n, start, end - start, "byhand[]", True))
        fields.sort(key=lambda f: f[1])
        if fields:
            out[op] = fields
    return out


def server_layouts(width_of, keep_all=False):
    """Opcode -> field list. One opcode can have SEVERAL layout files: 0x063 MISCDATA is a tagged union
    with a file per variant, and 0x055 and others follow the same pattern. With keep_all the value is a
    LIST of variants instead, which is what a caller needs when it must accept an offset that is valid in
    any of them. Without it the largest variant wins, so a checker never rejects a field that exists."""
    ok, skipped = {}, {}
    for name in sorted(os.listdir(S2C)):
        if not (name.startswith("0x") and name.endswith(".h")):
            continue
        op = name.split("_")[0].lower()
        text = open(os.path.join(S2C, name), encoding="utf-8", errors="replace").read()
        m = re.search(r"struct\s+PacketData\s*\{(.*?)\n\s*\};", text, re.S)
        if not m:
            skipped[op] = "no PacketData struct"
            continue
        local = dict(width_of)
        struct_types = set()
        for em in re.finditer(r"enum\s+(?:class\s+)?(\w+)\s*:\s*(\w+)", text):
            if em.group(2) in SIZE:
                local[em.group(1)] = SIZE[em.group(2)]
        # Structs declared in the same header (GP_SERV_POS_HEAD and friends) are sized by walking their
        # own fields, so a packet built out of them is still checkable instead of being skipped.
        for _ in range(3):
            for sm in re.finditer(r"struct\s+(\w+)\s*\{(.*?)\n\s*\};", text, re.S):
                nm = sm.group(1)
                if nm in local or nm == "PacketData":
                    continue
                total, complete = 0, True
                for line in sm.group(2).splitlines():
                    f = re.match(r"\s*(\w+)\s+(\w+)(?:\[(\d+)\])?\s*(?::\s*(\d+)\s*)?;", line)
                    if not f:
                        continue
                    if f.group(1) not in local:
                        complete = False
                        break
                    total += local[f.group(1)] * (int(f.group(3)) if f.group(3) else 1)
                if complete and total:
                    local[nm] = total
                    struct_types.add(nm)
        off, fields, bitleft, in_union, uw, bad = 4, [], 0, False, 0, None
        for line in m.group(1).splitlines():
            if in_union:
                if "}" in line:
                    fields.append(("union", off, max(uw, 4), "union[]"))
                    off += max(uw, 4)
                    in_union = False
                else:
                    um = re.match(r"\s*(\w+)\s+(\w+)(?:\[(\d+)\])?\s*;", line)
                    if um and um.group(1) in local:
                        uw = max(uw, local[um.group(1)] * (int(um.group(3)) if um.group(3) else 1))
                continue
            if re.match(r"\s*union\s*\{", line):
                in_union, uw = True, 0
                continue
            bm = re.match(r"\s*(\w+)\s+(\w+)\s*:\s*(\d+)\s*;", line)
            if bm:
                if bm.group(1) not in local:
                    bad = bm.group(1)
                    break
                unit, bits = local[bm.group(1)], int(bm.group(3))
                if bitleft < bits:
                    bitleft = unit * 8
                    fields.append((bm.group(2) + "(bitfield)", off, unit, bm.group(1)))
                    off += unit
                bitleft -= bits
                continue
            bitleft = 0
            fm = re.match(r"\s*(\w+)\s+(\w+)(?:\[(\d+)\])?\s*;", line)
            if not fm:
                continue
            ty, nm, arr = fm.group(1), fm.group(2), fm.group(3)
            if ty not in local:
                bad = ty
                break
            n = int(arr) if arr else 1
            fields.append((nm, off, local[ty] * n, ty + (f"[{arr}]" if arr else "")))
            off += local[ty] * n
        # A field that is itself a struct or an array is a REGION: reading one of its members at some
        # offset inside it is normal, so those offsets must not be reported.
        fields = [(n, o, w, t, (t.split("[")[0] in struct_types or t.endswith("]")))
                  for (n, o, w, t) in fields]
        if bad:
            skipped.setdefault(op, f"field type {bad} is a struct this tool cannot size")
        elif len(fields) < 2:
            skipped.setdefault(op, "fewer than two plain fields")
        elif keep_all:
            ok.setdefault(op, []).append(fields)
            skipped.pop(op, None)
        else:
            # Largest variant wins, so a checker never rejects a field that genuinely exists.
            prev = ok.get(op)
            if prev is None or fields[-1][1] + fields[-1][2] > prev[-1][1] + prev[-1][2]:
                ok[op] = fields
            skipped.pop(op, None)
    # Hand-read layouts fill in what the header scan cannot see. They never override a real struct.
    for op, fields in hand_layouts().items():
        if op in ok:
            continue
        ok[op] = [fields] if keep_all else fields
        skipped.pop(op, None)
    return ok, skipped


def parser_bodies(src):
    """opcode -> the parser method's source, resolved through the dispatch switch."""
    inner = src[src.index("static void DispatchInner"):]
    by_op = {}
    for m in re.finditer(r"case\s+(0x[0-9A-Fa-f]+):\s*(?:case\s+0x[0-9A-Fa-f]+:\s*)*(\w+)\(", inner):
        by_op.setdefault(m.group(2), []).append(m.group(1).lower())
    out = {}
    for method, ops in sorted(by_op.items()):
        mm = re.search(r"static\s+\w[\w<>?]*\s+" + method + r"\s*\([^)]*\)\s*\{", src)
        if not mm:
            continue
        depth, i = 0, mm.end() - 1
        while i < len(src):
            if src[i] == "{":
                depth += 1
            elif src[i] == "}":
                depth -= 1
                if depth == 0:
                    break
            i += 1
        body = src[mm.end():i]
        for op in ops:
            out[op] = (method, body, ops)
    return out


def main():
    width_of = dict(SIZE)
    width_of.update(tree_enum_sizes())
    layouts, skipped = server_layouts(width_of)
    src = open("XiProtocol/vendor/Game/PacketParsers.cs", encoding="utf-8").read()
    bodies = parser_bodies(src)

    problems, audited, unmapped = [], 0, []
    for op, (method, body, sibling_ops) in sorted(bodies.items()):
        key = "0x%03x" % int(op, 16)
        fields = layouts.get(key)
        if fields is None:
            unmapped.append(f"{op} {method}: {skipped.get(key, 'no layout')}")
            continue
        sibling_keys = ["0x%03x" % int(o, 16) for o in sibling_ops]
        if len(sibling_keys) > 1 and any(k not in layouts for k in sibling_keys):
            # This parser branches between opcodes and at least one branch's layout is unreadable, so a
            # read cannot be attributed. Skipping beats reporting a read against the wrong branch.
            unmapped.append(f"{op} {method}: shares a parser with an opcode whose layout is unreadable")
            continue
        audited += 1
        reads = set()
        for m in re.finditer(r"\b(U16|U32|F32|I16|I32)\(\s*b\s*,\s*(0x[0-9A-Fa-f]+|\d+)\s*\)", body):
            reads.add((int(m.group(2), 0), 2 if "16" in m.group(1) else 4))
        for m in re.finditer(r"\bStr\(\s*b\s*,\s*(0x[0-9A-Fa-f]+|\d+)\s*,", body):
            reads.add((int(m.group(1), 0), 0))
        for m in re.finditer(r"\bb\[(0x[0-9A-Fa-f]+|\d+)\]", body):
            reads.add((int(m.group(1), 0), 1))
        # One parser can serve several opcodes with different layouts, branching internally (GroupMember
        # handles 0x0DD and 0x0DF, whose HP byte sits at a different offset in each). A read is only wrong
        # if it fits NONE of the layouts that method handles, so all of them are consulted.
        candidates = [layouts["0x%03x" % int(o, 16)] for o in sibling_ops
                      if "0x%03x" % int(o, 16) in layouts]
        end = fields[-1][1] + fields[-1][2]
        starts = {f[1]: f for f in fields}

        def fits(off, sz):
            for cand in candidates:
                cstart = {f[1]: f for f in cand}
                if off in cstart:
                    width = cstart[off][2]
                    if not sz or width == sz or (width > sz and width % sz == 0):
                        return True
                    continue
                hit = [f for f in cand if f[1] <= off < f[1] + f[2]]
                if hit and (hit[0][4] or "bitfield" in hit[0][0]):
                    return True
            return False

        for off, sz in sorted(reads):
            if len(candidates) > 1 and fits(off, sz):
                continue
            if off in starts:
                nm, _, width, ty, _region = starts[off]
                if sz and width != sz and not (width > sz and width % sz == 0):
                    problems.append(f"{op} {method}: offset {off} is {nm} ({width}B) read as {sz}B")
                continue
            inside = [f for f in fields if f[1] <= off < f[1] + f[2]]
            if inside and not (inside[0][4] or "bitfield" in inside[0][0]):
                f = inside[0]
                problems.append(
                    f"{op} {method}: offset {off} lands inside {f[3]} {f[0]}@{f[1]}, not at a field start")
            elif not inside:
                problems.append(f"{op} {method}: offset {off} is past the end of the struct ({end})"
                                if off >= end else f"{op} {method}: offset {off} matches no field")

    print(f"{len(layouts)} usable s2c layouts, {audited} parsers audited, {len(unmapped)} not checkable")
    for u in unmapped:
        print("  skip  " + u)
    for p in sorted(set(problems)):
        print("  FIND  " + p)
    print("clean" if not problems else f"{len(set(problems))} finding(s)")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
