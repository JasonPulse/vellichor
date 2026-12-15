using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;

namespace Vellichor.Dat;

/// One elevation slice of the sky dome: a colour and its height, 0 at the horizon to 1 at the zenith.
public readonly record struct SkySlice(Vector3 Color, float Elevation);

/// One keyframe of a zone's lighting: a chunk of type 0x2F, 176 bytes, named for its time of day ("0000", "0600",
/// "1200"...). Colours are bytes / 255. Layout after GordianXI's EnvironmentDecoder (MIT, after xi-model-viewer and xim):
///
///   0x00 indoor flag (u32 1)
///   0x0C model (actor) block: sun, moon, ambient, fog colours, fog end, fog start, light power (0x24)
///   0x2C terrain block: the same seven fields, fog colour at 0x38, light power at 0x44
///   0x4C clear colour   0x58 draw distance   0x5E sky spokes
///   0x6C eight sky slice colours, horizon first; 0x8C their elevations
///
/// Indoors the moon slot is not a colour but a signed light direction (IndoorLightDirection).
public sealed class ZoneLightKey
{
    public int Minutes;
    public bool Indoors;
    public Vector3 ModelSun, ModelMoon, ModelAmbient, ModelFog;
    public float ModelFogStart, ModelFogEnd, ModelPower;
    public Vector3 TerrainSun, TerrainMoon, TerrainAmbient, TerrainFog;
    public float TerrainFogStart, TerrainFogEnd, TerrainPower;
    public Vector3 Clear;
    public float DrawDistance;
    public SkySlice[] Slices = new SkySlice[8];

    /// Component by component, as xim's computeInterpolatedEnvResource (GordianXI EnvironmentKeyframe.Lerp).
    public static ZoneLightKey Lerp(ZoneLightKey a, ZoneLightKey b, float t)
    {
        var r = new ZoneLightKey
        {
            Minutes = a.Minutes, Indoors = a.Indoors,
            ModelSun = Vector3.Lerp(a.ModelSun, b.ModelSun, t), ModelMoon = Vector3.Lerp(a.ModelMoon, b.ModelMoon, t),
            ModelAmbient = Vector3.Lerp(a.ModelAmbient, b.ModelAmbient, t), ModelFog = Vector3.Lerp(a.ModelFog, b.ModelFog, t),
            ModelFogStart = float.Lerp(a.ModelFogStart, b.ModelFogStart, t), ModelFogEnd = float.Lerp(a.ModelFogEnd, b.ModelFogEnd, t),
            ModelPower = float.Lerp(a.ModelPower, b.ModelPower, t),
            TerrainSun = Vector3.Lerp(a.TerrainSun, b.TerrainSun, t), TerrainMoon = Vector3.Lerp(a.TerrainMoon, b.TerrainMoon, t),
            TerrainAmbient = Vector3.Lerp(a.TerrainAmbient, b.TerrainAmbient, t), TerrainFog = Vector3.Lerp(a.TerrainFog, b.TerrainFog, t),
            TerrainFogStart = float.Lerp(a.TerrainFogStart, b.TerrainFogStart, t), TerrainFogEnd = float.Lerp(a.TerrainFogEnd, b.TerrainFogEnd, t),
            TerrainPower = float.Lerp(a.TerrainPower, b.TerrainPower, t),
            Clear = Vector3.Lerp(a.Clear, b.Clear, t),
            DrawDistance = float.Lerp(a.DrawDistance, b.DrawDistance, t),
        };
        for (int i = 0; i < 8; i++)
            r.Slices[i] = new SkySlice(Vector3.Lerp(a.Slices[i].Color, b.Slices[i].Color, t),
                                       float.Lerp(a.Slices[i].Elevation, b.Slices[i].Elevation, t));
        return r;
    }
}

/// The lights, fog and sky one keyframe resolves to, in the units the shaders take. Terrain is lit per vertex with
/// clamp(vc x (ambient + max(N.L, 0) x sun + max(-N.L, 0) x moon)) and drawn as 2 x lit x texel; actors take the
/// model lights doubled with the sum capped at ActorMaxLight (GordianXI TerrainShaders, ActorLighting).
public readonly record struct ZoneLightState(
    Vector3 SunDirection, Vector3 Sun, Vector3 Moon, Vector3 Ambient,
    Vector3 ActorSun, Vector3 ActorMoon, Vector3 ActorAmbient,
    bool FogOn, Vector3 FogColor, float FogStart, float FogEnd,
    Vector3 Clear, SkySlice[] Slices, bool Indoors);

/// A zone's whole lighting table: the outdoor keyframes per weather (the weat/&lt;weather&gt;/HHMM directories), and the
/// indoor sub-environments (ev01, ev02...) kept apart, since only the placements linked to them are lit by them.
public sealed class ZoneLightTable
{
    public readonly Dictionary<string, List<ZoneLightKey>> Weather = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, Dictionary<string, List<ZoneLightKey>>> SubEnvironments = new(StringComparer.OrdinalIgnoreCase);

    public int Count { get { int n = 0; foreach (var l in Weather.Values) n += l.Count; return n; } }

    /// Every keyframe carries the indoor flag: a dungeon, a Mog House room. Such a zone shows no weather: Eldieme
    /// authors a dust keyframe with a brown fog retail does not show inside (GordianXI ZoneEnvironmentData.IsIndoorOnly).
    public bool IndoorOnly
    {
        get
        {
            if (Weather.Count == 0) return false;
            foreach (var l in Weather.Values) foreach (var k in l) if (!k.Indoors) return false;
            return true;
        }
    }

    /// The keyframe for a time of day and the server's weather id, blended between the two keys either side of the hour
    /// and wrapping through midnight. A weather the zone does not author falls back to its category, then to fine.
    public ZoneLightKey? At(float hour, int weather) => Interpolate(Weather, hour, IndoorOnly ? null : ZoneLighting.WeatherDir(weather));

    public ZoneLightKey? SubAt(string environment, float hour, int weather)
        => SubEnvironments.TryGetValue(environment, out var byWeather) ? Interpolate(byWeather, hour, ZoneLighting.WeatherDir(weather)) : null;

    private static ZoneLightKey? Interpolate(Dictionary<string, List<ZoneLightKey>> source, float hour, string? weather)
    {
        if (source.Count == 0) return null;
        List<ZoneLightKey>? frames = null;
        if (weather is not null && !source.TryGetValue(weather, out frames))
            source.TryGetValue(ZoneLighting.WeatherCategory(weather), out frames);
        if (frames is not { Count: > 0 })
        {
            string cat = ZoneLighting.WeatherCategory(weather);
            string[] order = cat == "clod" ? ["clod", "mist", "fine", "suny"]
                           : cat == "mist" ? ["mist", "clod", "fine", "suny"]
                           : ["fine", "suny", "clod", "mist"];
            foreach (var w in order) if (source.TryGetValue(w, out frames) && frames.Count > 0) break;
            if (frames is not { Count: > 0 }) foreach (var l in source.Values) { frames = l; break; }
        }
        if (frames is not { Count: > 0 }) return null;
        if (frames.Count == 1) return frames[0];

        int now = (int)(((hour % 24f) + 24f) % 24f * 60f);
        int lo = frames.Count - 1, hi = 0;
        for (int i = 0; i < frames.Count; i++)
        {
            if (frames[i].Minutes <= now) lo = i;
            else { hi = i; break; }
        }
        if (lo == frames.Count - 1) hi = 0;
        int span = hi > lo ? frames[hi].Minutes - frames[lo].Minutes : 24 * 60 - frames[lo].Minutes + frames[hi].Minutes;
        int into = now >= frames[lo].Minutes ? now - frames[lo].Minutes : now + 24 * 60 - frames[lo].Minutes;
        float t = span <= 0 ? 0f : Math.Clamp(into / (float)span, 0f, 1f);
        var r = ZoneLightKey.Lerp(frames[lo], frames[hi], t);
        r.Minutes = now;
        return r;
    }
}

public static class ZoneLighting
{
    public const int ChunkType = 0x2F;
    private const int MinPayload = 0xAC;

    /// The weather directory names in the order of the server's weather ids (0 none ... 19 darkness).
    public static readonly string[] WeatherDirs =
    {
        "fine", "suny", "clod", "mist", "dryw", "heat", "rain", "squl", "dust", "sand",
        "wind", "stom", "snow", "bliz", "thdr", "bolt", "aura", "ligt", "fogd", "dark",
    };
    private static readonly HashSet<string> WeatherDirSet = new(WeatherDirs, StringComparer.OrdinalIgnoreCase) { "even" };

    public static string WeatherDir(int weather) => weather >= 0 && weather < WeatherDirs.Length ? WeatherDirs[weather] : "fine";

    /// The authored sky category a weather borrows when the zone has no keyframes of its own for it
    /// (GordianXI VanaTime.GetCanonicalWeatherCategory).
    public static string WeatherCategory(string? weather) => weather?.ToLowerInvariant() switch
    {
        "suny" or "dryw" or "heat" => "suny",
        "clod" or "rain" or "squl" or "dust" or "sand" or "stom" or "snow" or "bliz" or "thdr" or "bolt" or "dark" or "fogd" => "clod",
        "mist" => "mist",
        _ => "fine",
    };

    /// Every keyframe in a zone DAT, filed by the directories it sits in. Outdoor keyframes go under their weather;
    /// keyframes inside an ev?? directory go to that sub-environment. A dungeon authors only indoor keyframes under
    /// weat/&lt;weather&gt;, and those become its main lighting when the zone has no outdoor one (GordianXI #612).
    public static ZoneLightTable Decode(byte[] zoneDat)
    {
        var table = new ZoneLightTable();
        var indoorWeather = new List<(string, ZoneLightKey)>();
        var dirs = new List<string>();
        foreach (var c in ChunkReader.Walk(zoneDat))
        {
            if (c.Type == 0x01) { dirs.Add(c.Name.Trim()); continue; }
            if (c.Type == 0x00) { if (dirs.Count > 0) dirs.RemoveAt(dirs.Count - 1); continue; }
            if (c.Type != ChunkType || c.PayloadLength < MinPayload || !TryMinutes(c.Name, out int minutes)) continue;
            var key = Read(zoneDat.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray(), minutes);
            string? weather = null, sub = null;
            bool underWeat = false;
            for (int i = dirs.Count - 1; i >= 0; i--)
            {
                string d = dirs[i];
                if (weather is null && WeatherDirSet.Contains(d)) weather = d.ToLowerInvariant();
                if (sub is null && d.Length == 4 && d.StartsWith("ev", StringComparison.OrdinalIgnoreCase) && char.IsDigit(d[2]) && char.IsDigit(d[3])) sub = d;
                if (string.Equals(d, "weat", StringComparison.OrdinalIgnoreCase)) underWeat = true;
            }
            weather ??= "fine";
            if (weather == "even") weather = "fine";
            if (sub is not null) Add(SubFor(table, sub), weather, key);
            else if (!key.Indoors) Add(table.Weather, weather, key);
            else if (underWeat) indoorWeather.Add((weather, key));
        }
        if (table.Weather.Count == 0)
            foreach (var (w, k) in indoorWeather) Add(table.Weather, w, k);
        return table;
    }

    private static Dictionary<string, List<ZoneLightKey>> SubFor(ZoneLightTable t, string sub)
    {
        if (!t.SubEnvironments.TryGetValue(sub, out var d)) t.SubEnvironments[sub] = d = new(StringComparer.OrdinalIgnoreCase);
        return d;
    }

    // A zone repeats its table per area; the first keyframe for each weather and time wins.
    private static void Add(Dictionary<string, List<ZoneLightKey>> d, string weather, ZoneLightKey key)
    {
        if (!d.TryGetValue(weather, out var l)) d[weather] = l = new();
        if (l.Exists(k => k.Minutes == key.Minutes)) return;
        l.Add(key);
        l.Sort((a, b) => a.Minutes.CompareTo(b.Minutes));
    }

    private static ZoneLightKey Read(byte[] p, int minutes)
    {
        Vector3 C(int o) => new(p[o] / 255f, p[o + 1] / 255f, p[o + 2] / 255f);
        float F(int o) => BinaryPrimitives.ReadSingleLittleEndian(p.AsSpan(o));
        var k = new ZoneLightKey
        {
            Minutes = minutes,
            Indoors = BinaryPrimitives.ReadUInt32LittleEndian(p) == 1,
            ModelSun = C(0x0C), ModelMoon = C(0x10), ModelAmbient = C(0x14), ModelFog = C(0x18),
            ModelFogEnd = F(0x1C), ModelFogStart = F(0x20), ModelPower = F(0x24),
            TerrainSun = C(0x2C), TerrainMoon = C(0x30), TerrainAmbient = C(0x34), TerrainFog = C(0x38),
            TerrainFogEnd = F(0x3C), TerrainFogStart = F(0x40), TerrainPower = F(0x44),
            Clear = C(0x4C),
            DrawDistance = F(0x58) > 0f ? F(0x58) : 300f,
        };
        for (int i = 0; i < 8; i++) k.Slices[i] = new SkySlice(C(0x6C + i * 4), F(0x8C + i * 4));
        return k;
    }

    // The per-channel lift xim gives a dark light (all channels under 0xCC), and the cap on the ambient
    // (xi-model-viewer environment.js BIAS, TH; GordianXI ZoneEnvironmentSettings, calibrated against retail #516).
    public static readonly Vector3 DarkLightBias = new(1.40f, 1.36f, 1.45f);
    public const float DarkLightThreshold = 0xCC / 255f, MaxAmbient = 0.5f;
    /// Actors: the model lights doubled (their meshes carry no vertex colour, so the neutral 0x80 stands in) and the
    /// summed light capped at 0.9 before the modulate-2x (GordianXI ActorLighting, fitted to retail at Valkurm noon).
    public const float ActorScale = 2f, ActorMaxLight = 0.9f;
    /// Retail's outdoor fog runs linearly from the authored start to 1.25 x the authored end; dungeon fog is 3 x the
    /// authored distances (GordianXI OutdoorFogEndScale, IndoorFogMultiplier; both provisional there).
    public const float OutdoorFogEndScale = 1.25f, IndoorFogScale = 3f;

    private static bool IsDark(Vector3 c) => c.X < DarkLightThreshold && c.Y < DarkLightThreshold && c.Z < DarkLightThreshold;

    /// An authored ambient as a light: byte / 510, lifted when dark, capped at 0.5.
    public static Vector3 AmbientToLight(Vector3 c) => Vector3.Min(c * 0.5f * (IsDark(c) ? DarkLightBias : Vector3.One), new Vector3(MaxAmbient));

    /// An authored sun or moon as a light: byte / 255 x the light power, lifted when dark, not clamped.
    public static Vector3 DiffuseToLight(Vector3 c, float power)
    {
        var d = c * (power > 0f ? power : 1f);
        return IsDark(d) ? d * DarkLightBias : d;
    }

    /// An indoor keyframe that authors a sun (any non-black terrain sun) lights like a dungeon: ambient byte / 255,
    /// the sun without the lift. A black sun is a room lit by its lamps and keeps the outdoor conversion.
    public static bool IsDungeonLight(ZoneLightKey k) => k.Indoors && k.TerrainSun != Vector3.Zero;

    /// Indoors the moon slot is a signed direction in FFXI space (+Y down) along which the light shines; returned as
    /// the direction toward the light in our space. Metalworks authors (0, 0x7F, 0): light from straight above.
    public static Vector3 IndoorLightDirection(Vector3 moonSlot)
    {
        static float S(float ch) { int b = (int)MathF.Round(ch * 255f); return (b > 127 ? b - 256 : b) / 128f; }
        var raw = new Vector3(S(moonSlot.X), S(moonSlot.Y), S(moonSlot.Z));
        if (raw.LengthSquared() < 1e-6f) return Vector3.UnitY;
        raw = Vector3.Normalize(raw);
        return new Vector3(raw.X, raw.Y, -raw.Z);
    }

    /// The sun's direction for a Vana'diel hour: overhead at noon, under the ground at midnight, on an east-west arc
    /// (GordianXI VanaTime.GetSunDirection, after xi-model-viewer; the client's own tilt is still unmeasured there).
    public static Vector3 SunDirection(float hour)
    {
        float a = hour * MathF.PI / 12f;
        return new Vector3(-MathF.Sin(a), -MathF.Cos(a), 0f);
    }

    /// What one keyframe lights the scene with at a given hour (GordianXI ZoneEnvironmentSettings.ApplyKeyframe).
    public static ZoneLightState Resolve(ZoneLightKey k, float hour)
    {
        bool dungeon = IsDungeonLight(k);
        var sun = dungeon ? k.TerrainSun * (k.TerrainPower > 0f ? k.TerrainPower : 1f) : DiffuseToLight(k.TerrainSun, k.TerrainPower);
        var moon = k.Indoors ? Vector3.Zero : DiffuseToLight(k.TerrainMoon, k.TerrainPower);
        var amb = dungeon ? Vector3.Min(k.TerrainAmbient * (IsDark(k.TerrainAmbient) ? DarkLightBias : Vector3.One), new Vector3(MaxAmbient))
                          : AmbientToLight(k.TerrainAmbient);
        var dir = k.Indoors ? IndoorLightDirection(k.TerrainMoon) : SunDirection(hour);
        var aSun = DiffuseToLight(k.ModelSun, k.ModelPower) * ActorScale;
        var aMoon = k.Indoors ? Vector3.Zero : DiffuseToLight(k.ModelMoon, k.ModelPower) * ActorScale;
        var aAmb = AmbientToLight(k.ModelAmbient) * ActorScale;

        bool fog = k.TerrainFogEnd > k.TerrainFogStart && k.TerrainFogEnd > 0f;
        float start = k.TerrainFogStart, end = k.TerrainFogEnd;
        if (dungeon) { start *= IndoorFogScale; end *= IndoorFogScale; }
        else if (!k.Indoors && fog) end *= OutdoorFogEndScale;

        // Outdoors the clear colour is the horizon slice, so the sky meets the background without a seam.
        var clear = !k.Indoors ? k.Slices[0].Color : k.Clear;
        return new ZoneLightState(dir, sun, moon, amb, aSun, aMoon, aAmb, fog, k.TerrainFog, start, end, clear, k.Slices, k.Indoors);
    }

    // Chunk names are the time of day as "HHMM", which is also how they sort.
    private static bool TryMinutes(string name, out int minutes)
    {
        minutes = 0;
        if (name.Length != 4) return false;
        foreach (char ch in name) if (ch is < '0' or > '9') return false;
        int h = (name[0] - '0') * 10 + (name[1] - '0');
        int m = (name[2] - '0') * 10 + (name[3] - '0');
        if (h > 23 || m > 59) return false;
        minutes = h * 60 + m;
        return true;
    }
}
