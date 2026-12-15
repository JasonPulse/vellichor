using System;
using System.Collections.Generic;

namespace Vellichor.Dat;

/// <summary>One op from a generator stream: the op, the particle field it works on, and its words after the
/// header word (docs/effect-format.md).</summary>
public readonly record struct EffectOp(byte Op, int Field, uint[] Words)
{
    public float F(int i) => i < Words.Length ? BitConverter.Int32BitsToSingle((int)Words[i]) : 0f;
}

/// <summary>
/// One particle GENERATOR from an effect DAT (chunk type 0x05, named g000/gs00/…), as read by AltanaView's
/// effect runtime: a 0x90-byte header (emission timing, the four stream starts) and four op streams, generator,
/// particle init, particle update and expiry. docs/effect-format.md has the layout.
/// </summary>
public sealed class EffectGenerator
{
    public required string Name;
    public required byte[] Payload;
    /// The directory path the chunk sits in, lower case and '/'-joined ("f_ki/effe/umi3"). Curve names repeat
    /// across directories (Valkurm's umi1..umi3 each have their own "ussy"), so its curves are looked up here first.
    public string Dir = "";
    /// Dir and name, "hit1/g010", how a scheduler in that directory names it.
    public string Key => Dir.Length > 0 ? Dir + "/" + Name.TrimEnd('\0', ' ') : Name.TrimEnd('\0', ' ');
    public float[] Color = { 1f, 1f, 1f, 1f };   // base tint (fire etc. is white here — the texture carries color)
    public float Scale = 0.5f;
    /// Seconds between bursts ((u16 at +0x76 + 1) / 60) and particles per burst (+0x78 + 1).
    public float Interval = 1f / 60f;
    public int Burst = 1;
    /// From init op 0x01: particle lifetime in seconds (0 when the op is missing), what to draw (a chunk id and
    /// its type: 0x1F mesh, 0x21 sprite, 0x25), and the spawn position.
    public float Lifetime;
    public string DrawId = "";
    public int DrawType;
    public float OriginX, OriginY, OriginZ;
    public List<EffectOp> Gen = new(), Init = new(), Update = new(), Expiry = new();
    /// The built-in ring (drawable "ring", type 0x24), set by init op 0x3A: three radii, a colour at each
    /// (RGBA bytes), and the segment count (AltanaView FUN_0040d0f0 and its strip draw, FUN_0040d160).
    public float[] RingRadii = { 0.5f, 1f, 1.5f };
    public uint[] RingColors = { 0x80808080, 0x80808080, 0x80808080 };
    public int RingSegments = 16;
}

/// <summary>An animated sprite (chunk 0x21): frames of textured quads over one texture.</summary>
public sealed class EffectSprite
{
    public string Texture = "";
    /// Per frame, per quad: four vertices of (x, y, z, u, v).
    public List<List<float[]>> Frames = new();
}

/// <summary>A mesh drawable (chunk 0x1F): a triangle list in groups, one texture per group.</summary>
/// A morphing mesh (chunk 0x25): keyframes of the same vertices blended by the particle's weights (floats 0x2F on),
/// drawn as triangles whose corners carry their own colour and UV. Ambient birds (tobi, kamome) and the like.
public sealed class EffectMorph
{
    public string Texture = "";
    public int VertexCount;
    /// Per keyframe: the vertices' positions, 3 floats each.
    public List<float[]> Keys = new();
    /// Per triangle corner: a vertex index, its colour (r, g, b, a in 0..1) and its UV.
    public ushort[] Indices = System.Array.Empty<ushort>();
    public float[] Colors = System.Array.Empty<float>();
    public float[] Uvs = System.Array.Empty<float>();

    /// The mesh at given keyframe weights (normalised here; all zero means the first keyframe), as an EffectMesh
    /// so it draws through the same path as a 0x1F mesh.
    public EffectMesh Blend(System.ReadOnlySpan<float> weights)
    {
        float sum = 0f;
        for (int k = 0; k < Keys.Count && k < weights.Length; k++) sum += weights[k];
        var pos = new float[VertexCount * 3];
        for (int k = 0; k < Keys.Count; k++)
        {
            float w = sum > 1e-6f ? (k < weights.Length ? weights[k] / sum : 0f) : (k == 0 ? 1f : 0f);
            if (w == 0f) continue;
            var key = Keys[k];
            for (int i = 0; i < pos.Length && i < key.Length; i++) pos[i] += key[i] * w;
        }
        var v = new float[Indices.Length * 9];
        for (int c = 0; c < Indices.Length; c++)
        {
            int vi = Indices[c] * 3;
            if (vi + 2 >= pos.Length) continue;
            v[c * 9] = pos[vi]; v[c * 9 + 1] = pos[vi + 1]; v[c * 9 + 2] = pos[vi + 2];
            v[c * 9 + 3] = Uvs[c * 2]; v[c * 9 + 4] = Uvs[c * 2 + 1];
            v[c * 9 + 5] = Colors[c * 4]; v[c * 9 + 6] = Colors[c * 4 + 1]; v[c * 9 + 7] = Colors[c * 4 + 2]; v[c * 9 + 8] = Colors[c * 4 + 3];
        }
        var m = new EffectMesh();
        m.Groups.Add((Texture, v));
        return m;
    }
}

public sealed class EffectMesh
{
    /// Per group: its texture name and its vertices, three per triangle, each (x, y, z, u, v, r, g, b, a).
    public List<(string Texture, float[] Verts)> Groups = new();
}

public static class EffectRing
{
    /// The ring as a mesh: a flat annulus in the xy plane, two bands from the inner radius to the middle and
    /// on to the outer, each vertex coloured by its radius's colour, untextured.
    public static EffectMesh Mesh(EffectGenerator g)
    {
        int n = Math.Max(g.RingSegments, 3);
        var verts = new List<float>();
        void V(int seg, int ring)
        {
            double a = seg * 2 * Math.PI / n;
            float r = g.RingRadii[ring];
            uint c = g.RingColors[ring];
            verts.AddRange(new[] { (float)Math.Cos(a) * r, (float)Math.Sin(a) * r, 0f, 0.5f, 0.5f,
                (c & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, (c >> 24) / 255f });
        }
        for (int s = 0; s < n; s++)
            for (int ring = 0; ring < 2; ring++)
            {
                V(s, ring); V(s + 1, ring); V(s, ring + 1);
                V(s, ring + 1); V(s + 1, ring); V(s + 1, ring + 1);
            }
        var m = new EffectMesh();
        m.Groups.Add(("", verts.ToArray()));
        return m;
    }
}

/// <summary>Decoded contents of an FFXI effect DAT (spells, abilities, weapon skills…).</summary>
/// One step of a moving zone part's scheduler: turn (Rotate) or move to (X, Y, Z) relative to rest, from
/// Start seconds for Duration seconds (EffectDecoder.ElementMoves).
public readonly record struct ElementMove(bool Rotate, float Start, float Duration, float X, float Y, float Z);

/// One leg of a ship's flight (op 0x27 of a ship DAT's "seq" scheduler, EffectDecoder.ShipLegs): along the named
/// path (EffectData.Paths), from Start seconds for Duration seconds, the hull turned Yaw radians from its direction
/// of travel (pi when it backs out of its berth). Mode is op word 5 as stored (1, 2 or 4); it does not give the
/// direction: Port Bastok's departure flies 'pat1' dock to sky with mode 2, Port Jeuno's arrival flies 'pts0'
/// sky to dock (stored dock to sky) with mode 2 as well. ShipDriver orients legs by where they meet.
public readonly record struct ShipLeg(string Path, float Start, float Duration, int Mode, float Yaw);

public sealed class EffectData
{
    public List<ImgTexture> Textures = new();     // 0x20 IMG sprites the effect draws
    public List<EffectGenerator> Generators = new(); // 0x05 particle generators
    public Dictionary<string, EffectSprite> Sprites = new();      // 0x21 by chunk name
    /// 0x19 keyframes: (time, value) pairs, keyed by chunk name and again by "dir/name" (see EffectGenerator.Dir).
    public Dictionary<string, float[]> Curves = new();
    public Dictionary<string, EffectMesh> Meshes = new();          // 0x1F by chunk name
    public Dictionary<string, EffectMorph> Morphs = new();         // 0x25 by chunk name
    public Dictionary<string, float[]> Paths = new();              // 0x3E by chunk name: x, y, z per point (zone space)
    /// The effect's schedule from its 0x07 "main" chunk: when each generator starts and how long it emits
    /// (seconds; a duration of 0 is one burst). Empty when the DAT has none.
    public List<(string Generator, float Start, float Duration)> Timeline = new();
    /// Motions the timeline plays on its user (op 0x05): a clip family ("d30" for d300/d301) and its start.
    public List<(string Clip, float Start)> Motions = new();
    /// The scheduler the "main" timeline runs on the caster (op 0x3C): a spell's finish, "shbk" for Fire, which
    /// lives in the caster's race DAT. Empty when it names none.
    public string CasterScheduler = "";
    /// Colour changes the timeline makes to a character's model: op 0x29 to the one running it, op 0x2A to its target.
    /// Each eases to Rgba (0x80 is 1.0, so 1 is the model's own colour and alpha 0 is gone) from Start seconds over
    /// Duration seconds. Fire tints its target orange (0x800080FF) for half a second and back; a treasure chest's
    /// "ntoe" fades it out.
    public List<(bool OnTarget, float Start, float Duration, float R, float G, float B, float A)> Tints = new();
    /// The DAT's sound sequences (0x3D "SeSep" chunks) by chunk name: the u32 after the tag is the id of the
    /// install's sound*/win/se file the sequence plays (Fire's "8095" is se018095.spw).
    public Dictionary<string, int> SoundIds = new();
    /// Sounds the timeline plays and when (seconds): the sequence its op names, resolved to the file's id.
    public List<(int Id, float Start)> Sounds = new();
    /// The DAT the effect came from, for merging its motion clips into a character model.
    public byte[] Source = Array.Empty<byte>();
    public string Diag = "";
    public bool IsEmpty => Textures.Count == 0 && Generators.Count == 0;

    private HashSet<string>? _keys;
    /// Whether timeline entry `entry` starts generator `g`. A scheduler names its generators within its own
    /// directory ("hit1/g010", see SchedulerVm), so a qualified entry starts the generator with that key, and only
    /// when no generator has it does it fall back to every generator of the bare name, as an unqualified entry does.
    public bool Starts(string entry, EffectGenerator g)
    {
        if (entry == g.Name) return true;
        int slash = entry.LastIndexOf('/');
        if (slash < 0) return false;
        if (entry == g.Key) return true;
        _keys ??= new HashSet<string>(Generators.ConvertAll(x => x.Key));
        return !_keys.Contains(entry) && entry[(slash + 1)..] == g.Name;
    }
}

/// <summary>
/// Decodes an FFXI effect DAT into its sprites + generators. Pure C# (no Godot) so the client and the DAT
/// viewer share it, same as the model/animation decoders. Recovered by decompiling Altana Viewer (the
/// "FFXI Effect Viewer") — see the altana-decompile notes and docs/effect-format.md. Chunk map: 0x05
/// generators, 0x19 keyframe curves, 0x1f meshes, 0x20 textures, 0x21 sprites, 0x07 a driving motion.
/// </summary>
public static class EffectDecoder
{
    /// <param name="textures">false skips the 0x20 textures, for a caller that has decoded them already (a zone
    /// DAT's effect directories share the zone's textures, which ZoneLoader decoded first).</param>
    public static EffectData Decode(byte[] dat, bool textures = true)
    {
        var e = new EffectData { Source = dat };
        var dirs = new List<string>();
        byte[]? mainPayload = null;
        foreach (var c in ChunkReader.Walk(dat))
        {
            if (c.Type == 0x01) { dirs.Add(c.Name.ToLowerInvariant()); continue; }
            if (c.Type == 0x00) { if (dirs.Count > 0) dirs.RemoveAt(dirs.Count - 1); continue; }
            if (c.PayloadOffset < 0 || c.PayloadOffset + c.PayloadLength > dat.Length || c.PayloadLength <= 0) continue;
            var pay = dat[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)];
            switch (c.Type)
            {
                case 0x20 when textures:
                    ImgTexture? img = null;
                    try { img = ImgDecoder.Decode(pay); } catch { }
                    if (img is not null) e.Textures.Add(img);
                    break;
                case 0x05:
                    e.Generators.Add(ParseGenerator(c.Name, pay, string.Join("/", dirs)));
                    break;
                case 0x19:
                    // Keys from the payload's start (all 2,287 in zones 100..139 and effects 5000..5039 open with a
                    // time 0 key) through the time 1 key; 943 of them pad 8 bytes after it.
                    if (pay.Length >= 8)
                    {
                        var keys = new List<float>();
                        for (int o = 0; o + 8 <= pay.Length; o += 8)
                        {
                            keys.Add(F(pay, o)); keys.Add(F(pay, o + 4));
                            if (F(pay, o) >= 1f) break;
                        }
                        var pairs = keys.ToArray();
                        e.Curves[c.Name.TrimEnd()] = pairs;
                        if (dirs.Count > 0) e.Curves[string.Join("/", dirs) + "/" + c.Name.TrimEnd()] = pairs;
                    }
                    break;
                case 0x21:
                    if (ParseSprite(pay) is { } sp) e.Sprites[c.Name.TrimEnd()] = sp;
                    break;
                case 0x1F:
                    if (ParseMesh(pay) is { } me) e.Meshes[c.Name.TrimEnd()] = me;
                    break;
                case 0x25:
                    if (ParseMorph(pay) is { } mo) e.Morphs[c.Name.TrimEnd()] = mo;
                    break;
                // A ship's flight path: a u32 point count, padding to 0x10, then (x, y, z, 1) per point in the zone's
                // coordinates. Read off Port Bastok's airship (ROM/62/113 'path'): eight points from the sky at
                // (360, -60, 160) down to (-36.46, 6.36, -77.32), the server's dock for that ship.
                case 0x3E:
                    if (pay.Length >= 16 && BitConverter.ToUInt32(pay, 0) is var pn and > 0 and < 256 && 16 + pn * 16 <= pay.Length)
                    {
                        var pts = new float[pn * 3];
                        for (int i = 0; i < pn; i++) for (int k = 0; k < 3; k++) pts[i * 3 + k] = F(pay, 16 + (int)i * 16 + k * 4);
                        e.Paths[c.Name.TrimEnd()] = pts;
                    }
                    break;
                case 0x3D:
                    if (pay.Length >= 12 && pay[0] == (byte)'S' && pay[1] == (byte)'e' && pay[2] == (byte)'S' && pay[3] == (byte)'e' && pay[4] == (byte)'p')
                        e.SoundIds.TryAdd(c.Name.TrimEnd('\0', ' '), (int)BitConverter.ToUInt32(pay, 8));
                    break;
                case 0x07:
                    if (c.Name.TrimEnd() == "main" && mainPayload is null)
                    {
                        mainPayload = pay;
                        foreach (var (op, w) in RawOps(pay))
                            if (op == 0x3C && w.Length >= 2) { e.CasterScheduler = Id4(w[1]); break; }
                    }
                    break;
            }
        }
        // The DAT's sound sequences can follow its "main" chunk, so the timeline runs once every chunk is read.
        if (mainPayload is not null) SchedulerVm.RunMain(e, mainPayload);
        e.Diag = $"{e.Generators.Count} generator(s), {e.Textures.Count} texture(s), {e.Sprites.Count} sprite(s), {e.Curves.Count} curve(s)";
        return e;
    }

    /// One 0x05 chunk's payload as a generator (a zone's placement records are generators too).
    public static EffectGenerator Generator(string name, byte[] payload, string dir = "") => ParseGenerator(name, payload, dir);

    private static EffectGenerator ParseGenerator(string name, byte[] p, string dir = "")
    {
        var g = new EffectGenerator { Name = name, Payload = p, Dir = dir };
        // Best-effort base RGBA: the float group at +64 (observed = white on Fire; the sprite carries the hue).
        if (p.Length >= 80)
        {
            float[] col = { F(p, 64), F(p, 68), F(p, 72), F(p, 76) };
            bool valid = true;
            foreach (var v in col) if (v < 0f || v > 1f || float.IsNaN(v)) valid = false;
            if (valid && (col[0] + col[1] + col[2]) > 0f) g.Color = col;
        }
        // Header offsets count from the chunk start, 16 bytes before this payload.
        if (p.Length < 0x80) return g;
        g.Interval = (BitConverter.ToUInt16(p, 0x66) + 1) / 60f;
        g.Burst = p[0x68] + 1;
        var lists = new[] { g.Gen, g.Init, g.Update, g.Expiry };
        for (int s = 0; s < 4; s++)
        {
            int o = (int)BitConverter.ToUInt32(p, 0x70 + s * 4) - 16;
            for (int guard = 0; o >= 0x80 && o + 4 <= p.Length && guard < 96; guard++)
            {
                uint w = BitConverter.ToUInt32(p, o);
                int op = (int)(w & 0xFF), words = (int)((w >> 8) & 0x1F);
                if (op == 0 || words == 0 || o + words * 4 > p.Length) break;
                var args = new uint[words - 1];
                for (int k = 0; k < args.Length; k++) args[k] = BitConverter.ToUInt32(p, o + 4 + k * 4);
                lists[s].Add(new EffectOp((byte)op, (int)(w >> 13), args));
                o += words * 4;
            }
        }
        foreach (var op in g.Init)
        {
            if (op.Op == 0x3A && op.Words.Length >= 8)
            {
                g.RingRadii = new[] { op.F(0), op.F(1), op.F(2) };
                g.RingColors = new[] { op.Words[4], op.Words[5], op.Words[6] };
                if (op.Words.Length > 8 && (op.Words[8] & 0xFF) > 0) g.RingSegments = (int)(op.Words[8] & 0xFF);
                continue;
            }
            if (op.Op != 0x01 || op.Words.Length < 8) continue;
            g.DrawId = System.Text.Encoding.ASCII.GetString(BitConverter.GetBytes(op.Words[2])).TrimEnd('\0', ' ');
            g.OriginX = op.F(4); g.OriginY = op.F(5); g.OriginZ = op.F(6);
            uint t = op.Words[7];
            int type = (int)((t >> 8) & 0xFF);
            g.DrawType = type switch { 0x0B => 0x1F, 0x0E => 0x21, 0x1D => 0x25, _ => type };
            g.Lifetime = (t >> 16) / 60f;
        }
        return g;
    }

    /// The ops of a 0x07 scheduler's stream 1 in order, each with the time it runs at: ops 0x18 and 0x3E wait
    /// word 1's low u16 in 60 Hz frames. Words exclude the op's own header word.
    /// A 0x07 scheduler's ops in order (stream 1, from the offset at payload +0x14, counted from the chunk start), each
    /// op and its words without the header word.
    internal static List<(int Op, uint[] W)> RawOps(byte[] p)
    {
        var list = new List<(int, uint[])>();
        if (p.Length < 0x18) return list;
        int o = (int)BitConverter.ToUInt32(p, 0x14) - 16;
        for (int guard = 0; o >= 0 && o + 4 <= p.Length && guard < 1024; guard++)
        {
            uint w = BitConverter.ToUInt32(p, o);
            int op = (int)(w & 0xFF), words = (int)((w >> 8) & 0x1F);
            if (op == 0 || words == 0 || o + words * 4 > p.Length) break;
            var args = new uint[words - 1];
            for (int k = 0; k < args.Length; k++) args[k] = BitConverter.ToUInt32(p, o + 4 + k * 4);
            list.Add((op, args));
            o += words * 4;
        }
        return list;
    }

    private static IEnumerable<(int Op, uint[] Words, float Now)> TimelineOps(byte[] p)
    {
        float now = 0f;
        foreach (var (op, args) in RawOps(p))
        {
            yield return (op, args, now);
            if (op is 0x18 or 0x3E && args.Length > 0) now += (args[0] & 0xFFFF) / 60f;
        }
    }

    /// The effect run by one named 0x07 scheduler of the DAT it came from, the way the server's 0x038 asks for one
    /// on an entity (a treasure chest's "open"): its generators and motions, with each op 0x03 sub-scheduler of the
    /// same DAT run where it starts (word 1's low u16 frames, as op 0x02). Null when the DAT has no such scheduler.
    /// Read off the chest (ROM/8/113): "open" plays op0? (15 frames at speed 0.3, the lid lifting), then op1? (a
    /// 2-frame open pose), and at frame 69 runs "ef00", whose op 0x02 entries start the sparkle generators.
    public static EffectData? Scheduled(EffectData e, string name) => Scheduled(new[] { e }, name);

    /// The same across several DATs, searched in order for the scheduler and each sub-scheduler: a character's
    /// casting is its race DAT's "cabk" or "shbk", whose steps (stbk, eis3, hwmg) are in the common scheduler
    /// DAT, file 0 (ROM/0/0). The run carries every DAT's generators and textures; Source is the first DAT's,
    /// for merging motion clips.
    public static EffectData? Scheduled(IReadOnlyList<EffectData> dats, string name)
        => SchedulerVm.Run(new SchedulerVm.Actor(dats), null, name)?.Caster;

    /// The sounds a timeline plays through generators: a generator whose draw op names type 0x3D draws one of the
    /// DAT's sound sequences (DrawId), and plays it each time the timeline starts the generator. Berserk (ROM/15/89)
    /// sounds this way: its "g00s" draws "7001" (se007001), started by "main".
    internal static IEnumerable<(int, float)> GeneratorSounds(EffectData e)
    {
        foreach (var g in e.Generators)
        {
            if (g.DrawType != 0x3D || !e.SoundIds.TryGetValue(g.DrawId, out int id)) continue;
            foreach (var t in e.Timeline)
                if (e.Starts(t.Generator, g)) yield return (id, t.Start);
        }
    }

    /// Every 0x07 scheduler payload in a DAT by name, the first of each name.
    internal static Dictionary<string, (byte[] Payload, string Dir)> SchedulersOf(byte[] dat)
    {
        // Each with the directory it sits in, the way Decode names a generator's (EffectGenerator.Dir): the common
        // scheduler DAT keeps each hit effect in its own directory, and their generators reuse names (two g010s).
        var byName = new Dictionary<string, (byte[], string)>();
        var dirs = new List<string>();
        foreach (var c in ChunkReader.Walk(dat))
        {
            if (c.Type == 0x01) { dirs.Add(c.Name.ToLowerInvariant()); continue; }
            if (c.Type == 0x00) { if (dirs.Count > 0) dirs.RemoveAt(dirs.Count - 1); continue; }
            if (c.Type == 0x07 && c.PayloadLength > 0 && c.PayloadOffset + c.PayloadLength <= dat.Length)
                byName.TryAdd(c.Name.TrimEnd('\0', ' '), (dat[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)], string.Join("/", dirs)));
        }
        return byName;
    }

    /// The flight legs of a ship DAT's scheduler ("seq0" and on, under ship/even): op 0x27, word 1 (delay, duration)
    /// in frames from now, word 2 the path, word 4 0x3 or 0xB and word 5 1, 2 or 4 (kept as Mode, meaning unknown),
    /// word 6 a yaw.
    /// Read off Port Jeuno's airship (ROM/62/119), whose paths all run from a berth outward: seq0 flies 'pts0'
    /// over 1600 frames to arrive at San d'Oria's berth (the server's arrival is 26 s), seq1 backs out along
    /// 'pts1' (yaw pi) and leaves along 'pts2'. Empty when the DAT has no such scheduler.
    public static List<ShipLeg> ShipLegs(EffectData e, string scheduler)
    {
        var legs = new List<ShipLeg>();
        if (!SchedulersOf(e.Source).TryGetValue(scheduler, out var found)) return legs;
        var p = found.Payload;
        float end = 0f;
        foreach (var (op, w, now) in TimelineOps(p))
        {
            if (op != 0x27 || w.Length < 6) continue;
            // A leg follows the one before it: Kazham's departure (seq7) backs out along 'ptv1' for 900 frames,
            // and its second leg's 60-frame delay counts from there, or the ship would fly both at once.
            float start = MathF.Max(now, end) + (w[0] & 0xFFFF) / 60f, dur = (w[0] >> 16) / 60f;
            end = start + dur;
            legs.Add(new ShipLeg(Id4(w[1]), start, dur, (int)w[4],
                                 BitConverter.Int32BitsToSingle((int)w[5]) is var yaw && float.IsFinite(yaw) && MathF.Abs(yaw) < 7f ? yaw : 0f));
        }
        return legs;
    }

    internal static string Id4(uint w) => System.Text.Encoding.ASCII.GetString(BitConverter.GetBytes(w)).TrimEnd('\0', ' ');

    /// A moving zone part's scheduler (a door's "open" and "clos", in the zone DAT's directory named after the
    /// element): op 0x0C moves the part and op 0x0D turns it, each to a target relative to its resting place
    /// (x, y, z in words 2..4; radians for 0x0D), starting word 1's low u16 frames from now and taking its high
    /// u16 frames. Read off Port Jeuno's door _6ui: "open" turns (0, -80 degrees, 0) over 70 frames, "clos"
    /// turns back to 0. probe-level tally over every zone: 12,267 moves, 5,574 turns.
    public static List<ElementMove> ElementMoves(byte[] payload)
    {
        var moves = new List<ElementMove>();
        foreach (var (op, w, now) in TimelineOps(payload))
        {
            if (op is not (0x0C or 0x0D) || w.Length < 4) continue;
            float F(int i) => BitConverter.Int32BitsToSingle((int)w[i]);
            moves.Add(new ElementMove(op == 0x0D, now + (w[0] & 0xFFFF) / 60f, (w[0] >> 16) / 60f, F(1), F(2), F(3)));
        }
        return moves;
    }

    /// Chunk 0x25 (AltanaView FUN_0040c890 loads it, FUN_0040ca50 draws it). Payload: byte 2 the keyframe count,
    /// u16 4 the vertex count V, u16 6 a word count W, u16 8 the offset of the corner indices, u16 0x0A the triangle
    /// count T, u16 0x0C the offset of the corner colours, u16 0x0E the offset of the corner UVs (offsets from the
    /// payload), texture name at 0x10, keyframes from 0x20, each 3V position floats then W words the draw does not
    /// read. Read off East Sarutabaruta's kamo (seagull): V 28, T 29, indices up to 27, every section's size exact.
    private static EffectMorph? ParseMorph(byte[] p)
    {
        if (p.Length < 0x20) return null;
        int keys = p[2], v = BitConverter.ToUInt16(p, 4), w = BitConverter.ToUInt16(p, 6);
        int io = BitConverter.ToUInt16(p, 8), t = BitConverter.ToUInt16(p, 0x0A), co = BitConverter.ToUInt16(p, 0x0C), uo = BitConverter.ToUInt16(p, 0x0E);
        if (keys is < 1 or > 4 || v == 0 || t == 0) return null;
        if (0x20 + keys * (w + 3 * v) * 4 > p.Length || io + t * 6 > p.Length || co + t * 12 > p.Length || uo + t * 24 > p.Length) return null;
        var m = new EffectMorph { Texture = System.Text.Encoding.ASCII.GetString(p, 0x10, 16).TrimEnd('\0', ' '), VertexCount = v };
        for (int k = 0; k < keys; k++)
        {
            int o = 0x20 + k * (w + 3 * v) * 4;
            var pos = new float[v * 3];
            for (int i = 0; i < pos.Length; i++) pos[i] = F(p, o + i * 4);
            m.Keys.Add(pos);
        }
        m.Indices = new ushort[t * 3];
        m.Colors = new float[t * 3 * 4];
        m.Uvs = new float[t * 3 * 2];
        for (int c = 0; c < t * 3; c++)
        {
            m.Indices[c] = BitConverter.ToUInt16(p, io + c * 2);
            int b = co + c * 4;   // a D3DCOLOR: bytes B, G, R, A
            m.Colors[c * 4] = p[b + 2] / 255f; m.Colors[c * 4 + 1] = p[b + 1] / 255f; m.Colors[c * 4 + 2] = p[b] / 255f; m.Colors[c * 4 + 3] = p[b + 3] / 255f;
            m.Uvs[c * 2] = F(p, uo + c * 8); m.Uvs[c * 2 + 1] = F(p, uo + c * 8 + 4);
        }
        return m;
    }

    /// Chunk 0x21: frame count u16 +2, frame header size from byte +4 (4 or 20 bytes), texture name at +8,
    /// frames from +0x18, each its header (quad count at +2) then 0x90-byte quads of four (x, y, z, ?, u, v).
    private static EffectSprite? ParseSprite(byte[] p)
    {
        if (p.Length < 0x18) return null;
        int frames = BitConverter.ToUInt16(p, 2);
        int hdr = p[4] != 0 ? 0x14 : 4;
        var sp = new EffectSprite { Texture = System.Text.Encoding.ASCII.GetString(p, 8, 16).TrimEnd('\0', ' ') };
        int o = 0x18;
        for (int f = 0; f < frames && o + hdr <= p.Length; f++)
        {
            int quads = p[o + 2];
            int v = o + hdr;
            var list = new List<float[]>();
            for (int q = 0; q < quads && v + 0x90 <= p.Length; q++, v += 0x90)
            {
                var quad = new float[20];
                for (int k = 0; k < 4; k++)
                {
                    int b = v + k * 24;
                    quad[k * 5 + 0] = F(p, b); quad[k * 5 + 1] = F(p, b + 4); quad[k * 5 + 2] = F(p, b + 8);
                    quad[k * 5 + 3] = F(p, b + 16); quad[k * 5 + 4] = F(p, b + 20);
                }
                list.Add(quad);
            }
            sp.Frames.Add(list);
            o = o + hdr + quads * 0x90;
        }
        return sp.Frames.Count > 0 ? sp : null;
    }

    /// Chunk 0x1F (AltanaView FUN_0040b9d0 and its draw, FUN_0040bb80): texture count at +4, triangle count u16
    /// +6, one u16 triangle count per texture from +8, then the 16-byte texture names (found by scanning to the
    /// first printable pair, as the loader does), then 36-byte vertices: x, y, z, normal, BGRA colour, u, v.
    private static EffectMesh? ParseMesh(byte[] p)
    {
        if (p.Length < 10) return null;
        int texCount = p[4], tris = BitConverter.ToUInt16(p, 6);
        int groups = Math.Max(texCount, 1);
        var counts = new int[groups];
        int o = 8;
        for (int i = 0; i < groups && o + 2 <= p.Length; i++, o += 2) counts[i] = BitConverter.ToUInt16(p, o);
        if (texCount == 0) counts[0] = tris;
        var names = new string[groups];
        if (texCount > 0)
        {
            while (o + 2 <= p.Length && !(p[o] is >= 0x20 and < 0x7F && p[o + 1] is >= 0x20 and < 0x7F)) o += 2;
            for (int i = 0; i < texCount && o + 16 <= p.Length; i++, o += 16)
                names[i] = System.Text.Encoding.ASCII.GetString(p, o, 16).TrimEnd(' ', ' ');
        }
        else o += ((-groups - 1) & 3) * 2;   // without names the loader pads the u16 list instead
        var mesh = new EffectMesh();
        for (int gi = 0; gi < groups; gi++)
        {
            int n = counts[gi] * 3;
            if (o + n * 36 > p.Length) break;
            var v = new float[n * 9];
            for (int k = 0; k < n; k++, o += 36)
            {
                v[k * 9 + 0] = F(p, o); v[k * 9 + 1] = F(p, o + 4); v[k * 9 + 2] = F(p, o + 8);
                v[k * 9 + 3] = F(p, o + 28); v[k * 9 + 4] = F(p, o + 32);
                v[k * 9 + 5] = p[o + 26] / 255f; v[k * 9 + 6] = p[o + 25] / 255f; v[k * 9 + 7] = p[o + 24] / 255f; v[k * 9 + 8] = p[o + 27] / 255f;
            }
            mesh.Groups.Add((names[gi] ?? "", v));
        }
        return mesh.Groups.Count > 0 ? mesh : null;
    }

    private static float F(byte[] p, int o) => o + 4 <= p.Length ? BitConverter.ToSingle(p, o) : 0f;
}
