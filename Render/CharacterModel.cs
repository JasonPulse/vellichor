using System;
using System.Collections.Generic;
using Godot;
using Vellichor.Dat;

namespace Vellichor.Render;

/// <summary>
/// A decoded FFXI character/creature model (0x29 skeleton + 0x2a skinned meshes + 0x2b animation clips)
/// held in engine-ready but INSTANCE-FREE form, so one decode can spawn many live entities. Decoding is
/// expensive and shared; nodes are not, so <see cref="BuildInstance"/> mints a fresh Skeleton3D + skinned
/// MeshInstance3D tree each call (materials/textures are Godot resources and ARE shared). Animation clips
/// convert to skeleton-independent <see cref="AnimationDriver.Track"/>s (the driver reads the rest pose
/// from whichever skeleton it drives), so they're shared too.
///
/// This is the reusable core behind ModelViewer.BuildAnimatedCharacter and the live EntityRenderer.
/// </summary>
public sealed class CharacterModel
{
    private readonly MeshData[] _meshes;
    private readonly Material[] _mat;                 // parallel to _meshes
    private readonly ModelDecoder.SkelBone[] _bones;
    private readonly Dictionary<string, byte[]> _clipPayloads;   // clip name -> raw 0x2b payload (lazy-decoded)
    private readonly Dictionary<string, AnimationDriver.Track[]> _clipCache = new();

    public int BoneCount => _bones.Length;
    public IReadOnlyCollection<string> ClipNames => _clipPayloads.Keys;

    private CharacterModel(MeshData[] meshes, Material[] mat, ModelDecoder.SkelBone[] bones, Dictionary<string, byte[]> clips)
    { _meshes = meshes; _mat = mat; _bones = bones; _clipPayloads = clips; }

    /// Decode a SELF-CONTAINED character DAT (monster/creature: 0x29 skeleton + 0x2a mesh + 0x2b anim in
    /// one file). Returns null if it has no skinned mesh + skeleton.
    public static CharacterModel? Decode(byte[] dat)
    {
        var chunks = ChunkReader.Walk(dat);
        ModelDecoder.Skeleton? sk = null;
        var clips = new Dictionary<string, byte[]>();
        foreach (var c in chunks)
        {
            if (c.Type == 0x29 && sk is null) sk = ModelDecoder.DecodeSkeleton(dat[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)]);
            else if (c.Type == 0x2b && !clips.ContainsKey(c.Name)) clips[c.Name] = dat[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)];
        }
        if (sk is null) return null;
        var meshes = ModelDecoder.DecodeCharacterMeshes(dat);
        return Build(meshes, new[] { dat }, sk.Bones, clips);
    }

    /// Assemble a PC / humanoid-NPC model: a race SKELETON DAT (0x29 + base 0x2b anims, no mesh) plus one
    /// or more PART DATs (equipment/face; 0x2a mesh only) whose meshes bind to the shared race skeleton.
    /// Extra animation clips (walk/run from separate race anim DATs) can be merged via <paramref name="clipDats"/>.
    /// <param name="forceBones">optional, parallel to <paramref name="partDats"/>: if entry &gt;= 0, ALL of that
    /// part's vertices bind to that single bone (used to hang rigid weapon meshes off the hand grip bone).</param>
    public static CharacterModel? DecodeAssembled(byte[] skeletonDat, IReadOnlyList<byte[]> partDats,
        IReadOnlyList<byte[]>? clipDats = null, IReadOnlyList<int>? forceBones = null,
        IReadOnlyList<System.Numerics.Matrix4x4>? forceOffsets = null, IReadOnlyList<bool>? offsetsInModelSpace = null,
        IReadOnlyList<int>? partGroups = null)
    {
        ModelDecoder.Skeleton? sk = null;
        var clips = new Dictionary<string, byte[]>();
        void GatherClips(byte[] d)
        {
            foreach (var c in ChunkReader.Walk(d))
            {
                if (c.Type == 0x29 && sk is null) sk = ModelDecoder.DecodeSkeleton(d[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)]);
                else if (c.Type == 0x2b && !clips.ContainsKey(c.Name)) clips[c.Name] = d[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)];
            }
        }
        GatherClips(skeletonDat);
        if (clipDats is not null) foreach (var d in clipDats) GatherClips(d);
        if (sk is null) return null;

        var meshes = new List<MeshData>();
        var meshGroups = new List<int>();
        var diag = new System.Text.StringBuilder();
        for (int pi = 0; pi < partDats.Count; pi++)
        {
            int before = meshes.Count, tris = 0;
            int forceBone = forceBones is not null && pi < forceBones.Count ? forceBones[pi] : -1;
            System.Numerics.Matrix4x4? forceOffset = forceOffsets is not null && pi < forceOffsets.Count ? forceOffsets[pi] : null;
            bool modelSpace = offsetsInModelSpace is not null && pi < offsetsInModelSpace.Count && offsetsInModelSpace[pi];
            int group = partGroups is not null && pi < partGroups.Count ? partGroups[pi] : 0;
            try
            {
                var pm = ModelDecoder.DecodeMeshesWithSkeleton(partDats[pi], sk, forceBone, forceOffset, modelSpace);
                meshes.AddRange(pm);
                foreach (var m in pm) { tris += m.TriangleCount; meshGroups.Add(group); }
            }
            catch (Exception e) { diag.Append($"\n  part{pi}: EXCEPTION {e.GetType().Name} ({ModelDecoder.MeshDiag.Trim()})"); continue; }
            diag.Append($"\n  part{pi}: {meshes.Count - before} mesh(es), {tris} tris  [{ModelDecoder.MeshDiag.Trim()}]");
            // Diagnosis (VELLICHOR_PARTBOUNDS=1): each part's extent in model space. Tuning a weapon mount by
            // eye off a perspective render guesses at the axes; the numbers say which way the thing points.
            if (System.Environment.GetEnvironmentVariable("VELLICHOR_PARTBOUNDS") == "1")
            {
                float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
                for (int mi = before; mi < meshes.Count; mi++)
                {
                    var ps = meshes[mi].Positions;
                    for (int k = 0; k + 2 < ps.Length; k += 3)
                    {
                        x0 = Math.Min(x0, ps[k]); x1 = Math.Max(x1, ps[k]);
                        y0 = Math.Min(y0, ps[k + 1]); y1 = Math.Max(y1, ps[k + 1]);
                        z0 = Math.Min(z0, ps[k + 2]); z1 = Math.Max(z1, ps[k + 2]);
                    }
                }
                if (x1 > x0) Godot.GD.Print($"[partbounds] part{pi} bone={forceBone} x[{x0:0.00},{x1:0.00}] y[{y0:0.00},{y1:0.00}] z[{z0:0.00},{z1:0.00}]");
            }
        }
        ModelDecoder.MeshDiag = $"ASSEMBLY {partDats.Count} parts:" + diag; // so the viewer prints EVERY part, not just the last
        // Gear occlusion: the worn set's occlude types hide the body pieces they cover (hair under a helm, wrists
        // under sleeves), as retail does.
        var occlude = new HashSet<byte>();
        foreach (var m in meshes) occlude.Add(m.OccludeType);
        int hidden = 0;
        for (int mi = meshes.Count - 1; mi >= 0; mi--)
            if (MeshData.GearHides(occlude, meshes[mi].DisplayType)) { meshes.RemoveAt(mi); meshGroups.RemoveAt(mi); hidden++; }
        if (hidden > 0) GD.Print($"[gear] occlusion hid {hidden} piece group(s); worn set occludes [{string.Join(",", System.Linq.Enumerable.Select(occlude, o => $"0x{o:X2}"))}]");
        if (meshes.Count == 0) return null;

        var model = Build(meshes, partDats, sk.Bones, clips);
        model._meshGroups = meshGroups.ToArray();
        return model;
    }

    // Per mesh: 0 ordinary, 1 sheathed weapon, 2 drawn weapon (ModelResolver.GroupNormal and friends).
    private int[] _meshGroups = System.Array.Empty<int>();
    public const string SheathedNode = "weapon_sheathed", DrawnNode = "weapon_drawn";

    /// Show the weapon in the hand (engaged) or on the body (at rest), on an instance this model built.
    public static void SetWeaponsDrawn(Node root, bool drawn)
    {
        foreach (var n in root.FindChildren(SheathedNode + "*", "MeshInstance3D", true, false)) ((Node3D)n).Visible = !drawn;
        foreach (var n in root.FindChildren(DrawnNode + "*", "MeshInstance3D", true, false)) ((Node3D)n).Visible = drawn;
    }

    /// A character surface's material for one texture. The retail look (graphics.modern off) lights it from the zone's
    /// model light block (XiLighting.ActorShader); modern mode draws the texture as is.
    public static Material SurfaceMaterial(Texture2D tex)
        => Vellichor.Controls.ClientSettings.GetInt("graphics.modern", 0) == 0 ? XiLighting.ActorMaterial(tex) : ModernMaterial(tex);

    private static StandardMaterial3D ModernMaterial(Texture2D tex) => new()
    {
        AlbedoTexture = tex,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        // FFXI textures are pre-lit; shading them (with weak/absent ambient) is what made models
        // muddy-dark and painted inward-facing faces solid black. Unshaded = true texture color.
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        // Alpha is a cutout, not a fade. A character texture's alpha is 0 where the shape stops
        // (hair strands, eyelashes, fringes, ragged hems) and 224 or 255 everywhere else, the
        // high values being a specular level rather than coverage. Ignoring it drew the cut-away
        // texels as solid blocks of whatever colour they held. A scissor at one half drops the
        // zeros and leaves the rest untouched, and needs no depth sorting the way blending would.
        Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
        AlphaScissorThreshold = 0.5f,
    };

    /// Shared: build per-mesh materials from the 0x20 textures across the given source DATs, and package.
    private static CharacterModel Build(List<MeshData> meshes, IReadOnlyList<byte[]> textureDats,
                                        ModelDecoder.SkelBone[] bones, Dictionary<string, byte[]> clips)
    {
        var texMat = new Dictionary<string, Material>();
        foreach (var dat in textureDats)
            foreach (var c in ChunkReader.Walk(dat))
            {
                if (c.Type != 0x20) continue;
                ImgTexture? img;
                try { img = ImgDecoder.Decode(dat[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)]); } catch { continue; }
                if (img is null || texMat.ContainsKey(img.Id)) continue;
                var gi = Image.CreateFromData(img.Width, img.Height, false, Image.Format.Rgba8, img.Rgba);
                gi.GenerateMipmaps();
                texMat[img.Id] = SurfaceMaterial(ImageTexture.CreateFromImage(gi));
            }

        var fallback = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.82f, 0.78f, 0.72f),
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        // Mesh TextureId and IMG Id are BOTH the 16-byte ASCII texture name — match on the normalized name
        // (exact first, then substring) instead of the old brittle last-4-chars heuristic that dropped most
        // equipment meshes to the grey fallback (the untextured dark tunic).
        Material MatFor(string? tex)
        {
            string key = Norm(tex);
            if (key.Length > 0)
            {
                foreach (var (id, m) in texMat) if (Norm(id) == key) return m;
                if (key.Length >= 3)
                    foreach (var (id, m) in texMat)
                    { var nid = Norm(id); if (nid.Length >= 3 && (nid.Contains(key) || key.Contains(nid))) return m; }
            }
            return fallback;
        }
        var mats = new Material[meshes.Count];
        for (int i = 0; i < meshes.Count; i++) mats[i] = MatFor(meshes[i].TextureId);

        return new CharacterModel(meshes.ToArray(), mats, bones, clips);
    }

    /// Mint a fresh scene instance: a root carrying the FFXI->Godot display flip (180° about Z), a
    /// Skeleton3D with FFXI-local rests, and one skinned MeshInstance3D per mesh. Returns the root to add
    /// to the scene and the skeleton to drive.
    public (Node3D root, Skeleton3D skel, Aabb bounds) BuildInstance()
    {
        var s = new Skeleton3D();
        for (int i = 0; i < _bones.Length; i++) s.AddBone($"b{i}");
        for (int i = 0; i < _bones.Length; i++)
        {
            var b = _bones[i];
            if (b.Parent >= 0 && b.Parent < i) s.SetBoneParent(i, b.Parent);
            var q = new Quaternion(b.Qx, b.Qy, b.Qz, b.Qw);
            bool bad = q.LengthSquared() is < 0.9f or > 1.1f
                       || Mathf.Abs(b.Tx) > 20 || Mathf.Abs(b.Ty) > 20 || Mathf.Abs(b.Tz) > 20;
            var rest = bad ? Transform3D.Identity
                           : new Transform3D(new Basis(q.Normalized()), new Vector3(b.Tx, b.Ty, b.Tz));
            s.SetBoneRest(i, rest);
            s.SetBonePosePosition(i, rest.Origin);
            s.SetBonePoseRotation(i, rest.Basis.GetRotationQuaternion());
        }

        var root = new Node3D { Transform = new Transform3D(new Basis(new Vector3(0, 0, 1), Mathf.Pi), Vector3.Zero) };
        root.AddChild(s);

        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        for (int mi = 0; mi < _meshes.Length; mi++)
        {
            var md = _meshes[mi];
            int vc = md.VertexCount;
            var vtx = new Vector3[vc]; var nrm = new Vector3[vc]; var uvs = new Vector2[vc];
            for (int i = 0; i < vc; i++)
            {
                vtx[i] = new Vector3(md.Positions[i * 3], md.Positions[i * 3 + 1], md.Positions[i * 3 + 2]);
                if (md.Normals is { Length: > 0 }) nrm[i] = new Vector3(md.Normals[i * 3], md.Normals[i * 3 + 1], md.Normals[i * 3 + 2]);
                if (md.Uvs is { Length: > 0 }) uvs[i] = new Vector2(md.Uvs[i * 2], md.Uvs[i * 2 + 1]);
                var p = vtx[i];
                if (p.X < min.X) min.X = p.X; if (p.Y < min.Y) min.Y = p.Y; if (p.Z < min.Z) min.Z = p.Z;
                if (p.X > max.X) max.X = p.X; if (p.Y > max.Y) max.Y = p.Y; if (p.Z > max.Z) max.Z = p.Z;
            }
            var arr = new Godot.Collections.Array();
            arr.Resize((int)Mesh.ArrayType.Max);
            arr[(int)Mesh.ArrayType.Vertex] = vtx;
            arr[(int)Mesh.ArrayType.Normal] = nrm;
            arr[(int)Mesh.ArrayType.TexUV] = uvs;
            arr[(int)Mesh.ArrayType.Bones] = md.BoneIndices!;   // always set for character meshes
            arr[(int)Mesh.ArrayType.Weights] = md.BoneWeights!;
            arr[(int)Mesh.ArrayType.Index] = md.Indices;
            var am = new ArrayMesh();
            am.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
            var inst = new MeshInstance3D { Mesh = am, MaterialOverride = _mat[mi] };
            int g = mi < _meshGroups.Length ? _meshGroups[mi] : 0;
            if (g == 1) inst.Name = $"{SheathedNode}{mi}";
            else if (g == 2) { inst.Name = $"{DrawnNode}{mi}"; inst.Visible = false; }   // at rest until engaged
            s.AddChild(inst);
            inst.Skin = s.CreateSkinFromRestTransforms();
            inst.Skeleton = inst.GetPathTo(s);
        }
        return (root, s, new Aabb(min, max - min));
    }

    /// Normalize a texture name for matching: drop control/space bytes, lowercase (mesh refs and IMG ids
    /// are the same 16-byte name but can differ in padding/case).
    private static string Norm(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var c in s) if (c > 32 && c < 127) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// Best clip whose name starts with any of the given prefixes (e.g. "wlk","run" / "idl"), else null.
    public string? FindClip(params string[] prefixes)
    {
        // The lowest matching name, not the dictionary's order: "si" picked si21 (the stand-up's upper half)
        // for sitting, which the frame capture showed. Lowest also prefers a motion's lower half ("...0").
        foreach (var pre in prefixes)
        {
            string? best = null;
            foreach (var name in _clipPayloads.Keys)
                if (name.StartsWith(pre, StringComparison.OrdinalIgnoreCase) && (best is null || string.CompareOrdinal(name, best) < 0))
                    best = name;
            if (best is not null) return best;
        }
        return null;
    }

    /// The lower ("...0") and upper ("...1") halves of the motion a clip belongs to (either may be null).
    /// FFXI splits every motion into a lower-body clip (legs+spine, name ends in '0') and an upper-body clip
    /// (arms+torso, ends in '1') that play SIMULTANEOUSLY; pass the base to <see cref="AnimationDriver.Setup"/>
    /// and the upper to <see cref="AnimationDriver.SetOverlay"/> to animate the whole body. A locomotion clip
    /// like "wlk0" has no "wlk1" sibling → upper is null (arms rest, which reads naturally for walking).
    public (string? lower, string? upper) MotionHalves(string clip)
    {
        if (string.IsNullOrEmpty(clip)) return (null, null);
        string stem = clip[..^1];
        string lo = stem + "0", up = stem + "1";
        return (_clipPayloads.ContainsKey(lo) ? lo : null, _clipPayloads.ContainsKey(up) ? up : null);
    }

    /// Skeleton-independent driver tracks for a clip (decoded + cached). Returns (tracks, numFrames, fps)
    /// or null if the clip is missing/undecodable.
    public (AnimationDriver.Track[] tracks, int frames, float fps)? Clip(string name, float fps = 30f)
    {
        if (!_clipPayloads.TryGetValue(name, out var payload)) return null;
        if (!_clipCache.TryGetValue(name, out var tracks))
        {
            var anim = ModelDecoder.DecodeAnimation(payload);
            // FFXI playback rate = 30 * frameSpeed (ref: galkareeve TDWCharacter.cpp:896). The old fixed 30fps
            // ignored frameSpeed, so idle (small frameSpeed) played several times too fast.
            float useFps = anim.FrameSpeed > 0.001f ? 30f * anim.FrameSpeed : fps;
            tracks = AnimationDriver.ToTracks(anim, useFps);
            _clipCache[name] = tracks;
            _clipFrames[name] = anim.NumFrames;
            _clipFps[name] = useFps;
        }
        return (tracks, _clipFrames[name], _clipFps[name]);
    }

    /// Merge another DAT's motion clips (0x2B) into this model, replacing same-named ones: a weapon skill's
    /// DAT carries its own swing for the race, played when the weapon skill lands.
    public int AddClips(byte[] dat)
    {
        int n = 0;
        foreach (var c in ChunkReader.Walk(dat))
        {
            if (c.Type != 0x2b || c.PayloadOffset + c.PayloadLength > dat.Length) continue;
            _clipPayloads[c.Name] = dat[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)];
            _clipCache.Remove(c.Name); _clipFrames.Remove(c.Name); _clipFps.Remove(c.Name);
            n++;
        }
        return n;
    }

    private readonly Dictionary<string, int> _clipFrames = new();
    private readonly Dictionary<string, float> _clipFps = new();
}
