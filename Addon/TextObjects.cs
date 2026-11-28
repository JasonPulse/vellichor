using System.Collections.Concurrent;
using Godot;

namespace Vellichor.Addon;

/// <summary>
/// Windower's on-screen text objects and primitives (windower.text, windower.prim). The Lua side forwards
/// every change here and TextLayer draws whatever is visible. Names are Windower's own (its texts library makes them unique).
/// </summary>
public static class TextObjects
{
    public sealed class Obj
    {
        public string Text = "";
        public float X, Y;
        public bool Visible;
        public int Size = 12;
        public Color Color = Colors.White;
        public Color Bg = new(0, 0, 0, 0.5f);
        public bool BgVisible = true;
        public bool Bold;
        public bool Prim;                  // a windower.prim rectangle (or image) rather than text
        public float W, H;
        public string Texture = "";
        public int Version;
    }

    public static readonly ConcurrentDictionary<string, Obj> All = new();

    /// One change from Lua: the object's name, the field, and up to four numbers or a string.
    public static void Apply(string name, string field, string s, double a, double b, double c, double d)
    {
        if (field == "delete") { All.TryRemove(name, out _); return; }
        var o = All.GetOrAdd(name, _ => new Obj());
        switch (field)
        {
            case "text": o.Text = s; break;
            case "location": o.X = (float)a; o.Y = (float)b; break;
            case "visibility": o.Visible = a != 0; break;
            case "font_size": o.Size = (int)a; break;
            case "color": o.Color = new Color((float)b / 255f, (float)c / 255f, (float)d / 255f, (float)a / 255f); break;
            case "bg_color": o.Bg = new Color((float)b / 255f, (float)c / 255f, (float)d / 255f, (float)a / 255f); break;
            case "bg_visibility": o.BgVisible = a != 0; break;
            case "bold": o.Bold = a != 0; break;
            case "prim": o.Prim = true; break;
            case "size": o.W = (float)a; o.H = (float)b; break;
            case "texture": o.Texture = s; break;
        }
        o.Version++;
    }
}

/// <summary>Draws the visible windower.text objects, one Label each, in screen pixels like Windower.</summary>
public partial class TextLayer : CanvasLayer
{
    private readonly System.Collections.Generic.Dictionary<string, (Label label, StyleBoxFlat box, int version)> _labels = new();
    private readonly System.Collections.Generic.Dictionary<string, (TextureRect rect, int version)> _prims = new();

    private void DrawPrim(string name, TextObjects.Obj o)
    {
        if (!_prims.TryGetValue(name, out var p))
        {
            var rect = new TextureRect { MouseFilter = Control.MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                                         StretchMode = TextureRect.StretchModeEnum.Scale };
            AddChild(rect);
            _prims[name] = p = (rect, -1);
        }
        if (p.version == o.Version) return;
        // A prim with no image is a filled rectangle: a white pixel tinted by its colour.
        Texture2D? tex = null;
        if (o.Texture.Length > 0 && System.IO.File.Exists(o.Texture))
        {
            var img = Image.LoadFromFile(o.Texture);
            if (img is not null) tex = ImageTexture.CreateFromImage(img);
        }
        if (tex is null) { var px = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8); px.Fill(Colors.White); tex = ImageTexture.CreateFromImage(px); }
        p.rect.Texture = tex;
        p.rect.Position = new Vector2(o.X, o.Y);
        p.rect.Size = new Vector2(o.W, o.H);
        p.rect.Modulate = o.Color;
        p.rect.Visible = o.Visible;
        _prims[name] = (p.rect, o.Version);
    }

    public override void _Ready() => Layer = 50;

    public override void _Process(double delta)
    {
        foreach (var (name, o) in TextObjects.All)
        {
            if (o.Prim) { DrawPrim(name, o); continue; }
            if (!_labels.TryGetValue(name, out var l))
            {
                var box = new StyleBoxFlat { ContentMarginLeft = 4, ContentMarginRight = 4, ContentMarginTop = 2, ContentMarginBottom = 2 };
                var label = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
                label.AddThemeStyleboxOverride("normal", box);
                AddChild(label);
                _labels[name] = l = (label, box, -1);
            }
            if (l.version == o.Version) continue;
            l.label.Text = o.Text;
            l.label.Position = new Vector2(o.X, o.Y);
            l.label.Visible = o.Visible && o.Text.Length > 0;
            l.label.AddThemeFontSizeOverride("font_size", o.Size + 4);
            l.label.AddThemeColorOverride("font_color", o.Color);
            l.box.BgColor = o.BgVisible ? o.Bg : new Color(0, 0, 0, 0);
            _labels[name] = (l.label, l.box, o.Version);
        }
        foreach (var name in System.Linq.Enumerable.ToArray(_labels.Keys))
            if (!TextObjects.All.ContainsKey(name)) { _labels[name].label.QueueFree(); _labels.Remove(name); }
        foreach (var name in System.Linq.Enumerable.ToArray(_prims.Keys))
            if (!TextObjects.All.ContainsKey(name)) { _prims[name].rect.QueueFree(); _prims.Remove(name); }
    }
}
