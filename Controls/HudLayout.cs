using System.Collections.Generic;
using Godot;

namespace Vellichor.Controls;

/// Persists per-element HUD customisation for the movable/scalable HUD (WoW-style layout editing): a
/// position offset from the element's default anchor, plus a scale and opacity. Saved to
/// user://hudlayout.cfg as [dx, dy, scale%, alpha%]. Deltas (not absolute positions) keep the coded
/// defaults authoritative, so a reset is just "clear the entry" and new default layouts still apply.
public static class HudLayout
{
    public readonly record struct Entry(Vector2 Offset, float Scale, float Alpha);

    private const string Path = "user://hudlayout.cfg";
    private static readonly Dictionary<string, Entry> Entries = new();
    private static bool _loaded;

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        var cfg = new ConfigFile();
        if (cfg.Load(Path) != Error.Ok) return;
        foreach (var key in cfg.GetSectionKeys("elements"))
        {
            var a = cfg.GetValue("elements", key).AsInt32Array();
            if (a.Length >= 2)
                Entries[key] = new Entry(new Vector2(a[0], a[1]),
                                         a.Length > 2 ? a[2] / 100f : 1f,
                                         a.Length > 3 ? a[3] / 100f : 1f);
        }
    }

    public static Entry Get(string name) => Entries.TryGetValue(name, out var e) ? e : new Entry(Vector2.Zero, 1f, 1f);

    public static void SetOffset(string name, Vector2 offset)
    { var e = Get(name); Entries[name] = e with { Offset = offset }; Save(); }

    public static void SetScale(string name, float scale)
    { var e = Get(name); Entries[name] = e with { Scale = Mathf.Clamp(scale, 0.5f, 2.5f) }; Save(); }

    public static void SetAlpha(string name, float alpha)
    { var e = Get(name); Entries[name] = e with { Alpha = Mathf.Clamp(alpha, 0.15f, 1f) }; Save(); }

    public static void ResetAll() { Entries.Clear(); Save(); }

    private static void Save()
    {
        var cfg = new ConfigFile();
        foreach (var kv in Entries)
            cfg.SetValue("elements", kv.Key, new int[]
            { (int)kv.Value.Offset.X, (int)kv.Value.Offset.Y, (int)(kv.Value.Scale * 100), (int)(kv.Value.Alpha * 100) });
        cfg.Save(Path);
    }
}
