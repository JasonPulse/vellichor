using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using XiHeadless.Game;

namespace Vellichor.Render;

/// <summary>
/// Turns an entity's network "look" into ROM DAT paths for its model, using the community-harvested
/// FFXI model tables (Vanalytics/AltanaView, MIT data under data/models/): per-(race,slot) equipment
/// model files, per-race face files, and a name-keyed monster/NPC model list. There is no clean
/// arithmetic formula for the general case (expansion gear/monsters are scattered), so these tables are
/// the source of truth; file-id→path is otherwise handled by DatArchive/FTABLE.
///
/// - Monster / simple NPC (look type 0): one self-contained DAT (embedded skeleton+anim).
/// - PC / humanoid NPC (look type 1): a race SKELETON DAT + per-slot equipment/face mesh DATs that bind
///   to the shared skeleton (see <see cref="PcRecipe"/>).
/// Paths validated against this corpus (they matched the shipped tables exactly).
/// </summary>
public sealed class ModelResolver
{
    private readonly string _corpus;
    private Dictionary<string, Dictionary<int, string>>? _model;    // "race:slot" -> modelId -> ROM path
    private Dictionary<int, List<string>>? _face;                   // race -> face index -> ROM path
    private Dictionary<string, string>? _npcByName;                 // monster/NPC name -> ROM path
    private Dictionary<int, int>? _weaponSkill;                     // weapon model id -> FFXI weapon skill (for sheathing)

    // Per-race skeleton DATs (Vanalytics SKELETON_PATHS; race 6 Taru♀ reuses race 5).
    private static readonly Dictionary<int, string> Skeleton = new()
    {
        [1] = "ROM/27/82.dat", [2] = "ROM/32/58.dat", [3] = "ROM/37/31.dat", [4] = "ROM/42/4.dat",
        [5] = "ROM/46/93.dat", [6] = "ROM/46/93.dat", [7] = "ROM/51/89.dat", [8] = "ROM/56/59.dat",
    };

    // Wire equipment slots -> Vanalytics slotId (0=Race,1=Face reserved). Visible armor = head..feet.
    private const int SlotHead = 2, SlotBody = 3, SlotHands = 4, SlotLegs = 5, SlotFeet = 6, SlotMain = 7, SlotSub = 8, SlotRanged = 9;

    public ModelResolver(string corpusDir, string dataDir)
    {
        _corpus = corpusDir;
        try
        {
            _model = LoadModelPaths(Path.Combine(dataDir, "model-dat-paths.json"));
            _face = LoadFacePaths(Path.Combine(dataDir, "face-paths.json"));
            _npcByName = LoadNpcPaths(Path.Combine(dataDir, "npc-model-paths.json"));
            _weaponSkill = LoadWeaponSkill(Path.Combine(dataDir, "weapon-skill.json"));
            _battleAnims = LoadBattleAnims(Path.Combine(dataDir, "animation-paths.json"));
        }
        catch { /* tables missing -> resolver yields nothing, renderer uses capsules */ }
    }

    public bool Ready => _model is not null;

    /// Absolute corpus path for a ROM-relative "ROM/dir/file.dat" (normalizing case/separators), or null
    /// if the file isn't present.
    private string? Abs(string? romPath)
    {
        if (string.IsNullOrEmpty(romPath)) return null;
        var rel = romPath.Replace('/', Path.DirectorySeparatorChar);
        if (rel.EndsWith(".dat")) rel = rel[..^4] + ".DAT";
        var full = Path.Combine(_corpus, rel);
        return File.Exists(full) ? full : null;
    }

    /// Monster / simple NPC (look type 0): resolve by entity name via the harvested NPC list. Returns the
    /// self-contained model DAT path, or null.
    public string? MonsterPath(string name)
    {
        if (_npcByName is null || string.IsNullOrEmpty(name)) return null;
        if (_npcByName.TryGetValue(Norm(name), out var p)) return Abs(p);
        return null;
    }

    /// PC / humanoid NPC (look type 1): the race skeleton DAT + the ordered list of part DATs (face +
    /// visible armor slots + weapons), each resolved to an absolute path. Unequipped visible armor uses
    /// model 0 (the naked body part). Returns null if the race/skeleton is unknown.
    // Grip bone per race for attaching WEAPONS (which are rigid meshes that otherwise skin to a root bone at
    // the origin and end up at the feet). +Z hand = main (right), -Z hand = sub (left). Found by dumping each
    // skeleton's bind pose (the palm = upper-body, laterally-offset, finger-rich bone). See ffxi-model notes.
    private static readonly Dictionary<int, (int main, int sub)> HandBones = new()
    {
        [1] = (80, 66), [2] = (47, 62), [3] = (61, 47), [4] = (88, 74),
        // Taru (5, and 6 which reuses it): (20,34) were the clavicles, so weapons floated at the chest.
        // The real palms are 22 (+Z, main/right) and 36 (-Z, sub/left) — verified by rest-pose lateral offset.
        [5] = (22, 36), [6] = (22, 36), [7] = (58, 73), [8] = (68, 55),
    };

    // Sheath mount per (race, weapon SKILL): anchor bone + rotation (pitch,yaw,roll degrees) in the bone's
    // local frame + a position nudge. Skill-specific because e.g. a great AXE's broad head and a great SWORD's
    // flat blade need different rolls (~90° apart) even though both go on the back. Tuned by render against
    // Jason's reference shots on Mithra (race 7); other races fall back to in-hand until tuned. Skill ids:
    // 2 Dagger, 3 Sword, 4 GreatSword, 5 Axe, 6 GreatAxe, 7 Scythe, 8 Polearm, 9 Katana, 10 GreatKatana,
    // 11 Club, 12 Staff. See ffxi-weapon-sheath notes.
    private static readonly Dictionary<(int race, int skill), (int bone, float pitch, float yaw, float roll, float px, float py, float pz)> WeaponMounts = new()
    {
        // Mithra (7). Hips: bone 20 = right, bone 18 = left, pitch 90 = blade down. Back: bone 2, pitch -90 = up.
        [(7, 2)]  = (20, 90f, 0f, 0f, 0f, 0f, 0f),    // Dagger      -> right hip
        [(7, 3)]  = (18, 90f, 0f, 0f, 0f, 0f, 0f),    // Sword       -> left hip
        [(7, 5)]  = (18, 90f, 0f, 0f, 0f, 0f, 0f),    // Axe (1H)    -> left hip
        [(7, 9)]  = (18, 90f, 0f, 0f, 0f, 0f, 0f),    // Katana      -> left hip
        [(7, 11)] = (18, 90f, 0f, 0f, 0f, 0f, 0f),    // Club        -> left hip
        [(7, 4)]  = (2, -65f, 0f, 25f, 0.15f, 0.30f, 0.20f), // GreatSword -> back, edge out. The zero
                                                              // offset ran it up the spine centreline and
                                                              // out through the skull; X clears the torso,
                                                              // Y drops the grip to shoulder height, Z sits
                                                              // it behind the back.
        [(7, 10)] = (18, 120f, 0f, 30f, 0f, 0f, 0f),  // GreatKatana -> LEFT HIP, angled down-back (samurai carry, the one 2H not on the back)
        [(7, 6)]  = (2, -90f, 0f, 90f, 0f, 0.3f, 0f), // GreatAxe    -> back, broad side out; +Y drops the heavy head from the ear to the shoulder
        [(7, 7)]  = (2, -90f, 0f, 90f, 0f, 0.3f, 0f), // Scythe      -> back, broad side out, same down-offset
        [(7, 8)]  = (2, -65f, 0f, 0f, 0.15f, 0.30f, 0.20f),  // Polearm -> back (pole, roll ~irrelevant)
        [(7, 12)] = (2, -65f, 0f, 0f, 0.15f, 0.30f, 0.20f),  // Staff   -> back
    };

    static float Deg(float d) => d * (float)System.Math.PI / 180f;

    /// When false, weapons render DRAWN (in the hand) instead of sheathed at rest. Showcase/portrait renderers
    /// (e.g. the xiherald front-facing portrait) set this so the weapon is visible from the front rather than
    /// hidden on the back/hip. The live game client leaves it true. Set via VELLICHOR_WEAPONS_DRAWN in Main.
    public static bool SheatheWeapons = true;

    static Dictionary<int, int>? LoadWeaponSkill(string path)
    {
        if (!File.Exists(path)) return null;
        var raw = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path));
        if (raw is null) return null;
        var d = new Dictionary<int, int>(raw.Count);
        foreach (var (k, v) in raw) if (int.TryParse(k, out var id)) d[id] = v;
        return d;
    }

    /// The sheath mount (anchor bone + local offset transform) for a weapon MODEL on a race, or null → keep it
    /// in-hand. Looks up the model's FFXI weapon skill (weapon-skill.json, from LandSandBoat item data) then the
    /// per-(race,skill) mount. Ranged skills (25/26/27) return null here — ranged is hidden at rest via its own
    /// dropped slot. H2H (1), unmapped models, and untuned races fall through to in-hand.
    (int bone, System.Numerics.Matrix4x4 offset)? WeaponMount(int race, int modelId)
    {
        if (_weaponSkill is null || !_weaponSkill.TryGetValue(modelId, out var skill)) return null;
        if (!WeaponMounts.TryGetValue((race, skill), out var m)) return null;
        var off = System.Numerics.Matrix4x4.CreateFromYawPitchRoll(Deg(m.yaw), Deg(m.pitch), Deg(m.roll))
                * System.Numerics.Matrix4x4.CreateTranslation(m.px, m.py, m.pz);
        return (m.bone, off);
    }

    // race -> ordered "Battle Stance" animation DATs (data/models/animation-paths.json). Each entry is one
    // weapon's motion set, and every set defines the SAME clip names (at00/at01 .. at40/at41 attack swings,
    // btl0/btl1 combat stance, in*/ot* unsheath/sheath), so which DAT is loaded is what picks the style.
    private Dictionary<int, List<string>>? _battleAnims;

    /// The battle motion DATs for a race, in the order the animation table lists them. Index 0 is the base
    /// set, which is what we load until the per-weapon index mapping is filled in.
    /// Number of distinct attack swings (at0N) a battle set defines. This is the set's fingerprint: the
    /// hand-to-hand set is the only one with five, and the ranged set is the only one with two. Cached
    /// because it reads the DAT.
    private readonly Dictionary<string, int> _battleAttackCount = new();

    private int AttackCount(string absPath)
    {
        if (_battleAttackCount.TryGetValue(absPath, out var n)) return n;
        n = 0;
        try
        {
            var d = File.ReadAllBytes(absPath);
            var seen = new HashSet<string>();
            bool bare = false;
            foreach (var c in Vellichor.Dat.ChunkReader.Walk(d))
            {
                if (c.Type != 0x2b) continue;
                if (c.Name.StartsWith("at") && c.Name.EndsWith("0")) seen.Add(c.Name);
                // "in0" is the unarmed draw clip and only the hand-to-hand set carries it. Every other set
                // uses a lettered draw clip (ina, inb, ... ink). Checked across three races.
                if (c.Name.StartsWith("in0")) bare = true;
            }
            n = seen.Count;
            _battleBare[absPath] = bare;
        }
        catch { }
        _battleAttackCount[absPath] = n;
        return n;
    }

    // Set path -> carries the unarmed draw clip. Filled by AttackCount, which already reads the file.
    private readonly Dictionary<string, bool> _battleBare = new();

    private bool IsBareHanded(string absPath)
    {
        AttackCount(absPath);
        return _battleBare.TryGetValue(absPath, out var b) && b;
    }

    /// Pick a battle set for a race. Selecting by index is wrong across races: the same index is a different
    /// weapon style for each one (the five-attack hand-to-hand set is index 2 for Hume male, 3 for Hume
    /// female and 1 for Mithra), so a fixed index gives most races the wrong style. Selection is therefore by
    /// fingerprint. Unarmed picks the five-swing set, which is hand-to-hand; anything else picks a
    /// three-swing set, which is the ordinary melee shape, and the specific weapon family still needs the
    /// draw-clip letter mapping (see the TODO).
    public List<string> BattleAnimPaths(int race, bool unarmed = false)
    {
        var found = new List<string>();
        if (_battleAnims is null || !_battleAnims.TryGetValue(race, out var paths) || paths.Count == 0) return found;

        int setIndex = -1;
        // VELLICHOR_BATTLESET still forces one set, for identification work.
        if (int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_BATTLESET"), out var forced)) setIndex = forced;
        else
        {
            // Unarmed is settled by direct evidence rather than by shape: the hand-to-hand set is the one
            // that carries the unarmed draw clip "in0". Swing count stays as the fallback and as the only
            // test for armed sets.
            if (unarmed)
                for (int i = 0; i < paths.Count && i < 9; i++)
                    if (Abs(paths[i]) is { } probe && IsBareHanded(probe)) { setIndex = i; break; }
            int wantSwings = unarmed ? 5 : 3;
            if (setIndex < 0)
                for (int i = 0; i < paths.Count && i < 9; i++)
                    if (Abs(paths[i]) is { } probe && AttackCount(probe) == wantSwings) { setIndex = i; break; }
            // No set with that shape: fall back to the first that defines any swing at all.
            if (setIndex < 0)
                for (int i = 0; i < paths.Count && i < 9; i++)
                    if (Abs(paths[i]) is { } probe && AttackCount(probe) > 0) { setIndex = i; break; }
        }
        if (setIndex < 0 || setIndex >= paths.Count) setIndex = 0;
        if (Abs(paths[setIndex]) is { } abs) found.Add(abs);
        return found;
    }

    private static Dictionary<int, List<string>> LoadBattleAnims(string path)
    {
        var map = new Dictionary<int, List<string>>();
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        foreach (var race in doc.RootElement.EnumerateObject())
        {
            if (!int.TryParse(race.Name, out var rid)) continue;
            foreach (var set in race.Value.EnumerateArray())
            {
                if (!set.TryGetProperty("name", out var nm) || nm.GetString() != "Battle Stance") continue;
                var list = new List<string>();
                foreach (var pth in set.GetProperty("paths").EnumerateArray())
                    if (pth.GetString() is { } sp) list.Add(sp);
                map[rid] = list;
                break;
            }
        }
        return map;
    }

    public (string skeleton, List<string> parts, List<int> forceBones, List<System.Numerics.Matrix4x4> forceOffsets)? PcRecipe(in EntityLook look)
    {
        if (_model is null || !Skeleton.TryGetValue(look.Race, out var skelRel)) return null;
        var skel = Abs(skelRel);
        if (skel is null) return null;

        int race = look.Race == 6 ? 6 : look.Race; // race 6 uses race-5 model data but its own key exists
        var parts = new List<string>();
        var forceBones = new List<int>();
        // forceOffset (parallel to forceBones): an extra transform in the forced bone's local frame, so a rigid
        // weapon can be placed/oriented (sheathed at a hip/back, blade angled) instead of dropped at the bone
        // origin. Identity for normal skinned parts and for hand-held weapons with no correction.
        var forceOffsets = new List<System.Numerics.Matrix4x4>();
        // forceBone: a weapon is rigid, so bind ALL its verts to one bone (a hand grip or a sheath anchor);
        // else it collapses to the feet. -1 = normal skinned part.
        void Add(string? p, int forceBone = -1, System.Numerics.Matrix4x4? offset = null)
        { if (p is not null) { parts.Add(p); forceBones.Add(forceBone); forceOffsets.Add(offset ?? System.Numerics.Matrix4x4.Identity); } }
        (int mainHand, int subHand) = HandBones.TryGetValue(look.Race, out var hb) ? hb : (-1, -1);

        // Face (index by the Face byte; table is 1-based F1A.. so clamp into range).
        if (_face is not null && _face.TryGetValue(look.Race, out var faces) && faces.Count > 0)
            Add(Abs(faces[System.Math.Clamp(look.Face, 0, faces.Count - 1)]));

        // The wire equipment ids carry a slot tag in the high nibble (head+0x1000 … ranged+0x8000, from the
        // server's GrapIDTbl); mask it off (& 0x0FFF) to get the actual model id the tables are keyed by.
        Add(EquipPath(race, SlotHead, look.Head & 0x0FFF));
        Add(EquipPath(race, SlotBody, look.Body & 0x0FFF));
        Add(EquipPath(race, SlotHands, look.Hands & 0x0FFF));
        Add(EquipPath(race, SlotLegs, look.Legs & 0x0FFF));
        Add(EquipPath(race, SlotFeet, look.Feet & 0x0FFF));
        // Weapons: sheath by category at rest (dagger->right hip, 1H->left hip, 2H->back), falling back to the
        // hand grip when the category is unknown or the race's sheath isn't tuned yet.
        void AddWeapon(int slot, int modelId, int handBone, bool isSub)
        {
            var path = EquipPath(race, slot, modelId);
            if (path is null) return;
            if (SheatheWeapons && WeaponMount(race, modelId) is { } wm) Add(path, wm.bone, wm.offset);  // sheathed
            else Add(path, handBone);                                                  // in-hand (identity offset)
        }
        AddWeapon(SlotMain, look.Main & 0x0FFF, mainHand, isSub: false);
        AddWeapon(SlotSub, look.Sub & 0x0FFF, subHand, isSub: true);
        // Ranged (gun/bow) is NOT shown at rest in FFXI — it only appears during ranged-attack animations.
        // We have no per-animation weapon visibility yet, so hide it entirely rather than float it at the hand.
        // TODO: show the ranged model only while a ranged (shoot) motion is playing.

        return parts.Count > 0 ? (skel, parts, forceBones, forceOffsets) : null;
    }

    /// The NAKED base body of a race as labeled (slot → DAT path) parts + the skeleton DAT — so a tool
    /// (the DAT viewer) can swap ONE slot for an arbitrary equipment DAT and preview it worn on a real
    /// body. Slots in draw order: face, head, body, hands, legs, feet. Null if the race is unknown.
    public (string skeleton, List<(string slot, string path)> parts)? PcBaseParts(int race, int face)
    {
        if (_model is null || !Skeleton.TryGetValue(race, out var skelRel)) return null;
        var skel = Abs(skelRel);
        if (skel is null) return null;
        var parts = new List<(string, string)>();
        void Add(string slot, string? p) { if (p is not null) parts.Add((slot, p)); }
        if (_face is not null && _face.TryGetValue(race, out var faces) && faces.Count > 0)
            Add("face", Abs(faces[System.Math.Clamp(face, 0, faces.Count - 1)]));
        Add("head", EquipPath(race, SlotHead, 0));
        Add("body", EquipPath(race, SlotBody, 0));
        Add("hands", EquipPath(race, SlotHands, 0));
        Add("legs", EquipPath(race, SlotLegs, 0));
        Add("feet", EquipPath(race, SlotFeet, 0));
        return parts.Count > 0 ? (skel, parts) : null;
    }

    /// Resolve one (race, slot, modelId) equipment mesh; visible armor falls back to model 0.
    private string? EquipPath(int race, int slot, int modelId)
    {
        if (_model is null) return null;
        string key = $"{race}:{slot}";
        Dictionary<int, string>? table = _model.GetValueOrDefault(key);
        if (table is null && slot == SlotSub) table = _model.GetValueOrDefault($"{race}:{SlotMain}"); // sub reuses main
        if (table is null) return null;
        if (table.TryGetValue(modelId, out var p)) return Abs(p);
        // visible armor: default to the naked model 0 when the specific id is missing
        bool visibleArmor = slot is SlotHead or SlotBody or SlotHands or SlotLegs or SlotFeet;
        if (visibleArmor && modelId != 0 && table.TryGetValue(0, out var p0)) return Abs(p0);
        return null;
    }

    private static string Norm(string s) => s.Trim().ToLowerInvariant();

    // ---- table loaders -----------------------------------------------------
    private static Dictionary<string, Dictionary<int, string>> LoadModelPaths(string path)
    {
        var result = new Dictionary<string, Dictionary<int, string>>();
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var raceSlot in doc.RootElement.EnumerateObject())
        {
            var inner = new Dictionary<int, string>();
            foreach (var kv in raceSlot.Value.EnumerateObject())
                if (int.TryParse(kv.Name, out var id) && kv.Value.GetString() is { } s) inner[id] = s;
            result[raceSlot.Name] = inner;
        }
        return result;
    }

    private static Dictionary<int, List<string>> LoadFacePaths(string path)
    {
        var result = new Dictionary<int, List<string>>();
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var race in doc.RootElement.EnumerateObject())
        {
            if (!int.TryParse(race.Name, out var r)) continue;
            var list = new List<string>();
            foreach (var e in race.Value.EnumerateArray())
                if (e.TryGetProperty("path", out var p) && p.GetString() is { } s) list.Add(s);
            result[r] = list;
        }
        return result;
    }

    private static Dictionary<string, string> LoadNpcPaths(string path)
    {
        var result = new Dictionary<string, string>();
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var e in doc.RootElement.EnumerateArray())
            if (e.TryGetProperty("name", out var n) && e.TryGetProperty("path", out var p)
                && n.GetString() is { } name && p.GetString() is { } pth)
                result[Norm(name)] = pth;
        return result;
    }
}
