using Godot;

namespace Vellichor;

/// <summary>
/// The modern post effects on the world environment (xi-on-mac's set and defaults), all behind the
/// graphics.modern switch so that off is the retail look: ambient occlusion (strength), bloom (intensity,
/// threshold) and colour grading (saturation, contrast). Values are percentages in ClientSettings and are
/// re-applied whenever a setting changes.
/// </summary>
public partial class Main
{
    private Godot.Environment? _env;
    private int _graphicsVersion = -1;

    private DirectionalLight3D? _sunLight;
    private MeshInstance3D? _playerBlob;
    private (bool ShadowEnabled, bool Indoors)? _shadowLogged;
    private float _sunShadow;   // the shadow strength the settings ask for, before indoors and the horizon

    /// The zone draws on render layer 2 and everything else (characters, effects) on layer 1, so the sun's
    /// shadow caster mask can pick who casts (graphics.shadow_casters: all, characters, zone).
    private const uint ZoneLayer = 2;

    private static void PutOnZoneLayer(Node n)
    {
        if (n is VisualInstance3D v) v.Layers = ZoneLayer;
        foreach (var c in n.GetChildren()) PutOnZoneLayer(c);
    }

    private void ApplyGraphics()
    {
        if (_env is null) return;
        _graphicsVersion = Controls.ClientSettings.Version;
        bool modern = Controls.ClientSettings.GetInt("graphics.modern", 0) == 1;
        float P(string key, int def) => Controls.ClientSettings.GetInt(key, def) / 100f;
        // Retail draws 2 x lit x texel and clamps, with no tone curve; its lit shaders (XiLighting) assume it.
        _env.TonemapMode = modern ? Environment.ToneMapper.Filmic : Environment.ToneMapper.Linear;
        float ao = P("graphics.ao", 80), bloom = P("graphics.bloom", 30);
        _env.SsaoEnabled = modern && ao > 0;
        _env.SsaoIntensity = 2f * ao;     // Godot's default intensity is 2; xi-on-mac's 0.8 strength scales it
        _env.SsaoRadius = 1f;
        // xi-on-mac's low / medium / high (6, 10, 16 taps); Godot's quality levels are the nearest match.
        string aoQuality = Controls.ClientSettings.Get("graphics.ao_quality") ?? "medium";
        RenderingServer.EnvironmentSetSsaoQuality(aoQuality switch
        {
            "low" => RenderingServer.EnvironmentSsaoQuality.Low,
            "high" => RenderingServer.EnvironmentSsaoQuality.High,
            _ => RenderingServer.EnvironmentSsaoQuality.Medium,
        }, true, 0.5f, 2, 50f, 300f);
        // Bounce light (off by default, as in xi-on-mac): Godot's screen-space indirect light, radius 6.
        float gi = P("graphics.gi", 0);
        _env.SsilEnabled = modern && gi > 0;
        _env.SsilIntensity = gi;
        _env.SsilRadius = 6f;
        _env.GlowEnabled = modern && bloom > 0;
        _env.GlowIntensity = bloom;
        // The threshold is a screen brightness, as xi-on-mac gives it; Godot compares linear scene values.
        _env.GlowHdrThreshold = Mathf.Pow(P("graphics.bloom_threshold", 75), 2.2f);
        // xi-on-mac's bloom adds the blurred light above the threshold on top of the frame. Godot's default
        // soft-light blend barely shows on a scene whose colours stay under 1.
        // The bloom debug view replaces the frame with the glow alone.
        _env.GlowBlendMode = Controls.ClientSettings.Get("graphics.debug_view") == "bloom"
            ? Environment.GlowBlendModeEnum.Replace : Environment.GlowBlendModeEnum.Additive;
        // Gamma (retail's brightness slider, graphics.gamma, 100 = as is) shares the adjustment block with
        // the modern colour grading, which only applies its saturation and contrast when modern is on.
        float gamma = P("graphics.gamma", 100);
        float saturation = modern ? P("graphics.saturation", 112) : 1f;
        _env.AdjustmentContrast = modern ? 1f + P("graphics.contrast", 20) : 1f;
        if (_sky is not null)
        {
            // The sky driver owns brightness and saturation (time of day) and applies these on top.
            _sky.BrightnessScale = gamma;
            _sky.SaturationScale = saturation;
        }
        else
        {
            _env.AdjustmentEnabled = modern || System.Math.Abs(gamma - 1f) > 0.001f;
            _env.AdjustmentBrightness = gamma;
            _env.AdjustmentSaturation = saturation;
        }
        // Height fog with sun in-scattering: Godot's volumetric fog, coloured by the zone's own fog (SkyDriver
        // sets FogLightColor from the zone lighting table), anisotropy 0.6 so it brightens toward the sun.
        float fog = Controls.ClientSettings.GetInt("graphics.fog_density", 40) / 10000f;
        _env.VolumetricFogEnabled = modern && fog > 0;
        _env.VolumetricFogDensity = fog;
        _env.VolumetricFogAnisotropy = 0.6f;
        _env.VolumetricFogAlbedo = _env.FogLightColor;
        _env.FogHeight = 2f;
        _env.FogHeightDensity = modern ? 0.08f : 0f;
        // Draw distance (retail's clipping plane): a percentage of the camera's 4,000 default far plane.
        if (_cam is not null) _cam.Far = 40f * Mathf.Clamp(Controls.ClientSettings.GetInt("graphics.draw_distance", 100), 1, 100);
        ApplySharpen(modern ? P("graphics.sharpen", 30) : 0f);
        ApplyGodRays(modern ? P("graphics.god_rays", 60) : 0f);
        // Sun shadows (xi-on-mac: strength 0.45, distance 100, sun_min 0.15). The bias skips casters closer
        // than 0.15 to the surface, which is what kept clothes shells from shading the body in blocks;
        // characters are unshaded anyway, so they cast onto the ground without shading themselves. Two
        // cascades: a near one about 10 units out, a far one to 170.
        // Retail's Shadows option (graphics.shadows): 0 off, 1 normal (the game's blobs, sun shadows only with
        // the modern effects), 2 high (sun shadows whatever the modern switch says).
        int shadowMode = Controls.ClientSettings.GetInt("graphics.shadows", 1);
        _sunShadow = shadowMode == 2 || (shadowMode == 1 && modern) ? P("graphics.sun_shadows", 45) : 0f;
        if (_sunLight is not null)
        {
            _sunLight.ShadowBias = 0.15f;
            _sunLight.ShadowNormalBias = 1f;
            _sunLight.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits;
            _sunLight.DirectionalShadowMaxDistance = 170f;
            _sunLight.DirectionalShadowSplit1 = 10f / 170f;
            _sunLight.DirectionalShadowBlendSplits = true;
            // Who casts. Characters only suits the zone's own baked shadows, which its vertex colours carry;
            // zone only leaves characters to their blob shadows.
            _sunLight.ShadowCasterMask = (Controls.ClientSettings.Get("graphics.shadow_casters") ?? "all") switch
            {
                "characters" => 1u,
                "zone" => ZoneLayer,
                _ => 0xFFFFFu,
            };
        }
        // Debug views show one effect alone. bloom is the glow blend above, and fog is the
        // clay view with the volumetric fog left on. Godot has no view of rays by themselves.
        string view = Controls.ClientSettings.Get("graphics.debug_view") ?? "none";
        GetViewport().DebugDraw = view switch
        {
            "clay" or "fog" => Viewport.DebugDrawEnum.Lighting,   // fog: the volumetric fog over clay
            "ao" => Viewport.DebugDrawEnum.Ssao,
            "gi" => Viewport.DebugDrawEnum.Ssil,
            "shadow" => Viewport.DebugDrawEnum.DirectionalShadowAtlas,
            "unshaded" => Viewport.DebugDrawEnum.Unshaded,
            "wireframe" => Viewport.DebugDrawEnum.Wireframe,
            "normals" => Viewport.DebugDrawEnum.NormalBuffer,
            _ => Viewport.DebugDrawEnum.Disabled,
        };
        GD.Print($"[graphics] far {_cam?.Far ?? 0:0}, modern {(modern ? "on" : "off")}: ao {ao:0.##} {aoQuality}, bloom {bloom:0.##}, gi {gi:0.##}, saturation {_env.AdjustmentSaturation:0.##}, contrast {_env.AdjustmentContrast:0.##}, shadows {_sunShadow:0.##}, sharpen {(_sharpenQuad?.Visible == true ? P("graphics.sharpen", 30) : 0):0.##}, view {view}");
    }

    private MeshInstance3D? _sharpenQuad;
    private ShaderMaterial? _sharpenMat;

    /// Sharpening (xi-on-mac's, default 0.3): an unsharp mask over the opaque frame, drawn by a quad that
    /// covers the screen. It goes first among the transparent passes, so particles, water and the interface
    /// land on top of it unsharpened.
    private MeshInstance3D? _raysQuad;
    private ShaderMaterial? _raysMat;
    private float _raysStrength;
    private bool _raysLogged;

    /// God rays (xi-on-mac's: strength 0.6, decay 0.965, length 0.85): from each pixel, step toward the
    /// sun's place on screen and count the sky seen along the way (the depth buffer is empty there), then
    /// add the sun's colour by that much. Added on top, so nothing drawn is copied or lost.
    private void ApplyGodRays(float strength)
    {
        _raysStrength = strength;
        if (_cam is null) return;
        if (_raysQuad is null && strength > 0f)
        {
            _raysMat = new ShaderMaterial
            {
                RenderPriority = (int)Material.RenderPriorityMax,
                Shader = new Shader
                {
                    Code = """
                        shader_type spatial;
                        render_mode unshaded, blend_add, depth_test_disabled, depth_draw_never, cull_disabled, fog_disabled;
                        uniform sampler2D depth : hint_depth_texture, filter_nearest;
                        uniform vec2 sun_uv;
                        uniform vec3 sun_color;
                        uniform float strength = 0.6;
                        uniform float decay = 0.965;
                        uniform float reach = 0.85;
                        void vertex() { POSITION = vec4(VERTEX.xy * 2.0, 0.0, 1.0); }
                        void fragment() {
                            const int N = 48;
                            vec2 step = (sun_uv - SCREEN_UV) * reach / float(N);
                            // A per-pixel start offset turns the step bands into fine noise.
                            float jitter = fract(sin(dot(FRAGCOORD.xy, vec2(12.9898, 78.233))) * 43758.5453);
                            vec2 uv = SCREEN_UV + step * jitter;
                            float w = 1.0, sum = 0.0;
                            for (int i = 0; i < N; i++) {
                                uv += step;
                                if (uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0) break;
                                sum += (texture(depth, uv).r <= 0.00001 ? 1.0 : 0.0) * w;   // reverse Z: sky is 0
                                w *= decay;
                            }
                            ALBEDO = sun_color * strength * sum / float(N);
                        }
                        """,
                },
            };
            _raysQuad = new MeshInstance3D
            {
                Name = "GodRays",
                Mesh = new QuadMesh { Size = Vector2.One },
                MaterialOverride = _raysMat,
                ExtraCullMargin = 16384f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _cam.AddChild(_raysQuad);
        }
        if (_raysQuad is not null) _raysQuad.Visible = false;   // RaysTick shows it while the sun is in view
    }

    /// Every frame: where the sun is on screen, and whether rays should show at all (outdoors, sun up and
    /// in front of the camera, fading in over its first few degrees like the shadows).
    private void RaysTick()
    {
        if (_raysQuad is null || _raysMat is null || _cam is null || _sunLight is null || _sky is null) return;
        Vector3 toSun = _sunLight.GlobalTransform.Basis.Z;   // a directional light shines along -Z
        Vector3 far = _cam.GlobalPosition + toSun * 1000f;
        bool show = _raysStrength > 0f && !_sky.Indoors && _sky.SunElevationDeg > 0f && !_cam.IsPositionBehind(far);
        _raysQuad.Visible = show;
        if (show != _raysLogged) { _raysLogged = show; GD.Print($"[graphics] god rays {(show ? "on" : "off")}"); }
        if (!show) return;
        Vector2 px = _cam.UnprojectPosition(far);
        Vector2 size = GetViewport().GetVisibleRect().Size;
        _raysMat.SetShaderParameter("sun_uv", px / size);
        _raysMat.SetShaderParameter("sun_color", new Vector3(_sky.SunColor.R, _sky.SunColor.G, _sky.SunColor.B));
        _raysMat.SetShaderParameter("strength", _raysStrength * Mathf.Clamp(_sky.SunElevationDeg / 3f, 0f, 1f));
    }

    private void ApplySharpen(float amount)
    {
        if (_cam is null) return;
        if (_sharpenQuad is null)
        {
            _sharpenMat = new ShaderMaterial
            {
                RenderPriority = (int)Material.RenderPriorityMin,
                Shader = new Shader
                {
                    Code = """
                        shader_type spatial;
                        render_mode unshaded, depth_test_disabled, depth_draw_never, cull_disabled, fog_disabled;
                        uniform sampler2D screen : hint_screen_texture, filter_nearest;
                        uniform float amount = 0.3;
                        void vertex() { POSITION = vec4(VERTEX.xy * 2.0, 0.0, 1.0); }
                        void fragment() {
                            vec2 px = 1.0 / vec2(textureSize(screen, 0));
                            vec3 c = texture(screen, SCREEN_UV).rgb;
                            vec3 n = texture(screen, SCREEN_UV + vec2(px.x, 0.0)).rgb + texture(screen, SCREEN_UV - vec2(px.x, 0.0)).rgb
                                   + texture(screen, SCREEN_UV + vec2(0.0, px.y)).rgb + texture(screen, SCREEN_UV - vec2(0.0, px.y)).rgb;
                            ALBEDO = max(c + amount * (4.0 * c - n), vec3(0.0));
                        }
                        """,
                },
            };
            _sharpenQuad = new MeshInstance3D
            {
                Name = "Sharpen",
                Mesh = new QuadMesh { Size = Vector2.One },
                MaterialOverride = _sharpenMat,
                ExtraCullMargin = 16384f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _cam.AddChild(_sharpenQuad);
        }
        _sharpenMat!.SetShaderParameter("amount", amount);
        _sharpenQuad.Visible = amount > 0f;
    }

    private Vector3 _lastStepAt;

    /// Retail's footstep effects (graphics.footstep_effects, on by default): a puff of dust at the feet
    /// every stride (1.1 yalms) while the player moves.
    private void FootstepTick()
    {
        if (_playerBody is not { } body || Controls.ClientSettings.GetInt("graphics.footstep_effects", 1) == 0) return;
        var at = body.GlobalPosition;
        if (_lastStepAt == Vector3.Zero || at.DistanceTo(_lastStepAt) > 5f) { _lastStepAt = at; return; }   // spawn or warp
        if (new Vector2(at.X - _lastStepAt.X, at.Z - _lastStepAt.Z).Length() < 1.1f) return;
        _lastStepAt = at;
        Render.EffectFx.Dust(this, at + new Vector3(0, 0.05f, 0));
    }

    /// Re-apply when any setting changed since the last apply.
    private void GraphicsTick()
    {
        if (Controls.ClientSettings.Version != _graphicsVersion) ApplyGraphics();
        RaysTick();
        FootstepTick();
        if (_sky is not null) Render.ZoneLoader.SetWaterSky(_sky.SkyHorizon.Lerp(_sky.SkyZenith, 0.5f));   // the water reflects the sky
        if (_sunLight is not null) Render.ZoneLoader.SetWaterSun(_sunLight.GlobalTransform.Basis.Z, _sunLight.LightColor * _sunLight.LightEnergy);
        // Indoors (and in the Mog House) the shadows take the indoor scale, none by default; outdoors they
        // fade out over the sun's last three degrees above the horizon, so dawn and dusk keep long shadows.
        if (_sunLight is not null)
        {
            float k = _sky is null ? 1f
                : _sky.Indoors ? Controls.ClientSettings.GetInt("graphics.indoor_shadows", 0) / 100f
                : Mathf.Clamp(_sky.SunElevationDeg / 3f, 0f, 1f);
            float opacity = _sunShadow * k;
            _sunLight.ShadowEnabled = opacity > 0.001f;
            _sunLight.ShadowOpacity = opacity;
            Render.BlobShadow.SunShadowsOn = _sunLight.ShadowEnabled;
            if (_playerBlob is not null) _playerBlob.Visible = Render.BlobShadow.Wanted();
            var state = (_sunLight.ShadowEnabled, _sky?.Indoors == true);
            if (state != _shadowLogged)
            {
                _shadowLogged = state;
                GD.Print($"[graphics] sun shadows {(state.ShadowEnabled ? $"on at {opacity:0.##}" : "off")} (sun {_sky?.SunElevationDeg ?? 0:0.#} deg, {(state.Item2 ? "indoors" : "outdoors")})");
            }
        }
        // SkyDriver moves the zone's fog colour through the day; the volumetric fog follows it.
        if (_env is { VolumetricFogEnabled: true }) _env.VolumetricFogAlbedo = _env.FogLightColor;
    }
}
