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
        public EntityLook BuiltLook;  // the look the model was built from
        public Vector3 LastPos;
        public double SinceUpdate;    // seconds since the server last moved it
        public float SegSpeed;        // yalms per second to cover the current gap at the pace updates arrive
        public double StillFor = 1;   // seconds since last significant move (for idle/walk hysteresis); a new
                                      // entity starts standing, or it ran in place for 0.45 s on every spawn
        public bool Fresh = true;     // first update: place exactly rather than sliding in from the origin
        public float Phase;           // per-entity clip phase, so a crowd does not breathe in lockstep
        public MeshInstance3D? HpFill; // thin billboarded HP bar under the nameplate (shown when damaged)
        public MeshInstance3D? Blob;           // the game's round shadow under the feet
        public bool WeaponsDrawn;              // which weapon set the model shows (CharacterModel.SetWeaponsDrawn)
        public string? RestMotion;             // an event's resting motion in place of the idle (EventVm.IdleMotions)
        public TintTrack Tint = new();         // colour from effect timelines (EffectData.Tints)
        public ShipDriver? Ship;               // a port ship's hull and flight (look type 4)
        public bool ShipTried;
        public uint ShipStart;                 // the phase start the ship was last run from
    }

    // Shared billboard material for the HP-bar fill (vertex-colored per entity via instance modulate is not
    // available on a plain quad, so we tint the material per update — cheap, one quad per entity).
    private static QuadMesh HpQuad() => new() { Size = new Vector2(1.0f, 0.12f) };

    private readonly Dictionary<uint, EntNode> _nodes = new();

    /// Resolves+decodes models for entity looks (capsule fallback when null). Set by Main after zone load.
    public EntityModelCache? Models { get; set; }
    /// An action's decoded effect DAT (by 0x028 category, id and the actor's race: 4 a spell, 6 a job
    /// ability, 3 a weapon skill, which is per race), or null when unknown (Main supplies it; it owns the DAT
    /// archive and the decode cache).
    public System.Func<int, int, int, Vellichor.Dat.EffectData?>? ActionData { get; set; }
    /// Plays a weapon skill's own motions on the player (Main draws the player): merges the DAT's clips into
    /// the player's model and plays its timeline's motions.
    public System.Action<Vellichor.Dat.EffectData>? PlayerMotions { get; set; }
    /// Our own scheduler motions: merge a DAT's clips into our model, and play one with a hold (Main.PlayerAction).
    public System.Action<byte[]>? PlayerClips { get; set; }
    public System.Action<string, double>? PlayerMotion { get; set; }
    public System.Action? PlayerReleaseHold { get; set; }
    /// The loaded zone's own effects (its DAT decoded once), for map schedulers.
    public System.Func<Vellichor.Dat.EffectData?>? ZoneEffects { get; set; }

    /// The action's effect, played once, or null.
    private Node3D? ActionEffect(int category, int id, int race)
        => ActionData?.Invoke(category, id, race) is { } d ? EffectPlayer.PlayOnce(d) : null;
    /// The player's transform (drawn by Main, not here), for weapon skills they perform.
    public System.Func<Transform3D?>? PlayerTransform { get; set; }
    /// Whether a combat message prints its number (Main supplies it from the battle message table).
    public System.Func<int, bool>? MessageShowsAmount { get; set; }
    /// Where the player stands (the player is drawn by Main, not here), for spells cast on them.
    public System.Func<Vector3?>? PlayerPosition { get; set; }
    /// The floor under (x, z) near height y, or null: moving characters ride it between server positions.
    public System.Func<float, float, float, float?>? GroundNear { get; set; }
    /// A lift element's two stops from the zone's 0x36 record (FFXI heights), or null when it has none.
    public System.Func<string, (float Floor0, float Floor1)?>? LiftStops { get; set; }

    public int Rendered => _nodes.Count;

    public static readonly float YSign =
        System.Environment.GetEnvironmentVariable("VELLICHOR_ENT_YSIGN") == "1" ? 1f : -1f;

    /// The one colour for what an entity is, used by nameplates, the radar and the map. Allegiance alone
    /// cannot tell an NPC from a monster (both are 0), so monsters are IsMob (the server's combatant flag)
    /// and every other non-player is an NPC.
    public static Color ColorFor(Entity e) =>
        e.Allegiance == 1 ? new Color(0.30f, 0.70f, 1.00f)            // player (cyan)
        : e.Allegiance is 5 or 6 ? new Color(0.95f, 0.65f, 0.15f)      // beastmen (orange)
        : e.IsMob ? new Color(0.85f, 0.25f, 0.20f)                     // monster (red)
        : new Color(0.35f, 0.85f, 0.40f);                              // NPC (green)

    private Entity[] _lastEnts = System.Array.Empty<Entity>();
    private readonly System.Collections.Generic.HashSet<uint> _noLookReported = new();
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
                // No rotation: Godot's TorusMesh already lies in the XZ plane with its hole facing up,
                // which is a ring on the ground. The quarter turn that used to be here stood it on edge,
                // so half of it sank into the floor and the other half rose through the target.
                Visible = false,
            };
            AddChild(_targetRing);
        }
        return _targetRing;
    }

    public void Update(WorldState ws) => Update(ws, 1.0 / 60.0);

    /// Which character models draw. Retail's "Character Models Displayed": with graphics.character_models
    /// above 0, only the nearest that many players draw their model. And the character draw distance: with
    /// graphics.character_distance above 0, no character farther than that many yalms draws its model. The
    /// current target always draws, and the rest keep their nameplate. 0 is no limit for both.
    private void CapPlayerModels(WorldState ws, Entity[] ents)
    {
        int cap = Vellichor.Controls.ClientSettings.GetInt("graphics.character_models", 0);
        int reach = Vellichor.Controls.ClientSettings.GetInt("graphics.character_distance", 0);
        var pcs = new List<(Entity e, EntNode n, float d)>();
        foreach (var e in ents)
            if (_nodes.TryGetValue(e.Id, out var n))
                pcs.Add((e, n, new Vector3(e.X - ws.X, e.Y - ws.Y, e.Z - ws.Z).LengthSquared()));
        pcs.Sort((a, b) => a.d.CompareTo(b.d));
        int pcRank = 0;
        foreach (var (e, n, d) in pcs)
        {
            bool show = (cap <= 0 || !e.IsPc || pcRank < cap) && (reach <= 0 || d <= (float)reach * reach);
            if (e.IsPc) pcRank++;
            show |= e.Id == ws.CurrentTargetId;
            if (n.ModelNode is { } m) m.Visible = show;
            if (n.Capsule is { } c) c.Visible = show && n.ModelNode is null;
        }
    }

    public void Update(WorldState ws, double delta)
    {
        _tintClock += delta;
        Entity[] ents = _lastEnts;
        try { ents = System.Linq.Enumerable.ToArray(ws.Entities.Values); _lastEnts = ents; }
        catch { /* raced with the receive thread — reuse last good snapshot this frame */ }

        var cam = GetViewport()?.GetCamera3D();
        var seen = new HashSet<uint>();
        bool blobs = BlobShadow.Wanted();
        foreach (var e in ents)
        {
            if (!string.IsNullOrEmpty(ws.MyName) && e.Name == ws.MyName) continue; // Main renders self
            seen.Add(e.Id);
            var pos = new Vector3(-e.X, YSign * e.Y, e.Z);
            if (!_nodes.TryGetValue(e.Id, out var n))
            {
                n = new EntNode { Root = new Node3D { Name = $"{e.Name}#{e.Id:X}".Replace('/', ' ').Replace(':', ' ') }, LastPos = pos };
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
                n.Blob = BlobShadow.Make();
                n.Root.AddChild(n.Blob);
                // Derived from the entity id so it is stable across respawns and does not need a random
                // source; the multiply-and-fold keeps neighbouring ids from landing on the same phase.
                n.Phase = ((e.Id * 2654435761u) % 997u) / 997f;
                AddChild(n.Root);
                _nodes[e.Id] = n;
            }

            EnsureVisual(ws, n, e);
            TickTint(n, delta);
            // Weapons come out while engaged (the server's animation byte 1) and go back after.
            bool drawWeapons = e.Animation == 1;
            if (n.ModelNode is not null && drawWeapons != n.WeaponsDrawn)
            {
                n.WeaponsDrawn = drawWeapons;
                CharacterModel.SetWeaponsDrawn(n.ModelNode, drawWeapons);
                PlayAction(e.Id, drawWeapons ? "in" : "ot");   // draw or sheathe; monsters carry neither and skip it
            }
            // A scheduler made it vanish ("kesu", 0x038) until one makes it appear again ("deru").
            // A server-hidden entity (HideFlag / SleepFlag: a cutscene-only helper) is drawn only while an event runs,
            // since that is the event it exists for.
            n.Root.Visible = !ws.HiddenEntities.ContainsKey(e.Id) && (!e.ServerHidden || ws.EventActive);
            if (n.Blob is not null) n.Blob.Visible = blobs;

            // Move + face the SERVER heading (a real 0-255 byte); drive idle/walk from movement.
            // (Deriving facing from the movement delta only turned entities while walking, snapped to input
            //  directions, and was axis-flipped — the server heading is authoritative and always valid.)
            // Server position updates arrive at a couple of hertz, so assigning them directly makes every
            // NPC teleport between stops. Chase the last reported position instead: the walk clip then lines
            // up with real motion, which is what makes a patrolling mob read as walking a path. A large jump
            // (a spawn, a warp, a zone line) is applied instantly rather than slid across the map.
            // The chase runs at a constant speed per update: the gap to the new position covered over the time
            // the last update took to arrive. An exponential chase surged after each packet and crawled
            // before the next (a frame capture measured monsters' speed varying about 100% frame to frame).
            // The speed is the server's own step over the time it took (two updates landing close together
            // must not fling it across the gap), and a body that has fallen behind catches up within a second.
            float gap = n.Root.Position.DistanceTo(pos);
            n.SinceUpdate += delta;
            float step = n.LastPos.DistanceTo(pos);
            if (step > 1e-3f)
            {
                n.SegSpeed = step / (float)System.Math.Clamp(n.SinceUpdate, 0.1, 1.0);
                n.SinceUpdate = 0;
            }
            if (n.Fresh || gap > 12f) { n.Root.Position = pos; n.Fresh = false; }
            else
            {
                n.Root.Position = n.Root.Position.MoveToward(pos, Mathf.Max(Mathf.Max(n.SegSpeed, gap), 0.5f) * (float)delta);
                // Between two server positions the straight line cuts through any rise in the ground (Jason:
                // monsters "clip through the floor" from A to B). While it is still travelling, stand it on the
                // floor under it when there is one close to the line's height.
                if (Flat(n.Root.Position, pos) > 0.05f && GroundNear?.Invoke(n.Root.Position.X, n.Root.Position.Z, n.Root.Position.Y) is { } gy
                    && Mathf.Abs(gy - n.Root.Position.Y) < 2f)
                    n.Root.Position = n.Root.Position with { Y = gy };
            }
            // Standing, it sits on the floor when the server's height is a hair off it: positions come rounded,
            // and a Savanna Rarab at y 5.000 over ground 5.125 stood an eighth of a yalm in the grass.
            if (Flat(n.Root.Position, pos) <= 0.05f && GroundNear?.Invoke(pos.X, pos.Z, pos.Y) is { } sy
                && Mathf.Abs(sy - pos.Y) < 0.5f)
                n.Root.Position = n.Root.Position with { Y = sy };
            // "Moving" is judged from the SERVER deltas, not from our own smoothing, or the chase itself
            // would read as movement for a frame after the target stops.
            float reported = n.LastPos.DistanceTo(pos);
            n.StillFor = reported > 0.02f ? 0 : n.StillFor + delta;
            // Turn toward the server heading rather than snapping, for the same reason.
            float wantYaw = HeadingToYaw(e.Rotation);
            // An event turned it toward someone (EventVm.LookAts): it holds that facing until the event ends, then
            // eases back to the server's heading. The yaw is the one a heading byte gives, atan2(dz, dx) in FFXI.
            if (ws.EventActive && _faceTargets.TryGetValue(e.Id, out var faceAt)
                && (faceAt == ws.MyId ? (ws.X, ws.Z) : ws.Entities.TryGetValue(faceAt, out var fe) ? (fe.X, fe.Z) : ((float, float)?)null) is var (fx, fz))
                wantYaw = Mathf.Atan2(fz - e.Z, fx - e.X);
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
            string kind = ws.PartyMembers.ContainsKey(e.Id) ? "party" : e.IsPc ? "others" : e.IsNpc ? "npcs" : "monsters";
            n.Tag.Visible = tc.A > 0.02f && !e.NameHidden && !e.ServerHidden && (NameShown(kind) || ws.CurrentTargetId == e.Id);

            if (n.Driver is not null && n.Model is not null && n.Skel is not null
                && Time.GetTicksMsec() >= n.ActionEndMs)   // don't stomp a one-shot action motion mid-play
            {
                // Walking while updates keep coming (hysteresis across the gaps between them) or while the body is
                // still covering ground toward the last one, or it glides in the idle pose.
                bool walking = n.StillFor < 0.45 || Flat(n.Root.Position, pos) > 0.05f;
                // A corpse holds the death pose and does not idle or run. HP% 0 with a known type is the
                // signal; unknown-type entities have not reported HP yet, so they are left alone.
                bool dead = e.Hpp == 0 && e.TypeKnown;
                // Normal movement is running (walk is a slow toggle we don't expose), so prefer the run clip.
                // Seated, by the server's animation byte: 33 resting, 47 sitting, 63 to 83 a chair.
                bool seated = !walking && e.Animation is 33 or 47 or (>= 63 and <= 83);
                // Synthesizing (44): the crystal effect's scheduler plays ri0? on the crafter, held like a death.
                bool synth = !walking && e.Animation == 44;
                string? want = dead ? n.Model.FindClip("ded", "dbm", "idl")
                             : synth ? n.Model.FindClip("ri0", "idl")
                             : walking ? n.Model.FindClip("run", "mov", "wlk")
                             : seated ? (e.Animation is >= 63 and <= 83 ? n.Model.FindClip("ce0", "si1", "si", "idl") : n.Model.FindClip("si1", "si", "idl"))
                             // Engaged (animation byte 1): the combat stance, as the player shows.
                             : e.Animation == 1 ? n.Model.FindClip("btl", "idl", "dw0")
                             : n.RestMotion is { } rest && n.Model.FindClip(rest) is { } restClip ? restClip
                             : n.Model.FindClip("idl", "dw0", "brth");
                want ??= n.Model.FindClip(""); // any clip as a last resort
                // A corpse plays its death once and HOLDS the last frame. Looping it replayed the death
                // over and over (Jason counted four) instead of leaving a body on the ground.
                if (want is not null) SetMotion(n, want, loop: !dead && !synth);
            }
        }

        // Age out.
        var gone = new List<uint>();
        foreach (var id in _nodes.Keys) if (!seen.Contains(id)) gone.Add(id);
        foreach (var id in gone) { _nodes[id].Root.QueueFree(); _nodes.Remove(id); }

        SpawnCombatFx(ws);
        RunSchedulers(ws);
        RunMagicSchedulers(ws);
        if (!ws.EventActive && _faceTargets.Count > 0) _faceTargets.Clear();   // facings last one event
        CapPlayerModels(ws, ents);
        // Someone else's emote plays its motion on them (ours is played on the player model by Main).
        if (ws.EmoteSerial != _emoteSeen)
        {
            _emoteSeen = ws.EmoteSerial;
            var (caster, _, emote, _) = ws.LastEmote;
            if (caster != ws.MyId && Vellichor.UI.Menus.GameData.EmoteClipFor(emote, ws.LastEmoteParam) is { } clip) PlayAction(caster, clip);
        }

        // ui.target_cursor: 0 hides the ring under the target, 1 draws it.
        var ring = TargetRing();
        if (Vellichor.Controls.ClientSettings.GetInt("ui.target_cursor", 1) != 0
            && ws.CurrentTargetId != 0 && _nodes.TryGetValue(ws.CurrentTargetId, out var tn))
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
        // ui.hp_bar_display: 0 never, 1 when damaged or targeted (retail), 2 always on a living entity.
        int mode = Vellichor.Controls.ClientSettings.GetInt("ui.hp_bar_display", 1);
        bool show = mode != 0 && !e.NameHidden && !e.ServerHidden && (e.Hpp is > 0 and < 100 || (isTarget && e.Hpp > 0) || (mode >= 2 && e.Hpp > 0));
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
        // A one-shot (swing, death, emote) starts at its first frame; looping locomotion keeps its clock.
        n.Driver.Setup(n.Skel, cb.tracks, cb.frames, cb.fps, resetClock: !loop);
        n.Driver.Label = oc is null ? bc : $"{bc}+{oc}";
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

    /// The schedulers the server runs on entities by name (0x038, 0x039): each is a 0x07 chunk in the entity's
    /// own DAT (EffectDecoder.Scheduled), whose generators play once where the entity stands and whose motions
    /// play on it in order. Each motion holds its final frame until the next, and the last holds unless it is
    /// an idle, so a chest that lifts its lid stays open rather than snapping shut when the one-shot ends. Names with nothing to play here
    /// ("kesu" and "deru" only hide and show) are logged once each.
    private void RunSchedulers(WorldState ws)
    {
        while (ws.SchedulerRuns.TryDequeue(out var run))
        {
            // We have no node here (Main draws us), so our own runs resolve against our look and play through
            // PlayerTransform and PlayerMotions, as a weapon skill's do.
            bool self = run.Caster == ws.MyId;
            EntNode? n = null;
            Entity? e = null;
            if (!self && (!_nodes.TryGetValue(run.Caster, out n) || !ws.Entities.TryGetValue(run.Caster, out e))) continue;
            var look = self ? ws.MyLook : e!.Look;
            string whoName = self ? ws.MyName : e!.Name;
            // A map scheduler (0x039, event opcode 0x2D) is the zone's own, in the zone DAT; it plays where the entity
            // is. Any other is the entity's own DAT's, its steps reaching into the common scheduler DAT.
            var dats = new List<Vellichor.Dat.EffectData>();
            if (run.Map) { if (ZoneEffects?.Invoke() is { } z) dats.Add(z); }
            else
            {
                if (Models?.Effects(look, whoName) is { } own) dats.Add(own);
                if (Models?.CommonEffects is { } common) dats.Add(common);
            }
            if (Vellichor.Dat.EffectDecoder.Scheduled(dats, run.Name) is not { } fx)
            {
                if (_schedMissing.Add(run.Name)) GD.Print($"[sched] '{run.Name}' on {whoName}: not in {(run.Map ? "the zone's" : "its")} DAT");
                continue;
            }
            GD.Print($"[sched] '{run.Name}' on {whoName}: {fx.Timeline.Count} generator run(s), {fx.Sounds.Count} sound(s), motions {string.Join(",", fx.Motions.ConvertAll(m => $"{m.Clip}@{m.Start:0.##}s"))}");
            Transform3D? at = self ? PlayerTransform?.Invoke() : n!.Root.GlobalTransform;
            if ((fx.Timeline.Count > 0 || fx.Sounds.Count > 0) && at is { } xf && !EffectHidden(ws, run.Caster) && EffectPlayer.PlayOnce(fx) is { } node)
            {
                AddChild(node);
                node.GlobalTransform = xf;
            }
            if (!self && !run.Map && fx.Tints.Count > 0) QueueTints(n!, fx, onTarget: false);
            if (run.Map || fx.Motions.Count == 0) continue;
            if (self) PlayerClips?.Invoke(fx.Source);
            else if (n!.Model is null) continue;
            else n.Model.AddClips(fx.Source);
            uint who = run.Caster;
            // A newer scheduler on the same actor cancels the motions this one has not played yet: an item's
            // "shit" arrives half a second into its "cait", whose second motion then fired on top of the finish.
            int gen = _schedGen[who] = _schedGen.GetValueOrDefault(who) + 1;
            // When it ends, for an event waiting on it (0x53): its last motion's start plus that clip's length.
            double end = 0;
            foreach (var (clip, start) in fx.Motions)
            {
                var model = self ? null : n!.Model;
                float len = model?.FindClip(clip) is { } cn && model.Clip(cn) is { } c && c.fps > 0 ? c.frames / c.fps : 0.5f;
                end = System.Math.Max(end, start + len);
            }
            _schedBusy[(who, run.Name)] = _tintClock + end;
            for (int i = 0; i < fx.Motions.Count; i++)
            {
                var (clip, start) = fx.Motions[i];
                // Each motion holds until the next replaces it: the chest's lid motion ends 1.5 s in and its open
                // pose starts at 5.4 s, and falling back to idle between them snapped the lid shut (frame capture).
                // A hold sized to the gap ran out early, because it counts real ticks while the timers count frame
                // deltas, which Godot smooths through hitches; so every motion but a closing idle holds long.
                // A finish or interrupt ("sh..", "sp..", the server's CAST_*_STOP and _INTERRUPT names) hands the
                // character back to standing when its last motion ends; anything else (a cast's "ca..", a chest
                // opening) holds its last pose until the next one.
                bool last = i == fx.Motions.Count - 1;
                double holdMs = last && (clip.StartsWith("idl") || run.Name.StartsWith("sh") || run.Name.StartsWith("sp")) ? 0 : 60_000;
                GetTree().CreateTimer(start).Timeout += () =>
                {
                    if (_schedGen.GetValueOrDefault(who) != gen) return;
                    if (self) PlayerMotion?.Invoke(clip, holdMs); else PlayAction(who, clip, holdMs);
                };
            }
        }
    }

    private readonly HashSet<string> _schedMissing = new();
    private readonly Dictionary<uint, int> _schedGen = new();
    private readonly Dictionary<(uint, string), double> _schedBusy = new();

    /// Whether an entity is still playing a scheduler: queued and not run yet, or its motions not finished.
    public bool SchedulerBusy(WorldState ws, uint who, string name)
    {
        foreach (var q in ws.SchedulerRuns) if (q.Caster == who && q.Name == name) return true;
        return _schedBusy.TryGetValue((who, name), out var end) && _tintClock < end;
    }
    private uint _lastFinishActor;
    private long _lastFinishMs;

    /// The scheduler a finished spell runs on its caster (its DAT's op 0x3C, EffectData.CasterScheduler), or null.
    public string? CastFinish(XiHeadless.Game.WorldState.CombatFxEvent e)
        => e.Category == 4 && ActionData?.Invoke(4, (int)e.ActionId, 0) is { CasterScheduler.Length: > 0 } d ? d.CasterScheduler : null;
    private readonly Dictionary<uint, uint> _faceTargets = new();

    private double _tintClock;   // seconds since the renderer started, the clock tint steps run on

    /// Queue an effect's colour steps on a character: the ones for its target (op 0x2A) or for its user (op 0x29).
    private void QueueTints(EntNode n, Vellichor.Dat.EffectData fx, bool onTarget) => n.Tint.Queue(fx, onTarget, _tintClock);

    private void TickTint(EntNode n, double delta)
    {
        if (n.ModelNode is not null && n.Tint.Tick(_tintClock, n.ModelNode)) GD.Print($"[tint] {n.Root.Name} -> {n.Tint.Now}");
    }

    /// An event's alpha fade (EventVm.Fades): the entity keeps its colour and eases to the alpha (0x80 opaque) over the
    /// frames given, at 60 a second.
    public void FadeEntity(uint who, int alpha, int frames)
    {
        if (!_nodes.TryGetValue(who, out var n)) return;
        var now = n.Tint.Now;
        n.Tint.Queue(new Color(now.R, now.G, now.B, alpha / 128f), _tintClock, System.Math.Max(frames, 1) / 60.0);
        GD.Print($"[event] 0x{who:X} fades to alpha {alpha} over {frames} frames");
    }

    /// Our own model's tint steps (Main runs them on its model): an effect landing on us or used by us.
    public System.Action<Vellichor.Dat.EffectData, bool>? PlayerTints { get; set; }

    /// An event stopped an entity and gave it a resting motion (EventVm.IdleMotions, opcodes 0x5E and 0x6B): what it
    /// was playing for a scheduler stops (pending motions cancelled, a held pose let go), and a motion other than
    /// the plain idle ("dft0", "cry0") becomes what it rests in. "idl0", the usual case, just ends a gesture.
    public void RestEntity(WorldState ws, uint who, string motion)
    {
        _schedGen[who] = _schedGen.GetValueOrDefault(who) + 1;
        if (who == ws.MyId) { PlayerReleaseHold?.Invoke(); return; }
        if (!_nodes.TryGetValue(who, out var n)) return;
        n.ActionEndMs = 0;
        n.RestMotion = motion.StartsWith("idl") || motion.Contains('?') ? null : motion;
    }

    /// An event turned an entity to face another (EventVm.LookAts); held while the event lasts.
    public void FaceDuringEvent(uint who, uint at)
    {
        if (who == at) return;
        _faceTargets[who] = at;
        GD.Print($"[event] 0x{who:X} turns to face 0x{at:X}");
    }

    /// A port ship: its hull from the DAT its number names, run through the scheduler for the server's animation
    /// from the phase's start whenever either changes (we may arrive mid-flight). Between flights it sits where
    /// the server puts the entity, facing its heading.
    private void DriveShip(EntNode n, Entity e)
    {
        if (!n.ShipTried)
        {
            n.ShipTried = true;
            string? path = Models?.ShipPath(e.TransportId);
            if (path is not null && ShipDriver.Load(System.IO.File.ReadAllBytes(path)) is { } ship) { n.Root.AddChild(ship); n.Ship = ship; }
            GD.Print($"[ship] 0x{e.Id:X} ship {e.TransportId} -> {path ?? "no DAT"}{(n.Ship is null && path is not null ? " (no hull)" : "")}");
        }
        if (n.Ship is not { } s) return;
        if (s.Seq != e.Animation - 18 || n.ShipStart != e.TransportStart)
        {
            n.ShipStart = e.TransportStart;
            long vanaNow = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() - WorldState.VanadielEpochUnix;
            s.Run(e.Animation, e.TransportStart > 0 ? System.Math.Max(0, vanaNow - e.TransportStart) : 0, new Vector3(e.X, e.Y, e.Z));
        }
        if (!s.Flying) s.Transform = Transform3D.Identity;
        // A departed ship is gone until its next arrival: retail stops drawing it partway into the departure (the
        // server's "hide"), and the entity stays at its spot meanwhile, so a hull left there showed a ship that
        // had left five minutes before. An arrival ends on the entity and stays.
        s.Visible = s.Finished is not { } end || new Vector2(end.X - e.X, end.Z - e.Z).Length() < 30f;
    }

    /// A lift's floors are its doors' heights: the door entities (look type 2) 1.5 to 9 yalms from the platform,
    /// the lowest of them the lower floor (FFXI heights grow downward) and the highest the upper. A door
    /// reporting 8 is open. Waits until both floors are known (the doors may arrive after the platform).
    private void DriveLift(WorldState ws, Entity lift)
    {
        float lower = float.MinValue, upper = float.MaxValue;
        bool lowerOpen = false, upperOpen = false;
        foreach (var d in System.Linq.Enumerable.ToArray(ws.Entities.Values))
        {
            // A door right over the platform is a hatch in the shaft's ceiling (Metalworks _6lk, 0.1 yalms off and
            // 2 above the top floor), not a floor's door; those stand 2.8 to 8.4 yalms to the side on every lift.
            float off = new Vector2(d.X - lift.X, d.Z - lift.Z).Length();
            if (!d.Look.Known || d.Look.Type != 2 || off > 9f || off < 1.5f) continue;
            if (d.Y > lower) { lower = d.Y; lowerOpen = d.Animation == 8; }
            if (d.Y < upper) { upper = d.Y; upperOpen = d.Animation == 8; }
        }
        // The zone's lift record gives the exact stops; the doors then only say which floor is open.
        var stops = LiftStops?.Invoke(lift.Element);
        bool exact = stops is not null;
        if (stops is { } s) { lower = System.Math.Max(s.Floor0, s.Floor1); upper = System.Math.Min(s.Floor0, s.Floor1); }
        else if (lower - upper < 3f) return;
        ZoneElements.Current?.DriveLift(lift.Element, lift.Animation, lower, upper, lift.TransportTravel > 0 ? lift.TransportTravel : 8, upperOpen, lowerOpen, exact);
    }

    /// 0x03A, a script's entity:independentAnimation: the effect of a spell (type 0, whose file number is the
    /// spell id: the server's scripts pass xi.magic.spell.WARP), job ability (2), weapon skill (6) or monster
    /// skill (9), played where the target stands. The event types (4: the hearts of 250 to 252) have no table
    /// here yet and are logged once each.
    private void RunMagicSchedulers(WorldState ws)
    {
        while (ws.MagicRuns.TryDequeue(out var run))
        {
            int category = run.Type switch { 0 => 4, 2 => 6, 6 => 3, 9 => 11, _ => 0 };
            int race = run.Caster == ws.MyId ? ws.MyLook.Race : ws.Entities.TryGetValue(run.Caster, out var ce) ? ce.Look.Race : 0;
            Vector3? at = run.Target == ws.MyId ? PlayerPosition?.Invoke()
                        : _nodes.TryGetValue(run.Target, out var tn) ? tn.Root.GlobalPosition : null;
            if (category == 0 || at is not { } pos || ActionEffect(category, run.File, race) is not { } fx)
            {
                if (_schedMissing.Add($"magic {run.Type}:{run.File}")) GD.Print($"[sched] magic type {run.Type} file {run.File}: nothing to play");
                continue;
            }
            GD.Print($"[sched] magic type {run.Type} file {run.File} on 0x{run.Target:X}");
            AddChild(fx);
            fx.GlobalPosition = pos;
        }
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

    /// Horizontal distance: the floor follow moves a character's height off the server's, so "still travelling"
    /// and "walking" must not count height.
    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    /// The rendered position of an entity node, for verification harnesses. Null if it has no node.
    public Vector3? PositionOf(uint id) => _nodes.TryGetValue(id, out var n) ? n.Root.Position : null;

    /// The clip an entity node is currently playing, for verification harnesses.
    public string? ClipOf(uint id) => _nodes.TryGetValue(id, out var n) ? n.Clip : null;

    private long _lastFxSeq;
    private int _meleeLogged;

    /// A melee round's scheduler, as retail runs it (SchedulerVm): the attacker's swing (ati0, ati1 ... by the result's
    /// animation) with its whoosh, then the common DAT's "dada", which picks the added-effect spark, the critical
    /// flash and the target's reaction by the result. A hit runs the target's "damg" (its hit sound) and "chit" back
    /// on the attacker (the weapon's impact sound and spark, "se h" and "ef h"); a miss runs only the evade. The swing
    /// motion keeps playing through AttackClip; this adds the effects and sounds, at the target, where the blow lands.
    private void PlayMeleeRound(WorldState ws, WorldState.CombatFxEvent e, ActionResult res)
    {
        if (Models is null) return;
        bool Look(uint id, out EntityLook look, out string name)
        {
            if (id == ws.MyId) { look = ws.MyLook; name = ws.MyName; return true; }
            if (ws.Entities.TryGetValue(id, out var en)) { look = en.Look; name = en.Name; return true; }
            look = default; name = ""; return false;
        }
        if (!Look(e.Actor, out var aLook, out var aName) || !Look(e.Target, out var tLook, out var tName)) return;
        Transform3D? at = e.Target == ws.MyId ? PlayerTransform?.Invoke()
                        : _nodes.TryGetValue(e.Target, out var tn) ? tn.Root.GlobalTransform : null;
        if (at is not { } xf) return;
        var caster = new Vellichor.Dat.SchedulerVm.Actor(Models.ActorDats(aLook, aName));
        var target = new Vellichor.Dat.SchedulerVm.Actor(Models.ActorDats(tLook, tName));
        var vars = Vellichor.Dat.SchedulerVm.ActionVars(e.Category, (int)e.ActionId, res.Reaction, res.Animation, res.Effect,
            res.Knockback, res.Param, res.Message,
            res.HasAddEffect ? res.AddEffectAnimation : 0, res.AddEffectEffect, res.AddEffectParam, res.AddEffectMessage,
            res.HasSpikeEffect ? res.SpikeEffectAnimation : 0, res.SpikeEffectEffect, res.SpikeEffectParam, res.SpikeEffectMessage,
            targetIsCharacter: tLook.Type == 1);
        string name = SwingScheduler(caster, res.Animation);
        var run = Vellichor.Dat.SchedulerVm.Run(caster, target, name, vars) ?? Vellichor.Dat.SchedulerVm.Run(caster, target, name = "ati0", vars);
        if (_meleeLogged < 40)
        {
            _meleeLogged++;
            GD.Print(run is { } lr
                ? $"[melee] '{name}' (sub_kind {res.Animation}) {aName} -> {tName} reaction {res.Reaction}: {lr.Caster.Timeline.Count + lr.Target.Timeline.Count} generator run(s), sounds {string.Join(",", System.Linq.Enumerable.Select(System.Linq.Enumerable.Concat(lr.Caster.Sounds, lr.Target.Sounds), x => $"se{x.Id:D6}@{x.Start:0.00}s"))}"
                : $"[melee] '{name}' {aName}: no swing scheduler in its {caster.Dats.Count} DAT(s)");
        }
        if (run is not { } r) return;
        foreach (var fx in new[] { r.Caster, r.Target })
            if (EffectPlayer.PlayOnce(fx) is { } node)
            {
                AddChild(node);
                node.GlobalTransform = xf;
            }
    }

    /// The swing scheduler a melee result plays. The result's animation field is the swing FAMILY, not a variant
    /// (XiPackets 0x028 sub_kind: 0 main hand, 1 off hand, 2 right foot, 3 left foot): ati*, bti*, cti*, dti*. Only
    /// hand-to-hand and dual-wield packs carry the others; anything missing falls back to ati*. Retail shows a
    /// family's variants in no fixed order, and a pack need not start at 0 (dual-wield daggers carry bti1..bti3).
    /// Source: GordianXI EntityAnimationState.SwingPrefix (MIT).
    private static string SwingScheduler(Vellichor.Dat.SchedulerVm.Actor caster, int subKind)
    {
        var found = new List<string>();
        void Collect(string prefix)
        {
            for (int i = 0; i < 10; i++)
                if (Vellichor.Dat.SchedulerVm.Has(caster, prefix + i)) found.Add(prefix + i);
        }
        if (subKind is >= 1 and <= 3) Collect($"{(char)('a' + subKind)}ti");
        if (found.Count == 0) Collect("ati");
        return found.Count == 0 ? "ati0" : found[System.Random.Shared.Next(found.Count)];
    }

    private uint _lastWsActor;
    private long _lastWsMs;
    private int _emoteSeen;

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
            // A finish lets go of the pose its start held (a "cate" readying, an item's "cait"): its own motion, if
            // it has one, plays next, and if not the actor goes back to standing rather than holding for a minute.
            // (Not an item's finish: its "shit" below replaces the pose itself, and releasing first flashed the idle.)
            if (e.Category is 2 or 3 or 6 or 11)
            {
                if (e.Actor == ws.MyId) PlayerReleaseHold?.Invoke();
                else if (_nodes.TryGetValue(e.Actor, out var held)) held.ActionEndMs = 0;
            }
            // An item's use ends with the race's "shit" (the server's CAST_ITEM_STOP), once per use.
            if (e.Category == 5 && e.Actor != 0 && !(e.Actor == _lastFinishActor && e.Ms - _lastFinishMs < 500))
            {
                ws.SchedulerRuns.Enqueue((e.Actor, "shit", false));
                _lastFinishActor = e.Actor; _lastFinishMs = e.Ms;
            }
            // A weapon skill's (3) or monster skill's (11) effect plays once at the one performing it, facing as
            // they face: a weapon skill's lives in its user's race DAT with the swing. One action with several
            // targets plays it once.
            bool userFx = e.Category is 3 or 11;
            bool wsShown = userFx && e.Actor == _lastWsActor && e.Ms - _lastWsMs < 500;
            if (userFx && !wsShown && !EffectHidden(ws, e.Actor))
            {
                int race = e.Category == 11 ? -1 : e.Actor == ws.MyId ? ws.MyLook.Race : ws.Entities.TryGetValue(e.Actor, out var ae) ? ae.Look.Race : 0;
                Transform3D? at = e.Actor == ws.MyId ? PlayerTransform?.Invoke()
                                : _nodes.TryGetValue(e.Actor, out var an) ? an.Root.GlobalTransform : null;
                if (race != 0 && at is { } xf && ActionData?.Invoke(e.Category, (int)e.ActionId, race) is { } wsData)
                {
                    if (EffectPlayer.PlayOnce(wsData) is { } wsFx)
                    {
                        AddChild(wsFx);
                        wsFx.GlobalTransform = xf;
                    }
                    // The weapon skill's own swing, from the same DAT, on its user.
                    if (wsData.Motions.Count > 0)
                    {
                        if (e.Actor == ws.MyId) PlayerMotions?.Invoke(wsData);
                        else if (_nodes.TryGetValue(e.Actor, out var un) && un.Model is { } um && um.AddClips(wsData.Source) > 0)
                        {
                            uint who = e.Actor;
                            foreach (var (clip, start) in wsData.Motions)
                                GetTree().CreateTimer(start).Timeout += () => PlayAction(who, clip);
                        }
                    }
                    _lastWsActor = e.Actor; _lastWsMs = e.Ms; wsShown = true;
                }
            }
            if (e.Category == 1 && e.Result is { } melee && e.Actor != 0 && !EffectHidden(ws, e.Actor)) PlayMeleeRound(ws, e, melee);
            // The attacker swings, whoever the target is. This sat below the target lookup, which skips the rest
            // for the player (no node here), so every monster attacking the player stood idle: a frame capture of
            // a Savanna Rarab attacking showed only idl0 and run0. The battle-stance DAT merged into every PC
            // model supplies at00/at01 and btl0/btl1; monsters carry their own at00..at20; magic plays "mb". A
            // number-less action (kind 3) and a weapon skill with its own motions are left out.
            // A finished spell runs the scheduler its DAT names on the caster (Fire's "shbk": the release, mb1 then
            // mb2, and the casting flash's end), once per cast however many targets it hit; the cast itself was
            // started by its category 8 action. A spell naming none keeps the generic "mb".
            if (e.Category == 4 && e.Actor != 0 && CastFinish(e) is { } finish)
            {
                if (!(e.Actor == _lastFinishActor && e.Ms - _lastFinishMs < 500))
                {
                    ws.SchedulerRuns.Enqueue((e.Actor, finish, false));
                    _lastFinishActor = e.Actor; _lastFinishMs = e.Ms;
                }
            }
            else if (e.Actor != 0 && e.Actor != e.Target && e.Kind != 3 && !wsShown)
                PlayAction(e.Actor, e.Category == 4 ? "mb" : AttackClip(e.Actor));
            if (e.Target == ws.MyId && e.Category is 4 or 6 or 11 && ActionData?.Invoke(e.Category, (int)e.ActionId, 0) is { Tints.Count: > 0 } selfTints)
                PlayerTints?.Invoke(selfTints, true);
            if (e.Actor == ws.MyId && e.Category is 4 or 6 && ActionData?.Invoke(e.Category, (int)e.ActionId, 0) is { Tints.Count: > 0 } userTints)
                PlayerTints?.Invoke(userTints, false);
            if (!_nodes.TryGetValue(e.Target, out var tn))
            {
                // The player has no node here; a spell on them still plays its effect where they stand.
                if (e.Target == ws.MyId && !EffectHidden(ws, e.Actor)
                    && PlayerPosition?.Invoke() is { } pp && ActionEffect(e.Category, (int)e.ActionId, 0) is { } selfFx)
                {
                    AddChild(selfFx);
                    selfFx.GlobalPosition = pp;
                }
                continue;
            }
            // The action's colour ops tint its target (op 0x2A, Fire's orange) and its user (op 0x29).
            if (e.Category is 4 or 6 or 11 && ActionData?.Invoke(e.Category, (int)e.ActionId, 0) is { Tints.Count: > 0 } td)
            {
                QueueTints(tn, td, onTarget: true);
                if (_nodes.TryGetValue(e.Actor, out var tintUser)) QueueTints(tintUser, td, onTarget: false);
            }
            // A positive param is only an amount when the message prints it; for the rest (Berserk's param is its
            // status id) the action plays its effect without a number.
            byte kind = e.Kind;
            if (kind == 0 && e.Message != 0 && MessageShowsAmount?.Invoke(e.Message) == false) kind = 3;
            if (kind == 3)
            {
                // No number: just the action's own effect, when its DAT draws one.
                if (!EffectHidden(ws, e.Actor) && ActionEffect(e.Category, (int)e.ActionId, 0) is { } quietFx)
                {
                    AddChild(quietFx);
                    quietFx.Position = tn.Root.Position;
                }
                continue;
            }
            var col = kind == 1 ? new Color(0.4f, 1f, 0.5f) : new Color(1f, 0.95f, 0.9f);
            string txt = kind == 2 ? "miss" : (kind == 1 ? "+" : "") + e.Amount;
            // Damage Display "Log" (ui.damage_display 2) keeps the numbers to the chat log.
            if (Vellichor.Controls.ClientSettings.GetInt("ui.damage_display", 0) != 2)
                FloatingText.Spawn(this, tn.Root.Position + new Vector3(0, 2.2f, 0), txt, col);
            // A landed hit (damage, not a heal or a miss) makes the target flinch — a full-body "rx" reaction
            // over its locomotion, auto-reverting when done. First live use of the lower+upper motion pairing.
            bool targetDead = ws.Entities.TryGetValue(e.Target, out var tent) && tent.TypeKnown && tent.Hpp == 0;
            if (kind == 0 && e.Amount > 0 && !targetDead) PlayAction(e.Target, "rx");
            // Impact effect on the target, coloured by the spell's real element (cmd_arg off the action
            // packet). A heal reads green regardless of element, a physical hit reads as a pale spark.
            Color tint = kind == 1 ? new Color(0.45f, 1f, 0.55f)
                       : e.Category == 4 && Vellichor.UI.Menus.GameData.SpellElement.TryGetValue((int)e.ActionId, out var el)
                            ? EffectFx.ElementColor(el)
                            : EffectFx.ElementColor(0);
            float scale = e.Category == 4 ? 1.3f : e.Category == 3 ? 1.6f : 0.9f;   // magic, weaponskill, swing
            if (!EffectHidden(ws, e.Actor))
            {
                // A spell or ability with a decoded effect DAT plays it at the target; everything else keeps the burst.
                if (ActionEffect(e.Category, (int)e.ActionId, 0) is { } spellFx)
                {
                    AddChild(spellFx);
                    spellFx.Position = tn.Root.Position;
                }
                else if (wsShown) { }   // the weapon skill's own effect is playing at its user
                else EffectFx.Burst(this, tn.Root.Position + new Vector3(0, 1.1f, 0), tint, scale,
                                    e.Category == 3 ? 140 : 90);
            }
        }
    }

    /// Whose names show, as retail's name display picks: ui.name_display 0 hides every nameplate, and
    /// ui.names.self / party / others / npcs / monsters turn each kind off (the current target keeps its).
    public static bool NameShown(string kind) =>
        Vellichor.Controls.ClientSettings.GetInt("ui.name_display", 1) != 0
        && Vellichor.Controls.ClientSettings.GetInt("ui.names." + kind, 1) != 0;

    /// Retail's effects filter: hide the effects of actions by yourself, your party, other players or
    /// monsters (effects.hide_self / hide_party / hide_others / hide_monsters, 1 hides, as retail's "On").
    private static bool EffectHidden(WorldState ws, uint actor)
    {
        string who = actor == ws.MyId ? "self"
                   : ws.PartyMembers.ContainsKey(actor) ? "party"
                   : ws.Entities.TryGetValue(actor, out var a) && a.IsPc ? "others"
                   : "monsters";
        return Vellichor.Controls.ClientSettings.GetInt("effects.hide_" + who, 0) == 1;
    }

    /// Ensure the entity has the best visual it can: a real animated model if its look resolves, else a
    /// capsule. Upgrades capsule -> model once the look arrives (entities often spawn before UPDATE_LOOK).
    private void EnsureVisual(WorldState ws, EntNode n, Entity e)
    {
        if (n.ModelNode is not null)
        {
            // Rebuilt when the look changes (another player's gear swap, a costume, a Monipulator's species):
            // the model used to be built once, so everyone kept their first look. The new one decodes on a worker
            // while the old one stays up; once it is ready the old one goes and the build below takes the cached one.
            if (!e.Look.Known || e.Look.Equals(n.BuiltLook) || Models is null || !Models.TryGet(e.Look, e.Name, out var next)) return;
            n.BuiltLook = e.Look;
            if (next is null) return;
            n.ModelNode.QueueFree(); n.ModelNode = null; n.Model = null; n.Skel = null;
            n.Driver?.QueueFree(); n.Driver = null;
            n.ModelTried = false; n.WeaponsDrawn = false;
        }
        bool canTry = e.Look.Known || (Models?.HasForce ?? false);
        if (!canTry && _noLookReported.Add(e.Id)) GD.Print($"[models] '{e.Name}' 0x{e.Id:X}: no look received yet");

        // The model decodes on a worker (EntityModelCache.TryGet); the placeholder below stands in until it lands.
        if (Models is not null && canTry && !n.ModelTried && Models.TryGet(e.Look, e.Name, out var model))
        {
            n.ModelTried = true;
            n.BuiltLook = e.Look;
            if (model is not null)
            {
                var swb = System.Diagnostics.Stopwatch.StartNew();
                var (root, skel, _) = model.BuildInstance();
                // A slow instance build names itself in the log, beside the frame probe's hitch lines.
                if (swb.Elapsed.TotalMilliseconds > 10) GD.Print($"[models] '{e.Name}' instance built in {swb.Elapsed.TotalMilliseconds:0} ms");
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

        // Doors, elevators and ships (look types 2-4) are moving parts of the zone geometry, not models of
        // their own, so they get neither a model nor a placeholder; the part named after them moves instead.
        if (e.Look.Known && e.Look.Type == 3 && e.Element.StartsWith('@')) { DriveLift(ws, e); return; }
        if (e.Look.Known && e.Look.Type == 4 && !e.Element.StartsWith('_')) { DriveShip(n, e); return; }
        if (e.Look.Known && e.Look.Type is 2 or 3 or 4) { ZoneElements.Current?.Drive(e.Element, e.Animation); return; }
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
