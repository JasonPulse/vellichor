# Standalone model

Vellichor renders a single model DAT — a monster, simple NPC, or world object — on its own (MMB geometry +
IMG textures), centered at the origin. Unlike a PC, these are self-contained (no separate skeleton/equipment
assembly), so this viewer isolates raw model decode + texturing.

## Sub-features

- `model-geometry` decodes and draws the MMB mesh.
- `model-textures` applies the embedded IMG textures.
- `model-frame` auto-frames the model regardless of its native scale.

## How to get to it (user POV)

- In gameplay, monsters/NPCs/objects render from these DATs (live client, not scripted here).
- For verification, select the model viewer with `VELLICHOR_MODEL="<fileId | ROM/dir/file.DAT>"`.

## Driving it with render.sh

Preconditions:

- `bin/doctor.sh` OK. You need the id or ROM path of a model DAT.

- **Render a model.**
  `bin/render.sh artifacts/standalone-model/mob.png VELLICHOR_MODEL=ROM/… .DAT`
  (substitute a real model path/id). Status: `[model] <arg> -> <resolved path>: <report>`. The PNG shows the
  textured model centered and framed, facing the default forward camera.
- **Orbit to inspect completeness.** `VELLICHOR_PC_CAM` also orbits this viewer:
  `bin/render.sh artifacts/standalone-model/mob-90.png VELLICHOR_MODEL=ROM/… .DAT VELLICHOR_PC_CAM=90`.
- **Proof.** Read the PNG plus the `[model]` report. An untextured (flat/white) mesh or an empty frame is
  a decode/texture failure even if a silhouette appears.

## Gotchas

- `VELLICHOR_MODEL` takes a numeric file id (FTABLE-resolved) or a `ROM/dir/file.DAT` path; a bad path
  prints `[model] not found` and bails.
- Some object DATs have no texture — a plain mesh there is correct, not a texturing bug. Cross-check the
  `[model]` report.
- This viewer does not animate (no skeleton) — for animated creatures use the character-model /
  skeletal-animation viewers instead.
