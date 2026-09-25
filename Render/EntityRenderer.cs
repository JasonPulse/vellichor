using System.Collections.Generic;
using Godot;
using XiHeadless.Game;

namespace Vellichor.Render;

/// <summary>
/// Renders live entities from a <see cref="WorldState"/>. Each entity shows its real animated FFXI model
/// when its look resolves (via <see cref="EntityModelCache"/>), else a colored capsule placeholder; both
/// carry a billboard nameplate colored by allegiance. Idle/walk clips are chosen from per-frame movement.
/// Positions use the same FFXI(Y-down)->Godot(Y-up) flip as the zone: Godot = (-X, YSign*Y, Z).
/// </summary>
public partial class EntityRenderer : Node3D
{
    private sealed class EntNode
    {
        public Node3D Root = null!;
        public Label3D Tag = null!;
        public MeshInstance3D? Capsule;
        public Node3D? ModelNode;
        public Skeleton3D? Skel;
        public AnimationDriver? Driver;
        public CharacterModel? Model;
        public string? Clip;          // current base (lower-body) clip
        public string? Overlay;       // current overlay (upper-body) clip, if any
        public double ActionEndMs;    // while >now, a one-shot action motion is playing; don't override with locomotion
        public bool ModelTried;       // resolution attempted for the current (Known) look
        public Vector3 LastPos;
        public double StillFor;       // seconds since last significant move (for idle/walk hysteresis)
        public bool Fresh = true;     // first update: place exactly rather than sliding in from the origin
        public float Phase;           // per-entity clip phase, so a crowd does not breathe in lockstep
        public MeshInstance3D? HpFill; // thin billboarded HP bar under the nameplate (shown when damaged)
    }

    // Shared billboard material for the HP-bar fill (vertex-colored per entity via instance modulate is not
    // available on a plain quad, so we tint the material per update — cheap, one quad per entity).
    private static QuadMesh HpQuad() => new() { Size = new Vector2(1.0f, 0.12f) };

    private readonly Dictionary<uint, EntNode> _nodes = new();

    /// Resolves+decodes models for entity looks (capsule fallback when null). Set by Main after zone load.
    public EntityModelCache? Models { get; set; }

    public int Rendered => _nodes.Count;

    public static readonly float YSign =
        System.Environment.GetEnvironmentVariable("VELLICHOR_ENT_YSIGN") == "1" ? 1f : -1f;

    private static Color ColorFor(Entity e) => e.Allegiance switch
    {
        0 => new Color(0.85f, 0.25f, 0.20f), // mob (red)
        1 => new Color(0.30f, 0.70f, 1.00f), // player (cyan)
        >= 2 and <= 4 => new Color(0.35f, 0.85f, 0.40f), // town NPC (green)
        _ => new Color(0.95f, 0.65f, 0.15f), // beastmen / other (orange)
    };

    private Entity[] _lastEnts = System.Array.Empty<Entity>();
    private MeshInstance3D? _targetRing;

    private MeshInstance3D TargetRing()
    {
        if (_targetRing is null)
        {
            _targetRing = new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = 0.55f, OuterRadius = 0.7f, RingSegments = 24 },
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(1f, 0.85f, 0.2f),
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                },
                Rotation = new Vector3(Mathf.Pi / 2, 0, 0),
                Visible = false,
            };
            AddChild(_targetRing);
        }
        return _targetRing;
    }

    public void Update(WorldState ws) => Update(ws, 1.0 / 60.0);

    public void Update(WorldState ws, double delta)
    {
        Entity[] ents = _lastEnts;
        try { ents = System.Linq.Enumerable.ToArray(ws.Entities.Values); _lastEnts = ents; }
        catch { /* raced with the receive thread — reuse last good snapshot this frame */ }

        var cam = GetViewport()?.GetCamera3D();
        var seen = new HashSet<uint>();
        foreach (var e in ents)
        {
            if (!string.IsNullOrEmpty(ws.MyName) && e.Name == ws.MyName) continue; // Main renders self
            seen.Add(e.Id);
            var pos = new Vector3(-e.X, YSign * e.Y, e.Z);
            if (!_nodes.TryGetValue(e.Id, out var n))
            {
                n = new EntNode { Root = new Node3D(), LastPos = pos };
                n.Tag = new Label3D
                {
                    Text = e.Name,
                    Position = new Vector3(0, 2.4f, 0),
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    FontSize = 48,
                    NoDepthTest = true,
                    Modulate = ColorFor(e),
                };
                n.Root.AddChild(n.Tag);
                // Derived from the entity id so it is stable across respawns and does not need a random
                // source; the multiply-and-fold keeps neighbouring ids from landing on the same phase.
                n.Phase = ((e.Id * 2654435761u) % 997u) / 997f;
                AddChild(n.Root);
                _nodes[e.Id] = n;
            }

            EnsureVisual(n, e);

            // Move + face the SERVER heading (a real 0-255 byte); drive idle/walk from movement.
            // (Deriving facing from the movement delta only turned entities while walking, snapped to input
            //  directions, and was axis-flipped — the server heading is authoritative and always valid.)
            // Server position updates arrive at a couple of hertz, so assigning them directly makes every
            // NPC teleport between stops. Chase the last reported position instead: the walk clip then lines
            // up with real motion, which is what makes a patrolling mob read as walking a path. A large jump
            // (a spawn, a warp, a zone line) is applied instantly rather than slid across the map.
            float gap = n.Root.Position.DistanceTo(pos);
            if (n.Fresh || gap > 12f) { n.Root.Position = pos; n.Fresh = false; }
            else n.Root.Position = n.Root.Position.Lerp(pos, Mathf.Clamp((float)delta * 9f, 0f, 1f));
            // "Moving" is judged from the SERVER deltas, not from our own smoothing, or the chase itself
            // would read as movement for a frame after the target stops.
            float reported = n.LastPos.DistanceTo(pos);
            n.StillFor = reported > 0.02f ? 0 : n.StillFor + delta;
            // Turn toward the server heading rather than snapping, for the same reason.
            float wantYaw = HeadingToYaw(e.Rotation);
            n.Root.Rotation = new Vector3(0, Mathf.LerpAngle(n.Root.Rotation.Y, wantYaw, Mathf.Clamp((float)delta * 10f, 0f, 1f)), 0);
            n.LastPos = pos;
            n.Tag.Text = string.IsNullOrEmpty(e.Name) ? $"#{e.Index:X4}" : e.Name;
            UpdateHpBar(n, e, ws.CurrentTargetId == e.Id);

            // Fade distant nameplates so a crowded town stays readable (full <=25y, gone by ~55y);
            // the current target always stays fully visible.
            var tc = ColorFor(e);
            if (cam is not null && ws.CurrentTargetId != e.Id)
                tc.A = Mathf.Clamp(1f - (cam.GlobalPosition.DistanceTo(pos) - 25f) / 30f, 0f, 1f);
            n.Tag.Modulate = tc;
            n.Tag.Visible = tc.A > 0.02f;

            if (n.Driver is not null && n.Model is not null && n.Skel is not null
                && Time.GetTicksMsec() >= n.ActionEndMs)   // don't stomp a one-shot action motion mid-play
            {
                bool walking = n.StillFor < 0.45; // hysteresis: stay "walking" across gaps between server pos updates
                // A corpse holds the death pose and does not idle or run. HP% 0 with a known type is the
                // signal; unknown-type entities have not reported HP yet, so they are left alone.
                bool dead = e.Hpp == 0 && e.TypeKnown;
                // Normal movement is running (walk is a slow toggle we don't expose), so prefer the run clip.
                string? want = dead ? n.Model.FindClip("ded", "dbm", "idl")
                             : walking ? n.Model.FindClip("run", "mov", "wlk") : n.Model.FindClip("idl", "dw0", "brth");
                want ??= n.Model.FindClip(""); // any clip as a last resort
                if (want is not null) SetMotion(n, want, loop: true);
            }
        }

        // Age out.
        var gone = new List<uint>();
        foreach (var id in _nodes.Keys) if (!seen.Contains(id)) gone.Add(id);
        foreach (var id in gone) { _nodes[id].Root.QueueFree(); _nodes.Remove(id); }

        SpawnCombatFx(ws);

        var ring = TargetRing();
        if (ws.CurrentTargetId != 0 && _nodes.TryGetValue(ws.CurrentTargetId, out var tn))
        {
            ring.Position = tn.Root.Position + new Vector3(0, 0.06f, 0);
            ring.Visible = true;
        }
        else ring.Visible = false;
    }

    /// FFXI heading byte (0-255 over a full circle) -> Godot Y yaw. The offset/sign folds in FFXI's heading
    /// convention, our (-X) coordinate flip, and the quarter turn the FFXI skeleton's root bone carries in
    /// every clip (idle and locomotion alike, which is why the body used to run forward while facing left).
    /// One knob for the player and every entity, since both go through this. Verified by VELLICHOR_WALKTEST,
    /// which walks all four directions and checks the rendered forward vector against the travel vector.
    // Pi, not Pi/2. The player's heading used to be computed with a plain atan2 that sat a quarter turn
    // away from the server's worldAngle(), and this knob was tuned to cancel that. Entities never went
    // through that formula (their rotation byte comes straight off the wire), so they were rendered a
    // quarter turn out the whole time. With the player on the server's own formula, one value is right
    // for both.
    public const float HeadingOffset = 0f;
    public static float HeadingToYaw(byte rot) => -(rot / 256f * Mathf.Tau) + HeadingOffset;

    /// Show a small HP bar under an entity's nameplate when it's damaged (Hpp 1..99) or is the current
    /// target; hide it otherwise. Fill width = Hpp%, color green->red. One billboarded quad per entity.
    private void UpdateHpBar(EntNode n, Entity e, bool isTarget)
    {
        bool show = e.Hpp is > 0 and < 100 || (isTarget && e.Hpp > 0);
        if (!show) { if (n.HpFill is not null) n.HpFill.Visible = false; return; }
        if (n.HpFill is null)
        {
            n.HpFill = new MeshInstance3D
            {
                Mesh = HpQuad(),
                Position = new Vector3(0, 2.05f, 0),
                MaterialOverride = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                    NoDepthTest = true,
                },
            };
            n.Root.AddChild(n.HpFill);
        }
        float f = e.Hpp / 100f;
        n.HpFill.Visible = true;
        n.HpFill.Scale = new Vector3(f, 1, 1); // centered shrink (billboarded; entity rotation makes an x-offset drift)
        ((StandardMaterial3D)n.HpFill.MaterialOverride).AlbedoColor =
            new Color(Mathf.Lerp(0.9f, 0.2f, f), Mathf.Lerp(0.15f, 0.85f, f), 0.2f); // red(low)->green(high)
    }

    /// Play a motion on an entity as a FULL-BODY lower+upper pair. FFXI splits each motion into a lower-body
    /// ("...0") and upper-body ("...1") clip; playing only one animates half the body. This sets the lower
    /// half as the base and overlays the upper half so the whole body moves. Locomotion (idl/wlk/run) has no
    /// upper sibling, so this behaves exactly as before for those. Returns the motion length in seconds.
    private float SetMotion(EntNode n, string baseWant, bool loop)
    {
        if (n.Driver is null || n.Skel is null || n.Model is null) return 0f;
        var (lo, up) = n.Model.MotionHalves(baseWant);
        string bc = lo ?? baseWant;
        string? oc = up is not null && up != bc ? up : null;
        if (bc == n.Clip && oc == n.Overlay) return 0f;   // already playing this pair
        if (n.Model.Clip(bc) is not { } cb) return 0f;
        n.Driver.Setup(n.Skel, cb.tracks, cb.frames, cb.fps);
        float dur = cb.fps > 0.01f ? cb.frames / cb.fps : 0f;
        if (oc is not null && n.Model.Clip(oc) is { } cu)
        {
            n.Driver.SetOverlay(cu.tracks, cu.frames, cu.fps);
            if (cu.fps > 0.01f) dur = Mathf.Max(dur, cu.frames / cu.fps);
        }
        else n.Driver.ClearOverlay();
        n.Driver.Loop = loop;
        // Start a looping clip at a per-entity offset. Without this every idle in a crowded town breathes on
        // the same frame, which is the single most artificial-looking thing about a group of NPCs.
        if (loop && dur > 0.01f) n.Driver.Seek(n.Phase * dur);
        n.Clip = bc; n.Overlay = oc;
        return dur;
    }

    /// Play a one-shot full-body action motion (weaponskill/spell/ability/hit-reaction) on an entity, then
    /// automatically revert to locomotion when it finishes. <paramref name="motion"/> is a clip name/prefix
    /// (e.g. "rx" hit-reaction, "mb" cast); combat code calls this when the server reports an action.
    public void PlayAction(uint id, string motion, double holdMs = 0)
    {
        if (!_nodes.TryGetValue(id, out var n) || n.Model is null || n.Skel is null || n.Driver is null) return;
        if (n.Model.FindClip(motion) is not { } m) return;
        n.Clip = null; n.Overlay = null;                 // force SetMotion to (re)apply even if same as current
        float dur = SetMotion(n, m, loop: false);
        n.ActionEndMs = Time.GetTicksMsec() + (holdMs > 0 ? holdMs : System.Math.Max(300.0, dur * 1000.0));
    }

    // Melee rounds alternate between the swing variants the battle DAT provides (at00, at10, at20, ...) so
    // repeated hits do not look like one frame stuck on repeat.
    private readonly Dictionary<uint, int> _swingVariant = new();

    private string AttackClip(uint id)
    {
        _swingVariant.TryGetValue(id, out int v);
        _swingVariant[id] = v + 1;
        if (!_nodes.TryGetValue(id, out var n) || n.Model is null) return "at0";
        // Probe which variants this model actually has rather than assuming three.
        int have = 0;
        while (have < 5 && n.Model.FindClip($"at{have}") is not null) have++;
        return have == 0 ? "at0" : $"at{v % have}";
    }

    /// The rendered position of an entity node, for verification harnesses. Null if it has no node.
    public Vector3? PositionOf(uint id) => _nodes.TryGetValue(id, out var n) ? n.Root.Position : null;

    /// The clip an entity node is currently playing, for verification harnesses.
    public string? ClipOf(uint id) => _nodes.TryGetValue(id, out var n) ? n.Clip : null;

    private long _lastFxSeq;

    /// Spawn floating damage/heal numbers for combat events newer than the last we showed, positioned over
    /// the target entity. Damage = white, heal = green. Self-targeted events (no entity node here) are skipped.
    private void SpawnCombatFx(WorldState ws)
    {
        XiHeadless.Game.WorldState.CombatFxEvent[] fx;
        try { fx = System.Linq.Enumerable.ToArray(ws.CombatFx); } catch { return; }
        foreach (var e in fx)
        {
            if (e.Seq <= _lastFxSeq) continue;
            _lastFxSeq = e.Seq;
            if (!_nodes.TryGetValue(e.Target, out var tn)) continue;
            var col = e.Kind == 1 ? new Color(0.4f, 1f, 0.5f) : new Color(1f, 0.95f, 0.9f);
            string txt = e.Kind == 2 ? "miss" : (e.Kind == 1 ? "+" : "") + e.Amount;
            FloatingText.Spawn(this, tn.Root.Position + new Vector3(0, 2.2f, 0), txt, col);
            // A landed hit (damage, not a heal or a miss) makes the target flinch — a full-body "rx" reaction
            // over its locomotion, auto-reverting when done. First live use of the lower+upper motion pairing.
            if (e.Kind == 0 && e.Amount > 0) PlayAction(e.Target, "rx");
            // And the attacker swings. The battle-stance DAT merged into every PC model supplies at00/at01
            // (attack swing, lower + upper) and btl0/btl1 (combat stance); a weaponskill uses the same swing
            // until the per-weaponskill motion DATs are wired, and magic keeps its existing "mb" cast motion.
            if (e.Actor != 0 && e.Actor != e.Target)
                PlayAction(e.Actor, e.Category == 4 ? "mb" : AttackClip(e.Actor));
            // Impact effect on the target, coloured by the spell's real element (cmd_arg off the action
            // packet). A heal reads green regardless of element, a physical hit reads as a pale spark.
            Color tint = e.Kind == 1 ? new Color(0.45f, 1f, 0.55f)
                       : e.Category == 4 && Vellichor.UI.Menus.GameData.SpellElement.TryGetValue((int)e.ActionId, out var el)
                            ? EffectFx.ElementColor(el)
                            : EffectFx.ElementColor(0);
            float scale = e.Category == 4 ? 1.3f : e.Category == 3 ? 1.6f : 0.9f;   // magic, weaponskill, swing
            EffectFx.Burst(this, tn.Root.Position + new Vector3(0, 1.1f, 0), tint, scale,
                           e.Category == 3 ? 140 : 90);
        }
    }

    /// Ensure the entity has the best visual it can: a real animated model if its look resolves, else a
    /// capsule. Upgrades capsule -> model once the look arrives (entities often spawn before UPDATE_LOOK).
    private void EnsureVisual(EntNode n, Entity e)
    {
        if (n.ModelNode is not null) return;               // already has a model
        bool canTry = e.Look.Known || (Models?.HasForce ?? false);

        if (Models is not null && canTry && !n.ModelTried)
        {
            n.ModelTried = true;
            var model = Models.Get(e.Look, e.Name);
            if (model is not null)
            {
                var (root, skel, _) = model.BuildInstance();
                n.ModelNode = root;
                n.Model = model;
                n.Skel = skel;
                n.Root.AddChild(root);
                if (model.FindClip("") is not null)
                {
                    var driver = new AnimationDriver();
                    n.Root.AddChild(driver);
                    n.Driver = driver;
                    n.Clip = null; // forces clip setup on first Update pass
                }
                if (n.Capsule is not null) { n.Capsule.QueueFree(); n.Capsule = null; }
                return;
            }
        }

        if (n.Capsule is null)
        {
            n.Capsule = new MeshInstance3D
            {
                Mesh = new CapsuleMesh { Radius = 0.4f, Height = 2.0f },
                Position = new Vector3(0, 1f, 0),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = ColorFor(e) },
            };
            n.Root.AddChild(n.Capsule);
        }
    }
}
