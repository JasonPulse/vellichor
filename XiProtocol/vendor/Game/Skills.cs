using System.Collections.Generic;

namespace XiHeadless.Game;

/// Skill ids (the server's SKILLTYPE, the index into 0x062's skill_base) and the names the game shows for
/// them. One table for the status menu, the skill-up log and Windower's res.skills.
public static class Skills
{
    public static readonly IReadOnlyDictionary<int, string> Names = new Dictionary<int, string>
    {
        [1] = "Hand-to-Hand", [2] = "Dagger", [3] = "Sword", [4] = "Great Sword", [5] = "Axe", [6] = "Great Axe",
        [7] = "Scythe", [8] = "Polearm", [9] = "Katana", [10] = "Great Katana", [11] = "Club", [12] = "Staff",
        [22] = "Automaton Melee", [23] = "Automaton Archery", [24] = "Automaton Magic",
        [25] = "Archery", [26] = "Marksmanship", [27] = "Throwing", [28] = "Guarding", [29] = "Evasion",
        [30] = "Shield", [31] = "Parrying",
        [32] = "Divine Magic", [33] = "Healing Magic", [34] = "Enhancing Magic", [35] = "Enfeebling Magic",
        [36] = "Elemental Magic", [37] = "Dark Magic", [38] = "Summoning Magic", [39] = "Ninjutsu",
        [40] = "Singing", [41] = "String Instrument", [42] = "Wind Instrument", [43] = "Blue Magic",
        [44] = "Geomancy", [45] = "Handbell",
        [48] = "Fishing", [49] = "Woodworking", [50] = "Smithing", [51] = "Goldsmithing", [52] = "Clothcraft",
        [53] = "Leathercraft", [54] = "Bonecraft", [55] = "Alchemy", [56] = "Cooking", [57] = "Synergy",
    };

    public static string Name(int id) => Names.TryGetValue(id, out var n) ? n : $"skill {id}";

    /// The status menu's three pages. Automaton skills live on the Automaton page, not here.
    public static readonly int[] Combat = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 25, 26, 27, 28, 29, 30, 31 };
    public static readonly int[] Magic = { 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45 };
    public static readonly int[] Craft = { 48, 49, 50, 51, 52, 53, 54, 55, 56, 57 };
}
