# Vellichor verification map

This directory is the maintained source for verifying Vellichor's user-facing 3D render. Read this index,
then use the matching feature file as the recipe. A proof that drives one convenient viewer is incomplete
when the map lists others.

## Baseline preconditions

- Run `bin/doctor.sh` first. Require an executable Godot binary, a `project.godot`, and either a dev
  `corpus/` or an installed FFXI the app can auto-detect.
- Drive every viewer through `bin/render.sh OUT.png VELLICHOR_KEY=VAL …` — never invoke Godot by hand, so
  the windowed-mode + shot-frame rules are always applied.
- Write proof PNGs under `artifacts/<feature>/`. Never drive an instance this run did not start.

## Driving conventions

- One `render.sh` call renders one thing and exits; there is no shared session to corrupt.
- Default camera is **forward-facing** (`VELLICHOR_PC_CAM=270`). Do not submit a side/back shot as proof of
  completeness — it hides a missing lateral half.
- Freeze animation frames with `VELLICHOR_ANIM_SEEK=<sec>` so a shot is deterministic.
- Read both halves of the proof: the PNG **and** the printed `[pc]`/`[effect]`/`[model]` status line.

## Proof and skip reporting

- Capture the action's result, not a neutral pose: a walk shot mid-stride, a cast shot hands-up.
- The status line is the non-visual check — `bones=N`, `clips=[…]`, `tracks=N`, generator/texture counts.
  `tracks=0` or an empty clip list means a decode failure regardless of what the image shows.
- Record the race/clip/effect id used with every artifact.
- Report an unreachable path with the attempted command and the unmet precondition (usually: no corpus).
- Do not report a viewer you skipped as verified through a different viewer.

## Features

- [character-model](character-model.md) — assemble a race + face + equipment into a whole, correctly
  mirrored humanoid.
- [skeletal-animation](skeletal-animation.md) — play embedded clips, including the FFXI lower/upper motion
  pairing that animates the whole body.
- [spell-effects](spell-effects.md) — decode an effect DAT and render its real sprites as particles.
- [standalone-model](standalone-model.md) — render a creature / NPC / object model DAT on its own.

## Known entry points not scripted here

- **Live client zone render** (the real game): `Main.cs` connects to an FFXI server and renders the zone +
  entities via `EntityRenderer` (this is where the animation pairing and flinch-on-hit actually run in
  gameplay). It needs a running server + login, so it is verified by hand, not by this offline harness.
  When a change affects live behavior, say so and note it was not covered here.

## Live tier

Packet-level behavior (login, zoning, actions, combat, equip, trade, AH, search, chat) is proven only by
`features/live-session.md` via `bin/live.sh`. Offline renders do not count for these items.
