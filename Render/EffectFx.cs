using Godot;

namespace Vellichor.Render;

/// <summary>
/// GPU particle effects (smoke / fire / glow). FFXI's real effect scheduler/generator format is
/// undocumented, so this is the "reads-as-an-effect" approximation: camera-facing additive
/// billboards driven by a <see cref="ParticleProcessMaterial"/>. The billboard texture can be a
/// generated soft dot (default) or a decoded FFXI effect IMG — both plug into the same draw pass.
/// </summary>
public static class EffectFx
{
    /// A soft radial alpha dot — the particle sprite when no FFXI effect texture is supplied.
    public static ImageTexture SoftDot(int size = 64)
    {
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        float c = (size - 1) / 2f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                float a = Mathf.Clamp(1f - d, 0f, 1f);
                a = a * a; // soft falloff
                img.SetPixel(x, y, new Color(1, 1, 1, a));
            }
        return ImageTexture.CreateFromImage(img);
    }

    public static StandardMaterial3D BillboardMat(Texture2D tex, bool additive)
    {
        return new StandardMaterial3D
        {
            AlbedoTexture = tex,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = additive ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            BillboardKeepScale = true,
            VertexColorUseAsAlbedo = true, // per-particle color/alpha from the process material
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            DisableReceiveShadows = true,
            // Fog on an additive quad adds the fog colour over its transparent part: a grey rectangle at night.
            DisableFog = additive,
        };
    }

    private static GradientTexture1D Ramp(params Color[] stops)
    {
        var g = new Gradient();
        var offs = new float[stops.Length];
        for (int i = 0; i < stops.Length; i++) offs[i] = stops.Length == 1 ? 0 : i / (float)(stops.Length - 1);
        g.Offsets = offs;
        g.Colors = stops;
        return new GradientTexture1D { Gradient = g };
    }

    private static CurveTexture Curve(params (float t, float v)[] pts)
    {
        var c = new Curve();
        foreach (var (t, v) in pts) c.AddPoint(new Vector2(t, v));
        return new CurveTexture { Curve = c };
    }

    /// A drifting smoke plume. <paramref name="tex"/> overrides the sprite (e.g. a real FFXI IMG).
    /// The eight FFXI elements plus none, in the server's ELEMENT order, as effect colours. These are the
    /// colours the retail spell effects read as, not decoded from the DATs: FFXI's effect scheduler format
    /// is undocumented, so this is a procedural stand-in keyed off the real spell element.
    public static Color ElementColor(int element) => element switch
    {
        1 => new Color(1.00f, 0.42f, 0.14f),   // fire
        2 => new Color(0.60f, 0.86f, 1.00f),   // ice
        3 => new Color(0.55f, 0.95f, 0.62f),   // wind
        4 => new Color(0.78f, 0.62f, 0.36f),   // earth
        5 => new Color(0.72f, 0.55f, 1.00f),   // thunder
        6 => new Color(0.35f, 0.62f, 1.00f),   // water
        7 => new Color(1.00f, 0.96f, 0.72f),   // light
        8 => new Color(0.62f, 0.36f, 0.78f),   // dark
        _ => new Color(0.90f, 0.90f, 0.95f),   // none / physical
    };

    /// ElementColor's index for a synthesis crystal (0x030 EffectNum: 0x10 water, 0x11 wind, 0x12 fire,
    /// 0x13 earth, 0x14 lightning, 0x15 ice, 0x16 light, 0x17 dark), 0 for none.
    public static int SynthElement(short effect) => effect switch
    {
        0x10 => 6, 0x11 => 3, 0x12 => 1, 0x13 => 4, 0x14 => 5, 0x15 => 2, 0x16 => 7, 0x17 => 8, _ => 0,
    };

    /// A one-shot burst at a world position: a short outward puff of additive billboards that frees itself
    /// when it finishes. Used for spell impacts, weaponskill hits and cures.
    public static void Burst(Node parent, Vector3 at, Color tint, float scale = 1f, int count = 90)
    {
        var p = new GpuParticles3D
        {
            Amount = count,
            Lifetime = 0.55,
            OneShot = true,
            Explosiveness = 0.9f,
            LocalCoords = false,
            Position = at,
            VisibilityAabb = new Aabb(new Vector3(-8, -8, -8), new Vector3(16, 16, 16)),
        };
        var mesh = new QuadMesh { Size = new Vector2(0.5f * scale, 0.5f * scale) };
        mesh.Material = BillboardMat(SoftDot(), additive: true);
        ((StandardMaterial3D)mesh.Material).AlbedoColor = tint;
        p.DrawPass1 = mesh;
        var mat = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 0.35f * scale,
            Direction = new Vector3(0, 1, 0),
            Spread = 180f,
            Gravity = new Vector3(0, -2.5f, 0),
        };
        mat.SetParam(ParticleProcessMaterial.Parameter.InitialLinearVelocity, new Vector2(2.5f * scale, 5.5f * scale));
        mat.SetParam(ParticleProcessMaterial.Parameter.Scale, new Vector2(0.6f, 1.4f));
        mat.SetParam(ParticleProcessMaterial.Parameter.Damping, new Vector2(1.5f, 3f));
        p.ProcessMaterial = mat;
        parent.AddChild(p);
        p.Emitting = true;
        // Free after the last particle dies. A timer rather than the finished signal, because a one-shot
        // emitter with Explosiveness 0.9 reports finished before its particles have faded.
        var t = parent.GetTree()?.CreateTimer(1.4);
        t?.Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() => { if (GodotObject.IsInstanceValid(p)) p.QueueFree(); }));
    }

    private static StandardMaterial3D? _dustMat;

    /// A footstep's puff of dust: a few soft, earth-coloured, alpha-blended dots that rise a little and fade.
    public static void Dust(Node parent, Vector3 at)
    {
        _dustMat ??= BillboardMat(SoftDot(), additive: false);
        var ramp = new Gradient
        {
            Offsets = new[] { 0f, 1f },
            Colors = new[] { new Color(0.62f, 0.55f, 0.44f, 0.55f), new Color(0.62f, 0.55f, 0.44f, 0f) },
        };
        var p = new GpuParticles3D
        {
            Amount = 6, Lifetime = 0.7, OneShot = true, Explosiveness = 0.95f, LocalCoords = false, Position = at,
            VisibilityAabb = new Aabb(new Vector3(-2, -1, -2), new Vector3(4, 3, 4)),
            DrawPass1 = new QuadMesh { Size = new Vector2(0.35f, 0.35f), Material = _dustMat },
        };
        var mat = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere, EmissionSphereRadius = 0.15f,
            Direction = new Vector3(0, 1, 0), Spread = 70f, Gravity = new Vector3(0, -0.4f, 0),
            ColorRamp = new GradientTexture1D { Gradient = ramp },
        };
        mat.SetParam(ParticleProcessMaterial.Parameter.InitialLinearVelocity, new Vector2(0.3f, 0.8f));
        mat.SetParam(ParticleProcessMaterial.Parameter.Scale, new Vector2(0.7f, 1.3f));
        p.ProcessMaterial = mat;
        parent.AddChild(p);
        p.Emitting = true;
        var t = parent.GetTree()?.CreateTimer(1.2);
        t?.Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() => { if (GodotObject.IsInstanceValid(p)) p.QueueFree(); }));
    }

    public static GpuParticles3D Smoke(Texture2D? tex = null)
    {
        var pm = new ParticleProcessMaterial
        {
            Direction = new Vector3(0, 1, 0),
            Spread = 18f,
            InitialVelocityMin = 0.6f, InitialVelocityMax = 1.1f,
            Gravity = new Vector3(0, 0.15f, 0),
            EmissionShapeScale = Vector3.One * 0.25f,
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 0.25f,
            ScaleMin = 0.6f, ScaleMax = 1.2f,
            ScaleCurve = Curve((0, 0.4f), (1, 1.6f)),
            ColorRamp = Ramp(new Color(0.7f, 0.7f, 0.72f, 0.0f), new Color(0.6f, 0.6f, 0.62f, 0.5f), new Color(0.5f, 0.5f, 0.52f, 0f)),
            AngularVelocityMin = -30, AngularVelocityMax = 30,
        };
        return new GpuParticles3D
        {
            Amount = 40,
            Lifetime = 2.4,
            ProcessMaterial = pm,
            DrawPass1 = new QuadMesh { Size = new Vector2(0.7f, 0.7f), Material = BillboardMat(tex ?? SoftDot(), additive: false) },
        };
    }

    /// A flickering fire. <paramref name="tex"/> overrides the sprite (e.g. a real FFXI IMG).
    public static GpuParticles3D Fire(Texture2D? tex = null)
    {
        var pm = new ParticleProcessMaterial
        {
            Direction = new Vector3(0, 1, 0),
            Spread = 12f,
            InitialVelocityMin = 1.0f, InitialVelocityMax = 1.8f,
            Gravity = new Vector3(0, 0.6f, 0),
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 0.18f,
            ScaleMin = 0.5f, ScaleMax = 0.9f,
            ScaleCurve = Curve((0, 1.1f), (1, 0.1f)),
            ColorRamp = Ramp(new Color(1.0f, 0.95f, 0.5f, 1f), new Color(1.0f, 0.5f, 0.1f, 0.9f), new Color(0.6f, 0.1f, 0.05f, 0f)),
        };
        return new GpuParticles3D
        {
            Amount = 60,
            Lifetime = 0.9,
            ProcessMaterial = pm,
            DrawPass1 = new QuadMesh { Size = new Vector2(0.5f, 0.5f), Material = BillboardMat(tex ?? SoftDot(), additive: true) },
        };
    }
}
