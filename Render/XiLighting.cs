using System.Collections.Generic;
using Godot;
using Vellichor.Dat;

namespace Vellichor.Render;

/// The retail look's lighting (graphics.modern off): zone surfaces and actors lit per vertex from the zone's 0x2F
/// keyframe, as the legacy client's fixed-function pipeline does (GordianXI TerrainShaders and ActorLighting, MIT).
/// Terrain: lit = clamp(vc x (ambient + max(N.L, 0) x sun + max(-N.L, 0) x moon), 0, 1), drawn as 2 x lit x texel,
/// all in the game's own (sRGB) colour space and only then converted for Godot. Actors take the doubled model lights
/// with the neutral vertex colour 0x80 and the sum capped at 0.9. SkyDriver sets the lights as global shader
/// parameters every frame, so no material needs touching when the hour or the weather changes.
public static class XiLighting
{
    public const string SunDir = "xi_sun_dir", Sun = "xi_sun", Moon = "xi_moon", Ambient = "xi_ambient",
        ActorSun = "xi_actor_sun", ActorMoon = "xi_actor_moon", ActorAmbient = "xi_actor_ambient";

    private static bool _globals;

    /// Registers the global parameters. Every shader here reads them, and one that names a global that does not exist
    /// fails to compile, so the factories call this first. The defaults light a scene at noon before any zone loads.
    public static void EnsureGlobals()
    {
        if (_globals) return;
        _globals = true;
        void Add(string name, Vector3 v) => RenderingServer.GlobalShaderParameterAdd(name, RenderingServer.GlobalShaderParameterType.Vec3, v);
        Add(SunDir, Vector3.Up);
        Add(Sun, new Vector3(1.2f, 1.2f, 1.0f));
        Add(Moon, Vector3.Zero);
        Add(Ambient, new Vector3(0.45f, 0.45f, 0.48f));
        Add(ActorSun, new Vector3(2.4f, 2.4f, 2.2f));
        Add(ActorMoon, Vector3.Zero);
        Add(ActorAmbient, new Vector3(0.95f, 0.95f, 1.0f));
        _lightImage = Image.CreateEmpty(MaxPointLights, 2, false, Image.Format.Rgbaf);
        _lightTex = ImageTexture.CreateFromImage(_lightImage);
        RenderingServer.GlobalShaderParameterAdd(PointLights, RenderingServer.GlobalShaderParameterType.Sampler2D, _lightTex);
    }

    public const string PointLights = "xi_point_lights";
    /// The client's light pool is 256 entries (the ZoneDef light table).
    public const int MaxPointLights = 256;

    /// One zone point light: its 1-based slot, position in our space, colour (bytes / 128), range in yalms (already
    /// times its multiplier), theta (its power) and theta multiplier, and the clock curve that replaces the theta by
    /// the time of day when the generator has one.
    public readonly record struct PointLight(int Slot, Vector3 Position, Vector3 Color, float Range, float Theta, float ThetaMult, float[]? Curve);

    private static Image? _lightImage;
    private static ImageTexture? _lightTex;
    private static List<PointLight> _lights = new();
    private static float _lightHour = -1f;

    /// The light table the terrain shader reads: row 0 position and range, row 1 colour and power, one column per slot.
    public static void SetPointLights(List<PointLight> lights)
    {
        EnsureGlobals();
        _lights = lights;
        _lightHour = -1f;
        UpdatePointLights(12f);
    }

    /// A light's theta at an hour: its clock curve's value when it has one (lamps out by day), else the 0x58 theta.
    public static float ThetaAt(PointLight l, float hour)
    {
        if (l.Curve is not { Length: >= 2 } c) return l.Theta;
        float t = Mathf.PosMod(hour, 24f) / 24f;
        if (t <= c[0]) return c[1];
        for (int i = 2; i + 1 < c.Length; i += 2)
            if (t <= c[i]) return c[i] > c[i - 2] ? Mathf.Lerp(c[i - 1], c[i + 1], (t - c[i - 2]) / (c[i] - c[i - 2])) : c[i + 1];
        return c[^1];
    }

    /// Re-weights the lights for the hour. Cheap (a 256 x 2 texture), and skipped when the hour has not moved.
    public static void UpdatePointLights(float hour)
    {
        if (_lightImage is null || _lightTex is null || Mathf.Abs(hour - _lightHour) < 0.01f) return;
        _lightHour = hour;
        _lightImage.Fill(new Color(0, 0, 0, 0));
        foreach (var l in _lights)
        {
            int x = l.Slot - 1;
            if (x < 0 || x >= MaxPointLights) continue;
            _lightImage.SetPixel(x, 0, new Color(l.Position.X, l.Position.Y, l.Position.Z, l.Range));
            _lightImage.SetPixel(x, 1, new Color(l.Color.X, l.Color.Y, l.Color.Z, ThetaAt(l, hour) * l.ThetaMult));
        }
        _lightTex.Update(_lightImage);
    }

    private static Vector3 V(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    /// Hands one resolved keyframe to every lit shader.
    public static void Apply(ZoneLightState s)
    {
        EnsureGlobals();
        RenderingServer.GlobalShaderParameterSet(SunDir, V(s.SunDirection));
        RenderingServer.GlobalShaderParameterSet(Sun, V(s.Sun));
        RenderingServer.GlobalShaderParameterSet(Moon, V(s.Moon));
        RenderingServer.GlobalShaderParameterSet(Ambient, V(s.Ambient));
        RenderingServer.GlobalShaderParameterSet(ActorSun, V(s.ActorSun));
        RenderingServer.GlobalShaderParameterSet(ActorMoon, V(s.ActorMoon));
        RenderingServer.GlobalShaderParameterSet(ActorAmbient, V(s.ActorAmbient));
    }

    private const string Common = @"
global uniform vec3 xi_sun_dir;
global uniform vec3 xi_sun;
global uniform vec3 xi_moon;
global uniform vec3 xi_ambient;
global uniform vec3 xi_actor_sun;
global uniform vec3 xi_actor_moon;
global uniform vec3 xi_actor_ambient;
global uniform sampler2D xi_point_lights : filter_nearest;
varying vec3 xi_lit;
// The Compatibility renderer works in sRGB space and writes ALBEDO out as is, so decoding to linear there applied
// the curve twice: colours came out dark and oversaturated (skin a deep orange). Forward+ wants linear.
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
vec3 xi_to_linear(vec3 c) { return c; }
#else
vec3 xi_to_linear(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)); }
#endif
vec3 xi_light(vec3 n, vec3 amb, vec3 sun, vec3 moon) {
    vec3 L = normalize(xi_sun_dir);
    return amb + max(dot(n, L), 0.0) * sun + max(dot(n, -L), 0.0) * moon;
}
// Up to four point lights, by 1-based slot (0 none): colour x power x max(N.L, 0) / d^2, nothing at or past the range.
// D3D's fixed-function point light with quadratic attenuation 1 / theta (GordianXI PointLightTableLayout, #428).
vec3 xi_points(vec3 wp, vec3 n, vec4 slots) {
    vec3 sum = vec3(0.0);
    for (int k = 0; k < 4; k++) {
        int s = int(slots[k] + 0.5) - 1;
        if (s < 0) continue;
        vec4 a = texelFetch(xi_point_lights, ivec2(s, 0), 0);
        vec4 b = texelFetch(xi_point_lights, ivec2(s, 1), 0);
        vec3 L = a.xyz - wp;
        float d2 = max(dot(L, L), 1e-4);
        float d = sqrt(d2);
        if (d < a.w) sum += max(dot(n, L / d), 0.0) * b.rgb * b.a / d2;
    }
    return sum;
}
";

    private static readonly Dictionary<(int blend, bool doubleSided, bool wind, bool lights), Shader> TerrainShaders = new();

    /// A zone surface's shader. blend: 0 opaque, 1 alpha test, 2 alpha blend (with a depth pre-pass). wind adds the
    /// sway ZoneLoader.WindMaterial describes, from CUSTOM0. The texture is sampled as stored (no sRGB decode), since
    /// the modulate-2x happens in the game's colour space.
    public static Shader TerrainShader(int blend, bool doubleSided, bool wind, bool lights, string windFunction)
    {
        EnsureGlobals();
        if (TerrainShaders.TryGetValue((blend, doubleSided, wind, lights), out var shader)) return shader;
        var modes = new List<string> { "unshaded", doubleSided ? "cull_disabled" : "cull_back" };
        if (blend == 2) modes.Add("depth_prepass_alpha");
        string code = "shader_type spatial;\nrender_mode " + string.Join(", ", modes) + ";\n" + Common
            + "uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;\n"
            + "uniform float alpha_scissor = 0.5;\n"
            + (wind ? "uniform float wind_scale = 1.0;\n" + windFunction + "\n" : "")
            + "void vertex() {\n"
            + (wind ? "    VERTEX += CUSTOM0.xyz * wind_scale * zone_wind(fract(TIME / 5.15 + CUSTOM0.w));\n" : "")
            + "    vec3 n = normalize(mat3(MODEL_MATRIX) * NORMAL);\n"
            + (lights
                ? "    vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;\n"
                  + "    xi_lit = clamp(COLOR.rgb * (xi_light(n, xi_ambient, xi_sun, xi_moon) + xi_points(wp, n, CUSTOM1)), 0.0, 1.0);\n"
                : "    xi_lit = clamp(COLOR.rgb * xi_light(n, xi_ambient, xi_sun, xi_moon), 0.0, 1.0);\n")
            + "}\n"
            + "void fragment() {\n"
            + "    vec4 t = texture(albedo_tex, UV);\n"
            + "    ALBEDO = xi_to_linear(clamp(2.0 * xi_lit * t.rgb, 0.0, 1.0));\n"
            + (blend == 0 ? "" : "    ALPHA = t.a;\n")
            + (blend == 1 ? "    ALPHA_SCISSOR_THRESHOLD = alpha_scissor;\n" : "")
            + "}\n";
        TerrainShaders[(blend, doubleSided, wind, lights)] = shader = new Shader { Code = code };
        return shader;
    }

    private static Shader? _actor;

    /// An actor surface's shader: the doubled model lights at the neutral vertex colour, capped at 0.9, then the
    /// modulate-2x. Alpha is a cutout at one half, as CharacterModel.SurfaceMaterial draws it.
    public static Shader ActorShader()
    {
        EnsureGlobals();
        return _actor ??= new Shader
        {
            Code = "shader_type spatial;\nrender_mode unshaded, cull_disabled;\n" + Common + $@"
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
void vertex() {{
    vec3 n = normalize(mat3(MODEL_MATRIX) * NORMAL);
    xi_lit = min(0.5 * xi_light(n, xi_actor_ambient, xi_actor_sun, xi_actor_moon), vec3({ZoneLighting.ActorMaxLight.ToString(System.Globalization.CultureInfo.InvariantCulture)}));
}}
void fragment() {{
    vec4 t = texture(albedo_tex, UV);
    ALBEDO = xi_to_linear(clamp(2.0 * xi_lit * t.rgb, 0.0, 1.0));
    ALPHA = t.a;
    ALPHA_SCISSOR_THRESHOLD = 0.5;
}}
",
        };
    }

    public static ShaderMaterial ActorMaterial(Texture2D tex)
    {
        var m = new ShaderMaterial { Shader = ActorShader() };
        m.SetShaderParameter("albedo_tex", tex);
        return m;
    }

    private static Shader? _sky;

    /// The sky dome from the keyframe's eight slices, each at its elevation x 90 degrees above the horizon, the horizon
    /// colour continuing below it (GordianXI SkyDomeRenderer, which skirts to -0.15 and clears to slice 0).
    public static Shader SkyShader() => _sky ??= new Shader
    {
        Code = @"
shader_type sky;
uniform vec4 slice_color[8] : source_color;
uniform float slice_elev[8];
void sky() {
    float a = asin(clamp(EYEDIR.y, -1.0, 1.0)) / (PI * 0.5);
    vec3 c = slice_color[0].rgb;
    for (int i = 1; i < 8; i++) {
        float e0 = slice_elev[i - 1], e1 = slice_elev[i];
        if (a > e0) c = e1 > e0 ? mix(slice_color[i - 1].rgb, slice_color[i].rgb, clamp((a - e0) / (e1 - e0), 0.0, 1.0)) : slice_color[i].rgb;
    }
    COLOR = c;
}
",
    };
}
