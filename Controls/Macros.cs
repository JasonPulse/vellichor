using System.Collections.Generic;
using Godot;

namespace Vellichor.Controls;

/// Retail-style macro palettes: two palettes (Ctrl and Alt) of ten slots, each slot a name plus up to six
/// command lines. Persisted to user://macros.cfg. Execution is the host's job (Main parses each line and
/// routes it to the existing verbs); this type only stores and persists them.
public static class Macros
{
    private const string Path = "user://macros.cfg";
    public const int Palettes = 2;   // 0 = Ctrl, 1 = Alt
    public const int Slots = 10;     // keys 1..9,0
    public const int MaxLines = 6;

    public sealed class Macro { public string Name = ""; public List<string> Lines = new(); }

    private static readonly Macro[,] Grid = new Macro[Palettes, Slots];
    private static bool _loaded;

    public static string PaletteName(int p) => p == 0 ? "Ctrl" : "Alt";

    public static Macro Get(int palette, int slot)
    {
        Load();
        if (palette < 0 || palette >= Palettes || slot < 0 || slot >= Slots) return new Macro();
        return Grid[palette, slot] ??= new Macro();
    }

    /// When true, Set changes the in-memory palettes but never writes the file. Harnesses set this so a
    /// test macro cannot end up in the player's real palette, which is exactly what happened once with the
    /// client settings and once with the HUD layout. Mirrors ClientSettings.Transient.
    public static bool Transient;

    public static void Set(int palette, int slot, string name, IEnumerable<string> lines)
    {
        Load();
        if (palette < 0 || palette >= Palettes || slot < 0 || slot >= Slots) return;
        var m = new Macro { Name = name };
        foreach (var l in lines) { if (m.Lines.Count >= MaxLines) break; if (!string.IsNullOrWhiteSpace(l)) m.Lines.Add(l.Trim()); }
        Grid[palette, slot] = m;
        if (!Transient) Save();
    }

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        SeedDefaults();
        var cfg = new ConfigFile();
        if (cfg.Load(Path) != Error.Ok) return;
        for (int p = 0; p < Palettes; p++)
            for (int s = 0; s < Slots; s++)
            {
                string sec = $"p{p}", key = $"s{s}";
                if (!cfg.HasSectionKey(sec, key)) continue;
                var arr = cfg.GetValue(sec, key).AsStringArray();
                if (arr.Length == 0) continue;
                var m = new Macro { Name = arr[0] };
                for (int i = 1; i < arr.Length && m.Lines.Count < MaxLines; i++) m.Lines.Add(arr[i]);
                Grid[p, s] = m;
            }
    }

    // A couple of useful starters so the palette isn't blank on a fresh install.
    private static void SeedDefaults()
    {
        Grid[0, 0] = new Macro { Name = "Attack", Lines = { "/attack" } };
        Grid[0, 1] = new Macro { Name = "Check", Lines = { "/check" } };
        Grid[0, 2] = new Macro { Name = "Heal", Lines = { "/heal" } };
        Grid[1, 0] = new Macro { Name = "Wave", Lines = { "/emote 8" } };
        Grid[1, 1] = new Macro { Name = "Sit", Lines = { "/sit" } };
    }

    private static void Save()
    {
        var cfg = new ConfigFile();
        for (int p = 0; p < Palettes; p++)
            for (int s = 0; s < Slots; s++)
            {
                var m = Grid[p, s];
                if (m is null || (string.IsNullOrEmpty(m.Name) && m.Lines.Count == 0)) continue;
                var arr = new string[1 + m.Lines.Count];
                arr[0] = m.Name;
                m.Lines.CopyTo(arr, 1);
                cfg.SetValue($"p{p}", $"s{s}", arr);
            }
        cfg.Save(Path);
    }
}
