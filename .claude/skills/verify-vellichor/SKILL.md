---
name: verify-vellichor
description: Prove Vellichor's 3D render behaves — drive the Godot FFXI client's offline viewers (character models, skeletal animation, spell effects, standalone models) and capture PNG screenshots as evidence. Reach for this to verify any render/animation/effect change against the real engine instead of eyeballing, or when asked to prove a Vellichor rendering feature works.
---

# Verify Vellichor

Vellichor is a Godot 4.7.1 / C# fan client for Final Fantasy XI. The thing that must be *proven*, not
asserted, is the **3D render**: whether a character model assembles whole, whether a clip animates the
right bones, whether a spell effect draws. The app ships env-selected **offline viewers** in `Main.cs`
that build one thing at the origin, aim a camera, and — with `VELLICHOR_SHOT` set — save a PNG and quit.
That PNG, read back with the Read tool, is the proof. This skill wraps that loop.

The DAT decoders + posed-model build are shared with the sibling **DatViewer** repo (vendored there). A
render proven here is the same code the DatViewer runs, so verifying here covers both.

## Launch

There is no long-lived server — each drive is a short-lived windowed Godot process that renders a few
frames, writes a PNG, and exits. Use the helper:

```
.claude/skills/verify-vellichor/bin/render.sh OUT.png VELLICHOR_KEY=VALUE [VELLICHOR_KEY=VALUE ...]
```

Example (a Hume Male walking, frozen mid-stride, forward-facing):

```
.claude/skills/verify-vellichor/bin/render.sh artifacts/walk.png \
  VELLICHOR_PC=1,1 VELLICHOR_ANIM=wlk0 VELLICHOR_ANIM_SEEK=0.35
```

The helper injects `VELLICHOR_SHOT`/`VELLICHOR_SHOT_FRAME`, runs Godot **windowed** (never `--headless`),
waits for exit, prints the `[pc]`/`[effect]`/`[model]` status line and `saved screenshot -> …`, and exits
non-zero if no PNG was produced. It is "ready" when it prints `PROOF: <path> (<n> bytes)`.

Overrides via env: `GODOT` (binary, default `/Applications/Godot_mono.app/Contents/MacOS/Godot`),
`VELLICHOR_DIR` (project root, default: inferred from the skill path), `SHOT_FRAME` (default 40),
`QUIT_AFTER` (default 70 frames).

Teardown: each process quits itself via `--quit-after`. If one is wedged, see Cleanup.

## Doctor

Run before driving whenever anything looks off:

```
.claude/skills/verify-vellichor/bin/doctor.sh
```

Read-only. Confirms: the Godot binary is executable (prints its version), `project.godot` exists, and a
valid FFXI **corpus** is present (`corpus/VTABLE.DAT` + `FTABLE.DAT` + `ROM/`). DATs are NOT in the repo —
if there's no dev `corpus/`, the app auto-detects an installed FFXI at runtime via `InstallLocator`; doctor
warns rather than fails, because a real install still works. If doctor says the corpus is missing AND no
FFXI is installed, viewers that need DATs will print `[install]` and bail — that's a precondition failure,
not a render bug.

## Drive

The harness is `bin/render.sh` + `VELLICHOR_*` selectors read by `Main.cs`. Pick a viewer by which selector
you set (checked in this order): `VELLICHOR_PC` → `VELLICHOR_EFFECT` → `VELLICHOR_MODEL`.

- **Character model / animation:** `VELLICHOR_PC="race[,face]"` (race 1=HumeM 2=HumeF 3=ElvM 4=ElvF
  5=TaruM 6=TaruF 7=Mithra 8=Galka). Add `VELLICHOR_PC_EQUIP="body=135,head=12,main=..."` to dress it.
  Animate with `VELLICHOR_ANIM=<clip>` (e.g. `idl0`,`wlk0`,`run0`,`bb01`). FFXI motions are split into a
  lower-body `…0` and upper-body `…1` clip that play together — the viewer auto-pairs them; override with
  `VELLICHOR_ANIM_BASE` (legs) and `VELLICHOR_ANIM_UPPER` (arms). `VELLICHOR_ANIM_SEEK=<sec>` freezes a
  frame for a deterministic shot.
- **Spell effect:** `VELLICHOR_EFFECT="<fileId | ROM/dir/file.DAT>"` (+ `VELLICHOR_EFFECT_SCALE`).
- **Standalone model:** `VELLICHOR_MODEL="<fileId | ROM/dir/file.DAT>"` (creatures/NPCs/objects).
- **Camera:** `VELLICHOR_PC_CAM=<deg>` orbits Y (0=+Z, 90=+X, 180=-Z, 270=-X). **Default 270 = forward
  facing** — a viewer default is always forward-facing; a side/back shot hides a missing lateral half and
  is not acceptable proof. `VELLICHOR_PC_ZOOM=<f>` tightens framing.

Feature recipes with real selectors live in `features/`. Read `features/README.md` first.

## Evidence

Proof = the PNG (read it with the Read tool) **plus** the printed status line (bone/clip/generator counts).
Write PNGs under `artifacts/<feature>/` in the CWD. Standards:

- Drive the **real** viewer path (`Main.cs` builds the model/effect from actual DATs) — there is no
  test-only setter to shortcut. Good.
- Capture the **action and its result**: for animation, seek a frame that shows the pose (mid-stride,
  hands-up cast), not just a T-pose. For a completeness claim, the forward shot must show both left and
  right halves.
- Read the status line as a second, non-visual view: `[pc] … clips=[…] bones=N` and `playing base '<lo>'
  … + upper '<hi>' tracks=N` confirm which bones/tracks actually loaded — a blank pose with `tracks=0`
  is a decode failure the screenshot alone might not reveal.
- No mocks: the DAT decode + skin + pose is the production path end to end.

## Cleanup

`render.sh` processes self-terminate via `--quit-after`. Only if one hangs: find the PID of the Godot
process **this run** started (the helper backgrounds nothing, so a hang is the foreground `render.sh` — Ctrl-C
it). Never `pkill Godot` by name — that would kill the user's own editor/game sessions. Remove scratch
inputs a recipe created (e.g. a placeholder DAT), but **keep the `artifacts/` PNGs** — they are the proof
and must survive teardown.

## Live sessions

Anything that touches the server is proven with `bin/live.sh OUT.png <account> [--stage <Brain> <secs>]
[--secs N] [VELLICHOR_*=...]`. It reads credentials from `XiHeadless/ACCOUNTS.md`, refuses non-test
accounts, optionally stages the character with an XiHeadless bot brain (walk to a camp, change job, equip),
enforces the logout cooldowns, and passes only on `IN ZONE` plus a clean logout. Recipe and proof rules:
`features/live-session.md`.

To put something in frame, aim the camera at it before the shots: `VELLICHOR_TYPE="/target <name>|/lockon|..."`
swings the camera behind the character toward the target and keeps it there. Without it the live camera keeps
the character's login facing, and four checks on 2026-10-10 (a chest, a lift, a ship, an NPC turning) shot a
wall. Characters changed for a test go back afterwards; after a Monstrosity trip (job change to MON strips all
gear) use the restore steps in TODO.md's Extended job systems entry.

## Helpers

- `bin/render.sh OUT.png VELLICHOR_KEY=VAL …` — launch one offline viewer, capture a PNG, print status.
  Exit 0 + `PROOF:` on success; exit 1 + last log lines on failure.
- `bin/doctor.sh` — read-only health check (binary / project / corpus).
- `bin/live.sh OUT.png <account> [--stage Brain secs] [--secs N] VELLICHOR_*=…` — one safe live session with proof.
- `bin/retail.sh login|shot|chat|keys|logout` drives the retail client in the VM for side by side checks.
  Read `features/retail-session.md` first.

Both are executable. Keep the maintained feature map honest with `/maintain-verification-skill`.

## Animation and lag: measure, never eyeball

Stills and log lines cannot show a frozen pose, a stutter or a snap. Any animation, movement or performance
claim needs a frame capture:

    live.sh OUT.png <account> --secs 75 VELLICHOR_LIVEPLAY=1 VELLICHOR_AUTOENGAGE=1 VELLICHOR_FRAMELOG=/tmp/f.csv
    python3 -I tools/frame-report.py /tmp/f.csv [--who NAME]

(render.sh takes VELLICHOR_FRAMELOG too.) The report gives fps, frame-time percentiles and hitches (each
hitch also prints into the session log as "[frames] hitch N ms", so it lines up with what happened), then per
character: frozen (a looping clip not advancing), mid-start one-shots, glide, run in place, stalls, jumps,
flicker and speed variation. A clean run reads 0 frozen, 0 mid-start, 0 jumps, 0 stalls, no hitches after
zone-in. Report the numbers before and after a change. Do not combine it with VELLICHOR_SHOT_EVERY: each
periodic screenshot stalls a frame for about 120 ms and shows up as a hitch.

