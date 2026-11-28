using Godot;
using XiHeadless.Game;

namespace Vellichor.UI;

/// The full zone map. Rather than decoding the retail client's hand-drawn map DATs, this renders the zone
/// geometry we already have from straight overhead through a second camera sharing the same 3D world, then
/// draws markers on top. That works in every zone with no per-zone art, and the outline is the real
/// walkable geometry instead of an artist's approximation.
///
/// Markers: the player (with a heading wedge), party members, nearby entities, and a placed map flag.
public sealed partial class MapScreen : CanvasLayer
{
    private readonly SubViewport _view;
    private readonly Camera3D _cam;
    private readonly TextureRect _image;
    private readonly Control _markers;
    private readonly Label _title;
    private readonly Label _hint;

    private Aabb _bounds;
    // The game's own painted map for this zone, when we have it. Drawn under the markers, in place of
    // the overhead render of the walkable area.
    private Texture2D? _art;
    private Rect2 _artWorld;          // the art's world rectangle (server x, z), when its placement is known
    private float _artDim = 0.18f;   // how much of the walkable render still shows through, as a check
    private float _zoom = 1f;
    private Vector2 _pan;                 // world XZ offset from the zone centre
    private Vector3? _flag;               // placed waypoint, in world space
    private System.Func<WorldState?> _state = () => null;
    private System.Func<Node3D?> _player = () => null;

    /// Half-extent of the visible square, in world units, at zoom 1.
    private float Span => Mathf.Max(_bounds.Size.X, _bounds.Size.Z) * 0.5f / _zoom;

    public MapScreen()
    {
        Layer = 80;
        Visible = false;

        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.75f) };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(dim);

        _view = new SubViewport
        {
            Size = new Vector2I(900, 900),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            // Share the live 3D world so the real zone renders; a SubViewport with its own world would be
            // empty unless the whole zone were duplicated into it.
            OwnWorld3D = false,
            TransparentBg = true,
        };
        AddChild(_view);
        _cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Far = 6000f, Near = 0.05f };
        _view.AddChild(_cam);

        _image = new TextureRect
        {
            Texture = _view.GetTexture(),
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        _image.SetAnchorsPreset(Control.LayoutPreset.Center);
        AddChild(_image);

        // Clipped: a zoomed map image is far bigger than the panel and must not spill over the HUD.
        _markers = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, ClipContents = true };
        _markers.Draw += DrawMarkers;
        AddChild(_markers);

        _title = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _title.AddThemeFontSizeOverride("font_size", 22);
        _title.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _title.OffsetLeft = -400; _title.OffsetRight = 400; _title.OffsetTop = 18;
        AddChild(_title);

        _hint = new Label { HorizontalAlignment = HorizontalAlignment.Center, Modulate = new Color(0.7f, 0.75f, 0.85f) };
        _hint.AddThemeFontSizeOverride("font_size", 13);
        _hint.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _hint.OffsetLeft = -400; _hint.OffsetRight = 400; _hint.OffsetTop = -34;
        _hint.Text = "wheel zoom   arrows pan   PgUp/PgDn change map   click set flag   right-click clear flag   M / Esc close";
        AddChild(_hint);
    }

    public void Bind(System.Func<WorldState?> state, System.Func<Node3D?> player) { _state = state; _player = player; }

    /// Called on zone load so the overhead camera frames the new zone. `art` is the zone's painted map
    /// from the DATs, or null when we have no image for it (then the overhead render is all there is).
    public void SetZone(Aabb bounds, string name, Texture2D? art = null, Rect2? artWorld = null)
    {
        _artWorld = artWorld ?? new Rect2();
        _bounds = bounds;
        _title.Text = name;
        _zoom = 1f;
        _pan = Vector2.Zero;
        _flag = null;
        _zoneName = name;
        ShowArt(art, artWorld);
    }

    // The zone's other maps (floors of a dungeon, sections of a long map): Main hands over how many there are
    // and how to fetch each, and PageUp / PageDown step through them, as retail's Change Map does.
    public int MapCount;
    public int MapIndex { get; private set; }
    public System.Func<int, (Texture2D? Art, Rect2? World)>? MapAt;
    private string _zoneName = "";

    /// Show one of the zone's maps by index (the floor the server reports, or a Change Map step).
    public void ShowMap(int index)
    {
        if (MapAt is null || MapCount <= 0) return;
        MapIndex = ((index % MapCount) + MapCount) % MapCount;
        var (art, world) = MapAt(MapIndex);
        ShowArt(art, world);
        GD.Print($"[map] showing map {MapIndex + 1} of {MapCount}");
    }

    private void ShowArt(Texture2D? art, Rect2? artWorld)
    {
        _artWorld = artWorld ?? new Rect2();
        _art = art;
        _title.Text = MapCount > 1 ? $"{_zoneName}   map {MapIndex + 1}/{MapCount}" : _zoneName;
        // With a painted map up, the overhead render of the walkable area stays on underneath as a
        // faint check on the fit: the roads should line up. It is the whole picture without one.
        _image.Modulate = new Color(1, 1, 1, art is null ? 1f : _artDim);
    }

    public Vector3? Flag => _flag;

    /// Runs each time the map opens (the client asks the server for home points then).
    public System.Action? Opened;

    public void Toggle() { Visible = !Visible; if (Visible) { Recenter(); Opened?.Invoke(); } }

    /// Put the view over the player, which is what a player expects when the map opens.
    private void Recenter()
    {
        if (_player() is { } p) _pan = new Vector2(p.Position.X, p.Position.Z) - new Vector2(_bounds.GetCenter().X, _bounds.GetCenter().Z);
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        var vp = GetViewport().GetVisibleRect().Size;
        int side = (int)Mathf.Min(vp.X - 120, vp.Y - 120);
        if (side > 200 && _view.Size.X != side) _view.Size = new Vector2I(side, side);
        _image.Size = new Vector2(side, side);
        _image.Position = new Vector2((vp.X - side) / 2f, (vp.Y - side) / 2f);
        _markers.Position = _image.Position;
        _markers.Size = _image.Size;

        var c = _bounds.GetCenter();
        _cam.Position = new Vector3(c.X + _pan.X, _bounds.Position.Y + _bounds.Size.Y + 200f, c.Z + _pan.Y);
        // North up, east right, as every painted map in the DATs is drawn. Godot's X is the world's x
        // negated, so a plain top-down camera put east on the left and north at the bottom: the whole
        // map was turned half way round. The half turn about Y here undoes it, and every projection
        // below (WorldToScreen, ScreenToWorld, WorldToMap) negates both axes to match.
        _cam.Rotation = new Vector3(-Mathf.Pi / 2f, Mathf.Pi, 0);
        _cam.Size = Span * 2f;

        // Screen left is Godot +X and screen up is Godot +Z (see the camera above).
        if (Input.IsKeyPressed(Key.Left)) _pan.X += (float)delta * Span;
        if (Input.IsKeyPressed(Key.Right)) _pan.X -= (float)delta * Span;
        if (Input.IsKeyPressed(Key.Up)) _pan.Y += (float)delta * Span;
        if (Input.IsKeyPressed(Key.Down)) _pan.Y -= (float)delta * Span;

        _markers.QueueRedraw();
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible) return;
        if (e is InputEventMouseButton mb && mb.Pressed)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp) { _zoom = Mathf.Min(_zoom * 1.15f, 12f); GetViewport().SetInputAsHandled(); }
            else if (mb.ButtonIndex == MouseButton.WheelDown) { _zoom = Mathf.Max(_zoom / 1.15f, 0.4f); GetViewport().SetInputAsHandled(); }
            else if (mb.ButtonIndex == MouseButton.Left)
            {
                var local = mb.Position - _image.Position;
                if (local.X >= 0 && local.Y >= 0 && local.X < _image.Size.X && local.Y < _image.Size.Y)
                {
                    _flag = ScreenToWorld(local);
                    GD.Print($"[map] flag set at ({_flag!.Value.X:0.0}, {_flag.Value.Z:0.0})");
                    GetViewport().SetInputAsHandled();
                }
            }
            else if (mb.ButtonIndex == MouseButton.Right) { _flag = null; GD.Print("[map] flag cleared"); GetViewport().SetInputAsHandled(); }
            else if (mb.ButtonIndex == MouseButton.Middle)
            {
                // Middle click drops a pin that survives a logout, or lifts the one already there.
                var local = mb.Position - _image.Position;
                if (local.X >= 0 && local.Y >= 0 && local.X < _image.Size.X && local.Y < _image.Size.Y)
                {
                    // ScreenToWorld answers in Godot space; pins are kept in the server's, x negated.
                    var g = ScreenToWorld(local);
                    PinAt(new Vector3(-g.X, 0, g.Z));
                    GetViewport().SetInputAsHandled();
                }
            }
        }
        else if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode is Key.Escape or Key.M)
        {
            Visible = false;
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventKey pk && pk.Pressed && !pk.Echo && pk.Keycode is Key.Pageup or Key.Pagedown && MapCount > 1)
        {
            ShowMap(MapIndex + (pk.Keycode == Key.Pagedown ? 1 : -1));
            GetViewport().SetInputAsHandled();
        }
    }

    /// Drop or lift a saved pin at a world position (the server's x and z, not Godot's), in the zone
    /// the map is showing. Middle-click used to hand this a Godot position while /mappin handed it the
    /// server's, so the two kinds of pin landed mirrored across the zone from each other.
    public void PinAt(Vector3 world)
    {
        int zone = _state()?.ZoneId ?? 0;
        if (zone == 0) return;
        bool added = Vellichor.Controls.MapPins.Toggle(zone, new Vector2(world.X, world.Z));
        GD.Print($"[map] pin {(added ? "dropped" : "lifted")} at ({world.X:0.0}, {world.Z:0.0}) in zone {zone}");
    }

    /// A pin where the player stands, which is what /mappin with no argument means.
    public void PinHere()
    {
        if (_player() is { } p) PinAt(new Vector3(-p.Position.X, 0, p.Position.Z));
    }

    public void ClearPins()
    {
        int zone = _state()?.ZoneId ?? 0;
        if (zone != 0) { Vellichor.Controls.MapPins.Clear(zone); GD.Print($"[map] pins cleared in zone {zone}"); }
    }

    /// Map a point on the drawn map back to world XZ, for placing a flag.
    private Vector3 ScreenToWorld(Vector2 local)
    {
        var c = _bounds.GetCenter();
        float u = local.X / _image.Size.X * 2f - 1f;          // -1..1
        float v = local.Y / _image.Size.Y * 2f - 1f;
        return new Vector3(c.X + _pan.X - u * Span, _bounds.Position.Y, c.Z + _pan.Y - v * Span);
    }

    /// Draw the zone's painted map where it belongs, panned and zoomed with everything else.
    ///
    /// The placement comes from MapArt: the image's square of map units from its own 0x31 chunk,
    /// times the zone's scale from data/map-scales.json. Plotting the server's zone-line arrival
    /// points with that transform puts each one on the exit arrow painted on the map. Without
    /// placement data the image is stretched over the zone's bounds instead, which is only rough.
    private void DrawArt()
    {
        if (_art is null) return;
        Rect2 rect;
        if (_artWorld.Size.X > 0)
        {
            // Placed: the image's top-left is the world's (min x, max z) corner, since north is up.
            // Positions here are the server's, so x is negated into Godot space for the projection.
            var tl = WorldToMap(new Vector2(-_artWorld.Position.X, _artWorld.Position.Y + _artWorld.Size.Y));
            var br = WorldToMap(new Vector2(-(_artWorld.Position.X + _artWorld.Size.X), _artWorld.Position.Y));
            rect = new Rect2(tl, br - tl);
        }
        else
        {
            // No placement data: stretch over the zone's bounds, square, as a rough stand-in.
            var c = _bounds.GetCenter();
            float half = Mathf.Max(_bounds.Size.X, _bounds.Size.Z) * 0.5f;
            var a = WorldToMap(new Vector2(c.X - half, c.Z - half));
            var b = WorldToMap(new Vector2(c.X + half, c.Z + half));
            rect = new Rect2(a, b - a).Abs();
        }
        if (Mathf.Abs(rect.Size.X) < 1f || Mathf.Abs(rect.Size.Y) < 1f) return;
        _markers.DrawTextureRect(_art, rect, false);
    }

    /// World XZ to a point on the drawn map, without the on-screen clamp WorldToScreen applies. Both
    /// use the same camera framing; this one is for geometry that legitimately runs off the edge.
    private Vector2 WorldToMap(Vector2 worldXz)
    {
        var c = _bounds.GetCenter();
        float u = -(worldXz.X - c.X - _pan.X) / Span;
        float v = -(worldXz.Y - c.Z - _pan.Y) / Span;
        return new Vector2((u + 1f) * 0.5f * _image.Size.X, (v + 1f) * 0.5f * _image.Size.Y);
    }

    /// World XZ to a point on the drawn map. Null when it falls outside the visible square.
    private Vector2? WorldToScreen(Vector3 w)
    {
        var c = _bounds.GetCenter();
        float u = -(w.X - c.X - _pan.X) / Span;
        float v = -(w.Z - c.Z - _pan.Y) / Span;
        // Tolerance, not an exact bound: a point on the very edge divides to 1.0000001 at high zoom, which
        // would drop a marker (or a flag) that is legitimately on screen.
        const float edge = 1f + 1e-4f;
        if (Mathf.Abs(u) > edge || Mathf.Abs(v) > edge) return null;
        return new Vector2((u + 1f) * 0.5f * _image.Size.X, (v + 1f) * 0.5f * _image.Size.Y);
    }

    /// Round-trip check for the flag maths: a point on the map maps to a world position and back to the
    /// same point. Placing a waypoint is worthless if this drifts, and it is easy to get wrong when zoom
    /// and pan are both in play. Returns null on success or a description of the worst failure.
    public string? CoordSelfTest()
    {
        _image.Size = new Vector2(800, 800);
        var probes = new[] { new Vector2(0, 0), new Vector2(400, 400), new Vector2(799, 799), new Vector2(120, 640) };
        float worst = 0f; string detail = "";
        foreach (float z in new[] { 0.5f, 1f, 3f, 9f })
            foreach (var pan in new[] { Vector2.Zero, new Vector2(120, -80) })
            {
                _zoom = z; _pan = pan;
                foreach (var pt in probes)
                {
                    var w = ScreenToWorld(pt);
                    var back = WorldToScreen(w);
                    if (back is not { } b) { return $"zoom {z} pan {pan} point {pt} fell outside the view"; }
                    float err = b.DistanceTo(pt);
                    if (err > worst) { worst = err; detail = $"zoom {z} pan {pan} point {pt} -> world ({w.X:0.0},{w.Z:0.0}) -> {b}"; }
                }
            }
        _zoom = 1f; _pan = Vector2.Zero;
        return worst < 0.01f ? null : $"worst round-trip error {worst:0.000}px ({detail})";
    }

    private void DrawMarkers()
    {
        DrawArt();
        var ws = _state();
        // Nearby entities first, so the player and the flag draw over them.
        if (ws is not null)
        {
            System.Collections.Generic.KeyValuePair<uint, Entity>[] ents;
            try { ents = System.Linq.Enumerable.ToArray(ws.Entities); } catch { ents = System.Array.Empty<System.Collections.Generic.KeyValuePair<uint, Entity>>(); }
            foreach (var kv in ents)
            {
                var e = kv.Value;
                var w = new Vector3(-e.X, 0, e.Z);
                if (WorldToScreen(w) is not { } pt) continue;
                Color col = Vellichor.Render.EntityRenderer.ColorFor(e);
                _markers.DrawCircle(pt, 3.5f, col);
            }
        }

        // Teleport points in this zone that the character has unlocked, as on the retail map: home point
        // crystals are blue diamonds, survival guides green ones.
        if (ws is not null && ws.HomePointsKnown)
        {
            void Diamonds(System.Collections.Generic.Dictionary<int, Vellichor.UI.Menus.GameData.HomePoint> points,
                          System.Func<int, bool> have, Color col)
            {
                foreach (var (id, p) in points)
                {
                    if (p.Zone != ws.ZoneId || !have(id)) continue;
                    if (WorldToScreen(new Vector3(-p.X, 0, p.Z)) is not { } pt) continue;
                    _markers.DrawPolygon(new[] { pt + new Vector2(0, -8), pt + new Vector2(6, 0), pt + new Vector2(0, 8), pt + new Vector2(-6, 0) },
                                         new[] { col, col, col, col });
                }
            }
            Diamonds(Vellichor.UI.Menus.GameData.HomePoints, ws.HasHomePoint, new Color(0.45f, 0.75f, 1f));
            Diamonds(Vellichor.UI.Menus.GameData.SurvivalGuides, ws.HasSurvivalGuide, new Color(0.5f, 1f, 0.5f));
            Diamonds(Vellichor.UI.Menus.GameData.Waypoints, ws.HasWaypoint, new Color(0.8f, 0.6f, 1f));
        }

        // Party and alliance members from 0x0A0, ringed so they stand out from the other dots (ourselves are
        // the arrow).
        if (ws is not null)
        {
            System.Collections.Generic.KeyValuePair<uint, (float X, float Y, float Z, long Ms)>[] party;
            lock (ws.PartyMapPositions) party = System.Linq.Enumerable.ToArray(ws.PartyMapPositions);
            var pc = new Color(0.4f, 0.8f, 1f);
            foreach (var kv in party)
            {
                if (kv.Key == ws.MyId) continue;
                if (WorldToScreen(new Vector3(-kv.Value.X, 0, kv.Value.Z)) is not { } ppt) continue;
                _markers.DrawArc(ppt, 7f, 0, Mathf.Tau, 20, pc, 2f);
                _markers.DrawCircle(ppt, 3f, pc);
            }
        }

        // Saved pins: a small white cross per pin, so they read differently from the teleport diamonds.
        if (ws is not null)
            foreach (var pin in Vellichor.Controls.MapPins.For(ws.ZoneId))
            {
                if (WorldToScreen(new Vector3(-pin.X, 0, pin.Y)) is not { } pp2) continue;
                var pc2 = new Color(1f, 1f, 1f);
                _markers.DrawLine(pp2 + new Vector2(-5, 0), pp2 + new Vector2(5, 0), pc2, 2f);
                _markers.DrawLine(pp2 + new Vector2(0, -5), pp2 + new Vector2(0, 5), pc2, 2f);
            }

        if (_flag is { } f && WorldToScreen(f) is { } fp)
        {
            _markers.DrawLine(fp, fp + new Vector2(0, -16), new Color(1f, 0.85f, 0.2f), 2f);
            _markers.DrawPolygon(new[] { fp + new Vector2(0, -16), fp + new Vector2(11, -12), fp + new Vector2(0, -8) },
                                 new[] { new Color(1f, 0.85f, 0.2f), new Color(1f, 0.85f, 0.2f), new Color(1f, 0.85f, 0.2f) });
        }

        if (_player() is { } p && WorldToScreen(p.Position) is { } pp)
        {
            // A wedge pointing where the character faces, the same convention the radar uses.
            float yaw = p.Rotation.Y;
            var dir = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));   // north-up screen, see the camera
            var side = new Vector2(-dir.Y, dir.X);
            var me = new Color(1f, 1f, 0.35f);
            _markers.DrawPolygon(new[] { pp + dir * 11f, pp - dir * 6f + side * 7f, pp - dir * 6f - side * 7f },
                                 new[] { me, me, me });
        }
    }
}
