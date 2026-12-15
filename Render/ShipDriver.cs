using System.Collections.Generic;
using Godot;
using Vellichor.Dat;

namespace Vellichor.Render;

/// <summary>
/// A port ship (look type 4): the airships at Jeuno and the nation ports, the Selbina and Mhaura ferries, the
/// airships passing over the field zones. Its DAT is file 31004 + the number in the 0x00E name field (Port
/// Bastok 0, Port Jeuno 6): one MMB for the hull, and under ship/even a "seq" scheduler per animation the server
/// sends (seq0 for 18, seq1 for 19, and on), each a few legs along the DAT's paths (EffectDecoder.ShipLegs).
/// The server moves the entity only between its dock and staging spots, so the flight itself is ours: while a
/// leg is running the hull follows the path; otherwise it sits where the entity is, facing its heading.
/// </summary>
public partial class ShipDriver : Node3D
{
    private readonly EffectData _fx;
    private List<ShipLeg> _legs = new();
    private bool[] _reverse = System.Array.Empty<bool>();
    private double _clock;

    /// True while a leg places the hull; EntityRenderer leaves the ship's own transform alone then.
    public bool Flying { get; private set; }
    public int Seq { get; private set; } = -1;

    /// Where the last leg left the hull (FFXI space) once every leg has run, else null: a departure ends far out
    /// at sea or in the sky, an arrival on its berth.
    public Vector3? Finished
    {
        get
        {
            if (_legs.Count == 0) return null;
            var last = _legs[^1];
            if (_clock <= last.Start + last.Duration) return null;
            return Along(_fx.Paths[last.Path], _reverse[^1] ? 0f : 1f).Pos;
        }
    }

    private ShipDriver(EffectData fx) => _fx = fx;

    /// The ship in one DAT, or null when it has no hull.
    public static ShipDriver? Load(byte[] dat)
    {
        var fx = EffectDecoder.Decode(dat);
        var textures = EffectPlayer.TexturesById(fx);
        bool unlit = Vellichor.Controls.ClientSettings.GetInt("graphics.modern", 0) == 0;
        var hull = EffectPlayer.Flipped();
        foreach (var c in ChunkReader.Walk(dat))
        {
            if (c.Type != 0x2e || c.PayloadOffset + c.PayloadLength > dat.Length) continue;
            var mmb = MmbDecoder.Decode(dat[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)]);
            foreach (var md in mmb.Meshes)
            {
                // Baked lighting scaled as the zone's scenery stores it.
                float scale = ZoneLoader.VertexColorScale(unlit);
                var lit = new MeshData
                {
                    Positions = md.Positions, Normals = md.Normals, Uvs = md.Uvs, Indices = md.Indices,
                    Colors = md.Colors is { Length: > 0 } ? System.Array.ConvertAll(md.Colors, x => x * scale)
                           : System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Repeat(0.5f * scale, md.VertexCount * 3)),
                };
                var mi = new MeshInstance3D { Mesh = ZoneRenderer.BuildRawMesh(lit) };
                if (md.TextureId is { } id && textures.TryGetValue(id.Trim(), out var tex))
                    mi.MaterialOverride = ZoneLoader.SurfaceMaterial(tex, md.UsesAlpha, md.UsesAlpha ? md.AlphaMultiplier : 1, unlit);
                hull.AddChild(mi);
            }
        }
        if (hull.GetChildCount() == 0) { hull.QueueFree(); return null; }
        // The moving parts run as effects on the hull: an airship's propellers (ship/prop "move" starts mov1..mov6)
        // and the generators its ship/hiku "main" starts. EffectPlayer.View runs one generator for good, in FFXI
        // space like the hull.
        var running = new HashSet<string>();
        foreach (var sched in new[] { "move", "main" })
            if (EffectDecoder.Scheduled(fx, sched) is { } run)
                foreach (var (name, _, _) in run.Timeline)
                    if (running.Add(name) && fx.Generators.Find(g => g.Name.TrimEnd() == name) is { } gen
                        && EffectPlayer.View(gen, fx, textures) is { } view)
                        hull.AddChild(view);
        if (running.Count > 0) GD.Print($"[ship] {running.Count} moving part generator(s): {string.Join(" ", running)}");
        var ship = new ShipDriver(fx) { Name = "Ship" };
        ship.AddChild(hull);
        return ship;
    }

    /// Start the scheduler for the server's animation, <paramref name="elapsed"/> seconds into it (the phase began
    /// before we saw it, or before we zoned in). False when the DAT has no scheduler for it.
    /// <paramref name="at"/> is where the server has the entity (FFXI space): its berth while it arrives, its
    /// berth or staging spot as it leaves.
    public bool Run(byte animation, double elapsed, Vector3 at)
    {
        int seq = animation - 18;
        if (seq < 0) return false;
        _legs = EffectDecoder.ShipLegs(_fx, $"seq{seq}");
        _legs.RemoveAll(l => !_fx.Paths.ContainsKey(l.Path));
        // Which way each leg is flown. The stored mode does not say (see ShipLeg), so the legs are chained by where
        // they meet. Every server pair is arrival then departure (18 and 19, ..., 24 and 25): an arrival's last leg
        // ends at the path end nearest the entity, a departure's at the end farthest from it (the sky), and each
        // earlier leg ends where the next one starts. Port Jeuno's departure: 'pts2' staging to sky, so 'pts1'
        // runs berth to staging, backing out.
        _reverse = new bool[_legs.Count];
        Vector3 target = at;
        for (int i = _legs.Count - 1; i >= 0; i--)
        {
            var pts = _fx.Paths[_legs[i].Path];
            Vector3 first = Point(pts, 0), last = Point(pts, pts.Length / 3 - 1);
            bool farthest = i == _legs.Count - 1 && animation % 2 == 1;
            bool endFirst = farthest ? first.DistanceTo(target) > last.DistanceTo(target) : first.DistanceTo(target) < last.DistanceTo(target);
            _reverse[i] = endFirst;
            target = endFirst ? last : first;
        }
        Seq = seq;
        _clock = elapsed;
        GD.Print($"[ship] animation {animation}: seq{seq}, {_legs.Count} leg(s) {string.Join(", ", _legs.ConvertAll(l => $"{l.Path}{(_reverse[_legs.IndexOf(l)] ? " reversed" : "")} {l.Start:0.#}+{l.Duration:0.#}s"))}, {elapsed:0.#} s in");
        return _legs.Count > 0;
    }

    private static Vector3 Point(float[] pts, int i) => new(pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]);

    public override void _Process(double delta)
    {
        _clock += delta;
        Flying = false;
        for (int i = 0; i < _legs.Count; i++)
        {
            var leg = _legs[i];
            if (_clock < leg.Start || _clock > leg.Start + leg.Duration) continue;
            float t = leg.Duration > 0 ? (float)((_clock - leg.Start) / leg.Duration) : 1f;
            var pts = _fx.Paths[leg.Path];
            var (pos, dir) = Along(pts, _reverse[i] ? 1f - t : t);
            if (_reverse[i]) dir = -dir;
            // FFXI space to Godot's: x and y negated. Facing: the same yaw a heading byte gives
            // (EntityRenderer.HeadingToYaw), atan2(dz, dx) of the direction of travel, plus the leg's turn.
            GlobalPosition = new Vector3(-pos.X, -pos.Y, pos.Z);
            if (dir.LengthSquared() > 1e-6f) GlobalRotation = new Vector3(0, Mathf.Atan2(dir.Z, dir.X) + leg.Yaw, 0);
            Flying = true;
            return;
        }
    }

    /// A point and its direction at fraction <paramref name="t"/> of a path's length, on a Catmull-Rom curve
    /// through its points (a path has 4 to 8 points, too few for straight segments to look like flight).
    private static (Vector3 Pos, Vector3 Dir) Along(float[] pts, float t)
    {
        int n = pts.Length / 3;
        Vector3 P(int i) { i = Mathf.Clamp(i, 0, n - 1); return new Vector3(pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]); }
        if (n < 2) return (P(0), Vector3.Zero);
        var lengths = new float[n - 1];
        float total = 0f;
        for (int i = 0; i < n - 1; i++) { lengths[i] = P(i).DistanceTo(P(i + 1)); total += lengths[i]; }
        float want = Mathf.Clamp(t, 0f, 1f) * total;
        int seg = 0;
        while (seg < n - 2 && want > lengths[seg]) { want -= lengths[seg]; seg++; }
        float u = lengths[seg] > 0 ? Mathf.Clamp(want / lengths[seg], 0f, 1f) : 0f;
        Vector3 p0 = P(seg - 1), p1 = P(seg), p2 = P(seg + 1), p3 = P(seg + 2);
        var pos = p1.CubicInterpolate(p2, p0, p3, u);
        var ahead = p1.CubicInterpolate(p2, p0, p3, Mathf.Min(u + 0.01f, 1f)) - p1.CubicInterpolate(p2, p0, p3, Mathf.Max(u - 0.01f, 0f));
        return (pos, ahead);
    }
}
