using System.Collections.Generic;
using Godot;

namespace Vellichor.UI;

/// <summary>
/// Top-right radar: nearby entities as dots (colored by allegiance) around the player at center,
/// north up and east right, over the zone's own painted map when we have it. Dots arrive as Godot XZ
/// offsets from the player; Godot's X is the world's x negated, so both axes are flipped on the way to
/// the screen (the radar used to draw them straight, which put north at the bottom).
/// </summary>
public partial class Radar : Control
{
    private const float Radius = 90f;   // px
    private const float Range = 60f;     // world units mapped to the radar edge
    private readonly List<(Vector2 rel, Color col)> _dots = new();

    // The zone's map art and the world rectangle it covers (server x across, z up), plus where the
    // player stands in the same frame. Null art means dots on black, as before.
    private Texture2D? _art;
    private Rect2 _artWorld;
    private Vector2 _me;

    public void SetArt(Texture2D? art, Rect2? world) { _art = world is null ? null : art; _artWorld = world ?? new Rect2(); QueueRedraw(); }

    /// The player's position in the server's frame (x, z), for centring the map art.
    public void SetPlayer(Vector2 serverXz) { _me = serverXz; }

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.TopRight);
        OffsetLeft = -(Radius * 2) - 16; OffsetTop = 16;
        OffsetRight = -16; OffsetBottom = 16 + Radius * 2;
        QueueRedraw();
    }

    /// <param name="entities">(relative world XZ from player, color) — already player-relative.</param>
    public void SetDots(List<(Vector2 rel, Color col)> dots)
    {
        _dots.Clear();
        _dots.AddRange(dots);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var c = new Vector2(Radius, Radius);
        DrawCircle(c, Radius, new Color(0, 0, 0, 0.45f));
        if (_art is not null && _artWorld.Size.X > 0)
        {
            // A textured disc: each rim vertex is a world point Range away from the player, looked up
            // in the map image by the same transform the big map uses (top of the image is max z).
            const int n = 48;
            var pts = new Vector2[n]; var uvs = new Vector2[n]; var cols = new Color[n];
            for (int i = 0; i < n; i++)
            {
                float a = Mathf.Tau * i / n;
                var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Radius;
                float wx = _me.X + d.X / Radius * Range;     // east is right
                float wz = _me.Y - d.Y / Radius * Range;     // north is up
                pts[i] = c + d;
                uvs[i] = new Vector2((wx - _artWorld.Position.X) / _artWorld.Size.X,
                                     (_artWorld.End.Y - wz) / _artWorld.Size.Y);
                cols[i] = new Color(1, 1, 1, 0.85f);
            }
            DrawPolygon(pts, cols, uvs, _art);
        }
        DrawArc(c, Radius, 0, Mathf.Tau, 48, new Color(1, 1, 1, 0.25f), 1.5f);
        DrawArc(c, Radius * 0.5f, 0, Mathf.Tau, 32, new Color(1, 1, 1, 0.12f), 1f);
        // player at center (small triangle pointing up = north)
        DrawColoredPolygon(new[] { c + new Vector2(0, -6), c + new Vector2(-4, 5), c + new Vector2(4, 5) },
                           new Color(1f, 0.95f, 0.3f));
        foreach (var (rel, col) in _dots)
        {
            // Godot XZ offset -> radar px: Godot +X is west and +Z is north, so both flip.
            var p = c + new Vector2(-rel.X, -rel.Y) / Range * Radius;
            if (p.DistanceTo(c) > Radius) continue;
            DrawCircle(p, 3f, col);
        }
    }
}
