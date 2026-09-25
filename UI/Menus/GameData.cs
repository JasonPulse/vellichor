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
    // Item id -> equip slot bitmask (bit i = usable in equipment slot i). From data/item-slots.json
    // (built from LandSandBoat item_equipment.slot). Drives the gear-swap picker's per-slot filter.
    public static readonly Dictionary<ushort, int> ItemSlotMask = new();
    // Status-effect / icon id -> internal name (lowercase). From data/status-effects.json (LSB
    // status_effects table). The buff bar shows these; StatusName title-cases for display.
    public static readonly Dictionary<int, string> StatusEffects = new();

    // Zone id -> conquest region id, from data/zone-regions.json generated from the server's
    // zoneutils::GetCurrentRegion switch (235 zones across 45 regions).
    public static readonly Dictionary<int, int> ZoneRegion = new();

    // Conquest region id -> name, from data/regions.json generated from the server's region enum.
    public static readonly Dictionary<int, string> Regions = new();

    // Mount id -> display name, from data/mounts.json generated from the server's MOUNTTYPE enum.
    public static readonly Dictionary<int, string> Mounts = new();

    // Spell id -> element (0 none, 1 fire .. 8 dark), from data/spell-elements.json generated from the
    // server's spell_list.sql. Drives the colour of a spell's impact effect.
    public static readonly Dictionary<int, int> SpellElement = new();

    // Ability recast id (the id the 0x119 recast packet uses, NOT the ability id) -> (name, base seconds).
    // From data/recast-ids.json, generated from the server's abilities.sql recastId column.
    public static readonly Dictionary<int, (string Name, int Seconds)> RecastIds = new();

    // Merit id -> (display name, category). From data/merits.json, generated from the server's MERIT_TYPE
    // enum so the ids match the wire exactly.
    public static readonly Dictionary<ushort, (string Name, string Category)> Merits = new();
    // JOBPOINT_TYPE -> (display name, job abbreviation). From data/jobpoints.json, same provenance.
    public static readonly Dictionary<ushort, (string Name, string Job)> JobPointGifts = new();

    private static bool _loaded;

    public static void Load(string dataDir)
    {
        if (_loaded) return;
        _loaded = true;
        LoadNames(Path.Combine(dataDir, "spell_names.json"), Spells);
        LoadNames(Path.Combine(dataDir, "ability_names.json"), Abilities);
        LoadNames(Path.Combine(dataDir, "keyitem_names.json"), KeyItems);
        LoadNames(Path.Combine(dataDir, "roe_names.json"), RoeRecords);
        LoadCurrencyFields(Path.Combine(dataDir, "currencies.json"));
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
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "item-slots.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
                if (ushort.TryParse(kv.Name, out var id) && kv.Value.ValueKind == JsonValueKind.Number)
                    ItemSlotMask[id] = kv.Value.GetInt32();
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
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "spell-elements.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
                if (int.TryParse(kv.Name, out var sid)) SpellElement[sid] = kv.Value.GetInt32();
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
        "Wardrobe 6", "Wardrobe 7", "Wardrobe 8",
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
    };
    public static string Job(int id) => id >= 0 && id < JobAbbr.Length ? JobAbbr[id] : $"job{id}";
}
