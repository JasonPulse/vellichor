# model-dat-paths.json

**2026-10-10: checked against AltanaViewer.** Every race and slot table was compared with AltanaViewer's
per-race equipment lists (DatViewer/List/PC/<race>/<slot>.csv, file path and item name), joined to the
server's model ids through Windower's item names (res/items.lua) and item_equipment. Where every Altana
row for a model id names the same file (and the id is not 0), the table now uses that file: 2,364
entries changed or added. The notes below describe how the table was built and fixed before that; where
they disagree with Altana, Altana won and renders agreed (head 4 to 6, body 111 to 113 on every race).

Maps `"<race>:<slot>"` to `{ "<model id>": "<ROM path>" }`, where slot is 2 head, 3 body, 4 hands,
5 legs, 6 feet, 7 main, 8 sub, 9 ranged. `ModelResolver.EquipPath` looks a model id up directly, so a
wrong entry silently renders the wrong armour with no error anywhere.

## Body: what the ids really map to (corrected 2026-10-09)

An earlier fix (2026-09-21, below) decided that body model id 1 is a shared "none" model, a 256-byte stub
in `ROM/157`, and shifted every body id from 2 up down by one. That broke ids 1 to 29. The server's own
model ids prove it: id 1 is the Leather Vest (and Studded Vest, Cuir Bouilli...), which drew as nothing,
so Zzthenenfen had no torso; id 3 is the Tunic, a hooded robe, and the hooded robe is `base + 3`
(Mithra `52/16`, Tarutaru `47/20`), not `base + 2`. Gear that shares a mesh has identical file sizes,
and the runs line up at `base + id` for every race: the Cloak and White Cloak (10, 11), the three
harnesses (14 to 16), the scale mails (26 to 28).

The Mithra Savage top that prompted the old fix is id 31 and really is `base + 30` (`52/43`), so the
non-Hume blocks drop a file somewhere between 29 and 31 (they keep `base + id - 1` from 30 up).

The two Hume blocks do not drop it. Checked 2026-10-10 by rendering each body id (`VELLICHOR_PC=r,1
VELLICHOR_PC_EQUIP=body=n`) against the server's item_equipment names: for Hume male and female every
entry from 30 up drew the item of the id below (31 drew the Judge's Cuirass, 32 the race's RSE top, 46
the Justaucorps, 52 Toci's Harness). The file list was right and its labels were one low, so for races 1
and 2 every id from 30 up now takes the entry of id + 1. Where id + 1 had no entry the next file number
is used, except where Hume male and female files sit side by side (one file per race per id), where the
entry was removed and falls back to the base body (male 586, 589, 8783; female 407, 586, 589, 8783).
Rendered after the change: male 30 Judge's Cuirass, 45 Justaucorps, 51 Toci's Harness, 62 Crimson Scale
Mail, 200 Shadow Breastplate; female 31 Custom Vest. Elvaan, Tarutaru, Mithra and Galka show their RSE
top at 31 under the old rule and were left alone.

Hands, legs and feet had the same one-low labels at 30 and 31 for Hume male and female (31 drew the red
Judge's gauntlets, cuisses and greaves, 32 the Custom pieces), so those two ids now take the entries of
31 and 32; rendered after, 30 is a matching red Judge's suit and 31 a matching Custom suit. Past 31 those
tables are sparse and the shift was not proven (hands 46 is an id no item uses, sitting where 45 should
be), so nothing else in them changed.

## The old id-1 convention (body corrected above; hands, legs, feet unchecked)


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
