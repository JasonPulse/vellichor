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

        _markers = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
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
        _hint.Text = "wheel zoom   arrows pan   click set flag   right-click clear flag   M / Esc close";
        AddChild(_hint);
    }

    public void Bind(System.Func<WorldState?> state, System.Func<Node3D?> player) { _state = state; _player = player; }

    /// Called on zone load so the overhead camera frames the new zone.
    public void SetZone(Aabb bounds, string name)
    {
        _bounds = bounds;
        _title.Text = name;
        _zoom = 1f;
        _pan = Vector2.Zero;
        _flag = null;
    }

    public Vector3? Flag => _flag;

    public void Toggle() { Visible = !Visible; if (Visible) Recenter(); }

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
        _cam.Rotation = new Vector3(-Mathf.Pi / 2f, 0, 0);
        _cam.Size = Span * 2f;

        if (Input.IsKeyPressed(Key.Left)) _pan.X -= (float)delta * Span;
        if (Input.IsKeyPressed(Key.Right)) _pan.X += (float)delta * Span;
        if (Input.IsKeyPressed(Key.Up)) _pan.Y -= (float)delta * Span;
        if (Input.IsKeyPressed(Key.Down)) _pan.Y += (float)delta * Span;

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
        }
        else if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode is Key.Escape or Key.M)
        {
            Visible = false;
            GetViewport().SetInputAsHandled();
        }
    }

    /// Map a point on the drawn map back to world XZ, for placing a flag.
    private Vector3 ScreenToWorld(Vector2 local)
    {
        var c = _bounds.GetCenter();
        float u = local.X / _image.Size.X * 2f - 1f;          // -1..1
        float v = local.Y / _image.Size.Y * 2f - 1f;
        return new Vector3(c.X + _pan.X + u * Span, _bounds.Position.Y, c.Z + _pan.Y + v * Span);
    }

    /// World XZ to a point on the drawn map. Null when it falls outside the visible square.
    private Vector2? WorldToScreen(Vector3 w)
    {
        var c = _bounds.GetCenter();
        float u = (w.X - c.X - _pan.X) / Span;
        float v = (w.Z - c.Z - _pan.Y) / Span;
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
                Color col = e.Allegiance == 1 ? new Color(0.55f, 0.8f, 1f)
                          : e.IsMob ? new Color(1f, 0.5f, 0.45f)
                          : new Color(0.7f, 0.9f, 0.6f);
                _markers.DrawCircle(pt, 3.5f, col);
            }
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
            var dir = new Vector2(-Mathf.Sin(yaw), -Mathf.Cos(yaw));
            var side = new Vector2(-dir.Y, dir.X);
            var me = new Color(1f, 1f, 0.35f);
            _markers.DrawPolygon(new[] { pp + dir * 11f, pp - dir * 6f + side * 7f, pp - dir * 6f - side * 7f },
                                 new[] { me, me, me });
        }
    }
}
