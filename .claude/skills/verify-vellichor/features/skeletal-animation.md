# Skeletal animation

Vellichor plays a character's embedded 0x2b clips on its skeleton. FFXI splits every motion into a
lower-body clip (name ends `0`, animates legs + spine) and an upper-body clip (ends `1`, animates arms +
torso) that are meant to play **at the same time**. Playing only one animates half the body; the viewer
pairs them so the whole body moves.

## Sub-features

- `anim-locomotion` plays idle/walk/run, which are lower-body-only (arms rest naturally).
- `anim-pairing` plays a lower+upper pair (e.g. a combat or cast motion) as one full-body pose.
- `anim-override` lets you mix halves — walk legs under cast arms — via BASE/UPPER selectors.
- `anim-seek` freezes a chosen frame for a deterministic screenshot.

## How to get to it (user POV)

- In gameplay, a character animates as it idles, walks, casts, or is struck (live client, not scripted here).
- For verification, select the assembled-PC viewer with `VELLICHOR_PC` and a clip with `VELLICHOR_ANIM`.

## Driving it with render.sh

Preconditions:

- `bin/doctor.sh` reports OK (or a real FFXI install is detectable).
- Use forward-facing camera (the default). Seek a frame that shows the pose.

- **Locomotion animates the legs.** Walk a Hume Male, frozen mid-stride:
  `bin/render.sh artifacts/skeletal-animation/walk.png VELLICHOR_PC=1,1 VELLICHOR_ANIM=wlk0 VELLICHOR_ANIM_SEEK=0.35`.
  Status shows `playing base 'wlk0' … + upper (none)`. The PNG shows one foot forward and lifted, arms at
  sides. (Idle: `VELLICHOR_ANIM=idl0`. Run: `run0`.)
- **A half-clip alone animates half the body (the failure to guard against).** Force the upper half only:
  `bin/render.sh artifacts/skeletal-animation/half.png VELLICHOR_PC=7,1 VELLICHOR_ANIM=bb01 VELLICHOR_ANIM_BASE=bb01 VELLICHOR_ANIM_SEEK=0.3`.
  Status: `base 'bb01' … + upper (none)`. The PNG shows fists up but legs straight/rest — half animated.
- **The pair animates the whole body (the fix).** Let the viewer auto-pair:
  `bin/render.sh artifacts/skeletal-animation/full.png VELLICHOR_PC=7,1 VELLICHOR_ANIM=bb01 VELLICHOR_ANIM_SEEK=0.3`.
  Status: `base 'bb00' … + upper 'bb01' tracks=…`. The PNG shows fists up **and** legs in a bent combat
  stance. This is the proof that lower+upper layering works.
- **Mix halves.** Cast arms over walking legs:
  `bin/render.sh artifacts/skeletal-animation/cast-walk.png VELLICHOR_PC=1,1 VELLICHOR_ANIM=mb01 VELLICHOR_ANIM_BASE=wlk0 VELLICHOR_ANIM_SEEK=0.3`.
  Status: `base 'wlk0' … + upper 'mb01' …`. Hands raised to cast while the legs stride.
- **Proof.** Read `full.png` (or the relevant PNG) and the status line together. `tracks=0` or an empty
  `clips=[…]` list is a decode failure even if a body is drawn.

Known clip meanings (verified by render): `idl`=idle, `wlk`/`run`=locomotion, `bb`=fists-up guard,
`mb`=cast (hands up), `rx`=hit reaction (hunch/recoil), `gu`=emote, `std`=prone/KO.

## Gotchas

- The 0x2b header's first count is the **track count**, not the skeleton bone count. "Animates 40 of 108
  bones" is normal for an upper-half clip — not a decode bug. Verify by pairing, not by counting.
- Without a seek, the shot lands on whatever frame `SHOT_FRAME` reached — often a near-rest frame that
  looks static. Always `VELLICHOR_ANIM_SEEK` for a pose proof.
- Locomotion clips have **no** `…1` sibling; `+ upper (none)` there is correct, not a missing overlay.
- A side/back camera can hide that only one arm/leg moved. Keep the default forward camera.
