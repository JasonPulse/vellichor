using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Vellichor.UI.Menus;

/// <summary>
/// Loads the client's static game tables (spell / ability / item names + item details) once, into
/// fast lookups the menus share. Data files live in res://data (converted from the decoded DATs).
/// </summary>
public static class GameData
{
    /// Every emote the player can perform, by its retail command name (the server's xi.emote ids). The
    /// Emotes menu lists them and "/wave", "/bow" and the rest look them up here.
    public static readonly (string Name, byte Id)[] Emotes =
    {
        ("point", 0), ("bow", 1), ("salute", 2), ("kneel", 3), ("laugh", 4), ("cry", 5), ("no", 6),
        ("yes", 7), ("wave", 8), ("goodbye", 9), ("welcome", 10), ("joy", 11), ("cheer", 12), ("clap", 13),
        ("praise", 14), ("smile", 15), ("poke", 16), ("slap", 17), ("stagger", 18), ("sigh", 19),
        ("comfort", 20), ("surprised", 21), ("amazed", 22), ("stare", 23), ("blush", 24), ("angry", 25),
        ("disgusted", 26), ("muted", 27), ("doze", 28), ("panic", 29), ("grin", 30), ("dance", 31),
        ("think", 32), ("fume", 33), ("doubt", 34), ("sulk", 35), ("psych", 36), ("huh", 37),
        ("shocked", 38), ("hurray", 43), ("toss", 44), ("dance1", 65), ("dance2", 66), ("dance3", 67),
        ("dance4", 68), ("bell", 73),
    };

    /// The motion clip family each emote plays, from the race emote files (see EntityModelCache.EmoteBase):
    /// named after the motion (wav, lau, wee for cry, den for no, sl1 salute, dc0 to dc3 the dances). An
    /// emote missing here has no motion found yet and plays only its sentence.
    public static readonly Dictionary<int, string> EmoteClip = new()
    {
        [0] = "poi", [1] = "bow", [2] = "sl1", [3] = "kne", [4] = "lau", [5] = "wee", [6] = "den", [7] = "nod",
        [8] = "wav", [10] = "wel", [12] = "che", [13] = "clp", [16] = "pok", [18] = "sta", [19] = "sig",
        [20] = "cmf", [21] = "sur", [23] = "gla", [24] = "blu", [25] = "ang", [26] = "ups", [29] = "pan",
        [30] = "gut", [31] = "dc0", [32] = "thk", [33] = "fum", [34] = "why", [44] = "tos", [65] = "dc0",
        [66] = "dc1", [67] = "dc2", [68] = "dc3", [73] = "bel",
    };

    /// The clip family an emote plays, the job emote (74) included: "jb" plus the job id in base 36
    /// (jb1 Warrior, jba Bard, jbh Corsair), with the job from the emote's param. Null when none is known.
    public static string? EmoteClipFor(int emote, int param)
    {
        if (emote == 74) return param is >= 1 and <= 35 ? "jb" + "0123456789abcdefghijklmnopqrstuvwxyz"[param] : null;
        return EmoteClip.TryGetValue(emote, out var c) ? c : null;
    }

    /// The emote id for a command name ("wave"), or null.
    public static byte? EmoteId(string name)
    {
        foreach (var (n, id) in Emotes) if (n.Equals(name, System.StringComparison.OrdinalIgnoreCase)) return id;
        return null;
    }

    public readonly record struct ItemInfo(string Name, string Desc, string Type, int Stack, string Level);

    public static readonly Dictionary<ushort, string> Spells = new();
    // Key item id -> display name, generated from the server's key_item enum. 3,204 of them.
    public static readonly Dictionary<ushort, string> KeyItems = new();
    // Records of Eminence objective id -> name, taken from the comment the server's own record table
    // carries on each entry, which is the only place these names exist.
    public static readonly Dictionary<ushort, string> RoeRecords = new();
    public static readonly Dictionary<ushort, string> Abilities = new();
    public static readonly Dictionary<ushort, ItemInfo> Items = new();
    // Weapon model id -> FFXI weapon skill id (2=Dagger,3=Sword,...); lets the WS menu resolve the
    // equipped weapon's skill category. Built from data/models/weapon-skill.json (the sheath work).
    public static readonly Dictionary<int, int> WeaponSkillByModel = new();
    // Item id -> equip slot bitmask (bit i = usable in equipment slot i)
    // (LandSandBoat item_equipment.slot, data/item-equipment.json). Drives the gear-swap picker's per-slot filter.
    public static readonly Dictionary<ushort, int> ItemSlotMask = new();
    /// What it takes to wear an item, from the same table: its level, the jobs that can (bit n-1 for job n),
    /// and its superior level.
    public static readonly Dictionary<ushort, (int Level, uint Jobs, int SuperiorLevel)> ItemEquip = new();
    // Status-effect / icon id -> internal name (lowercase). From data/status-effects.json (LSB
    // status_effects table). The buff bar shows these; StatusName title-cases for display.
    public static readonly Dictionary<int, string> StatusEffects = new();

    // Zone id -> conquest region id, from data/zone-regions.json generated from the server's
    // zoneutils::GetCurrentRegion switch (235 zones across 45 regions).
    public static readonly Dictionary<int, int> ZoneRegion = new();

    /// Whether a zone has Mog Houses: the regions the server's GetMogHouseModelID knows (the three nations,
    /// Jeuno, West Aht Urhgan, the Ronfaure, Gustaberg and Sarutabaruta fronts, the Adoulin Islands).
    public static bool HasMogHouse(int zoneId) =>
        ZoneRegion.TryGetValue(zoneId, out var r) && r is 19 or 20 or 21 or 22 or 28 or 33 or 35 or 37 or 44;

    // Conquest region id -> name, from data/regions.json generated from the server's region enum.
    public static readonly Dictionary<int, string> Regions = new();

    /// Home point index -> where its crystal stands (data/homepoints.json, tools/homepoints.py from the
    /// server's homepoint table). X and Z are horizontal, Y is height, in server coordinates.
    public sealed record HomePoint(int Zone, float X, float Y, float Z, string Name);
    public static readonly Dictionary<int, HomePoint> HomePoints = new();

    /// Survival guide positions by the same kind of access bit (data/survival-guides.json, tools/teleports.py).
    public static readonly Dictionary<int, HomePoint> SurvivalGuides = new();

    /// Adoulin waypoint positions by access bit (data/waypoints.json, tools/teleports.py).
    public static readonly Dictionary<int, HomePoint> Waypoints = new();

    // Mount id -> display name, from data/mounts.json generated from the server's MOUNTTYPE enum.
    public static readonly Dictionary<int, string> Mounts = new();

    // Spell id -> element (0 none, 1 fire .. 8 dark), from data/spell-elements.json generated from the
    // server's spell_list.sql. Drives the colour of a spell's impact effect.
    public static readonly Dictionary<int, int> SpellElement = new();
    /// The effect DAT each spell and job ability plays (data/spell-effects.json, ability-effects.json, both
    /// from AltanaView's effect lists via tools/action-effects.py).
    public static readonly Dictionary<int, string> SpellEffect = new();
    public static readonly Dictionary<int, string> AbilityEffect = new();
    /// Monster skills (0x028 category 11), from AltanaView's Effect lists (monsterskill-effects.json).
    public static readonly Dictionary<int, string> MonsterSkillEffect = new();
    /// Monster skill names by the server's skill id (Windower res monster_abilities, data/monsterskill-names.json).
    public static readonly Dictionary<int, string> MonsterSkillNames = new();
    /// Weapon skills are per race (their DAT holds the swing and the effect): id -> race -> DAT.
    public static readonly Dictionary<int, Dictionary<int, string>> WeaponSkillEffect = new();
    /// For combat messages that name an action: which kind, in 0x028 numbering (4 spell, 5 item, 6 ability,
    /// 3 weapon skill). 0x029 lines carry no category, so this is how they name it (battle-message-refs.json).
    public static readonly Dictionary<int, int> BattleMessageRef = new();

    // Ability recast id (the id the 0x119 recast packet uses, NOT the ability id) -> (name, base seconds).
    // From data/recast-ids.json, generated from the server's abilities.sql recastId column.
    public static readonly Dictionary<int, (string Name, int Seconds)> RecastIds = new();

    // Merit id -> (display name, category). From data/merits.json, generated from the server's MERIT_TYPE
    // enum so the ids match the wire exactly.
    public static readonly Dictionary<ushort, (string Name, string Category)> Merits = new();
    // JOBPOINT_TYPE -> (display name, job abbreviation). From data/jobpoints.json, same provenance.
    public static readonly Dictionary<ushort, (string Name, string Job)> JobPointGifts = new();

    // Combat message id -> its log mode, or a class letter whose mode depends on who it hit
    // (data/battle-message-modes.json, generated by tools/windower-res.py; source recorded in the file).
    private static readonly Dictionary<int, string> BattleModeClass = new();

    /// The chat-log mode a combat line prints in. Class letters resolve the way Battlemod's color_filt does
    /// ("the same as using in-game colors"): damage 28 when it lands on you and 20 otherwise, misses 29/21,
    /// healing 30/22, beneficial 56/60, detrimental 57/61, resists 59/63. Unknown ids keep mode 0.
    public static byte BattleMode(int messageId, bool aimedAtMe)
    {
        if (!BattleModeClass.TryGetValue(messageId, out var v)) return 0;
        if (byte.TryParse(v, out var mode)) return mode;
        return v switch
        {
            "D" => aimedAtMe ? (byte)28 : (byte)20,
            "M" => aimedAtMe ? (byte)29 : (byte)21,
            "H" => aimedAtMe ? (byte)30 : (byte)22,
            "B" => aimedAtMe ? (byte)56 : (byte)60,
            "DB" => aimedAtMe ? (byte)57 : (byte)61,
            "R" => aimedAtMe ? (byte)59 : (byte)63,
            _ => 0,
        };
    }

    /// Status effect id -> its name as an adjective in the log ("paralyzed"; data/status-log-names.json).
    public static readonly Dictionary<ushort, string> StatusLogNames = new();

    /// Title id -> name (data/title-names.json, generated by tools/windower-res.py).
    public static readonly Dictionary<ushort, string> Titles = new();
    public static string TitleName(ushort id) => Titles.TryGetValue(id, out var t) ? t : $"title {id}";

    /// Mission names by log area (0 San d'Oria .. 14 TVR) then mission id, from data/mission-names.json
    /// (tools/log-names.py, the same reader that builds the quest names).
    public static readonly Dictionary<int, Dictionary<int, string>> MissionNames = new();

    /// Quest names by log area (0 San d'Oria .. 10 Coalition) then quest id, from data/quest-names.json
    /// (tools/quest-names.py reads the server's own quest table).
    public static readonly Dictionary<int, Dictionary<int, string>> QuestNames = new();

    /// Key item id -> its Key Items category ("Temporary Key Items", "Mounts"...), from
    /// data/keyitem-categories.json (tools/windower-res.py on Windower's key_items).
    public static readonly Dictionary<ushort, string> KeyItemCategory = new();

    /// Job trait id -> name (data/trait-names.json, generated by tools/windower-res.py from job_traits).
    public static readonly Dictionary<ushort, string> Traits = new();

    /// Spell id -> magic group (data/spell-groups.json, from the server's spell_list; tools/spell-groups.py).
    public static readonly Dictionary<ushort, byte> SpellGroups = new();
    /// Blue magic spell id -> the set points it costs (data/blue-spell-points.json, from the server's
    /// blue_spell_list; tools/blue-spell-points.py).
    public static readonly Dictionary<ushort, byte> BluePoints = new();

    /// The Magic menu's categories in retail order, as (group id, name).
    public static readonly (byte group, string name)[] MagicCategories =
    {
        (6, "White Magic"), (2, "Black Magic"), (1, "Songs"), (4, "Ninjutsu"), (5, "Summoning Magic"),
        (3, "Blue Magic"), (7, "Geomancy"), (8, "Trust"),
    };

    private static bool _loaded;

    public static void Load(string dataDir)
    {
        if (_loaded) return;
        _loaded = true;
        LoadNames(Path.Combine(dataDir, "spell_names.json"), Spells);
        LoadNames(Path.Combine(dataDir, "ability_names.json"), Abilities);
        try
        {
            using var logDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "item-log-names.json")));
            foreach (var kv in logDoc.RootElement.EnumerateObject())
                if (ushort.TryParse(kv.Name, out var lid) && kv.Value.GetArrayLength() >= 3)
                    ItemLog[lid] = (kv.Value[0].GetString() ?? "", kv.Value[1].GetString() ?? "", kv.Value[2].GetString() ?? "a");
        }
        catch (System.Exception e) when (e is IOException or JsonException) { }
        LoadNames(Path.Combine(dataDir, "keyitem_names.json"), KeyItems);
        LoadNames(Path.Combine(dataDir, "roe_names.json"), RoeRecords);
        LoadCurrencyFields(Path.Combine(dataDir, "currencies.json"));
        LoadResValues(Path.Combine(dataDir, "status-log-names.json"), StatusLogNames);
        LoadResValues(Path.Combine(dataDir, "title-names.json"), Titles);
        LoadResValues(Path.Combine(dataDir, "trait-names.json"), Traits);
        LoadResValues(Path.Combine(dataDir, "keyitem-categories.json"), KeyItemCategory);
        try
        {
            LoadLogNames(Path.Combine(dataDir, "quest-names.json"), QuestNames);
            LoadLogNames(Path.Combine(dataDir, "mission-names.json"), MissionNames);
        }
        catch (System.Exception e) when (e is IOException or JsonException) { }
        try
        {
            using var sg = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "spell-groups.json")));
            foreach (var kv in sg.RootElement.EnumerateObject())
                if (ushort.TryParse(kv.Name, out var sid)) SpellGroups[sid] = (byte)kv.Value.GetInt32();
        }
        catch (System.Exception e) when (e is IOException or JsonException) { }
        try
        {
            using var bp = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "blue-spell-points.json")));
            foreach (var kv in bp.RootElement.EnumerateObject())
                if (ushort.TryParse(kv.Name, out var bid)) BluePoints[bid] = (byte)kv.Value.GetInt32();
        }
        catch (System.Exception e) when (e is IOException or JsonException) { }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "battle-message-modes.json")));
            foreach (var kv in doc.RootElement.GetProperty("values").EnumerateObject())
                if (int.TryParse(kv.Name, out var id))
                    BattleModeClass[id] = kv.Value.ValueKind == JsonValueKind.Number ? kv.Value.GetInt32().ToString() : kv.Value.GetString() ?? "";
        }
        catch (System.Exception e) when (e is IOException or JsonException or KeyNotFoundException) { }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "models", "weapon-skill.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
                if (int.TryParse(kv.Name, out var model) && kv.Value.ValueKind == JsonValueKind.Number)
                    WeaponSkillByModel[model] = kv.Value.GetInt32();
        }
        catch { }
        try
        {
            // The server's item_equipment, exported by tools/item-equipment.sh: [level, jobs, slot, su_level].
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "item-equipment.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
                if (ushort.TryParse(kv.Name, out var id) && kv.Value.ValueKind == JsonValueKind.Array && kv.Value.GetArrayLength() >= 4)
                {
                    var a = kv.Value;
                    ItemSlotMask[id] = a[2].GetInt32();
                    ItemEquip[id] = (a[0].GetInt32(), a[1].GetUInt32(), a[3].GetInt32());
                }
        }
        catch { }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "status-effects.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
                if (int.TryParse(kv.Name, out var id) && kv.Value.GetString() is { } n) StatusEffects[id] = n;
        }
        catch { }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "item_details.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
            {
                if (!ushort.TryParse(kv.Name, out var id)) continue;
                var a = kv.Value; // [name, desc, type, stack, level]
                int len = a.GetArrayLength();
                string Str(int i) => len > i && a[i].ValueKind == JsonValueKind.String ? a[i].GetString() ?? "" : "";
                string LevelStr() => len > 4 ? (a[4].ValueKind == JsonValueKind.Number ? a[4].GetInt32().ToString() : a[4].GetString() ?? "") : "";
                int stack = len > 3 && a[3].ValueKind == JsonValueKind.Number ? a[3].GetInt32() : 1;
                Items[id] = new ItemInfo(Str(0), Str(1), Str(2), stack, LevelStr());
            }
        }
        catch { }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "zone-regions.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
                if (int.TryParse(kv.Name, out var zid)) ZoneRegion[zid] = kv.Value.GetInt32();
        }
        catch { }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "regions.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
                if (int.TryParse(kv.Name, out var rid) && kv.Value.GetString() is { } rn) Regions[rid] = rn;
        }
        catch { }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "mounts.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
                if (int.TryParse(kv.Name, out var mid) && kv.Value.GetString() is { } mn) Mounts[mid] = mn;
        }
        catch { }
        try
        {
            LoadTeleportPoints(Path.Combine(dataDir, "homepoints.json"), HomePoints);
            LoadTeleportPoints(Path.Combine(dataDir, "survival-guides.json"), SurvivalGuides);
            LoadTeleportPoints(Path.Combine(dataDir, "waypoints.json"), Waypoints);
        }
        catch (System.Exception e) when (e is IOException or JsonException or KeyNotFoundException) { }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "spell-elements.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
                if (int.TryParse(kv.Name, out var sid)) SpellElement[sid] = kv.Value.GetInt32();
        }
        catch { }
        try
        {
            using (var refs = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "battle-message-refs.json"))))
                foreach (var kv in refs.RootElement.GetProperty("values").EnumerateObject())
                    if (int.TryParse(kv.Name, out var mid)) BattleMessageRef[mid] = kv.Value.GetInt32();
            using (var ws = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "weaponskill-effects.json"))))
                foreach (var kv in ws.RootElement.EnumerateObject())
                    if (int.TryParse(kv.Name, out var wsId))
                    {
                        var byRace = WeaponSkillEffect[wsId] = new Dictionary<int, string>();
                        foreach (var r in kv.Value.EnumerateObject())
                            if (int.TryParse(r.Name, out var race) && r.Value.GetString() is { } path) byRace[race] = path;
                    }
            foreach (var (file, map) in new[] { ("spell-effects.json", SpellEffect), ("ability-effects.json", AbilityEffect), ("monsterskill-effects.json", MonsterSkillEffect), ("monsterskill-names.json", MonsterSkillNames) })
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, file)));
                foreach (var kv in doc.RootElement.EnumerateObject())
                    if (int.TryParse(kv.Name, out var sid) && kv.Value.GetString() is { } path) map[sid] = path;
            }
        }
        catch { }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "recast-ids.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
            {
                if (!int.TryParse(kv.Name, out var rid) || kv.Value.GetArrayLength() < 2) continue;
                RecastIds[rid] = (Title(kv.Value[0].GetString() ?? ""), kv.Value[1].GetInt32());
            }
        }
        catch { }
        LoadPairs(Path.Combine(dataDir, "merits.json"), (id, a, b2) => Merits[id] = (a, b2));
        LoadPairs(Path.Combine(dataDir, "jobpoints.json"), (id, a, b2) => JobPointGifts[id] = (a, b2));
    }

    /// Read a {"id": ["name", "group"]} table. Both merit and job point tables share this shape.
    private static void LoadPairs(string path, System.Action<ushort, string, string> set)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var kv in doc.RootElement.EnumerateObject())
            {
                if (!ushort.TryParse(kv.Name, out var id) || kv.Value.GetArrayLength() < 2) continue;
                set(id, kv.Value[0].GetString() ?? "", kv.Value[1].GetString() ?? "");
            }
        }
        catch { }
    }

    /// The server stores ability names lowercase with underscores ("last_resort"); make them presentable.
    private static string Title(string raw)
    {
        var parts = raw.Replace('_', ' ').Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
            parts[i] = parts[i].Length <= 2 ? parts[i].ToUpperInvariant()
                                            : char.ToUpperInvariant(parts[i][0]) + parts[i][1..];
        return string.Join(' ', parts);
    }

    public static string ItemName(ushort id) => Items.TryGetValue(id, out var i) ? i.Name : $"item#{id}";

    /// How the chat log names an item mid-sentence, from the client's item DATs
    /// (tools/item-log-names.py): "bag of herb seeds" where the menu says "Herb Seeds".
    /// plural gives "bags of herb seeds"; withArticle gives "a bag of herb seeds" / "an onion sword".
    /// Falls back to the display name when the item has no log entry.
    public static string ItemLogName(ushort id, bool plural = false, bool withArticle = false)
    {
        if (!ItemLog.TryGetValue(id, out var l)) return ItemName(id);
        if (plural) return l.plural.Length > 0 ? l.plural : l.singular;
        return withArticle ? $"{l.article} {l.singular}" : l.singular;
    }
    public static readonly Dictionary<ushort, (string singular, string plural, string article)> ItemLog = new();

    /// Whether a spell can target an ally (party / alliance / another player), so the UI should offer a
    /// sub-target picker. Bits (LSB battleentity.h): SELF 0x01, PLAYER_PARTY 0x02, ALLIANCE 0x08, PLAYER 0x10.
    public static bool SpellTargetsAlly(ushort id)
        => XiHeadless.Game.Spells.Info.TryGetValue((XiHeadless.Game.Spell)id, out var s)
           && (s.ValidTargets & (0x02 | 0x08 | 0x10)) != 0;

    /// Display name for a job ability / weaponskill id, from the generated Ability enum (the correct
    /// name source; ability_names.json is a different id space). Falls back to ability#N.
    public static string AbilityName(ushort id)
    {
        var ab = (XiHeadless.Game.Ability)id;
        return System.Enum.IsDefined(typeof(XiHeadless.Game.Ability), ab) ? MenuNames.Spaced(ab.ToString()) : $"ability#{id}";
    }

    /// Display name for a weapon skill id (the generated WeaponSkill enum, the table /ws and the Weapon
    /// Skills menu use; its ids overlap the job abilities', so the two cannot share a lookup).
    public static string WeaponSkillName(ushort id)
    {
        var ws = (XiHeadless.Game.WeaponSkill)id;
        return System.Enum.IsDefined(typeof(XiHeadless.Game.WeaponSkill), ws) ? MenuNames.Spaced(ws.ToString()) : $"weapon skill#{id}";
    }

    /// Display name for a status-effect icon id (title-cased, underscores/dashes to spaces).
    public static string StatusName(int id)
    {
        if (!StatusEffects.TryGetValue(id, out var raw) || string.IsNullOrEmpty(raw)) return $"fx#{id}";
        var parts = raw.Replace('_', ' ').Replace('-', ' ').Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
            parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1);
        return string.Join(' ', parts);
    }

    /// FFXI weapon skill id for an equipped weapon model (0 = unknown / not a weapon).
    public static int WeaponSkillType(int modelId) => WeaponSkillByModel.TryGetValue(modelId, out var s) ? s : 0;

    /// Whether an item can be worn in an equipment slot (0=main..15=back), from its slot bitmask.
    public static bool CanEquip(ushort itemId, int equipSlot)
        => ItemSlotMask.TryGetValue(itemId, out var m) && (m & (1 << equipSlot)) != 0;

    // Inventory container id (LOC_*, 0-16) -> display name. From LSB item_container.h.
    public static readonly string[] ContainerName =
    {
        "Inventory", "Mog Safe", "Storage", "Temporary", "Mog Locker", "Mog Satchel", "Mog Sack",
        "Mog Case", "Wardrobe", "Mog Safe 2", "Wardrobe 2", "Wardrobe 3", "Wardrobe 4", "Wardrobe 5",
        "Wardrobe 6", "Wardrobe 7", "Wardrobe 8", "Recycle Bin",
    };
    public static string Container(int id) => id >= 0 && id < ContainerName.Length ? ContainerName[id] : $"Bag {id}";

    // Equipment slot id (0-15) -> display name.
    public static readonly string[] SlotName =
    {
        "Main", "Sub", "Range", "Ammo", "Head", "Body", "Hands", "Legs",
        "Feet", "Neck", "Waist", "Ear 1", "Ear 2", "Ring 1", "Ring 2", "Back",
    };

    /// Hand the parser the generated currency field table. It lives here because this is where the other
    /// generated tables load, and the parser has no file access of its own.
    private static void LoadCurrencyFields(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var pkt in doc.RootElement.EnumerateObject())
            {
                var rows = new List<(string, int, int, bool)>();
                foreach (var f in pkt.Value.EnumerateArray())
                    rows.Add((f.GetProperty("n").GetString() ?? "", f.GetProperty("o").GetInt32(),
                              f.GetProperty("w").GetInt32(), f.GetProperty("s").GetInt32() != 0));
                XiHeadless.Game.PacketParsers.CurrencyFields[pkt.Name] = rows.ToArray();
            }
        }
        catch { }
    }

    /// "conquest_points_sandoria" -> "Conquest Points Sandoria". The server's field names are the only
    /// names these have, so they are title-cased rather than invented.
    public static string CurrencyName(string field)
    {
        var parts = field.Split('_', System.StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
            parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i][1..];
        return string.Join(' ', parts);
    }

    /// A teleport-point table (home points, survival guides) into bit -> where it stands.
    private static void LoadTeleportPoints(string path, Dictionary<int, HomePoint> into)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var kv in doc.RootElement.EnumerateObject())
            if (int.TryParse(kv.Name, out var id))
            {
                var v = kv.Value;
                into[id] = new HomePoint(v.GetProperty("zone").GetInt32(), v.GetProperty("x").GetSingle(),
                    v.GetProperty("y").GetSingle(), v.GetProperty("z").GetSingle(), v.GetProperty("name").GetString() ?? "");
            }
    }

    /// An area-keyed name table (quests, missions) into area -> id -> name.
    private static void LoadLogNames(string path, Dictionary<int, Dictionary<int, string>> into)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var area in doc.RootElement.EnumerateObject())
            if (int.TryParse(area.Name, out var ai))
            {
                var inner = new Dictionary<int, string>();
                foreach (var q in area.Value.EnumerateObject())
                    if (int.TryParse(q.Name, out var qi) && q.Value.GetString() is { } qn) inner[qi] = qn;
                into[ai] = inner;
            }
    }

    /// A tools/windower-res.py table of strings ({"values": {"id": "text"}}) into an id -> text map.
    private static void LoadResValues(string path, Dictionary<ushort, string> into)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var kv in doc.RootElement.GetProperty("values").EnumerateObject())
                if (ushort.TryParse(kv.Name, out var id) && kv.Value.ValueKind == JsonValueKind.String) into[id] = kv.Value.GetString()!;
        }
        catch (System.Exception e) when (e is IOException or JsonException or KeyNotFoundException) { }
    }

    private static void LoadNames(string path, Dictionary<ushort, string> into)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var kv in doc.RootElement.EnumerateObject())
                if (ushort.TryParse(kv.Name, out var id) && kv.Value.GetString() is { } n) into[id] = n;
        }
        catch { }
    }

    // FFXI job ids -> abbreviation (0 = none/monster).
    private static readonly string[] JobAbbr =
    {
        "---","WAR","MNK","WHM","BLM","RDM","THF","PLD","DRK","BST","BRD","RNG","SAM","NIN","DRG","SMN",
        "BLU","COR","PUP","DNC","SCH","GEO","RUN",
        "MON",   // 23: Monstrosity, the job a Monipulator holds as both main and support
    };
    public static string Job(int id) => id >= 0 && id < JobAbbr.Length ? JobAbbr[id] : $"job{id}";
}
