using System.Collections.Generic;
using Godot;
using Vellichor.Dat;

namespace Vellichor.Render;

/// <summary>
/// The zone's moving parts: doors, gates and lifts. Each is an MZB instance whose record names an element
/// (4 characters at 0x34, such as "_6ui"); the zone DAT keeps that element's schedulers in a directory of the
/// same name ("open", "clos", "into", "intc"), and the zone's entity of that name drives it through its
/// animation byte (the server's open_door 8, close_door 9). ZoneLoader keeps these instances out of the merged
/// scenery so each can move on its own.
/// </summary>
public partial class ZoneElements : Node3D
{
    /// The loaded zone's parts, for EntityRenderer to drive; null between zones.
    public static ZoneElements? Current { get; private set; }

    private sealed class Part
    {
        public required Node3D Node;
        public required MzbInstance Inst;
        public Vector3 Move, Turn;                 // current offset from rest (FFXI space; Turn in radians)
        public List<ElementMove>? Playing;
        public Vector3 FromMove, FromTurn;         // offset when each step began
        public float Clock;
        public int Step;
    }

    private readonly Dictionary<string, List<Part>> _parts = new();
    private readonly Dictionary<string, Dictionary<string, List<ElementMove>>> _schedulers = new();
    private readonly Dictionary<string, byte> _lastAnim = new();

    public int PartCount { get; private set; }
    public IEnumerable<string> ElementNames => _parts.Keys;
    public int SchedulerCount { get; private set; }

    public override void _EnterTree() => Current = this;
    public override void _ExitTree() { if (Current == this) Current = null; }

    /// One placed part, its meshes already built in the model's own space.
    public void AddPart(MzbInstance inst, Node3D node)
    {
        if (!_parts.TryGetValue(inst.Element, out var list)) _parts[inst.Element] = list = new();
        var part = new Part { Node = node, Inst = inst };
        list.Add(part);
        AddChild(node);
        Place(part);
        PartCount++;
    }

    /// Every 0x07 scheduler that sits directly in a directory named after one of the parts.
    public void LoadSchedulers(IReadOnlyList<DatChunk> chunks, byte[] data)
    {
        var dirs = new Stack<string>();
        foreach (var c in chunks)
        {
            string name = c.Name.TrimEnd('\0', ' ');
            if (c.Type == 0x01) { dirs.Push(name); continue; }
            if (c.Type == 0x00) { if (dirs.Count > 0) dirs.Pop(); continue; }
            if (c.Type != 0x07 || dirs.Count == 0 || !_parts.ContainsKey(dirs.Peek())) continue;
            var moves = EffectDecoder.ElementMoves(data[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)]);
            if (moves.Count == 0) continue;
            if (!_schedulers.TryGetValue(dirs.Peek(), out var byName)) _schedulers[dirs.Peek()] = byName = new();
            byName[name] = moves;
            SchedulerCount++;
        }
        // Offline check: VELLICHOR_DOOR=<element>:<scheduler> (e.g. "_6ui:open") plays one as soon as the zone loads.
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_DOOR") is { } door && door.Split(':') is [var el, var sch])
            GD.Print($"[zone] VELLICHOR_DOOR {el} {sch}: {(Play(el, sch) ? "playing" : "no such element or scheduler")}");
    }

    /// The entity named after an element reports its animation byte. A change to open or close plays the
    /// matching scheduler; the first report snaps the part to where that state ends (a door already open
    /// when we arrive).
    public void Drive(string element, byte animation)
    {
        if (!_parts.ContainsKey(element)) return;
        bool first = !_lastAnim.TryGetValue(element, out var last);
        if (!first && last == animation) return;
        _lastAnim[element] = animation;
        string[] names = animation switch { 8 => new[] { "open", "into" }, 9 => new[] { "clos", "intc" }, _ => System.Array.Empty<string>() };
        foreach (var n in names)
            if (Play(element, n, snap: first)) { GD.Print($"[door] {element} animation {animation}: {n}{(first ? " (snapped)" : "")}"); return; }
        GD.Print($"[door] {element} animation {animation}: no scheduler");
    }

    /// A lift ('@' element, look type 3). Its schedulers (mv01, mv10) carry the 8 s timing but a zero vector,
    /// and the server never moves the platform (elevator_handler.cpp only flips its animation between 10 and 11
    /// and stamps the leg's start), so the trip is measured from the lift's two doors: every lift in the
    /// server's data has a lower and an upper door within 9 yalms of the platform, and the platform's MZB
    /// placement rests about 2 yalms under one of them (Pso'Xja @090: rest 32.15, doors 30 and -2). Which way
    /// 10 and 11 point differs lift by lift (the server's "reversed" flag; Metalworks @6l0 rests at its top
    /// and @6l1 at its bottom with neither reversed), so the byte only marks that a leg started: the
    /// platform goes to the floor it is not at, over <paramref name="travel"/> seconds. At rest, an open door
    /// places it (the server opens a floor's door only with the platform there), so a lift we arrive at
    /// mid-leg corrects itself at its next stop. Called every frame.
    /// Heights are FFXI's (down is positive), the space MZB placements and server positions share.
    /// With <paramref name="exactStops"/> the floors are the zone record's stops, where the car's origin itself rests,
    /// so offsets are measured from the authored placement rather than from the nearer door's height.
    public void DriveLift(string element, byte animation, float lowerY, float upperY, float travel, bool upperOpen, bool lowerOpen,
                          bool exactStops = false)
    {
        if (!_parts.TryGetValue(element, out var parts)) return;
        bool first = !_lastAnim.TryGetValue(element, out var last);
        bool leg = !first && last != animation;
        _lastAnim[element] = animation;
        foreach (var p in parts)
        {
            float rest = p.Inst.PosY;
            float restFloor = exactStops ? rest : Mathf.Abs(rest - lowerY) <= Mathf.Abs(rest - upperY) ? lowerY : upperY;
            float lowerOff = lowerY - restFloor, upperOff = upperY - restFloor;
            if (leg)
            {
                float target = Mathf.Abs(p.Move.Y - upperOff) < Mathf.Abs(p.Move.Y - lowerOff) ? lowerOff : upperOff;
                p.Playing = new List<ElementMove> { new(false, 0f, travel, p.Move.X, target, p.Move.Z) };
                p.Clock = 0f; p.Step = 0; p.FromMove = p.Move; p.FromTurn = p.Turn;
                GD.Print($"[lift] {element} animation {animation}: travels {travel:0} s from {p.Move.Y:0.#} to {target:0.#} (floors {lowerY:0.#} / {upperY:0.#}; doors open: lower {lowerOpen}, upper {upperOpen})");
                continue;
            }
            // At rest, an open door says which floor the platform is at: placed on arrival, and corrected
            // whenever a door opens on the other floor (we arrived mid-leg, or missed a leg).
            float? at = upperOpen ? upperOff : lowerOpen ? lowerOff : first ? 0f : null;
            if (p.Playing is null && at is { } y && Mathf.Abs(p.Move.Y - y) > 0.01f)
            {
                GD.Print($"[lift] {element} {(first ? "placed" : "corrected")} at {y:0.#} (floors {lowerY:0.#} / {upperY:0.#}{(upperOpen ? ", upper door open" : lowerOpen ? ", lower door open" : "")})");
                p.Move.Y = y;
                Place(p);
            }
            else if (first) GD.Print($"[lift] {element} placed at rest (floors {lowerY:0.#} / {upperY:0.#})");
        }
    }

    /// Run one of an element's schedulers on all its parts; false when the element has no such scheduler.
    public bool Play(string element, string scheduler, bool snap = false)
    {
        if (!_schedulers.TryGetValue(element, out var byName) || !byName.TryGetValue(scheduler, out var moves)) return false;
        foreach (var p in _parts[element])
        {
            p.Playing = moves; p.Clock = 0f; p.Step = 0; p.FromMove = p.Move; p.FromTurn = p.Turn;
            if (snap) Advance(p, float.MaxValue / 4);
        }
        return true;
    }

    public override void _Process(double delta)
    {
        foreach (var list in _parts.Values)
            foreach (var p in list)
                if (p.Playing is not null) Advance(p, (float)delta);
    }

    /// Steps run in order: each eases linearly from where the part was when it began to its target.
    private void Advance(Part p, float dt)
    {
        p.Clock += dt;
        var moves = p.Playing!;
        while (p.Step < moves.Count)
        {
            var m = moves[p.Step];
            var target = new Vector3(m.X, m.Y, m.Z);
            float t = m.Duration <= 0f ? 1f : Mathf.Clamp((p.Clock - m.Start) / m.Duration, 0f, 1f);
            if (p.Clock < m.Start) break;
            if (m.Rotate) p.Turn = p.FromTurn.Lerp(target, t); else p.Move = p.FromMove.Lerp(target, t);
            if (t < 1f) break;
            p.Step++;
            p.FromMove = p.Move; p.FromTurn = p.Turn;
        }
        if (p.Step >= moves.Count) p.Playing = null;
        Place(p);
    }

    /// The part's transform: the instance's own (translate, rotate X then Y then Z, scale) with the offsets
    /// added, then the zone's flip (x and y negated, as ZoneLoader bakes the scenery). A turn about an FFXI axis
    /// is the same angle about the flipped axis, so the offsets go in before the flip.
    private static void Place(Part p)
    {
        var i = p.Inst;
        var rot = Basis.FromEuler(new Vector3(i.RotX, i.RotY, i.RotZ) + p.Turn, EulerOrder.Xyz);
        var xf = new Transform3D(rot * Basis.Identity.Scaled(new Vector3(i.ScaleX, i.ScaleY, i.ScaleZ)),
                                 new Vector3(i.PosX, i.PosY, i.PosZ) + p.Move);
        var flip = new Transform3D(Basis.Identity.Scaled(new Vector3(-1, -1, 1)), Vector3.Zero);
        p.Node.Transform = flip * xf;
    }
}
