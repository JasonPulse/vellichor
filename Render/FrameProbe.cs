using System.Globalization;
using System.IO;
using System.Text;
using Godot;

namespace Vellichor.Render;

/// <summary>
/// Animation and frame-time capture (VELLICHOR_FRAMELOG=path.csv). Every frame it writes one row per animated
/// character: time, the frame's delta, who it is, the clip pair playing, the clip clock, whether it is
/// playing, and where the character stands. tools/frame-report.py turns that into the numbers that show
/// lag and broken motion: frame hitches, clips that restart or flicker, one-shots that do not start at their
/// first frame, and characters that jump or stall instead of moving smoothly. Built because stills and log
/// lines cannot show any of that.
/// </summary>
public partial class FrameProbe : Node
{
    private StreamWriter? _out;
    private double _t;
    private int _g0, _g1, _g2;
    private ulong _pipes, _vram;
    private bool _reportedStart;
    private readonly StringBuilder _sb = new();

    public static FrameProbe? FromEnvironment()
    {
        var path = System.Environment.GetEnvironmentVariable("VELLICHOR_FRAMELOG");
        return string.IsNullOrEmpty(path) ? null : new FrameProbe { Name = "FrameProbe", _path = path };
    }

    private string _path = "";
    private static readonly RenderingServer.RenderingInfo[] PipeKinds =
    {
        RenderingServer.RenderingInfo.PipelineCompilationsCanvas, RenderingServer.RenderingInfo.PipelineCompilationsMesh,
        RenderingServer.RenderingInfo.PipelineCompilationsSurface, RenderingServer.RenderingInfo.PipelineCompilationsDraw,
        RenderingServer.RenderingInfo.PipelineCompilationsSpecialization,
    };
    private ulong[] _byKind = new ulong[PipeKinds.Length];

    public override void _Ready()
    {
        _out = new StreamWriter(_path, false) { AutoFlush = false };
        _out.WriteLine("t,dt_ms,who,clip,clock,playing,x,y,z,ground");
        ProcessPriority = 1000;   // after the drivers have advanced this frame
        GD.Print($"[frames] logging to {_path}");
    }

    public override void _Process(double delta)
    {
        if (_out is null) return;
        _t += delta;
        var inv = CultureInfo.InvariantCulture;
        // A hitch goes into the session log too, between the lines of whatever happened that frame.
        // The .NET collections since the last frame ride along, so a garbage-collection pause names itself.
        int g0 = System.GC.CollectionCount(0), g1 = System.GC.CollectionCount(1), g2 = System.GC.CollectionCount(2);
        // GPU-side causes: pipelines compiled this frame (a first-time material or mesh variant) and video memory.
        // By kind: canvas, mesh and surface ones compile at load, off the frame; draw and specialization ones
        // compile while drawing and are the ones that stall it.
        ulong pipes = 0;
        var byKind = new ulong[PipeKinds.Length];
        for (int k = 0; k < PipeKinds.Length; k++) pipes += byKind[k] = RenderingServer.GetRenderingInfo(PipeKinds[k]);
        ulong vram = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed);
        if (delta > 0.05 && _t > 1.0)
            GD.Print($"[frames] hitch {delta * 1000:0} ms at t={_t:0.00}s (gc gen0 +{g0 - _g0}, gen1 +{g1 - _g1}, gen2 +{g2 - _g2}; " +
                     $"pipelines +{pipes - _pipes} of {pipes} [canvas/mesh/surface/draw/spec +{string.Join("/", System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0, PipeKinds.Length), k => byKind[k] - _byKind[k]))}], vram {(long)(vram - _vram) / 1048576:+0;-0} MB)");
        if (!_reportedStart && _t > 1.0) { _reportedStart = true; GD.Print($"[frames] {pipes} pipelines compiled in the first second"); }
        _g0 = g0; _g1 = g1; _g2 = g2; _pipes = pipes; _vram = vram; _byKind = byKind;
        foreach (var n in GetTree().GetNodesInGroup(AnimationDriver.Group))
        {
            if (n is not AnimationDriver d || !IsInstanceValid(d)) continue;
            var body = d.GetParent() as Node3D;
            // Where it is drawn: the interpolated transform for a physics-interpolated body.
            var p = body is null ? Vector3.Zero : body.IsPhysicsInterpolatedAndEnabled() ? body.GetGlobalTransformInterpolated().Origin : body.GlobalPosition;
            _sb.Clear();
            _sb.Append(_t.ToString("0.0000", inv)).Append(',').Append((delta * 1000).ToString("0.00", inv)).Append(',')
               .Append(Who(d)).Append(',').Append(d.Label).Append(',').Append(d.Clock.ToString("0.0000", inv)).Append(',')
               .Append(d.Playing ? 1 : 0).Append(',').Append(p.X.ToString("0.000", inv)).Append(',')
               .Append(p.Y.ToString("0.000", inv)).Append(',').Append(p.Z.ToString("0.000", inv)).Append(',')
               .Append(Ground(p, OwnCollider(body)) is { } g ? g.ToString("0.000", inv) : "");
            _out.WriteLine(_sb.ToString());
        }
    }

    /// The floor under a point (a ray from 2 units above down 6), so the report can count frames spent under it.
    private float? Ground(Vector3 p, CollisionObject3D? self)
    {
        var space = GetViewport()?.World3D?.DirectSpaceState;
        if (space is null) return null;
        var q = PhysicsRayQueryParameters3D.Create(p + new Vector3(0, 2, 0), p - new Vector3(0, 4, 0));
        // The player's own capsule is the first thing the ray meets; it is not the floor.
        if (self is not null) q.Exclude = new Godot.Collections.Array<Rid> { self.GetRid() };
        var hit = space.IntersectRay(q);
        return hit.Count > 0 && hit.ContainsKey("position") ? ((Vector3)hit["position"]).Y : null;
    }

    /// The collider the character rides with (the player's capsule, which a mount sits under), or null.
    private static CollisionObject3D? OwnCollider(Node? n)
    {
        for (; n is not null; n = n.GetParent()) if (n is CollisionObject3D c) return c;
        return null;
    }

    /// The character's node name, the first ancestor that is not a bare engine node.
    private static string Who(Node d)
    {
        for (var n = d.GetParent(); n is not null; n = n.GetParent())
            if (!string.IsNullOrEmpty(n.Name) && !n.Name.ToString().StartsWith('@')) return n.Name.ToString().Replace(',', ' ');
        return "?";
    }

    public override void _ExitTree() { _out?.Flush(); _out?.Dispose(); _out = null; }
}
