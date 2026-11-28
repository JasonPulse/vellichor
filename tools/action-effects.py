#!/usr/bin/env python3
"""Build data/spell-effects.json, ability-effects.json and weaponskill-effects.json: which effect DAT each
action plays.

AltanaView's effect lists (vendored in the DatViewer repo at List/Effect/<list>.csv) name each effect DAT
as "dir/file,Name" (Fire is 11/17, so ROM/11/17.DAT). Windower's res/spells.lua and res/job_abilities.lua
give each action's id by its English name; job ability ids are the server's (Berserk is 31 in both). An
action is written only when its name matches exactly one id.

Monster skills come from AltanaView's Effect1..Effect9 lists, rows "Family (Skill Name)", joined to
res/monster_abilities.lua. A name used by one id maps directly; a name several ids share (Photosynthesis is
304, 324 and 3352) is paired in order, ids ascending against the rows as listed, and only when the counts
match. That pairing is a guess from the lists' layout, not a rule read from the game.

Weapon skills are per race: List/PC/<race>/Action.csv names each one's DAT (Hume male Fast Blade is
76/30), which holds the swing motions and the effect together; res/weapon_skills.lua gives the ids.

Also writes data/monsterskill-names.json (id -> name) from the same res table.

Usage:
    python3 -I tools/action-effects.py ~/Code/Godot/DatViewer/List/Effect res data
"""

import json
import re
import sys

SPELL_LISTS = ("WhiteMagic", "BlackMagic", "BlueMagic", "Song", "Ninjutsu", "SummoningMagic", "Geomancer")
ABILITY_LISTS = ("Ability", "Corsair", "RuneFencer")


def entries(res_lua):
    """(id, English name) for every row of a Windower res table."""
    for m in re.finditer(r'\[(\d+)\] = \{id=\d+,en="((?:[^"\\]|\\.)*)"', open(res_lua, encoding="utf-8").read()):
        yield int(m.group(1)), m.group(2)


def names(res_lua):
    ids = {}
    for i, en in entries(res_lua):
        ids.setdefault(en.lower(), []).append(i)
    return ids


def build(list_dir, lists, ids, out_path):
    out, unmatched = {}, 0
    for name in lists:
        try:
            lines = open(f"{list_dir}/{name}.csv", encoding="utf-8", errors="replace").read().splitlines()
        except FileNotFoundError:
            continue
        for line in lines:
            m = re.match(r"^(\d+)/(\d+),(.+)$", line.strip())
            if not m:
                continue
            hit = ids.get(re.sub(r"\s*\(.*?\)\s*$", "", m.group(3)).strip().lower(), [])
            if len(hit) == 1:
                out[str(hit[0])] = f"ROM/{m.group(1)}/{m.group(2)}.DAT"
            else:
                unmatched += 1
    json.dump(dict(sorted(out.items(), key=lambda kv: int(kv[0]))), open(out_path, "w"), indent=0)
    print(f"{out_path}: {len(out)} mapped, {unmatched} list rows unmatched")


RACES = {"HumeM": [1], "HumeF": [2], "ElvaanM": [3], "ElvaanF": [4], "Tarutaru": [5, 6], "Mithra": [7], "Galka": [8]}


def build_weapon_skills(pc_dir, ids, out_path):
    out = {}
    for folder, races in RACES.items():
        try:
            lines = open(f"{pc_dir}/{folder}/Action.csv", encoding="utf-8", errors="replace").read().splitlines()
        except FileNotFoundError:
            continue
        for line in lines:
            m = re.match(r"^(\d+)/(\d+),(.+)$", line.strip())
            if not m:
                continue
            hit = ids.get(re.sub(r"\s*\(.*?\)\s*$", "", m.group(3)).strip().lower(), [])
            if len(hit) == 1:
                for r in races:
                    out.setdefault(str(hit[0]), {})[str(r)] = f"ROM/{m.group(1)}/{m.group(2)}.DAT"
    json.dump(dict(sorted(out.items(), key=lambda kv: int(kv[0]))), open(out_path, "w"), indent=0)
    print(f"{out_path}: {len(out)} weapon skills mapped")


def build_monster_skills(list_dir, ids, out_path):
    rows = {}
    for n in range(1, 10):
        try:
            lines = open(f"{list_dir}/Effect{n}.csv", encoding="utf-8", errors="replace").read().splitlines()
        except FileNotFoundError:
            continue
        for line in lines:
            m = re.match(r"^(\d+)/(\d+),.*\(([^()]+)\)\s*$", line.strip())
            if m:
                rows.setdefault(m.group(3).strip().lower(), []).append(f"ROM/{m.group(1)}/{m.group(2)}.DAT")
    out = {}
    for name, paths in rows.items():
        hit = sorted(ids.get(name, []))
        if len(hit) == 1:
            out[str(hit[0])] = paths[0]
        elif len(hit) > 1 and len(hit) == len(paths):
            for i, p in zip(hit, paths):
                out[str(i)] = p
    json.dump(dict(sorted(out.items(), key=lambda kv: int(kv[0]))), open(out_path, "w"), indent=0)
    print(f"{out_path}: {len(out)} monster skills mapped")


def main():
    list_dir, res_dir, data_dir = sys.argv[1:4]
    build(list_dir, SPELL_LISTS, names(f"{res_dir}/spells.lua"), f"{data_dir}/spell-effects.json")
    build(list_dir, ABILITY_LISTS, names(f"{res_dir}/job_abilities.lua"), f"{data_dir}/ability-effects.json")
    build_monster_skills(list_dir, names(f"{res_dir}/monster_abilities.lua"), f"{data_dir}/monsterskill-effects.json")
    build_weapon_skills(list_dir.rstrip("/").rsplit("/", 1)[0] + "/PC", names(f"{res_dir}/weapon_skills.lua"),
                        f"{data_dir}/weaponskill-effects.json")
    # Monster skill names by id (the server's mob_skill_id; res ids match it: 289 Stone Throw, 300 Head Butt),
    # for the combat lines that name one ("readies", "uses").
    skill_names = {str(i): en for i, en in entries(f"{res_dir}/monster_abilities.lua")}
    json.dump(skill_names, open(f"{data_dir}/monsterskill-names.json", "w"), indent=0)
    print(f"{data_dir}/monsterskill-names.json: {len(skill_names)} names")


if __name__ == "__main__":
    main()
