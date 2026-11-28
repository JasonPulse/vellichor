# Spell effects

Vellichor decodes an FFXI effect DAT (spell/ability) into its 0x20 sprite textures and 0x05 generators, then
renders each generator as an additive, camera-facing particle emitter drawing the effect's own sprites. The
exact per-generator scheduler isn't fully reversed yet, so this is a **recognizable preview**, not a
frame-accurate effect.

## Sub-features

- `fx-decode` reads textures + generators from an effect DAT.
- `fx-render` draws one additive particle emitter per generator using the real sprites.
- `fx-scale` scales the whole effect for framing.

## How to get to it (user POV)

- In gameplay, effects play on spell/ability use (live client, not scripted here).
- For verification, select the effect viewer with `VELLICHOR_EFFECT="<fileId | ROM/dir/file.DAT>"`.

## Driving it with render.sh

Preconditions:

- `bin/doctor.sh` OK. You need the id or ROM path of an effect DAT (the user has test effect DATs).
- Particles need frames to populate — the helper's default `SHOT_FRAME=40` is enough; do not lower it.

- **Decode + render an effect.**
  `bin/render.sh artifacts/spell-effects/fire.png VELLICHOR_EFFECT=ROM/17/11.DAT`
  (substitute a real effect path/id). Status: `[effect] <arg>: <diag>` with texture + generator counts.
  The PNG shows a cluster of additive sprite particles at the origin (a simple effect like fire reads as a
  recognizable colored plume).
- **Scale for framing.** `bin/render.sh artifacts/spell-effects/fire-big.png VELLICHOR_EFFECT=ROM/17/11.DAT VELLICHOR_EFFECT_SCALE=1.5`.
- **Proof.** Read the PNG plus the `[effect]` diag line (generator/texture counts). Zero generators or zero
  textures means the DAT wasn't an effect or didn't decode — a failure regardless of the image.

## Gotchas

- This is a preview: complex effects with many generators over-saturate toward white. That is a known
  limitation (missing scheduler), not necessarily a regression — compare against a prior artifact before
  calling it broken.
- `VELLICHOR_EFFECT` accepts either a numeric file id (resolved via FTABLE) or a `ROM/dir/file.DAT` path;
  a path that doesn't exist prints `[effect] not found` and bails.
- Pointing this at a non-effect DAT (a model or skeleton) yields an empty/near-empty result — confirm the
  id is actually an effect.
