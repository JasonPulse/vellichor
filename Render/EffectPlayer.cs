using System.Collections.Generic;
using System.Linq;
using Godot;
using Vellichor.Dat;

namespace Vellichor.Render;

/// <summary>
/// Builds a playable Godot node from a decoded FFXI <see cref="EffectData"/> (a spell/ability effect DAT).
/// Each 0x05 generator becomes an additive, camera-facing particle emitter drawing the effect's own decoded
/// 0x20 sprite(s), tinted by the generator's base color. FFXI's exact generator scheduler (keyframe-animated
/// size/color/velocity in the 0x19 pools) isn't fully reversed yet, so emission uses tuned defaults — the
/// result is a recognizable, real-texture effect (Fire looks like the game's fire), refinable toward
/// frame-accuracy as the generator format is decoded. Shared render code, so the DAT viewer inherits it.
/// </summary>
public static partial class EffectPlayer
{
    /// Build a Node3D playing the effect. <paramref name="scale"/> scales the whole thing to taste.
    public static Node3D Build(EffectData eff, float scale = 1f)
    {
        var root = new Node3D { Name = "Effect" };
        if (eff.IsEmpty) return root;

        // Decode the effect's IMG sprites to Godot textures (largest first — the primary sprite is usually
        // the biggest, e.g. the fire body vs small glints).
        var texs = eff.Textures
            .OrderByDescending(t => t.Width * t.Height)
            .Select(t => (Texture2D)ImageTexture.CreateFromImage(
                Image.CreateFromData(t.Width, t.Height, false, Image.Format.Rgba8, t.Rgba)))
            .ToList();
        if (texs.Count == 0) return root;

        // One emitter per generator (fallback: a single emitter using the primary sprite).
        var gens = eff.Generators.Count > 0 ? eff.Generators : new List<EffectGenerator> { new() { Name = "g", Payload = System.Array.Empty<byte>() } };
        // Additive emitters stacked at one origin blow out to white as their count grows (we don't yet have
        // the scheduler's per-generator positions/counts), so damp per-emitter budget by the total.
        float damp = 1f / Mathf.Sqrt(gens.Count);
        var byId = TexturesById(eff);
        var flip = Flipped();
        root.AddChild(flip);
        // Viewer check: VELLICHOR_EFFECT_GEN=cri0,po00 shows only those generators.
        var only = System.Environment.GetEnvironmentVariable("VELLICHOR_EFFECT_GEN")?.Split(',');
        for (int i = 0; i < gens.Count; i++)
        {
            if (only is not null && System.Array.IndexOf(only, gens[i].Name.Trim()) < 0) continue;
            // A generator whose drawable is decoded runs the real generator (EffectSim); the rest keep the
            // tuned preview emitter until their drawables are decoded too.
            if (View(gens[i], eff, byId, scale, i + 1) is { } view)
            {
                flip.AddChild(view);
                GD.Print($"[effect] {gens[i].Name}: simulated, draws {gens[i].DrawId} (0x{gens[i].DrawType:X2}), life {gens[i].Lifetime:0.##}s, every {gens[i].Interval:0.###}s x{gens[i].Burst}");
                continue;
            }
            GD.Print($"[effect] {gens[i].Name}: preview (draws {gens[i].DrawId}, type 0x{gens[i].DrawType:X2})");
            var tex = texs[Mathf.Min(i, texs.Count - 1)];
            root.AddChild(Emitter(tex, gens[i], scale, damp));
        }
        return root;
    }

    /// The effect played once where it is added, as a landed spell is: its decoded generators emit for
    /// <paramref name="emitSeconds"/>, then stop, and the node frees itself when the last particle is gone
    /// (or after <paramref name="maxSeconds"/>, for particles that never expire). Generators whose drawable is
    /// not decoded are left out; null when none is.
    public static Node3D? PlayOnce(EffectData eff, float emitSeconds = 1f, float maxSeconds = 4f, float scale = 1f)
    {
        var byId = TexturesById(eff);
        var flip = Flipped();
        // With a timeline (0x07 "main") only the generators it starts run, each when it says; without one,
        // every generator emits from the start for emitSeconds.
        var schedule = new List<(EffectSim Sim, float Start, float Duration)>();
        for (int i = 0; i < eff.Generators.Count; i++)
        {
            var g = eff.Generators[i];
            var entries = eff.Timeline.FindAll(t => eff.Starts(t.Generator, g));
            if (eff.Timeline.Count > 0 && entries.Count == 0) continue;
            if (View(g, eff, byId, scale, i + 1) is not GeneratorView v) continue;
            flip.AddChild(v);
            v.Sim.Emitting = false;
            if (entries.Count == 0) schedule.Add((v.Sim, 0f, emitSeconds));
            foreach (var t in entries) schedule.Add((v.Sim, t.Start, t.Duration));
        }
        if (schedule.Count == 0 && eff.Sounds.Count == 0) return null;
        float end = 0f;
        foreach (var s in schedule) end = Mathf.Max(end, s.Start + s.Duration);
        foreach (var (_, at) in eff.Sounds) end = Mathf.Max(end, at);
        var root = new OneShot(schedule, eff.Sounds, Mathf.Min(end + maxSeconds, 12f)) { Name = "SpellEffect" };
        root.AddToGroup(OneShotGroup);
        root.AddChild(flip);
        return root;
    }

    /// The group every PlayOnce node joins (Godot renames duplicate sibling names, so names cannot count them).
    public const string OneShotGroup = "spell_effect";

    private sealed partial class OneShot : Node3D
    {
        private readonly List<(EffectSim Sim, float Start, float Duration)> _schedule;
        private readonly List<(int Id, float Start)> _sounds;
        private readonly bool[] _burst, _played;
        private readonly float _max;
        private float _t;
        public OneShot(List<(EffectSim, float, float)> schedule, List<(int, float)> sounds, float max)
        {
            _schedule = schedule; _sounds = sounds; _max = max;
            _burst = new bool[schedule.Count]; _played = new bool[sounds.Count];
        }
        public override void _Process(double delta)
        {
            _t += (float)delta;
            bool pending = false, alive = false;
            for (int i = 0; i < _sounds.Count; i++)
            {
                if (_played[i]) continue;
                if (_t < _sounds[i].Start) { pending = true; continue; }
                _played[i] = true;
                SoundEffects.PlayAt(this, _sounds[i].Id);
            }
            for (int i = 0; i < _schedule.Count; i++)
            {
                var (sim, start, dur) = _schedule[i];
                if (_t < start) { pending = true; continue; }
                if (dur <= 0f) { if (!_burst[i]) { _burst[i] = true; sim.BurstOnce(); } }
                else sim.Emitting = _t < start + dur;
                if (sim.Emitting) pending = true;
                if (sim.Particles.Count > 0) alive = true;
            }
            // The views step their sims; drop the effect once nothing is waiting, emitting or alive.
            if ((!pending && !alive && _t > 0.1f) || _t > _max) QueueFree();
        }
    }

    /// The effect's textures by id, for the sprites and meshes that name them.
    public static Dictionary<string, Texture2D> TexturesById(EffectData eff)
    {
        var byId = new Dictionary<string, Texture2D>();
        foreach (var t in eff.Textures)
            byId.TryAdd(t.Id.Trim(), ImageTexture.CreateFromImage(Image.CreateFromData(t.Width, t.Height, false, Image.Format.Rgba8, t.Rgba)));
        return byId;
    }

    /// FFXI space into Godot's: negate x (un-mirror) and y (y points down), the same flip the zone geometry
    /// gets (ZoneLoader), so generators placed in a zone line up with it.
    public static Node3D Flipped() => new() { Name = "FFXI", Scale = new Vector3(-1, -1, 1) };

    /// A running generator, or null when its drawable is not a decoded sprite or mesh. Coordinates are FFXI's;
    /// put it under <see cref="Flipped"/>. A mesh drawable (0x1F) that is not one of the effect's own meshes
    /// may name a zone model (<paramref name="zoneModels"/>, by chunk name or id): Valkurm Dunes' sea and surf
    /// (f_ki/effe/umi3 umi0, nmsa...) and West Ronfaure's light shafts (akar) are generators drawing zone MMBs,
    /// moved and faded by their own op streams, which the MZB layout never places.
    public static Node3D? View(EffectGenerator g, EffectData eff, IReadOnlyDictionary<string, Texture2D> byId, float scale = 1f, int seed = 1,
                               IReadOnlyDictionary<string, List<MeshData>>? zoneModels = null)
    {
        if (g.DrawType == 0x24 && g.DrawId == "ring")
            return new GeneratorView(new EffectSim(g, eff.Curves, seed), EffectRing.Mesh(g), byId, scale);
        if (g.DrawType == 0x1F && eff.Meshes.TryGetValue(g.DrawId, out var em))
        {
            return new GeneratorView(new EffectSim(g, eff.Curves, seed), em, byId, scale);
        }
        if (g.DrawType == 0x1F && zoneModels is not null && zoneModels.TryGetValue(g.DrawId.ToLowerInvariant(), out var zm))
            return new GeneratorView(new EffectSim(g, eff.Curves, seed), zm, byId, scale);
        if (g.DrawType == 0x25 && eff.Morphs.TryGetValue(g.DrawId, out var morph))
            return new GeneratorView(new EffectSim(g, eff.Curves, seed), morph, byId, scale);
        if (g.DrawType == 0x21 && eff.Sprites.TryGetValue(g.DrawId, out var sprite)
            && byId.TryGetValue(sprite.Texture, out var stex) && sprite.Frames[0].Count > 0)
        {
            return new GeneratorView(new EffectSim(g, eff.Curves, seed), sprite, stex, scale);
        }
        return null;
    }

    /// One generator drawn from its EffectSim: every particle is an instance of the drawable, with the
    /// particle's colour and scale. A sprite (0x21) faces the camera, spun by rotation z, and steps through its
    /// sheet frames over the particle's life; a mesh (0x1F) turns with the particle's rotation and scrolls its
    /// texture by particle floats 0x2D/0x2E (update ops 0x27/0x28).
    private sealed partial class GeneratorView : MultiMeshInstance3D
    {
        private readonly EffectSim _sim;
        public EffectSim Sim => _sim;
        private readonly EffectSprite? _sprite;
        private readonly float _scale;
        private readonly float _u0, _v0;

        public GeneratorView(EffectSim sim, EffectSprite sprite, Texture2D tex, float scale)
        {
            _sim = sim; _sprite = sprite; _scale = scale;
            var q = sprite.Frames[0][0];
            _u0 = q[3]; _v0 = q[4];
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            foreach (int k in new[] { 0, 1, 2, 2, 1, 3 })
            {
                st.SetUV(new Vector2(q[k * 5 + 3], q[k * 5 + 4]));
                // The billboard turns the quad to the camera, which the parent's flip does not reach, so the
                // sprite's own y (down in FFXI) is flipped here.
                st.AddVertex(new Vector3(q[k * 5], -q[k * 5 + 1], q[k * 5 + 2]));
            }
            var mesh = st.Commit();
            mesh.SurfaceSetMaterial(0, Material(SpriteShader, tex));
            Init(mesh);
        }

        public GeneratorView(EffectSim sim, EffectMesh em, IReadOnlyDictionary<string, Texture2D> textures, float scale)
        {
            _sim = sim; _scale = scale;
            Init(BuildMesh(em, textures));
        }

        /// A zone model (MMB) as the drawable: each mesh keeps its texture, UVs and baked colour, and blends by
        /// the MMB's own alpha flags (ZoneLoader.SurfaceMaterial) under the particle's colour and fade.
        public GeneratorView(EffectSim sim, List<MeshData> model, IReadOnlyDictionary<string, Texture2D> textures, float scale)
        {
            _sim = sim; _scale = scale;
            var mesh = new ArrayMesh();
            foreach (var md in model)
            {
                if (md.VertexCount == 0 || md.Indices.Length == 0) continue;
                var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                var pos = new Vector3[md.VertexCount];
                var uv = new Vector2[md.VertexCount];
                var col = new Color[md.VertexCount];
                for (int v = 0; v < md.VertexCount; v++)
                {
                    pos[v] = new Vector3(md.Positions[v * 3], md.Positions[v * 3 + 1], md.Positions[v * 3 + 2]);
                    if (md.Uvs is { Length: > 0 }) uv[v] = new Vector2(md.Uvs[v * 2], md.Uvs[v * 2 + 1]);
                    // Baked colour and alpha as stored, 0x80 neutral like an effect mesh's; both shaders double them.
                    float va = md.Alphas is { Length: > 0 } ? md.Alphas[v] : 0.5f;
                    col[v] = md.Colors is { Length: > 0 }
                        ? new Color(md.Colors[v * 3], md.Colors[v * 3 + 1], md.Colors[v * 3 + 2], va)
                        : new Color(0.5f, 0.5f, 0.5f, va);
                }
                arrays[(int)Mesh.ArrayType.Vertex] = pos;
                arrays[(int)Mesh.ArrayType.TexUV] = uv;
                arrays[(int)Mesh.ArrayType.Color] = col;
                arrays[(int)Mesh.ArrayType.Index] = md.Indices;
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                // A model with the MMB's alpha flag off is a glow (North Gustaberg's tunnel-mouth ghu1, the effe/ligh
                // lamp halos): drawn additively, as effect meshes are, it lights what is behind it instead of
                // laying a tinted sheet over it. With the flag on (the sea and surf, waterfalls) it blends by the
                // texture's alpha: a test keeps what passes 0.1 after the multiplier, a blend (bit 8) keeps it all.
                var mat = new ShaderMaterial { Shader = md.UsesAlpha ? ModelShader : MeshShader };
                if (md.TextureId is { } tid && textures.TryGetValue(tid.Trim(), out var tex)) mat.SetShaderParameter("tex", tex);
                if (md.UsesAlpha)
                {
                    mat.SetShaderParameter("alpha_mult", (float)md.AlphaMultiplier);
                    mat.SetShaderParameter("scissor", (md.AlphaMultiplier & 8) != 0 ? 0f : 0.1f);
                }
                mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, mat);
            }
            Init(mesh);
        }

        /// A morphing mesh (0x25): built at its first keyframe, then re-blended each frame by the first particle's
        /// weights (floats 0x2F on), so every particle of the generator shares one pose.
        public GeneratorView(EffectSim sim, EffectMorph morph, IReadOnlyDictionary<string, Texture2D> textures, float scale)
        {
            _sim = sim; _scale = scale; _morph = morph; _textures = textures;
            Init(BuildMesh(morph.Blend(System.ReadOnlySpan<float>.Empty), textures));
        }

        private readonly EffectMorph? _morph;
        private readonly IReadOnlyDictionary<string, Texture2D>? _textures;
        private float[] _lastWeights = System.Array.Empty<float>();

        private static ArrayMesh BuildMesh(EffectMesh em, IReadOnlyDictionary<string, Texture2D> textures)
        {
            var mesh = new ArrayMesh();
            foreach (var (texName, v) in em.Groups)
            {
                var st = new SurfaceTool();
                st.Begin(Mesh.PrimitiveType.Triangles);
                for (int k = 0; k < v.Length / 9; k++)
                {
                    st.SetUV(new Vector2(v[k * 9 + 3], v[k * 9 + 4]));
                    st.SetColor(new Color(v[k * 9 + 5], v[k * 9 + 6], v[k * 9 + 7], v[k * 9 + 8]));
                    st.AddVertex(new Vector3(v[k * 9], v[k * 9 + 1], v[k * 9 + 2]));
                }
                st.Commit(mesh);
                if (!textures.TryGetValue(texName, out var tex) && texName.Length > 0) GD.Print($"[effect] mesh texture '{texName}' not in the DAT");
                mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, Material(MeshShader, tex));
            }
            return mesh;
        }

        private static ShaderMaterial Material(Shader shader, Texture2D? tex)
        {
            var mat = new ShaderMaterial { Shader = shader };
            if (tex is not null) mat.SetShaderParameter("tex", tex);
            return mat;
        }

        private void Init(Mesh mesh) => Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true, UseCustomData = true, Mesh = mesh,
        };

        public override void _Process(double delta)
        {
            _sim.Step((float)delta);
            var ps = _sim.Particles;
            var mm = Multimesh;
            // A morph re-blends when the first particle's keyframe weights have moved.
            if (_morph is not null && _textures is not null && ps.Count > 0)
            {
                var w = new System.ReadOnlySpan<float>(ps[0].F, 0x2F, _morph.Keys.Count);
                bool changed = _lastWeights.Length != w.Length;
                for (int k = 0; !changed && k < w.Length; k++) changed = Mathf.Abs(w[k] - _lastWeights[k]) > 0.01f;
                if (changed) { _lastWeights = w.ToArray(); mm.Mesh = BuildMesh(_morph.Blend(w), _textures); }
            }
            if (mm.InstanceCount < ps.Count) mm.InstanceCount = ps.Count + 64;
            mm.VisibleInstanceCount = ps.Count;
            for (int i = 0; i < ps.Count; i++)
            {
                var f = ps[i].F;
                var size = new Vector3(f[EffectSim.Scl], f[EffectSim.Scl + 1], _sprite is null ? f[EffectSim.Scl + 2] : 1f) * _scale;
                // FFXI space (the parent flips it): meshes turn x, then y, then z, as zone instances do.
                var basis = _sprite is null
                    ? Basis.FromEuler(new Vector3(f[EffectSim.Rot], f[EffectSim.Rot + 1], f[EffectSim.Rot + 2]), EulerOrder.Xyz) * Basis.FromScale(size)
                    : Basis.FromScale(size);
                mm.SetInstanceTransform(i, new Transform3D(basis, new Vector3(f[EffectSim.Pos], f[EffectSim.Pos + 1], f[EffectSim.Pos + 2]) * _scale));
                mm.SetInstanceColor(i, new Color(f[EffectSim.Col], f[EffectSim.Col + 1], f[EffectSim.Col + 2], f[EffectSim.Col + 3] * ps[i].AlphaMul));
                if (_sprite is { } sp)
                {
                    int frames = sp.Frames.Count;
                    int fr = Mathf.Clamp((int)(f[EffectSim.Life] * frames), 0, frames - 1);
                    var fq = sp.Frames[fr].Count > 0 ? sp.Frames[fr][0] : sp.Frames[0][0];
                    mm.SetInstanceCustomData(i, new Color(fq[3] - _u0, fq[4] - _v0, f[EffectSim.Rot + 2], 0f));
                }
                else mm.SetInstanceCustomData(i, new Color(f[0x2D], f[0x2E], 0f, 0f));
            }
        }
    }

    /// Additive and unshaded like the sprites, but the mesh keeps its own orientation; vertex colour and the
    /// particle's colour both put full brightness at 0x80, so each is doubled. Fog is off on both: fogging an
    /// additive quad adds the fog colour over its transparent part, which drew a grey rectangle around a synth
    /// crystal at night in game.
    private static readonly Shader MeshShader = new()
    {
        Code = @"
shader_type spatial;
render_mode blend_add, unshaded, cull_disabled, depth_draw_never, fog_disabled;
uniform sampler2D tex : source_color, filter_linear, repeat_enable, hint_default_white;
varying vec4 tint;
void vertex() {
    tint = COLOR * 4.0;   // vertex colour times the instance colour
    UV += INSTANCE_CUSTOM.xy;
}
void fragment() {
    vec4 t = texture(tex, UV);
    ALBEDO = t.rgb * tint.rgb;
    ALPHA = clamp(t.a * tint.a, 0.0, 1.0);
}",
    };

    /// A zone model with the MMB's alpha flag on, drawn by a generator (the sea and surf): blended by the
    /// texture's alpha times the MMB's multiplier instead of added. Vertex and particle colour both put full
    /// brightness at 0x80, as in MeshShader. scissor drops texels below it, as an alpha-tested zone surface
    /// does. Particle floats 0x2D/0x2E scroll the UVs.
    private static readonly Shader ModelShader = new()
    {
        Code = @"
shader_type spatial;
render_mode blend_mix, unshaded, cull_disabled, depth_draw_never;
uniform sampler2D tex : source_color, filter_linear_mipmap, repeat_enable, hint_default_white;
uniform float alpha_mult = 1.0;
uniform float scissor = 0.0;
varying vec4 tint;
void vertex() {
    tint = COLOR * 4.0;   // vertex colour times the instance colour
    UV += INSTANCE_CUSTOM.xy;
}
void fragment() {
    vec4 t = texture(tex, UV);
    float a = clamp(t.a * alpha_mult, 0.0, 1.0);
    if (a < scissor) discard;
    ALBEDO = t.rgb * tint.rgb;
    ALPHA = clamp(a * tint.a, 0.0, 1.0);
}",
    };

    /// Additive, unshaded, camera-facing: the quad keeps the instance's position and scale and turns to face
    /// the view, spun by custom.z; custom.xy shifts the texture to the particle's sprite-sheet frame. FFXI
    /// colours put full brightness at 0x80, so colour and alpha are doubled.
    private static readonly Shader SpriteShader = new()
    {
        Code = @"
shader_type spatial;
render_mode blend_add, unshaded, cull_disabled, depth_draw_never, fog_disabled;
uniform sampler2D tex : source_color, filter_linear;
varying vec4 tint;
void vertex() {
    tint = COLOR;   // the instance colour (MultiMesh use_colors)
    UV += INSTANCE_CUSTOM.xy;
    float c = cos(INSTANCE_CUSTOM.z), s = sin(INSTANCE_CUSTOM.z);
    VERTEX.xy = vec2(VERTEX.x * c - VERTEX.y * s, VERTEX.x * s + VERTEX.y * c);
    vec3 sc = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0] * sc.x, INV_VIEW_MATRIX[1] * sc.y, INV_VIEW_MATRIX[2] * sc.z, MODEL_MATRIX[3]);
}
void fragment() {
    vec4 t = texture(tex, UV);
    ALBEDO = t.rgb * tint.rgb * 2.0;
    ALPHA = clamp(t.a * tint.a * 2.0, 0.0, 1.0);
}",
    };

    private static GpuParticles3D Emitter(Texture2D tex, EffectGenerator gen, float scale, float damp)
    {
        var c = gen.Color;
        var tint = new Color(c[0], c[1], c[2], (c.Length > 3 ? c[3] : 1f) * Mathf.Clamp(damp * 1.6f, 0.15f, 1f));
        var pm = new ParticleProcessMaterial
        {
            Direction = new Vector3(0, 1, 0),
            Spread = 20f,
            InitialVelocityMin = 0.6f * scale, InitialVelocityMax = 1.4f * scale,
            Gravity = new Vector3(0, 0.4f * scale, 0),
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 0.15f * scale,
            ScaleMin = 0.6f * scale * gen.Scale * 2f, ScaleMax = 1.1f * scale * gen.Scale * 2f,
            Color = tint,
            // fade in→out over life so particles don't pop
            AlphaCurve = MakeCurve((0f, 0f), (0.15f, 1f), (1f, 0f)),
        };
        return new GpuParticles3D
        {
            Amount = Mathf.Max(8, (int)(40 * damp)),
            Lifetime = 1.0,
            ProcessMaterial = pm,
            DrawPass1 = new QuadMesh { Size = new Vector2(0.5f, 0.5f) * scale, Material = EffectFx.BillboardMat(tex, additive: true) },
            Emitting = true,
        };
    }

    private static CurveTexture MakeCurve(params (float t, float v)[] pts)
    {
        var curve = new Curve();
        foreach (var (t, v) in pts) curve.AddPoint(new Vector2(t, v));
        return new CurveTexture { Curve = curve };
    }
}
