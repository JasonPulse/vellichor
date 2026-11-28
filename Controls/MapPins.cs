using System.Collections.Generic;
using Godot;

namespace Vellichor.Controls;

/// The player's own map pins, per zone, kept in user://mappins.cfg. Retail lets you mark places on the map
/// and they survive a logout; the flag that was already there is a single temporary mark, which is a
/// different thing and stays as it is.
public static class MapPins
{
    private const string Path = "user://mappins.cfg";
    public const int MaxPerZone = 8;   // retail's map holds a handful; enough to not clutter the view

    private static readonly Dictionary<int, List<Vector2>> Pins = new();   // zone -> (world X, world Z)
    private static bool _loaded;

    public static IReadOnlyList<Vector2> For(int zone)
    {
        Load();
        return Pins.TryGetValue(zone, out var l) ? l : (IReadOnlyList<Vector2>)System.Array.Empty<Vector2>();
    }

    /// Add a pin, or remove the one already within `near` world units of this spot (so the same click both
    /// places and clears). Returns true when a pin was added.
    public static bool Toggle(int zone, Vector2 worldXz, float near = 6f)
    {
        Load();
        if (!Pins.TryGetValue(zone, out var list)) Pins[zone] = list = new List<Vector2>();
        int hit = list.FindIndex(p => p.DistanceTo(worldXz) <= near);
        if (hit >= 0) { list.RemoveAt(hit); Persist(); return false; }
        if (list.Count >= MaxPerZone) list.RemoveAt(0);   // oldest falls off rather than refusing the click
        list.Add(worldXz);
        Persist();
        return true;
    }

    public static void Clear(int zone)
    {
        Load();
        if (Pins.Remove(zone)) Persist();
    }

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        var cfg = new ConfigFile();
        if (cfg.Load(Path) != Error.Ok) return;
        foreach (var key in cfg.GetSectionKeys("pins"))
        {
            if (!int.TryParse(key, out var zone)) continue;
            var arr = cfg.GetValue("pins", key).AsFloat32Array();
            var list = new List<Vector2>();
            for (int i = 0; i + 1 < arr.Length; i += 2) list.Add(new Vector2(arr[i], arr[i + 1]));
            if (list.Count > 0) Pins[zone] = list;
        }
    }

    private static void Persist()
    {
        var cfg = new ConfigFile();
        foreach (var (zone, list) in Pins)
        {
            if (list.Count == 0) continue;
            var arr = new float[list.Count * 2];
            for (int i = 0; i < list.Count; i++) { arr[i * 2] = list[i].X; arr[i * 2 + 1] = list[i].Y; }
            cfg.SetValue("pins", zone.ToString(), arr);
        }
        cfg.Save(Path);
    }
}
