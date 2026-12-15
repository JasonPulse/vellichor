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
    // The weapon sockets of a race skeleton: (right hand, left hand) joints, read from the skeleton's own
    // joint-reference table (refs 127 and 126). A drawn weapon's grip takes the socket's transform, as retail does
    // (GordianXI EntityModelLoader.ResolveWeaponParentOverrides). This replaced a per-race table picked by eye, whose
    // joints sat a few links up the arm and on the wrong side for most races: blades came out through the wrist and
    // upside down. Cached per skeleton path.
    private readonly Dictionary<string, int[]> _jointRefs = new();

    int[] JointRefs(string skelPath)
    {
        if (_jointRefs.TryGetValue(skelPath, out var refs)) return refs;
        refs = System.Array.Empty<int>();
        var d = File.ReadAllBytes(skelPath);
        foreach (var c in Vellichor.Dat.ChunkReader.Walk(d))
        {
            if (c.Type != 0x29) continue;
            refs = Vellichor.Dat.ModelDecoder.DecodeSkeleton(d[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)]).JointRefs;
            break;
        }
        return _jointRefs[skelPath] = refs;
    }

    (int main, int sub) HandSockets(string skelPath)
        => JointRefs(skelPath) is { Length: > 127 } r ? (r[127], r[126]) : (-1, -1);

    /// A weapon DAT's mount: Info (0x45) byte 6, a joint-reference index, or -1.
    static int WeaponMountRef(string weaponPath)
    {
        try
        {
            var d = File.ReadAllBytes(weaponPath);
            foreach (var c in Vellichor.Dat.ChunkReader.Walk(d))
                if (c.Type == 0x45 && c.PayloadLength > 6) return d[c.PayloadOffset + 6] is var b && b != 0xFF ? b : -1;
        }
        catch { }
        return -1;
    }

    private readonly Dictionary<(string, string, int), int> _drawnHand = new();

    /// Which hand socket a drawn main weapon belongs in: the one its mount joint sits on in the battle stance.
    /// Retail stance clips carry the weapon's mount (Info byte 6, a joint reference) onto the hand that holds it,
    /// and that is not always the right one: the Mithra polearm stance puts the spear's mount in her LEFT fist
    /// (retail footage: spear level at the waist, left hand leading). Forcing every main weapon into the right
    /// hand stood that spear point-down at her feet. The weapon then takes the socket's transform, as retail does.
    /// Poses btl0 then btl1 at frame 0 with additive keys; returns the right socket when anything is missing.
    int DrawnMainHand(string skelPath, string? packPath, string weaponPath)
    {
        var refs = JointRefs(skelPath);
        if (refs.Length <= 127) return -1;
        int right = refs[127], left = refs[126];
        int mountRef = WeaponMountRef(weaponPath);
        if (packPath is null || mountRef < 0 || mountRef >= refs.Length) return right;
        if (_drawnHand.TryGetValue((skelPath, packPath, mountRef), out var cached)) return cached;
        int hand = right;
        try
        {
            Vellichor.Dat.ModelDecoder.Skeleton? sk = null;
            var sd = File.ReadAllBytes(skelPath);
            foreach (var c in Vellichor.Dat.ChunkReader.Walk(sd))
                if (c.Type == 0x29) { sk = Vellichor.Dat.ModelDecoder.DecodeSkeleton(sd[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)]); break; }
            var clips = new Dictionary<string, Vellichor.Dat.ModelDecoder.Animation>();
            var pd = File.ReadAllBytes(packPath);
            foreach (var c in Vellichor.Dat.ChunkReader.Walk(pd))
                if (c.Type == 0x2b && c.Name is "btl0" or "btl1")
                    clips[c.Name] = Vellichor.Dat.ModelDecoder.DecodeAnimation(pd[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)]);
            if (sk is not null && clips.Count > 0)
            {
                var bones = sk.Bones;
                int n = bones.Length;
                var key = new Dictionary<int, (System.Numerics.Quaternion q, System.Numerics.Vector3 t)>();
                foreach (var name in new[] { "btl0", "btl1" })
                    if (clips.TryGetValue(name, out var a))
                        foreach (var tr in a.Tracks) if (tr.Keys.Length > 0) key[tr.Bone] = (tr.Keys[0].Rot, tr.Keys[0].Trans);
                var wq = new System.Numerics.Quaternion[n];
                var wt = new System.Numerics.Vector3[n];
                var done = new bool[n];
                void World(int i)
                {
                    if (done[i]) return;
                    var b = bones[i];
                    var rq = System.Numerics.Quaternion.Normalize(new System.Numerics.Quaternion(b.Qx, b.Qy, b.Qz, b.Qw));
                    var rt = new System.Numerics.Vector3(b.Tx, b.Ty, b.Tz);
                    var q = rq; var t = rt;
                    if (key.TryGetValue(i, out var k))
                    {
                        q = System.Numerics.Quaternion.Normalize(k.q * rq);
                        t = rt + System.Numerics.Vector3.Transform(k.t, rq);
                    }
                    int p = b.Parent;
                    if (p < 0 || p >= n || p == i) { wq[i] = q; wt[i] = t; }
                    else
                    {
                        World(p);
                        wq[i] = System.Numerics.Quaternion.Normalize(wq[p] * q);
                        wt[i] = wt[p] + System.Numerics.Vector3.Transform(t, wq[p]);
                    }
                    done[i] = true;
                }
                int mount = refs[mountRef];
                if (mount < n && right < n && left < n)
                {
                    World(mount); World(right); World(left);
                    if (System.Numerics.Vector3.Distance(wt[mount], wt[left]) < System.Numerics.Vector3.Distance(wt[mount], wt[right])) hand = left;
                }
            }
        }
        catch { }
        return _drawnHand[(skelPath, packPath, mountRef)] = hand;
    }

    // Where a sheathed weapon sits, in the character's own model space (see ModelDecoder: a forced part
    // with a model-space offset is placed by that offset alone, so one pose serves every race). The axes,
    // established by moving a weapon 0.4 along one at a time and reading the baked bounds back:
    //   +X forward, +Y DOWN (feet at 0, head top at -H), +Z the character's left.
    // Every weapon DAT shares an origin at the grip with the blade running along -Z, so one rotation per
    // weapon kind works for all of them: pitch 90 stands a one-hander blade-down, and the roll tips the
    // tip back so it does not plant straight into the ground.
    // Tuned by render on a Tarutaru (TunedHeight) with the Onion Sword and the Butterfly Axe, checked
    // against the Elvaan and the Galka, whose bodies are twice the size.
    private static readonly Dictionary<int, (float pitch, float yaw, float roll, float px, float py, float pz)> SheathPoses = new()
    {
        // One-handers: left hip, blade down, angled back.
        [2]  = (90f, 0f, -30f, 0f, -0.40f, 0.21f),   // Dagger
        [3]  = (90f, 0f, -30f, 0f, -0.40f, 0.21f),   // Sword
        [5]  = (90f, 0f, -30f, 0f, -0.40f, 0.21f),   // Axe
        [9]  = (90f, 0f, -30f, 0f, -0.40f, 0.21f),   // Katana
        [11] = (90f, 0f, -30f, 0f, -0.40f, 0.21f),   // Club
        // Two-handers: across the back, head up over the shoulder.
        [4]  = (-115f, 0f, 25f, -0.14f, -0.48f, 0.05f),  // GreatSword
        [6]  = (-115f, 0f, 25f, -0.14f, -0.48f, 0.05f),  // GreatAxe
        [7]  = (-115f, 0f, 25f, -0.14f, -0.48f, 0.05f),  // Scythe
        [8]  = (-115f, 0f, 25f, -0.14f, -0.48f, 0.05f),  // Polearm
        [10] = (-115f, 0f, 25f, -0.14f, -0.48f, 0.05f),  // GreatKatana
        [12] = (-115f, 0f, 25f, -0.14f, -0.48f, 0.05f),  // Staff
    };

    /// Each race's standing height in model units (the top of its head mesh), measured once with
    /// VELLICHOR_PARTBOUNDS. A sheath pose is a fraction of the body, so it scales by this; the weapon
    /// itself is one size for everyone, which is why a Taru's axe hangs past its feet and a Galka's does not.
    private static readonly Dictionary<int, float> RaceHeight = new()
    {
        [1] = 1.79f, [2] = 1.67f, [3] = 2.08f, [4] = 1.96f,
        [5] = 0.99f, [6] = 1.01f, [7] = 1.69f, [8] = 2.31f,
    };
    private const float TunedHeight = 1.01f;   // the Tarutaru the poses were tuned on

    /// Back weapons' depth behind the body per race (model units), where height scaling put them off the back.
    /// Hume male and Galka measured; the other slim races take the Hume value until measured.
    private static readonly Dictionary<int, float> BackDepth = new()
    {
        [1] = -0.10f, [2] = -0.10f, [3] = -0.10f, [4] = -0.10f, [5] = -0.14f, [6] = -0.14f, [7] = -0.10f, [8] = -0.34f,
    };

    /// Hip weapons' distance out from the body's centre per race (model units). Hume male and Galka measured by
    /// front renders; the other slim races take the Hume value, Tarutaru keeps its tuned 0.21.
    private static readonly Dictionary<int, float> HipWidth = new()
    {
        [1] = 0.20f, [2] = 0.20f, [3] = 0.20f, [4] = 0.20f, [5] = 0.21f, [6] = 0.21f, [7] = 0.20f, [8] = 0.38f,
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
        if (!SheathPoses.TryGetValue(skill, out var m)) return null;   // hand-to-hand and ranged stay as they are
        float s = (RaceHeight.TryGetValue(race, out var h) ? h : TunedHeight) / TunedHeight;
        // How far behind the body a back weapon sits follows the body's thickness, not its height: scaled by
        // height, a Hume's great axe hung a hand's width off its back (Jason: "floating on the back"). Measured
        // by side renders with VELLICHOR_WEAP_POS: the shaft meets the back at -0.10 on a Hume, -0.34 on a Galka.
        float px = m.px < 0 && BackDepth.TryGetValue(race, out var d) ? d : m.px * s;
        // Hip weapons likewise: out from the hip by the body's width, not its height (the dagger hung clear of a
        // Hume's hip at 0.37; it meets the hip at 0.20, a Galka's at 0.38).
        float pz = m.pz > 0.15f && HipWidth.TryGetValue(race, out var w) ? w : m.pz * s;
        var off = System.Numerics.Matrix4x4.CreateFromYawPitchRoll(Deg(m.yaw), Deg(m.pitch), Deg(m.roll))
                * System.Numerics.Matrix4x4.CreateTranslation(px, m.py * s, pz);
        // Bone 1 is the first bone under the root on every race: a sheathed weapon rides the torso. In
        // model space the bone does not place the weapon, it only says what it moves with.
        return (1, off);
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
    /// GordianXI (CharacterEquipmentResolver, MIT, after xi-model-viewer's characters.json) found the pack named in the
    /// data: the main weapon DAT's Info (0x45) byte 3 is a weapon animation type, numbered per race, and each race maps the
    /// 16 types to its battle packs below. Bare hands fight as the race's hand-to-hand type (Hume male 2, Hume female 3,
    /// Elvaan female and Mithra 1, the rest 0), the one pack with the off-hand and kick swings (bti*, cti*, dti*). The
    /// fingerprint below stays as the fallback for a weapon whose DAT gives no usable type.
    private static readonly Dictionary<int, int> UnarmedType = new() { [1] = 2, [2] = 3, [3] = 0, [4] = 1, [5] = 0, [6] = 0, [7] = 1, [8] = 0 };
    private static readonly Dictionary<int, (int Folder, int File)[]> BattlePackByType = new()
    {
        [1] = new[] { (32, 13), (32, 14), (32, 15), (32, 16), (32, 17), (32, 18), (32, 19), (98, 55), (32, 20), (32, 13), (32, 21), (32, 13), (32, 13), (32, 13), (32, 13), (32, 13) },
        [2] = new[] { (36, 117), (36, 118), (36, 119), (36, 120), (36, 121), (36, 122), (98, 86), (36, 123), (36, 117), (36, 117), (36, 124), (36, 117), (36, 117), (36, 117), (36, 117), (36, 117) },
        [3] = new[] { (41, 84), (41, 85), (41, 86), (98, 117), (41, 87), (41, 88), (41, 89), (41, 90), (41, 91), (41, 92), (41, 93), (41, 84), (41, 84), (41, 84), (41, 84), (41, 84) },
        [4] = new[] { (46, 57), (46, 58), (46, 59), (46, 60), (46, 57), (99, 20), (46, 61), (99, 21), (46, 57), (46, 57), (46, 62), (46, 57), (46, 57), (46, 57), (46, 57), (46, 57) },
        [5] = new[] { (51, 19), (51, 20), (51, 21), (99, 55), (51, 22), (51, 23), (51, 19), (51, 19), (51, 19), (51, 19), (51, 24), (51, 19), (51, 19), (51, 19), (51, 19), (51, 19) },
        [7] = new[] { (56, 14), (56, 15), (56, 16), (99, 86), (56, 17), (56, 18), (56, 19), (56, 20), (56, 21), (56, 14), (56, 22), (56, 14), (56, 14), (56, 14), (56, 14), (56, 14) },
        [8] = new[] { (60, 112), (60, 113), (60, 114), (60, 115), (99, 117), (60, 116), (60, 117), (60, 118), (99, 118), (60, 112), (60, 119), (60, 112), (60, 112), (60, 112), (60, 112), (60, 112) },
    };

    /// The weapon animation type a main weapon's DAT names (Info byte 3), or -1.
    public int WeaponAnimType(int race, int mainModelId) => WeaponInfoByte(race, SlotMain, mainModelId, 3);

    /// One byte of a weapon DAT's Info (0x45) section, or -1 (missing, or 0xFF): byte 3 the animation type, 6 the mount.
    int WeaponInfoByte(int race, int slot, int modelId, int at)
    {
        if (modelId == 0 || EquipPath(race == 6 ? 6 : race, slot, modelId) is not { } path) return -1;
        try
        {
            var d = File.ReadAllBytes(path);
            foreach (var c in Vellichor.Dat.ChunkReader.Walk(d))
                if (c.Type == 0x45 && c.PayloadLength > at) return d[c.PayloadOffset + at] is var b && b != 0xFF ? b : -1;
        }
        catch { }
        return -1;
    }

    /// Per race, the weapon types that can be dual wielded (ascending) and the first main-hand and off-hand motion packs;
    /// a weapon's pack is the first plus its type's rank. The main-hand pack carries the dual-wield engaged stance
    /// (btl0/btl1) and the main swings, the off-hand pack the off-hand swings. From GordianXI CharacterEquipmentResolver
    /// (MIT), read there from the retail data. Without it a dual-wielding Mithra stood in the one-katana stance.
    private static readonly Dictionary<int, (int[] Types, (int Folder, int File) Main, (int Folder, int File) Sub)> DualWieldPacks = new()
    {
        [1] = (new[] { 0, 1, 3, 7 }, (108, 112), (108, 100)),
        [2] = (new[] { 0, 1, 2, 6 }, (110, 31), (110, 19)),
        [3] = (new[] { 1, 2, 3, 9 }, (111, 78), (111, 66)),
        [4] = (new[] { 0, 5 }, (112, 119), (112, 113)),
        [5] = (new[] { 1, 3, 4 }, (114, 29), (114, 20)),
        [7] = (new[] { 0, 2, 3, 8 }, (115, 73), (115, 61)),
        [8] = (new[] { 1, 2, 4 }, (116, 117), (116, 108)),
    };

    static string PackPath((int Folder, int File) first, int offset)
    {
        int file = first.File + offset, folder = first.Folder + file / 128;
        return $"ROM/{folder}/{file % 128}.dat";
    }

    public List<string> BattleAnimPaths(int race, bool unarmed = false, int mainModelId = 0, int subModelId = 0)
    {
        var found = new List<string>();
        // Dual wield: a held off-hand weapon (it has a type, and its mount is not the shield mount 125) whose type and the
        // main weapon's both have dual-wield packs swaps in the pair, main-hand pack first for its stance.
        if (!unarmed && subModelId != 0 && DualWieldPacks.TryGetValue(race == 6 ? 5 : race, out var dw)
            && WeaponInfoByte(race, SlotMain, mainModelId, 3) is var mt and >= 0
            && WeaponInfoByte(race, SlotSub, subModelId, 3) is var st and >= 0
            && WeaponInfoByte(race, SlotSub, subModelId, 6) is not 125
            && System.Array.IndexOf(dw.Types, mt) is var mr and >= 0 && System.Array.IndexOf(dw.Types, st) is var sr and >= 0
            && Abs(PackPath(dw.Main, mr)) is { } dwMain && Abs(PackPath(dw.Sub, sr)) is { } dwSub)
        {
            found.Add(dwMain);
            found.Add(dwSub);
            return found;
        }
        // Both Tarutaru share one skeleton (the Skeleton table maps race 6 to race 5's file), so the female
        // uses the male's battle motions; animation-paths.json lists only race 5. Without this a Tarutaru
        // female had no swing and no combat stance and stood idle through a fight.
        if (race == 6) race = 5;
        if (_battleAnims is null || !_battleAnims.TryGetValue(race, out var paths) || paths.Count == 0) return found;

        int setIndex = -1;
        // VELLICHOR_BATTLESET still forces one set, for identification work.
        if (int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_BATTLESET"), out var forced)) setIndex = forced;
        else if ((unarmed ? (UnarmedType.TryGetValue(race, out var u) ? u : -1) : WeaponAnimType(race, mainModelId)) is var type and >= 0
                 && BattlePackByType.TryGetValue(race, out var byType)
                 && Abs($"ROM/{byType[System.Math.Min(type, byType.Length - 1)].Folder}/{byType[System.Math.Min(type, byType.Length - 1)].File}.dat") is { } typed)
        {
            found.Add(typed);
            return found;
        }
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

    /// Part groups in a recipe: 0 an ordinary part, 1 a weapon as sheathed at rest, 2 the same weapon drawn in the
    /// hand. A sheathable weapon is assembled both ways and the model shows one set by combat state.
    public const int GroupNormal = 0, GroupSheathed = 1, GroupDrawn = 2;

    public (string skeleton, List<string> parts, List<int> forceBones, List<System.Numerics.Matrix4x4> forceOffsets,
            List<bool> offsetsInModelSpace, List<int> groups)? PcRecipe(in EntityLook look)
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
        // Per part: is its offset a pose in the character's own space (a sheathed weapon) or a transform in
        // the anchor bone's local frame (everything else, including a weapon left in the hand)?
        var modelSpace = new List<bool>();
        var groups = new List<int>();
        // forceBone: a weapon is rigid, so bind ALL its verts to one bone (a hand grip or a sheath anchor);
        // else it collapses to the feet. -1 = normal skinned part.
        void Add(string? p, int forceBone = -1, System.Numerics.Matrix4x4? offset = null, bool inModelSpace = false, int group = GroupNormal)
        { if (p is not null) { parts.Add(p); forceBones.Add(forceBone); forceOffsets.Add(offset ?? System.Numerics.Matrix4x4.Identity); modelSpace.Add(inModelSpace); groups.Add(group); } }
        (int mainHand, int subHand) = HandSockets(skel);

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
        bool mainInLeft = false;
        int subId = look.Sub & 0x0FFF;
        void AddWeapon(int slot, int modelId, int handBone, bool isSub)
        {
            var path = EquipPath(race, slot, modelId);
            if (path is null) return;
            // Diagnosis hook (VELLICHOR_WEAPON_NATIVE=1): skin the weapon to the joints its own vertices name, the race
            // skeleton's weapon mounts, which GordianXI says the idle and battle clips carry between sheath and hand.
            if (System.Environment.GetEnvironmentVariable("VELLICHOR_WEAPON_NATIVE") == "1") { Add(path); return; }
            // The main weapon goes in the hand its stance puts it in; the off hand takes whichever socket is left.
            if (!isSub && DrawnMainHand(skel, BattleAnimPaths(race, unarmed: false, mainModelId: modelId, subModelId: subId) is { Count: > 0 } bp ? bp[0] : null, path) is var h and >= 0)
                handBone = h;
            else if (isSub && mainInLeft) handBone = mainHand;
            if (!isSub) mainInLeft = handBone == subHand;
            // A sheathable weapon goes in twice, on the torso and in the hand; the model shows the sheathed one at rest
            // and the drawn one while engaged (CharacterModel.SetWeaponsDrawn). Jason: weapons "never get
            // unsheathed for combat", because only the sheathed copy existed.
            if (SheatheWeapons && WeaponMount(race, modelId) is { } wm)
            {
                Add(path, wm.bone, wm.offset, inModelSpace: true, group: GroupSheathed);
                Add(path, handBone, group: GroupDrawn);
            }
            else Add(path, handBone);                                                  // in-hand (identity offset)
        }
        AddWeapon(SlotMain, look.Main & 0x0FFF, mainHand, isSub: false);
        AddWeapon(SlotSub, look.Sub & 0x0FFF, subHand, isSub: true);
        // Ranged (gun/bow) is NOT shown at rest in FFXI — it only appears during ranged-attack animations.
        // We have no per-animation weapon visibility yet, so hide it entirely rather than float it at the hand.
        // TODO: show the ranged model only while a ranged (shoot) motion is playing.

        return parts.Count > 0 ? (skel, parts, forceBones, forceOffsets, modelSpace, groups) : null;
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
