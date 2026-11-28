#!/usr/bin/env python3
"""Build data/event-opcodes.json: how many bytes each event-VM opcode takes.

Source: atom0s's XiEvents documentation (github.com/atom0s/XiEvents, OpCodes/0xNNNN.md), which gives each
opcode's size and, for the ones whose size depends on a sub-opcode, pseudo-code showing which byte picks
the case and how far each case advances the exec pointer. Only those facts are extracted here (a byte
position and some numbers per opcode); none of the documentation's text or code is copied.

Output shape:
  { "<op>": {"size": N} }                                   fixed size
  { "<op>": {"at": K, "cases": {"<v>": N, ...}, "default": N} }   size picked by byte K after the opcode

Opcodes the extraction cannot resolve are listed so they can be filled in by hand in OVERRIDES.

Usage: python3 -I tools/event-opcodes.py <XiEvents/OpCodes dir> data/event-opcodes.json
"""

import json
import os
import re
import sys

# Hand rules for opcodes whose pseudo-code is not a plain switch on one byte. Each is
# (byte position, {case value: size}, default size), read from the opcode's own documentation.
OVERRIDES = {
    # Movement and wait opcodes: stored with byte 1 = 0 and their full length; the VM rewrites byte 1 to 1
    # while it waits and then steps over a shorter tail.
    0x1F: (1, {0: 8}, 2),
    0x31: (1, {0: 10}, 2),
    0x46: (1, {0: 2, 1: 2, 2: 4}, 2),
    0x47: (1, {0: 10}, 2),
    0x5A: (1, {0: 8}, 2),
    0x60: (1, {0: 4, 1: 4, 2: 6}, 2),
    0x72: (1, {0: 4, 1: 6}, 4),
    # 0x75 2 steps back 6 to re-read an earlier operand, then forward 8: two bytes net.
    0x75: (1, {0: 4, 1: 2, 2: 2}, 2),
    0x79: (1, {0: 10, 1: 12, 2: 10}, 10),
    0x7E: (1, {0: 6, 1: 6, 2: 6, 4: 6, 5: 6, 8: 6, 3: 16, 6: 18, 7: 8}, 6),
    0xA6: (1, {0: 2, 1: 2, 2: 4}, 2),
    0xA7: (1, {0: 2, 1: 4}, 2),
    0xB2: (1, {0: 4, 1: 2}, 2),
    0xC2: (1, {1: 4, 2: 6}, 2),
    # 0x5B and 0x66 call one helper with its third argument 0, which is the 15-byte form.
    0x5B: (1, {}, 15),
    0x66: (1, {}, 15),
    # 0x5F 2..7 run another opcode's handler one byte further on (0xC1, 0x5B, 0x53), so each case is one
    # byte plus that opcode's own length.
    0x5F: (1, {0: 2, 1: 2, 2: 6, 3: 16, 4: 16, 5: 18, 6: 18, 7: 14}, 2),
    # 0xD4 2 opens a menu through 0x24's helper one byte further on: one byte plus 0x24's seven.
    0xD4: (1, {0: 8, 1: 8, 2: 8, 3: 6, 4: 12, 5: 12}, 0),
    # Deprecated, no handler: one byte so a stray one does not stall a disassembly.
    0xCA: (1, {}, 1),
    0xCB: (1, {}, 1),
}


def parse(path):
    text = open(path, encoding="utf-8").read()
    m = re.search(r"\*\*OpCode Size\*\*\s*\|\s*([^|]+)\|", text)
    raw = m.group(1).strip() if m else ""
    sizes = [int(x) for x in re.findall(r"`(\d+)`", raw)] or [int(x) for x in re.findall(r"\d+", raw)]
    if len(sizes) == 1:
        return {"size": sizes[0]}, None
    # A switch on one byte after the opcode, each case ending in "ExecPointer += N".
    sw = re.search(r"switch\s*\(\s*(?:this->)?EventData\[(?:this->)?ExecPointer\s*\+\s*(\d+)\]\s*\)", text) \
        or re.search(r"switch\s*\(\s*ptr\[(\d+)\]\s*\)", text)
    if not sw:
        # "const auto code = this->EventData[this->ExecPointer + K]; switch (code)" (or ptr[K], or the
        # documentation's ExecData typo).
        var = re.search(r"const auto (\w+)\s*=\s*(?:this->(?:EventData|ExecData)\[this->ExecPointer\s*\+\s*(\d+)\]|ptr\[(\d+)\])", text)
        if var:
            sw2 = re.search(r"switch\s*\(\s*" + re.escape(var.group(1)) + r"\s*\)", text)
            if sw2:
                class M:  # same shape as the regex match used below
                    def __init__(self, at, end): self._at, self._end = at, end
                    def group(self, _): return self._at
                    def end(self): return self._end
                sw = M(var.group(2) or var.group(3) or "1", sw2.end())
    if not sw:
        # An if/else on the byte after the opcode: nonzero takes one size, zero the other.
        iff = re.search(r"if\s*\(\s*this->EventData\[this->ExecPointer\s*\+\s*(\d+)\]\s*\)", text)
        return None, f"no switch ({raw})" if not iff else f"if-form on byte {iff.group(1)} ({raw})"
    at = int(sw.group(1))
    body = text[sw.end():]
    cases = {}
    default = None
    pending = []   # labels that fall through to the next one ("case 0x11: case 0x13:")
    for cm in re.finditer(r"(case\s+(0x[0-9A-Fa-f]+|\d+)\s*:|default\s*:)", body):
        seg = body[cm.end():]
        nxt = re.search(r"\bcase\s+(0x[0-9A-Fa-f]+|\d+)\s*:|\bdefault\s*:", seg)
        seg = seg[: nxt.start()] if nxt else seg
        pending.append(cm.group(2))
        # "ExecPointer += N", "ExecPointer = ptr + N", or a jump helper given "ptr + N" as the return point.
        adv = re.search(r"ExecPointer\s*(?:\+=|=\s*ptr\s*\+)\s*(\d+)", seg) \
            or re.search(r"SetJump\([^;]*ptr\s*\+\s*(\d+)\)", seg)
        if not adv:
            continue
        n = int(adv.group(1))
        for label in pending:
            if label is None:
                default = n
            else:
                cases[str(int(label, 0))] = n
        pending = []
    if not cases:
        return None, f"switch with no sizes ({raw})"
    rule = {"at": at, "cases": cases}
    if default is not None:
        rule["default"] = default
    return rule, None


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        return 2
    src, out = sys.argv[1], sys.argv[2]
    table, unresolved = {}, []
    for name in sorted(os.listdir(src)):
        m = re.match(r"0x([0-9A-Fa-f]{4})\.md$", name)
        if not m:
            continue
        op = int(m.group(1), 16)
        if op in OVERRIDES:
            at, cases, default = OVERRIDES[op]
            table[str(op)] = {"at": at, "cases": {str(k): v for k, v in cases.items()}, "default": default}
            continue
        rule, why = parse(os.path.join(src, name))
        if rule:
            table[str(op)] = rule
        else:
            unresolved.append(f"0x{op:02X}: {why}")
    with open(out, "w") as f:
        json.dump(table, f, indent=0, sort_keys=True)
    fixed = sum(1 for r in table.values() if "size" in r)
    print(f"{len(table)} opcodes -> {out} ({fixed} fixed, {len(table) - fixed} by sub-opcode)")
    for u in unresolved:
        print("  unresolved", u)
    return 0


if __name__ == "__main__":
    sys.exit(main())
