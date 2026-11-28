#!/usr/bin/env python3
"""Retail parity report: what the retail client can do, measured against what Vellichor does.

The backbone is the server's own protocol. Every retail feature that touches the server has a packet,
and LandSandBoat's packet enums are the complete list of them:
  - server-to-client (s2c): everything the client must understand and show the player
  - client-to-server (c2s): every action a player can take
  - 0x01A ACTION sub-ids: one packet, many player actions (attack, cast, weaponskill, ...)

For each one this reports whether the server actually uses it, whether Vellichor parses or sends it,
and for parsed packets whether the data reaches anything the player can see. Rerun after any change:

    python3 tools/retail-parity.py [path/to/xiserver]   > docs/retail-parity.md
"""
import re, sys, glob, os, collections

LSB = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser("~/Code/Lua/Personal/xiserver")
MAP = os.path.join(LSB, "src/map")
VEL = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

def read(p):
    try: return open(p, errors="replace").read()
    except OSError: return ""

def enum(path, kind):
    out = []
    for name, val in re.findall(r"^\s*(GP_\w+)\s*=\s*(0x[0-9A-Fa-f]+)", read(path), re.M):
        out.append((int(val, 16), name))
    return out

c2s = enum(os.path.join(MAP, "enums/packet_c2s.h"), "c2s")
s2c = enum(os.path.join(MAP, "enums/packet_s2c.h"), "s2c")

# one human sentence per packet, from the LSB header comment ("This packet is sent by ... to ...")
def describe(direction, pid):
    for h in glob.glob(os.path.join(MAP, f"packets/{direction}/0x{pid:03x}_*.h")):
        m = re.search(r"//\s*(This packet[^\n]*)", read(h))
        if m: return m.group(1).strip().rstrip(".")
    return ""

def short_name(direction, pid, enum_name):
    hs = glob.glob(os.path.join(MAP, f"packets/{direction}/0x{pid:03x}_*.h"))
    if hs: return os.path.basename(hs[0])[6:-2]
    return enum_name.replace("GP_SERV_COMMAND_", "").replace("GP_CLI_COMMAND_", "").lower()

# is it actually used by the server? c2s: has a process() body; s2c: constructed somewhere
all_src = "\n".join(read(f) for f in glob.glob(os.path.join(MAP, "**/*.cpp"), recursive=True))
def server_uses_s2c(enum_name):
    cls = enum_name  # class names match the enum names in LSB
    return len(re.findall(rf"\b{cls}\b", all_src)) > 1
def server_handles_c2s(pid):
    for cpp in glob.glob(os.path.join(MAP, f"packets/c2s/0x{pid:03x}_*.cpp")):
        if re.search(r"::process\s*\(", read(cpp)): return True
    return False

# --- Vellichor side ----------------------------------------------------------------------------------
pp = read(os.path.join(VEL, "XiProtocol/vendor/Game/PacketParsers.cs"))
def strip_comments(t):
    t = re.sub(r"/\*.*?\*/", "", t, flags=re.S)
    return re.sub(r"//[^\n]*", "", t)
code = strip_comments(pp)
parsed = {}   # pid -> handler text
# A statement can carry several stacked labels ("case 0x036: case 0x027: case 0x043: TalkNum(...)"), and
# every one of them shares the body; crediting only the first reported the others as missing.
for m in re.finditer(r"((?:case\s+0x[0-9A-Fa-f]+\s*:\s*)+)(.*?)(?=\bcase\s+0x[0-9A-Fa-f]+\s*:|\bdefault\s*:)", code, re.S):
    body = m.group(2)
    if not body.strip(): continue
    for pid in re.findall(r"case\s+(0x[0-9A-Fa-f]+)", m.group(1)):
        parsed[int(pid, 16)] = body

sends = set()
for f in glob.glob(os.path.join(VEL, "**/*.cs"), recursive=True):
    if "/obj/" in f: continue
    src = read(f)
    for m in re.finditer(r"WriteHeader\(\s*\w+\s*,\s*(0x[0-9A-Fa-f]+)", src):
        sends.add(int(m.group(1), 16))
    # packets whose header is written raw rather than through WriteHeader (the 0x00A zone-in login)
    for m in re.finditer(r"AsSpan\(\s*PH\s*\)\s*,\s*(0x[0-9A-Fa-f]+)", src):
        sends.add(int(m.group(1), 16))

# which WorldState fields a parser writes, and whether anything outside the protocol layer reads them
consumers = "\n".join(read(f) for pat in ("Main.cs", "UI/**/*.cs", "Render/**/*.cs", "Net/**/*.cs", "Addon/**/*.cs", "Controls/**/*.cs")
                      for f in glob.glob(os.path.join(VEL, pat), recursive=True))
ws_src = strip_comments(read(os.path.join(VEL, "XiProtocol/vendor/Game/WorldState.cs")))
def fn_body(name, src):
    m = re.search(rf"(?:static\s+)?[\w<>?,\s]+\s+{name}\s*\([^)]*\)\s*\{{", src)
    if not m: return ""
    i, depth = m.end(), 1
    while i < len(src) and depth:
        depth += {"{": 1, "}": -1}.get(src[i], 0); i += 1
    return src[m.start():i]
def surfaced(handler):
    body = handler
    for fn in re.findall(r"\b([A-Z]\w+)\(\s*sub\b", handler): body += fn_body(fn, code)
    # a parser that writes through a WorldState METHOD (w.AddChat(...), w.Enqueue...) touches whatever
    # fields that method does; follow it one level so those count as reaching the player too
    for meth in set(re.findall(r"\bw\.([A-Z]\w+)\s*\(", body)):
        mb = fn_body(meth, ws_src)
        body += re.sub(r"\b([A-Z]\w+)\b", r"w.\1", mb)
    fields = set(re.findall(r"\bw\.([A-Z]\w+)", body))
    if not fields: return None, []
    shown = sorted(f for f in fields if re.search(rf"\.\b{f}\b", consumers))
    return bool(shown), sorted(fields)

def logs_only(handler):
    return bool(re.search(r"no field-parser|Unhandled|LogUnknown", handler)) and "w." not in handler

act_h = read(os.path.join(MAP, "packets/c2s/0x01a_action.h"))
i = act_h.find("enum class GP_CLI_COMMAND_ACTION_ACTIONID")
actions = [(int(v, 16), n) for n, v in re.findall(r"(\w+)\s*=\s*(0x[0-9A-Fa-f]+)", act_h[i:i+4000])]
eb = read(os.path.join(VEL, "Net/EntityBridge.cs"))
act_consts = {int(v, 16) for v in re.findall(r"Act\w+\s*=\s*(0x[0-9A-Fa-f]+)", eb)}

# --- report ------------------------------------------------------------------------------------------
def pct(a, b): return f"{a}/{b} ({100*a//b if b else 0}%)"
rows_s, rows_c = [], []
for pid, name in s2c:
    used = server_uses_s2c(name)
    h = parsed.get(pid)
    if h is None: state = "MISSING"
    elif logs_only(h): state = "logged only"
    else:
        shown, fields = surfaced(h)
        state = "parsed, shown" if shown else ("parsed, reach unconfirmed" if shown is False else "parsed")
    rows_s.append((pid, short_name("s2c", pid, name), used, state, describe("s2c", pid)))
for pid, name in c2s:
    rows_c.append((pid, short_name("c2s", pid, name), server_handles_c2s(pid), pid in sends, describe("c2s", pid)))

live_s = [r for r in rows_s if r[2]]
live_c = [r for r in rows_c if r[2]]
print("# Retail parity report\n")
print("Generated by `tools/retail-parity.py` from LandSandBoat's packet enums and Vellichor's source. "
      "Rerun it rather than editing this file.\n")
print("| Measure | Covered | Of |")
print("|---|---|---|")
print(f"| Server packets the client must read | {sum(1 for r in live_s if r[3].startswith('parsed'))} | {len(live_s)} |")
print(f"| ... whose data reaches the player | {sum(1 for r in live_s if r[3]=='parsed, shown')} | {len(live_s)} |")
print(f"| Client actions the server accepts | {sum(1 for r in live_c if r[3])} | {len(live_c)} |")
print(f"| 0x01A action sub-types | {sum(1 for v,_ in actions if v in act_consts)} | {len(actions)} |")
print("\nOnly packets the server actually uses are counted; unused ones are listed separately at the end.\n")

print("## Server to client (what the client must understand)\n")
for st in ("MISSING", "logged only", "parsed, reach unconfirmed", "parsed", "parsed, shown"):
    group = [r for r in live_s if r[3] == st]
    if not group: continue
    print(f"### {st} ({len(group)})\n")
    for pid, nm, _, _, d in group:
        print(f"- `0x{pid:03X}` **{nm}**" + (f"  \n  {d}" if d else ""))
    print()
print("## Client to server (what the player can do)\n")
for title, pred in (("Not sent by Vellichor", lambda r: not r[3]), ("Sent by Vellichor", lambda r: r[3])):
    group = [r for r in live_c if pred(r)]
    print(f"### {title} ({len(group)})\n")
    for pid, nm, _, _, d in group:
        print(f"- `0x{pid:03X}` **{nm}**" + (f"  \n  {d}" if d else ""))
    print()
print("## 0x01A action sub-types\n")
for v, n in actions:
    print(f"- [{'x' if v in act_consts else ' '}] `0x{v:02X}` {n}")
print()
unused_s = [r for r in rows_s if not r[2]]; unused_c = [r for r in rows_c if not r[2]]
print(f"## Defined but unused by this server ({len(unused_s)} s2c, {len(unused_c)} c2s)\n")
print(", ".join(f"`0x{r[0]:03X}` {r[1]}" for r in unused_s + unused_c))
