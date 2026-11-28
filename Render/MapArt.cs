using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using Vellichor.Dat;

namespace Vellichor.Render;

/// <summary>
/// The game's own painted map for a zone, out of the DATs it ships in.
///
/// One IMG chunk per DAT, 512 by 512, paletted in the base game and DXT3 in the expansions, both of
/// which <see cref="ImgDecoder"/> reads. Which DAT belongs to which zone comes from
/// data/map-images.json, built by tools/map-images.py; the file id in that index is what
/// <see cref="DatArchive"/> resolves, so a mod pack dropped in as an XIPivot overlay (the FFXI
/// Remapster 2048 art, for one) is picked up without any further work.
///
/// A zone can have several images: floors of a dungeon, or halves of a long map. Index 0 is the one
/// shown until there is a floor picker.
/// </summary>
public sealed class MapArt
{
    /// One map image as the index describes it, before it is decoded.
    public readonly record struct Entry(int Index, string Image, string Dat, int FileId, int Width, int Height,
                                        Rect2 MapRect, float Scale);

    /// The world rectangle (server x across, z up) one of a zone's maps covers, or null without a
    /// scale for it. The transform, from tools/map-scales.py: px = x / s - x0, py = -z / s - y0, so
    /// the image spans x from x0*s to (x0 + w)*s and z from -(y0 + h)*s to -y0*s.
    public Rect2? WorldRect(int zone, int which = 0)
    {
        if (Describe(zone, which) is not { } e || e.Scale <= 0 || e.MapRect.Size.X <= 0) return null;
        float s = e.Scale;
        var r = e.MapRect;
        return new Rect2(r.Position.X * s, -(r.Position.Y + r.Size.Y) * s, r.Size.X * s, r.Size.Y * s);
    }

    private readonly Dictionary<int, List<Entry>> _byZone = new();
    private readonly Dictionary<string, ImageTexture?> _decoded = new();
    private readonly DatArchive? _dat;
    private readonly string _root;

    public MapArt(DatArchive? dat, string installRoot, string dataDir)
    {
        _dat = dat;
        _root = installRoot;
        var scales = new Dictionary<(int zone, int index), float>();
        try { scales = LoadScales(Path.Combine(dataDir, "map-scales.json")); }
        catch (System.Exception e) when (e is IOException or JsonException) { }
        try { Load(Path.Combine(dataDir, "map-images.json"), scales); }
        catch (System.Exception e) when (e is IOException or JsonException) { }
    }

    /// data/map-scales.json: zone -> image index -> { scale }, from tools/map-scales.py.
    private static Dictionary<(int, int), float> LoadScales(string path)
    {
        var d = new Dictionary<(int, int), float>();
        if (!File.Exists(path)) return d;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var zone in doc.RootElement.EnumerateObject())
        {
            if (!int.TryParse(zone.Name, out var z)) continue;
            foreach (var img in zone.Value.EnumerateObject())
                if (int.TryParse(img.Name, out var i) && img.Value.TryGetProperty("scale", out var sc))
                    d[(z, i)] = sc.GetSingle();
        }
        return d;
    }

    private void Load(string path, Dictionary<(int, int), float> scales)
    {
        if (!File.Exists(path)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var zone in doc.RootElement.EnumerateObject())
        {
            if (!int.TryParse(zone.Name, out var zoneId)) continue;
            var list = new List<Entry>();
            foreach (var e in zone.Value.EnumerateArray())
            {
                // The four corners are in map units; only the rectangle they span matters here.
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                if (e.TryGetProperty("corners", out var corners) && corners.ValueKind == JsonValueKind.Array)
                    foreach (var c in corners.EnumerateArray())
                    {
                        float cx = c[0].GetSingle(), cy = c[1].GetSingle();
                        x0 = Mathf.Min(x0, cx); y0 = Mathf.Min(y0, cy);
                        x1 = Mathf.Max(x1, cx); y1 = Mathf.Max(y1, cy);
                    }
                var rect = x1 > x0 ? new Rect2(x0, y0, x1 - x0, y1 - y0) : new Rect2();
                int index = e.GetProperty("index").GetInt32();
                list.Add(new Entry(
                    index,
                    e.GetProperty("image").GetString() ?? "",
                    e.GetProperty("dat").GetString() ?? "",
                    e.TryGetProperty("fileId", out var fid) && fid.ValueKind == JsonValueKind.Number ? fid.GetInt32() : -1,
                    e.GetProperty("width").GetInt32(),
                    e.GetProperty("height").GetInt32(),
                    rect,
                    scales.TryGetValue((zoneId, index), out var sc) ? sc : 0f));
            }
            list.Sort((a, b) => a.Index - b.Index);
            if (list.Count > 0) _byZone[zoneId] = list;
        }
    }

    /// How many maps this zone has (floors or sections). 0 when the index has none.
    public int Count(int zone) => _byZone.TryGetValue(zone, out var l) ? l.Count : 0;

    /// The index entry for one of a zone's maps, or null.
    public Entry? Describe(int zone, int which = 0)
        => _byZone.TryGetValue(zone, out var l) && which >= 0 && which < l.Count ? l[which] : null;

    /// The decoded texture for one of a zone's maps, or null when the DAT is missing or unreadable.
    /// Decoded once per image and kept: a 512 by 512 RGBA map is a megabyte, and there are not many.
    public ImageTexture? Texture(int zone, int which = 0)
    {
        if (Describe(zone, which) is not { } e) return null;
        if (_decoded.TryGetValue(e.Image, out var cached)) return cached;
        _decoded[e.Image] = null;   // remember the failure too, so a missing DAT is not retried per frame

        byte[]? raw = null;
        // The file id goes through DatArchive, which checks mod overlays before the install. The path
        // from the index is the fallback for an install whose tables do not list the id.
        if (e.FileId >= 0 && _dat is not null)
            try { raw = _dat.ReadFileId(e.FileId); } catch { }
        if (raw is null && _root.Length > 0)
        {
            string path = Path.Combine(_root, e.Dat.Replace('/', Path.DirectorySeparatorChar));
            try { if (File.Exists(path)) raw = File.ReadAllBytes(path); } catch { }
        }
        if (raw is null) return null;

        foreach (var c in ChunkReader.Walk(raw))
        {
            if (c.Type != 0x20) continue;
            ImgTexture? img;
            try { img = ImgDecoder.Decode(raw[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)]); }
            catch { continue; }
            if (img is null) continue;
            var image = Image.CreateFromData(img.Width, img.Height, false, Image.Format.Rgba8, img.Rgba);
            var tex = ImageTexture.CreateFromImage(image);
            _decoded[e.Image] = tex;
            return tex;
        }
        return null;
    }
}
