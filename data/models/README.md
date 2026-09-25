# model-dat-paths.json

Maps `"<race>:<slot>"` to `{ "<model id>": "<ROM path>" }`, where slot is 2 head, 3 body, 4 hands,
5 legs, 6 feet, 7 main, 8 sub, 9 ranged. `ModelResolver.EquipPath` looks a model id up directly, so a
wrong entry silently renders the wrong armour with no error anywhere.

## The id-1 convention (body, hands, legs, feet)

Within a race, each slot owns a contiguous block of DAT files, and the blocks sit end to end. The
mapping inside a block is NOT `file = base + id`, because **model id 1 is the shared "none" model**, a
single DAT far outside the block (`ROM/157/xx`, `ROM/13x/xx`) reused by several races:

```
id 0      -> block base
id 1      -> the shared none-model      (NOT base + 1)
id >= 2   -> base + (id - 1)
```

Mithra (race 7) body is `ROM/52/13..56`, so id 0 is `52/13`, id 1 is `157/49`, and id 31 is `52/43`.

## The bug this file was fixed for (2026-09-21)

The body table for races 1, 2, 4, 5, 6, 7 and 8 had no id-1 none-model and ran straight through
(`id 1 -> base+1`, `id 2 -> base+2`, ...), so **every body model from id 1 up resolved one DAT too
high**. Race 3 already carried the none-model and was correct, which is what identified the pattern:
one slot out of four, seven races out of eight.

Reported as the Mithra RSE2 "Savage" set rendering wrong everywhere except the legs. The whole RSE2
set is `MId 31` in all four slots (`item_equipment`: savage_separates, savage_gauntlets,
savage_loincloth, savage_gaiters), so one id has to resolve correctly in four different blocks.
Hands, legs and feet already did; body was the odd one out.

If you regenerate this file, check the convention holds:

```
python3 - <<'PY'
import json,re
d=json.load(open("data/models/model-dat-paths.json"))
for r in range(1,9):
    for s in (3,4,5,6):
        a=re.match(r"ROM/(\d+)/(\d+)\.dat$", d[f"{r}:{s}"]["0"])
        b=re.match(r"ROM/(\d+)/(\d+)\.dat$", d[f"{r}:{s}"]["1"])
        if a.group(1)==b.group(1) and int(b.group(2))==int(a.group(2))+1:
            print(f"race {r} slot {s}: id 1 is block+1, the none-model is MISSING")
PY
```
