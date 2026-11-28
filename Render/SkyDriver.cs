using Godot;
using XiHeadless.Game;

namespace Vellichor.Render;

/// Drives the sun, sky and weather from the Vana'diel clock the server sends. A Vana'diel day is 57.6 real
/// minutes, so the light visibly moves while you play: dawn near 06:00, noon overhead, dusk near 18:00, and
/// a dark night lit by ambient only. Weather ids come straight from the server's Weather enum.
public sealed partial class SkyDriver : Node
{
    // The Weather enum the server sends (map/enums/weather.h).
    public enum W
    {
        None = 0, Sunshine = 1, Clouds = 2, Fog = 3, HotSpell = 4, HeatWave = 5, Rain = 6, Squall = 7,
        DustStorm = 8, SandStorm = 9, Wind = 10, Gales = 11, Snow = 12, Blizzards = 13, Thunder = 14,
        Thunderstorms = 15, Auroras = 16, StellarGlare = 17, Gloom = 18, Darkness = 19,
    }

    public static string Name(int weather) => ((W)weather).ToString();

    private readonly DirectionalLight3D _sun;
    private readonly DirectionalLight3D _fill;
    private readonly Godot.Environment _env;
    private GpuParticles3D? _precip;
    private Node3D? _precipAnchor;
    private int _appliedWeather = -1;

    public SkyDriver(DirectionalLight3D sun, DirectionalLight3D fill, Godot.Environment env)
    { _sun = sun; _fill = fill; _env = env; }

    /// Last values applied, so a harness can assert on them without reading the scene.
    public float SunPitchDeg { get; private set; }
    /// The sun's height above the horizon in degrees; negative at night (the night light is a fill, not a sun).
    public float SunElevationDeg { get; private set; }
    public float SunEnergy { get; private set; }
    public Color SunColor { get; private set; }
    public float FogDensity { get; private set; }
    public int Weather { get; private set; }
    public int Hour { get; private set; }

    /// Follow the camera so precipitation stays around the viewer instead of sitting at the world origin.
    public void SetPrecipAnchor(Node3D anchor) => _precipAnchor = anchor;

    /// A room (the Mog House): lit as at midday whatever the hour, with no weather, so it is not dark at
    /// night the way the town outside is.
    public bool Indoors { get; set; }

    public void Update(WorldState? ws)
    {
        if (ws is null) return;
        // Fractional hour so the sun sweeps smoothly rather than stepping once a Vana'diel hour.
        float hour = Indoors ? 12f : ws.VanaHour + ws.VanaMinute / 60f;
        Hour = ws.VanaHour;
        ApplyTime(hour);
        ApplyWeather(Indoors ? (int)W.None : ws.Weather);
        if (_precip is not null && _precipAnchor is not null)
            _precip.GlobalPosition = _precipAnchor.GlobalPosition + new Vector3(0, 14, 0);
    }

    /// Sun elevation and colour for a Vana'diel hour. 06:00 rise, 12:00 zenith, 18:00 set.
    // The zone's own per-hour sky table, when its DAT carried one. Null falls back to the generic curve.
    private System.Collections.Generic.List<Vellichor.Dat.ZoneLightKey>? _zoneKeys;

    /// Hand the driver the lighting table decoded from the zone DAT. Passing an empty list clears it, so a
    /// zone without one falls back rather than keeping the previous zone's sky.
    public void SetZoneLighting(System.Collections.Generic.List<Vellichor.Dat.ZoneLightKey>? keys)
        => _zoneKeys = keys is { Count: > 0 } ? keys : null;

    // The zone's surface materials, tinted by the hour (see ApplyTime). Handed over by each zone load.
    private System.Collections.Generic.List<StandardMaterial3D> _zoneMaterials = new();
    public void SetZoneMaterials(System.Collections.Generic.IEnumerable<StandardMaterial3D> mats) => _zoneMaterials = new(mats);

    // The zone's point lights, scaled by their own day curve each hour (lamps go out in daylight).
    private System.Collections.Generic.List<OmniLight3D> _zoneLights = new();
    public void SetZoneLights(System.Collections.Generic.IEnumerable<OmniLight3D> lights) { _zoneLights = new(lights); ApplyLights(_lastHour); }
    private float _lastHour = 12f;

    private void ApplyLights(float hour)
    {
        foreach (var l in _zoneLights)
        {
            if (!GodotObject.IsInstanceValid(l)) continue;
            float full = l.HasMeta(ZoneLoader.LightEnergyMeta) ? (float)l.GetMeta(ZoneLoader.LightEnergyMeta) : 1f;
            float k = LightFactor(l.HasMeta(ZoneLoader.LightCurveMeta) ? l.GetMeta(ZoneLoader.LightCurveMeta).AsFloat32Array() : null, hour);
            l.LightEnergy = full * k;
            l.Visible = k > 0.01f;
        }
    }

    /// A light's strength for the hour: its curve (time of day 0..1, value) over the curve's peak. No curve is
    /// always on.
    public static float LightFactor(float[]? curve, float hour)
    {
        if (curve is null || curve.Length < 2) return 1f;
        float t = Mathf.PosMod(hour, 24f) / 24f, peak = 0f;
        for (int i = 1; i < curve.Length; i += 2) peak = Mathf.Max(peak, curve[i]);
        if (peak <= 0f) return 0f;
        float t0 = curve[0], v0 = curve[1];
        if (t <= t0) return v0 / peak;
        for (int i = 2; i + 1 < curve.Length; i += 2)
        {
            float t1 = curve[i], v1 = curve[i + 1];
            if (t <= t1) return (t1 > t0 ? Mathf.Lerp(v0, v1, (t - t0) / (t1 - t0)) : v1) / peak;
            t0 = t1; v0 = v1;
        }
        return v0 / peak;
    }

    /// The tint the zone's surfaces carry this hour: the table's ambient over its brightest hour's. White at
    /// midday; East Sarutabaruta's midnight is about (0.55, 0.56, 0.74), a blue night that still reads.
    public Color ZoneTint { get; private set; } = Colors.White;

    /// True when the sky colours are coming from the zone's own table rather than the fallback curve.
    public bool UsingZoneLighting => _zoneKeys is not null;

    private static Color C((byte R, byte G, byte B) c) => new(c.R / 255f, c.G / 255f, c.B / 255f);

    private void ApplyTime(float hour)
    {
        // -90 at midnight (below the horizon) through +90 at noon.
        float t = (hour - 6f) / 12f;                       // 0 at sunrise, 1 at sunset
        float pitch = -Mathf.Sin(t * Mathf.Pi) * 80f;      // negative pitch aims the light downward
        bool day = hour is >= 6f and <= 18f;
        // Warm and low near the horizon, white at midday, cold and dim at night.
        float horizonness = day ? 1f - Mathf.Sin(t * Mathf.Pi) : 1f;
        Color warm = new(1.0f, 0.72f, 0.45f), white = new(1.0f, 0.98f, 0.92f), night = new(0.42f, 0.5f, 0.72f);
        SunColor = day ? white.Lerp(warm, horizonness) : night;
        SunEnergy = day ? Mathf.Lerp(0.25f, 0.95f, Mathf.Sin(t * Mathf.Pi)) : 0.12f;
        SunPitchDeg = day ? pitch : -20f;                  // at night the fill light does the work
        SunElevationDeg = day ? -pitch : -90f;

        // The zone's own table wins on COLOUR. Brightness stays on the curve above: FFXI textures are
        // pre-lit, so what actually reads is the post-process exposure at the bottom of this method, and
        // that curve is tuned and covered by the sky harness. Swapping colours is the fidelity win;
        // swapping the exposure too would be re-tuning a working thing on a guess.
        Vellichor.Dat.ZoneLightKey? zk = _zoneKeys is null ? null : Vellichor.Dat.ZoneLighting.At(_zoneKeys, hour);
        if (zk is { } k2)
        {
            SunColor = C(k2.Sun);
            if (SunColor is { R: 0, G: 0, B: 0 }) SunColor = night;   // the table's night sun is pure black
        }

        _sun.RotationDegrees = new Vector3(SunPitchDeg, -40f, 0);
        _sun.LightColor = SunColor;
        _sun.LightEnergy = SunEnergy;
        _fill.LightEnergy = day ? 0.35f : 0.22f;
        _fill.LightColor = zk is { } k3 ? C(k3.Ambient)
                         : day ? new Color(0.85f, 0.9f, 1f) : new Color(0.3f, 0.36f, 0.55f);

        if (_env.Sky?.SkyMaterial is ProceduralSkyMaterial sky)
        {
            if (zk is { } k4)
            {
                // Gradient stop 0 is the horizon and the later stops climb to the zenith; the final entry
                // is a terminator rather than a colour, so the fifth is the top of the real ramp.
                sky.SkyHorizonColor = C(k4.Horizon);
                sky.SkyTopColor = C(k4.Zenith);
                SkyHorizon = sky.SkyHorizonColor; SkyZenith = sky.SkyTopColor;
            }
            else
            {
                Color zenithDay = new(0.32f, 0.52f, 0.85f), zenithNight = new(0.03f, 0.04f, 0.09f);
                Color horizDay = new(0.72f, 0.82f, 0.95f), horizNight = new(0.06f, 0.07f, 0.14f);
                float k = day ? Mathf.Clamp(Mathf.Sin(t * Mathf.Pi) * 1.4f, 0f, 1f) : 0f;
                sky.SkyTopColor = zenithNight.Lerp(zenithDay, k);
                sky.SkyHorizonColor = horizNight.Lerp(horizDay, k);
                SkyHorizon = sky.SkyHorizonColor; SkyZenith = sky.SkyTopColor;
            }
        }
        ZoneFog = zk is { } k5 ? C(k5.Fog) : null;
        ZoneFogFar = zk?.FogFar ?? 0f;
        _env.AmbientLightEnergy = day ? Mathf.Lerp(0.35f, 0.8f, Mathf.Sin(t * Mathf.Pi)) : 0.22f;

        // FFXI's surfaces are pre-lit, so the sun alone changes little on them. With the zone's table, the
        // hour's ambient against the table's brightest ambient tints the zone's materials: the game's own
        // night (East Sarutabaruta 98,100,136 against 177,179,184 at noon) is a blue night that still reads.
        // The frame itself is left alone, because the table's sky is already dark at night: darkening the
        // whole frame to 0.46 and desaturating to 0.62 on top of it drew a black sky (Jason, 2026-10-10).
        // Without a table, the old post-process curve stays.
        float lit = day ? Mathf.Clamp(Mathf.Sin(t * Mathf.Pi) * 1.25f, 0f, 1f) : 0f;
        if (zk is { } k6 && _zoneKeys is not null)
        {
            var brightest = _zoneKeys[0].Ambient;
            foreach (var key in _zoneKeys)
                if (key.Ambient.R + key.Ambient.G + key.Ambient.B > brightest.R + brightest.G + brightest.B) brightest = key.Ambient;
            float Ch(byte v, byte max) => max > 0 ? Mathf.Clamp(v / (float)max, 0f, 1f) : 1f;
            ZoneTint = new Color(Ch(k6.Ambient.R, brightest.R), Ch(k6.Ambient.G, brightest.G), Ch(k6.Ambient.B, brightest.B));
            Exposure = 1f;
            _env.AdjustmentSaturation = SaturationScale;
        }
        else
        {
            ZoneTint = Colors.White;
            Exposure = Mathf.Lerp(0.46f, 1.0f, lit);
            _env.AdjustmentSaturation = Mathf.Lerp(0.62f, 1.0f, lit) * SaturationScale;
        }
        foreach (var m in _zoneMaterials) if (GodotObject.IsInstanceValid(m)) m.AlbedoColor = ZoneTint;
        _lastHour = hour;
        Vellichor.Dat.EffectSim.DayFraction = hour / 24f;
        ApplyLights(hour);
        _env.AdjustmentEnabled = true;
        _env.AdjustmentBrightness = Exposure * BrightnessScale;
    }

    /// The sky gradient currently applied, for the harness. Godot's sky material is not readable back in a
    /// way that proves which branch ran, so the driver records what it set.
    public Color SkyHorizon { get; private set; }
    public Color SkyZenith { get; private set; }

    /// The zone table's fog tint and far distance for the current hour, or null when there is no table.
    /// Weather still wins when it is doing something: a squall's fog is the squall's, not the hour's.
    public Color? ZoneFog { get; private set; }
    public float ZoneFogFar { get; private set; }

    /// Post-process brightness applied for the current hour. 1.0 at midday, ~0.46 at night.
    public float Exposure { get; private set; } = 1f;

    /// The player's gamma and the modern colour grading's saturation (MainGraphics), applied on top of the
    /// time-of-day values this driver sets every frame; writing them straight to the environment was
    /// overwritten on the next frame.
    public float BrightnessScale = 1f, SaturationScale = 1f;

    /// Whether precipitation is currently emitting, and how many particles. For the sky harness.
    public bool Precipitating => _precip is { Emitting: true };
    public int PrecipAmount => _precip?.Amount ?? 0;

    /// Fog and precipitation per weather id. Rain, snow and sandstorms get particles; the rest are handled
    /// with fog density and tint, which is what actually reads at FFXI's draw distances.
    private void ApplyWeather(int weather)
    {
        Weather = weather;
        var w = (W)weather;
        // Densities are deliberately low. Godot's volumetric-style fog at 0.01 already erases the middle
        // distance; FFXI weather reads as haze on the horizon with the near field still crisp, so the heavy
        // values are reserved for the storms that really do blind you.
        (float density, Color tint) fog = w switch
        {
            W.Fog => (0.0060f, new Color(0.78f, 0.80f, 0.82f)),
            W.Rain => (0.0022f, new Color(0.55f, 0.60f, 0.66f)),
            W.Squall => (0.0040f, new Color(0.45f, 0.50f, 0.58f)),
            W.DustStorm => (0.0045f, new Color(0.72f, 0.62f, 0.42f)),
            W.SandStorm => (0.0090f, new Color(0.80f, 0.68f, 0.44f)),
            W.Snow => (0.0025f, new Color(0.85f, 0.88f, 0.94f)),
            W.Blizzards => (0.0080f, new Color(0.80f, 0.86f, 0.95f)),
            W.Thunder => (0.0018f, new Color(0.50f, 0.52f, 0.60f)),
            W.Thunderstorms => (0.0045f, new Color(0.40f, 0.42f, 0.52f)),
            W.Gloom => (0.0060f, new Color(0.24f, 0.22f, 0.30f)),
            W.Darkness => (0.0100f, new Color(0.10f, 0.09f, 0.14f)),
            W.HeatWave => (0.0022f, new Color(0.90f, 0.80f, 0.62f)),
            W.Gales => (0.0018f, new Color(0.70f, 0.76f, 0.80f)),
            _ => (0.0f, new Color(0.6f, 0.7f, 0.8f)),
        };
        // Clear weather falls back to the zone's own distance fog rather than to no fog at all. FFXI always
        // hazes the far field, and the table says how far: 396 yalms in Ronfaure, which is where the density
        // comes from instead of another hand-picked number. Any real weather still overrides it, because a
        // squall's fog is the squall's and not the hour's.
        // The zone's far value is a distance, as in D3D's linear fog: clear until well out, full at that distance.
        // Exponential fog at a density of 1/far put 22% haze at 100 yalms, a fog across the whole middle distance
        // in a clear field (Jason: "I don't think there is supposed to be fog in this zone"). So clear weather uses
        // Godot's depth fog, from 60% of the far value to all of it; weather keeps its exponential haze.
        bool zoneDepthFog = fog.density <= 0f && ZoneFog is not null && ZoneFogFar > 1f;
        if (zoneDepthFog)
        {
            _env.FogMode = Godot.Environment.FogModeEnum.Depth;
            _env.FogDepthBegin = ZoneFogFar * 0.6f;
            _env.FogDepthEnd = ZoneFogFar;
            _env.FogDepthCurve = 1f;
            _env.FogDensity = 1f;
            _env.FogLightColor = ZoneFog!.Value;
            _env.FogEnabled = true;
            FogDensity = 1f / ZoneFogFar;   // reported for the harness: still says how far the zone's fog sits
        }
        else
        {
            _env.FogMode = Godot.Environment.FogModeEnum.Exponential;
            FogDensity = fog.density;
            _env.FogEnabled = fog.density > 0f;
            _env.FogDensity = fog.density;
            _env.FogLightColor = fog.tint;
        }

        // Retail's "Weather effects" off (graphics.weather_effects 0) drops the rain, snow and sand; the
        // weather's haze stays, as it does in retail.
        int falling = Vellichor.Controls.ClientSettings.GetInt("graphics.weather_effects", 1) != 0 ? weather : 0;
        if (falling == _appliedWeather) return;
        _appliedWeather = falling;
        SetPrecip((W)falling);
    }

    /// Rebuild the precipitation emitter for a weather change. One emitter, retuned, rather than a node per
    /// weather type: only one kind of precipitation falls at a time.
    private void SetPrecip(W w)
    {
        bool rain = w is W.Rain or W.Squall or W.Thunder or W.Thunderstorms;
        bool snow = w is W.Snow or W.Blizzards;
        bool sand = w is W.DustStorm or W.SandStorm;
        if (!rain && !snow && !sand)
        {
            if (_precip is not null) _precip.Emitting = false;
            return;
        }
        if (_precip is null)
        {
            _precip = new GpuParticles3D { Amount = 1200, Lifetime = 2.0, LocalCoords = false };
            _precip.DrawPass1 = new QuadMesh { Size = new Vector2(0.05f, 0.35f) };
            // GPU particles are culled against this box, not against where the particles actually travel.
            // Left at its default the whole emitter vanishes as soon as its origin leaves the frustum.
            _precip.VisibilityAabb = new Aabb(new Vector3(-40, -40, -40), new Vector3(80, 80, 80));
            AddChild(_precip);
        }
        var mat = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
            EmissionBoxExtents = new Vector3(24, 1, 24),
            Direction = new Vector3(0, -1, 0),
            Spread = snow ? 25f : 3f,
            Gravity = new Vector3(sand ? 6f : 0f, snow ? -3f : -34f, 0),
        };
        mat.SetParam(ParticleProcessMaterial.Parameter.InitialLinearVelocity, new Vector2(snow ? 1f : 8f, snow ? 3f : 14f));
        mat.SetParam(ParticleProcessMaterial.Parameter.Scale, new Vector2(snow ? 1.4f : 1f, snow ? 2.2f : 1.6f));
        _precip.ProcessMaterial = mat;
        var quad = (QuadMesh)_precip.DrawPass1;
        quad.Size = snow ? new Vector2(0.09f, 0.09f) : sand ? new Vector2(0.07f, 0.14f) : new Vector2(0.03f, 0.42f);
        quad.Material = new StandardMaterial3D
        {
            AlbedoColor = snow ? new Color(1f, 1f, 1f, 0.85f)
                        : sand ? new Color(0.85f, 0.74f, 0.5f, 0.5f)
                               : new Color(0.75f, 0.82f, 0.92f, 0.55f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            // Particles mode is the one that orients per-particle from the particle system's transform;
            // plain Enabled billboarding fights the emitter's own basis.
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            BillboardKeepScale = true,
        };
        _precip.Amount = snow ? 900 : sand ? 1500 : 1600;
        _precip.Emitting = true;
    }
}
