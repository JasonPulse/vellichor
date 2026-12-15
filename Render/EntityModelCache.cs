using System.Collections.Generic;
using System.IO;
using Vellichor.Dat;
using XiHeadless.Game;

namespace Vellichor.Render;

/// <summary>
/// Resolves a live entity's network "look" to a decoded, instanceable <see cref="CharacterModel"/>,
/// caching one decode per resolved model so a zone full of the same mob/gear decodes once. Uses
/// <see cref="ModelResolver"/> (community model tables) to turn a look into ROM DAT paths:
/// - monster / simple NPC (type 0): one self-contained DAT (skeleton+mesh+anim) -> CharacterModel.Decode.
/// - PC / humanoid NPC (type 1): race skeleton + per-slot equipment/face parts -> DecodeAssembled.
/// Falls back to null (=> capsule) when a look can't be resolved. VELLICHOR_FORCE_MODEL forces one DAT
/// onto every entity for pipeline validation.
/// </summary>
public sealed class EntityModelCache
{
    private readonly DatArchive? _dat;
    private readonly string _corpusDir;
    private readonly string? _forcePath;
    private readonly ModelResolver _resolver;
    private readonly Dictionary<string, CharacterModel?> _cache = new();


    public bool HasForce => _forcePath is not null;

    /// The DAT file a standard (look type 0) model id names. Three ranges, each pinned by matching monsters
    /// and NPCs from the server's mob_pools against model files whose identity is known (VELLICHOR_PATHIDS,
    /// VELLICHOR_MODELPROBE): below 1500 the file is 1300 + id (273 renders as Bumblebee's bee); 1500-2999
    /// it is 50295 + id (Marid 1738, Provenance Watcher 2058, Shinryu 2367, Colkhab 2500, Porxie 2928); from
    /// 3000, the trusts, it is 96907 + id (Shantotto 3000, Naji 3001, and on in order).
    public static int ModelFileId(int modelId) => modelId switch
    {
        < 1500 => 1300 + modelId,
        < 3000 => 50295 + modelId,
        _ => 96907 + modelId,
    };
    private readonly HashSet<ushort> _reported = new();

    public EntityModelCache(DatArchive? dat, string corpusDir, string dataDir)
    {
        _dat = dat;
        _corpusDir = corpusDir;
        _resolver = new ModelResolver(corpusDir, dataDir);
        var force = System.Environment.GetEnvironmentVariable("VELLICHOR_FORCE_MODEL");
        if (!string.IsNullOrEmpty(force))
            _forcePath = Path.Combine(corpusDir, force.Replace('/', Path.DirectorySeparatorChar));
    }

    // Each race's emote motions: 192 files from this file id (galkareeve/ffxi TDWCharacter.h, "Motion2:
    // Emotion Motion"), in three 64-file variants. The first 32 hold the emotes themselves (bow, wav, poi,
    // lau, ...; each a 0/1 lower/upper pair), the dig, the job emotes (jb + job id in base 36) and the chair
    // poses; only those are merged.
    private static readonly int[] EmoteBase = { 0, 10056, 13232, 16408, 19584, 22760, 22984, 26160, 29336 };

    private IEnumerable<string> EmotePaths(int race)
    {
        if (_dat is null || race is < 1 or > 8) yield break;
        for (int i = 0; i < 32; i++)
            if (_dat.ResolveFileId(EmoteBase[race] + i) is { } p && File.Exists(p)) yield return p;
    }

    /// Decoded model for this entity, or null (=> capsule). Cached by a key derived from the resolution.
    /// Decodes on the calling thread; the entity renderer uses <see cref="TryGet"/> instead.
    public CharacterModel? Get(in EntityLook look, string name)
    {
        if (Resolve(look, name) is not { } r) return null;
        if (_cache.TryGetValue(r.Key, out var cached)) return cached;
        var model = r.Decode();
        _cache[r.Key] = model;
        r.Report(model);
        return model;
    }

    /// The same model without stalling the frame: the first call starts the decode on a worker and returns
    /// false (keep the placeholder); a later call returns true with the model, or null when there is none.
    /// Decoding a dressed character on the frame cost 25 to 40 ms each, and a town's arrivals stacked into
    /// 100 to 150 ms freezes (the Windurst Woods frame capture).
    public bool TryGet(in EntityLook look, string name, out CharacterModel? model)
    {
        model = null;
        if (Resolve(look, name) is not { } r) return true;
        if (_cache.TryGetValue(r.Key, out model)) return true;
        if (_pending.TryGetValue(r.Key, out var task))
        {
            if (!task.IsCompleted) return false;
            _pending.Remove(r.Key);
            model = task.IsCompletedSuccessfully ? task.Result : null;
            _cache[r.Key] = model;
            r.Report(model);
            return true;
        }
        _pending[r.Key] = System.Threading.Tasks.Task.Run(r.Decode);
        return false;
    }

    private readonly Dictionary<string, System.Threading.Tasks.Task<CharacterModel?>> _pending = new();
    private readonly Dictionary<string, Vellichor.Dat.EffectData?> _effects = new();
    private Vellichor.Dat.EffectData? _common;
    private bool _commonTried;

    /// The common scheduler DAT, file 0 (ROM/0/0): the steps a race DAT's schedulers call into, such as the
    /// casting flash "eis3" and the cast-stop "stbk". Decoded once on first need.
    public Vellichor.Dat.EffectData? CommonEffects
    {
        get
        {
            if (_commonTried) return _common;
            _commonTried = true;
            try { if (_dat?.ResolveFileId(0) is { } p && File.Exists(p)) _common = Vellichor.Dat.EffectDecoder.Decode(File.ReadAllBytes(p)); }
            catch { _common = null; }
            return _common;
        }
    }

    /// A port ship's DAT: file 31004 + the number its 0x00E name field carries (Port Bastok 0, Port Jeuno 6, the
    /// field zones' passing airships 7..12, the pirate ships 13 and 14). Later ships (15 and up) live elsewhere.
    public string? ShipPath(uint shipId)
        => _dat is not null && shipId <= 14 && _dat.ResolveFileId(31004 + (int)shipId) is { } p && File.Exists(p) ? p : null;

    /// The effects in the DAT a look's model comes from (a monster or NPC's own file, a character's race
    /// skeleton), for the schedulers the server runs on it by name (0x038). Decoded once per file; null when the
    /// look names no file.
    public Vellichor.Dat.EffectData? Effects(in EntityLook look, string name)
    {
        if (Resolve(look, name) is not { } r) return null;
        string path = r.Key.StartsWith("m:") ? r.Key[2..]
                    : r.Key.StartsWith("p:") ? r.Key[2..r.Key.IndexOf('|')] : "";
        return path.Length == 0 ? null : EffectsAt(path);
    }

    /// Every DAT an actor's schedulers and sounds are looked up in, in order: a character's battle motions (ati0 and
    /// the other swings), its race skeleton (chit, damg) and its gear (a weapon holds skaz, "se h", "ef h"), or a
    /// monster's own file; then the common scheduler DAT. Empty when the look names no model.
    public List<Vellichor.Dat.EffectData> ActorDats(in EntityLook look, string name)
    {
        var list = new List<Vellichor.Dat.EffectData>();
        if (Resolve(look, name) is { } r)
        {
            var paths = new List<string>();
            if (r.Key.StartsWith("m:")) paths.Add(r.Key[2..]);
            else if (r.Key.StartsWith("p:") && r.Key[2..].Split('|') is { Length: 3 } k)
            {
                paths.AddRange(k[2].Split(',', System.StringSplitOptions.RemoveEmptyEntries));
                paths.Add(k[0]);
                paths.AddRange(k[1].Split(',', System.StringSplitOptions.RemoveEmptyEntries));
            }
            foreach (var p in paths) if (EffectsAt(p) is { } e) list.Add(e);
        }
        if (CommonEffects is { } common) list.Add(common);
        return list;
    }

    private Vellichor.Dat.EffectData? EffectsAt(string path)
    {
        if (!_effects.TryGetValue(path, out var e))
        {
            try { e = Vellichor.Dat.EffectDecoder.Decode(File.ReadAllBytes(path)); } catch { e = null; }
            _effects[path] = e;
        }
        return e;
    }

    private readonly record struct Resolution(string Key, System.Func<CharacterModel?> Decode, System.Action<CharacterModel?> Report);

    /// What model a look names: its cache key, how to decode it (pure file reads and decoding, safe on a
    /// worker), and the log line to print once it is known. Null when the look names no model.
    private Resolution? Resolve(in EntityLook look, string name)
    {
        if (_forcePath is not null) { var fp = _forcePath; return new Resolution("force:" + fp, () => SelfContainedDecode(fp), _ => { }); }
        if (!look.Known) return null;

        // Equipped humanoid (PC / dressed NPC): assemble skeleton + parts.
        if (look.Type == 1 && look.Race is >= 1 and <= 8)
        {
            if (_resolver.PcRecipe(look) is not { } r) return null;
            // The race skeleton carries locomotion, emotes and weaponskill motions but no attack swing.
            // Merging a battle-stance DAT adds at00/at01 (and friends) plus the btl0 combat stance, which
            // is what makes a melee round visible.
            // Main hand id 0 means bare hands, which uses the five-swing hand-to-hand motion set.
            var battle = _resolver.BattleAnimPaths(look.Race, unarmed: (look.Main & 0x0FFF) == 0, mainModelId: look.Main & 0x0FFF, subModelId: look.Sub & 0x0FFF);
            var emotes = new List<string>(EmotePaths(look.Race));
            string key = "p:" + r.skeleton + "|" + string.Join(',', r.parts) + "|" + string.Join(',', battle);
            byte race = look.Race;
            int partCount = r.parts.Count;
            CharacterModel? Decode()
            {
                try
                {
                    var skelBytes = File.ReadAllBytes(r.skeleton);
                    var partBytes = new List<byte[]>(r.parts.Count);
                    foreach (var p in r.parts) partBytes.Add(File.ReadAllBytes(p));
                    var clipBytes = new List<byte[]>(battle.Count);
                    foreach (var b in battle) { try { clipBytes.Add(File.ReadAllBytes(b)); } catch { } }
                    foreach (var e in emotes) { try { clipBytes.Add(File.ReadAllBytes(e)); } catch { } }
                    return CharacterModel.DecodeAssembled(skelBytes, partBytes, clipBytes, r.forceBones, r.forceOffsets, r.offsetsInModelSpace, r.groups);
                }
                catch { return null; }
            }
            // One line per assembled look, the equipped-path twin of the model-id line below, so a
            // live log says whether another player resolved to a body or stayed a capsule.
            return new Resolution(key, Decode, m => Godot.GD.Print($"[models] '{name}' equipped race {race} -> {partCount} parts {(m is null ? "(no model)" : "ok")}"));
        }

        // Doors, elevators and ships are zone geometry, not entity models.
        if (look.Type is 2 or 3 or 4) return null;

        // Standard / monster (type 0): a self-contained DAT named by the packet's model id (ModelFileId). The
        // name table is only a fallback: it is keyed by monster FAMILY ("Crawler", "Moogle"), which instance
        // names ("Bumblebee") miss and some NPC names match wrongly (a "Moogle" NPC got the mount).
        string? path = null;
        if (_dat is not null && look.ModelId > 0)
        {
            var byId = _dat.ResolveFileId(ModelFileId(look.ModelId));
            if (byId is not null && File.Exists(byId)) path = byId;
        }
        path ??= _resolver.MonsterPath(name);
        var modelId = look.ModelId;
        // One line per model id, so a live log says which entities stay capsules and why.
        void Report(CharacterModel? m)
        {
            if (_reported.Add(modelId))
                Godot.GD.Print($"[models] '{name}' model {modelId} -> {(path ?? "no file")} {(m is null ? "(no model)" : "")}");
        }
        if (path is null) { Report(null); return null; }
        var mp = path;
        return new Resolution("m:" + mp, () => SelfContainedDecode(mp), Report);
    }

    private static CharacterModel? SelfContainedDecode(string path)
    {
        try { return File.Exists(path) ? CharacterModel.Decode(File.ReadAllBytes(path)) : null; } catch { return null; }
    }
}
