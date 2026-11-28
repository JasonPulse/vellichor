# Character model

Vellichor assembles a playable-character model from a race skeleton, a face, and equipment part DATs, skins
it, and mirrors the symmetric halves so the whole body is present. This is the render that gates everything
— if a character comes out as half a body, nothing downstream matters.

## Sub-features

- `pc-assemble` builds a naked race+face body from the model tables.
- `pc-mirror` renders both left and right halves (the two-field bone mirror) — a full body, not two quarters.
- `pc-equip` dresses the body with worn equipment model ids.
- `pc-races` covers all eight races, each with correct leg/arm posing.

## How to get to it (user POV)

- In gameplay, every PC and humanoid NPC shows this assembled model (live client, not scripted here).
- For verification, select the assembled-PC viewer with `VELLICHOR_PC="race[,face]"`.

## Driving it with render.sh

Preconditions:

- `bin/doctor.sh` reports OK (or a real FFXI install is detectable).
- Forward-facing camera (default). To prove completeness you must see left AND right halves.

- **Assemble a race.** Hume Male, default idle:
  `bin/render.sh artifacts/character-model/hume-m.png VELLICHOR_PC=1,1`.
  Status: `[pc] race 1 face 1: parts=N bones=M clips=[…]`. The PNG shows a whole, upright humanoid facing
  the camera — two arms, two legs, a full torso and head, symmetric.
- **Cover the races.** Repeat for each: race `2`=HumeF `3`=ElvM `4`=ElvF `5`=TaruM `6`=TaruF `7`=Mithra
  `8`=Galka, e.g. `bin/render.sh artifacts/character-model/mithra.png VELLICHOR_PC=7,1`. Each must be a
  whole body with legs straight/together (not crossed, not splayed to one side).
- **Dress it.** Add equipment model ids:
  `bin/render.sh artifacts/character-model/equipped.png VELLICHOR_PC=1,1 VELLICHOR_PC_EQUIP="body=135,head=12"`.
  The PNG shows the armor on the body; `parts=` in the status line rises accordingly.
- **Proof.** Read each PNG and confirm both lateral halves are present (mirror), plus the `bones=`/`parts=`
  status line. A body missing an arm/leg half, or with `parts=0`, is a failure.

## Gotchas

- A side or back camera hides a missing lateral half — the classic "looks fine from here, but it's half a
  body" trap. Always the default forward camera for a completeness proof.
- `bones=` should match the race's skeleton (HumeM 94, HumeF 97, Elvaan 99, TaruM 93, Mithra 108,
  Galka 107). A wildly smaller count means the skeleton didn't load.
- Taru Female (race 6) reuses race 5's skeleton with its own catalog entry — a missing TaruF is a catalog
  gap, not a decode bug.
- With no corpus and no installed FFXI, `[install]` prints and the viewer bails — a precondition failure.
