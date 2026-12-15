using System;
using System.Collections.Generic;

namespace Vellichor.Dat;

/// <summary>
/// Runs one effect generator the way AltanaView's runtime does (docs/effect-format.md): a burst of particles
/// every interval, each set up by the init stream and moved every frame by the update stream, until its
/// lifetime runs out. Pure C# so the client and the DAT viewer share it; the renderer reads the particles.
/// Ops not yet decoded are skipped.
/// </summary>
public sealed class EffectSim
{
    /// A particle: AltanaView's float layout, position 0x20, rotation 0x23, scale 0x26, colour 0x29 (RGBA),
    /// age 0x3B, normalised age 0x3C, op fields from 0x42. Curve slots (field + 1) hold an index into Curves.
    public sealed class Particle
    {
        public readonly float[] F = new float[0x42 + 256];
        public readonly float[] Start = new float[0x42];   // values at spawn, where curves start from
        public readonly int[] Curve = new int[256];        // per field: which curve (+1), 0 none
        public readonly int[] Cycles = new int[256];       // per field: times the curve repeats over a life
        /// The time-of-day alpha factor (op 0x3F), recomputed every update; the renderer multiplies it in.
        public float AlphaMul = 1f;
    }

    /// The Vana'diel day as 0..1 (midnight 0, noon 0.5), which the clock ops 0x3C..0x42 sample their curves
    /// at. The sky sets it each frame; one clock serves every effect.
    public static float DayFraction = 0.5f;

    // Init ops that bind a keyframe curve (0x19 chunk) to a field, as xim's parser lists them.
    private static readonly HashSet<int> CurveBinds = new()
    {
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2A, 0x2B, 0x2C, 0x2D, 0x2E, 0x2F,
        0x33, 0x34, 0x35, 0x36, 0x37, 0x39, 0x50, 0x51, 0x52,
        0x59, 0x5A, 0x5B, 0x5C, 0x5D, 0x5E, 0x5F, 0x60, 0x61, 0x62, 0x63, 0x64, 0x65, 0x66, 0x68, 0x69,
        0x6C, 0x6D, 0x6E, 0x6F, 0x70, 0x74, 0x75, 0x76, 0x77, 0x78, 0x7C, 0x7D, 0x80, 0x81,
        0x83, 0x84, 0x85, 0x8B, 0x8C, 0x8D, 0x95, 0x96, 0x97,
    };

    public const int Pos = 0x20, Rot = 0x23, Scl = 0x26, Col = 0x29, Age = 0x3B, Life = 0x3C, Fields = 0x42;

    private readonly EffectGenerator _g;
    private readonly List<float[]> _curves = new();
    private readonly Dictionary<string, int> _curveIndex = new();
    private readonly Random _rng;
    private float _timer;
    public readonly List<Particle> Particles = new();
    /// False stops new bursts; the particles already out live their lives (a one-shot effect winding down).
    public bool Emitting = true;

    /// One burst now, whatever Emitting says (a timeline entry with no duration).
    public void BurstOnce() { for (int i = 0; i < _g.Burst; i++) Spawn(); }

    public EffectSim(EffectGenerator g, IReadOnlyDictionary<string, float[]> curves, int seed = 1)
    {
        _g = g;
        _rng = new Random(seed);
        foreach (var kv in curves) { _curveIndex[kv.Key] = _curves.Count; _curves.Add(kv.Value); }
    }

    /// A lifetime of zero is a particle that stays: the generator spawns its burst once and nothing expires
    /// (a waterfall sheet scrolling its texture). AltanaView clears its repeat flag in that case.
    private bool Persistent => _g.Lifetime <= 0;
    private float Lifetime => Persistent ? float.PositiveInfinity : _g.Lifetime;
    private bool _spawnedOnce;

    public void Step(float dt)
    {
        if (!Emitting) { }
        else if (Persistent)
        {
            if (!_spawnedOnce) { _spawnedOnce = true; for (int i = 0; i < _g.Burst; i++) Spawn(); }
        }
        else
        {
            _timer -= dt;
            while (_timer <= 0f)
            {
                for (int i = 0; i < _g.Burst; i++) Spawn();
                _timer += Math.Max(_g.Interval, 1f / 60f);
            }
        }
        for (int i = Particles.Count - 1; i >= 0; i--)
        {
            var p = Particles[i];
            if (!Update(p, dt)) Particles.RemoveAt(i);
        }
    }

    private float Rand() => (float)_rng.NextDouble();

    private void Spawn()
    {
        var p = new Particle();
        p.F[Pos] = _g.OriginX; p.F[Pos + 1] = _g.OriginY; p.F[Pos + 2] = _g.OriginZ;
        p.F[Scl] = p.F[Scl + 1] = p.F[Scl + 2] = 1f;
        p.F[Col] = p.F[Col + 1] = p.F[Col + 2] = p.F[Col + 3] = 0.5f;
        foreach (var op in _g.Init) Init(p, op);
        Array.Copy(p.F, p.Start, p.Start.Length);
        Particles.Add(p);
    }

    private void Init(Particle p, EffectOp op)
    {
        int f = Fields + op.Field;
        if (f + 3 >= p.F.Length) return;
        switch (op.Op)
        {
            case 0x02: case 0x0B: case 0x12:
                p.F[f] = op.F(0); p.F[f + 1] = op.F(1); p.F[f + 2] = op.F(2); break;
            case 0x03: case 0x0C: case 0x13:
                for (int k = 0; k < 3; k++) p.F[f + k] += (Rand() * 2f - 1f) * op.F(k); break;
            case 0x06: case 0x07:
            {
                // A random offset in a shell of radius rand * w1 + w2 (0x07 also scales per axis; the extra
                // rotation it carries is not applied).
                float r = Rand() * op.F(0) + op.F(1);
                double yaw = Rand() * Math.PI * 2, pitch = Rand() * Math.PI - Math.PI / 2;
                float sx = op.Op == 0x07 ? op.F(2) : 1f, sy = op.Op == 0x07 ? op.F(3) : 1f, sz = op.Op == 0x07 ? op.F(4) : 1f;
                p.F[Pos] += (float)(Math.Cos(pitch) * Math.Cos(yaw)) * r * sx;
                p.F[Pos + 1] += (float)Math.Sin(pitch) * r * sy;
                p.F[Pos + 2] += (float)(Math.Cos(pitch) * Math.Sin(yaw)) * r * sz;
                break;
            }
            case 0x09: p.F[Rot] = op.F(0); p.F[Rot + 1] = op.F(1); p.F[Rot + 2] = op.F(2); break;
            case 0x0A: for (int k = 0; k < 3; k++) p.F[Rot + k] += (Rand() * 2f - 1f) * op.F(k); break;
            case 0x0F: p.F[Scl] = op.F(0); p.F[Scl + 1] = op.F(1); p.F[Scl + 2] = op.F(2); break;
            case 0x10: for (int k = 0; k < 3; k++) p.F[Scl + k] += Rand() * op.F(k); break;
            case 0x11: { float r = Rand() * op.F(0); for (int k = 0; k < 3; k++) p.F[Scl + k] += r; break; }
            case 0x16:
            {
                uint c = op.Words.Length > 0 ? op.Words[0] : 0x80808080;
                for (int k = 0; k < 4; k++) p.F[Col + k] = ((c >> (8 * k)) & 0xFF) / 255f;
                break;
            }
            case 0x17:
            {
                uint c = op.Words.Length > 0 ? op.Words[0] : 0;
                for (int k = 0; k < 4; k++) p.F[Col + k] += Rand() * (((c >> (8 * k)) & 0xFF) / 255f);
                break;
            }
            case 0x18:
            {
                float r = Rand() * ((op.Words.Length > 0 ? op.Words[0] & 0xFF : 0) / 255f);
                for (int k = 0; k < 3; k++) p.F[Col + k] += r;
                break;
            }
            default:
                // Curve binds: word 1 names a 0x19 chunk, kept for the update's curve ops on this field. Word 2
                // bits 5..15 are how many times the curve runs over the particle's life.
                if (CurveBinds.Contains(op.Op))
                {
                    string id = op.Words.Length > 1
                        ? System.Text.Encoding.ASCII.GetString(BitConverter.GetBytes(op.Words[1])).TrimEnd('\0', ' ') : "";
                    if ((_curveIndex.TryGetValue(_g.Dir + "/" + id, out int ci) || _curveIndex.TryGetValue(id, out ci)) && op.Field + 1 < p.Curve.Length)
                    {
                        p.Curve[op.Field + 1] = ci + 1;
                        p.Cycles[op.Field + 1] = Math.Max(1, (int)((op.Words.Length > 2 ? op.Words[2] & 0xFFFF : 0) >> 5));
                    }
                }
                break;
        }
    }

    /// Advance one particle; false when its life is over.
    private bool Update(Particle p, float dt)
    {
        p.F[Age] += dt;
        float t = Persistent ? 0f : p.F[Age] / Lifetime;
        if (t >= 1f) return false;
        p.F[Life] = t;
        p.AlphaMul = 1f;
        float d = dt * 60f;   // the runtime's per-frame units
        foreach (var op in _g.Update)
        {
            int f = Fields + op.Field;
            if (f + 3 >= p.F.Length) continue;
            switch (op.Op)
            {
                case 0x02: case 0x05: case 0x08:
                {
                    int target = op.Op + 0x1E;   // 0x20 position, 0x23 rotation, 0x26 scale
                    for (int k = 0; k < 3; k++) p.F[target + k] += d * p.F[f + k];
                    break;
                }
                case 0x03: case 0x06: case 0x09:
                    for (int k = 0; k < 3; k++) p.F[f + k] += d * op.F(k);
                    break;
                case 0x27: case 0x28:
                    p.F[op.Op + 6] += d * op.F(0);
                    break;
                case 0x2C:
                {
                    float m = (float)Math.Pow(op.F(0), d);
                    for (int k = 0; k < 3; k++) p.F[f + k] *= m;
                    break;
                }
                // The clock ops sample their curve at the hour, not the particle's age: 0x3C..0x3E set the colour
                // (the sea darkens at night), 0x3F scales alpha (the surf fades after dusk), 0x40..0x42 the scale.
                case >= 0x3C and <= 0x3E:
                    if (Sample(p, op.Field, DayFraction, null) is { } c) p.F[Col + op.Op - 0x3C] = c;
                    break;
                case 0x3F:
                    if (Sample(p, op.Field, DayFraction, null) is { } a) p.AlphaMul *= a;
                    break;
                case >= 0x40 and <= 0x42:
                    if (Sample(p, op.Field, DayFraction, null) is { } sc) p.F[Scl + op.Op - 0x40] = sc;
                    break;
                default:
                    if (op.Op is >= 0x0F and <= 0x21) Drive(p, op, op.Op + 0x11, t, op.Op is >= 0x12 and <= 0x14 ? MathF.PI : 1f);
                    else if (op.Op is >= 0x35 and <= 0x37) Drive(p, op, op.Op + 2, t, 1f);
                    break;
            }
        }
        return true;
    }

    /// Set particle float `target` from the curve bound to the op's field at the particle's age. Rotation,
    /// scale and colour (0x12..0x1B) start from the particle's value at spawn in place of the curve's first key;
    /// the rest take the curve as it stands. A position curve is an offset from the generator's origin.
    private void Drive(Particle p, EffectOp op, int target, float t, float scale)
    {
        if (target >= p.F.Length) return;
        int slot = op.Field + 1;
        if (slot >= p.Curve.Length || p.Curve[slot] == 0) return;
        float u = t * p.Cycles[slot];
        u -= MathF.Floor(u);
        float? start = op.Op is >= 0x12 and <= 0x1B && target < p.Start.Length ? p.Start[target] / scale : null;
        if (Sample(p, op.Field, u, start) is not { } v) return;
        p.F[target] = v * scale + op.Op switch { 0x0F => _g.OriginX, 0x10 => _g.OriginY, 0x11 => _g.OriginZ, _ => 0f };
    }

    /// The curve bound to `field` at `u` (0..1): piecewise linear over its (time, value) keys, holding the
    /// first and last values outside them. `first` replaces the first key's value. Null when nothing is bound.
    private float? Sample(Particle p, int field, float u, float? first)
    {
        int slot = field + 1;
        if (slot >= p.Curve.Length || p.Curve[slot] == 0) return null;
        var keys = _curves[p.Curve[slot] - 1];
        if (keys.Length < 2) return null;
        if (u >= 1f) return keys[^1];
        for (int i = 0; i + 1 < keys.Length; i += 2)
        {
            if (keys[i] <= u) continue;
            if (i == 0) return keys[1];
            float t0 = keys[i - 2], v0 = i == 2 && first is { } f ? f : keys[i - 1];
            float span = keys[i] - t0;
            return span > 0f ? v0 + (keys[i + 1] - v0) * (u - t0) / span : keys[i + 1];
        }
        return keys[^1];
    }
}
