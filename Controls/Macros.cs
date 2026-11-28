using System.Collections.Generic;
using Godot;

namespace Vellichor.Controls;

/// Retail-style macros: 40 books, each of 10 sets, each set holding a Ctrl bar and an Alt bar of ten
/// slots, and each slot a name plus up to six command lines. Only the current book and set are bound to
/// the keys, which is how retail works; changing set swaps both bars at once. Persisted to
/// user://macros.cfg. Execution is the host's job (Main parses each line and routes it to the existing
/// verbs); this type only stores and persists them.
public static class Macros
{
    private const string Path = "user://macros.cfg";
    public const int Palettes = 2;   // 0 = Ctrl, 1 = Alt
    public const int Slots = 10;     // keys 1..9,0
    public const int MaxLines = 6;
    public const int Books = 40;
    public const int SetsPerBook = 10;

    public sealed class Macro { public string Name = ""; public List<string> Lines = new(); }

    // [book, set, palette, slot]. Books and sets are 0-based here and shown 1-based.
    private static readonly Macro[,,,] Grid = new Macro[Books, SetsPerBook, Palettes, Slots];
    private static int _book, _set;
    private static bool _loaded;

    /// The book and set the keys are bound to, 1-based for display.
    public static int CurrentBook { get { Load(); return _book + 1; } }
    public static int CurrentSet { get { Load(); return _set + 1; } }

    public static void UseBook(int book1)
    {
        Load();
        if (book1 < 1 || book1 > Books) return;
        _book = book1 - 1;
        if (!Transient) Save();
    }

    public static void UseSet(int set1)
    {
        Load();
        if (set1 < 1 || set1 > SetsPerBook) return;
        _set = set1 - 1;
        if (!Transient) Save();
    }

    /// How many slots of a set are filled, for a menu row that has to say whether a set is worth opening.
    public static int FilledIn(int book1, int set1)
    {
        Load();
        if (book1 < 1 || book1 > Books || set1 < 1 || set1 > SetsPerBook) return 0;
        int n = 0;
        for (int p = 0; p < Palettes; p++)
            for (int s = 0; s < Slots; s++)
                if (Grid[book1 - 1, set1 - 1, p, s] is { } m && (m.Name.Length > 0 || m.Lines.Count > 0)) n++;
        return n;
    }

    public static string PaletteName(int p) => p == 0 ? "Ctrl" : "Alt";

    /// A slot of the CURRENT book and set, which is what the keys fire.
    public static Macro Get(int palette, int slot) => Get(CurrentBook, CurrentSet, palette, slot);

    public static Macro Get(int book1, int set1, int palette, int slot)
    {
        Load();
        if (book1 < 1 || book1 > Books || set1 < 1 || set1 > SetsPerBook
            || palette < 0 || palette >= Palettes || slot < 0 || slot >= Slots) return new Macro();
        return Grid[book1 - 1, set1 - 1, palette, slot] ??= new Macro();
    }

    /// When true, Set changes the in-memory palettes but never writes the file. Harnesses set this so a
    /// test macro cannot end up in the player's real palette, which is exactly what happened once with the
    /// client settings and once with the HUD layout. Mirrors ClientSettings.Transient.
    public static bool Transient;

    public static void Set(int palette, int slot, string name, IEnumerable<string> lines)
        => Set(CurrentBook, CurrentSet, palette, slot, name, lines);

    public static void Set(int book1, int set1, int palette, int slot, string name, IEnumerable<string> lines)
    {
        Load();
        if (book1 < 1 || book1 > Books || set1 < 1 || set1 > SetsPerBook
            || palette < 0 || palette >= Palettes || slot < 0 || slot >= Slots) return;
        var m = new Macro { Name = name };
        foreach (var l in lines) { if (m.Lines.Count >= MaxLines) break; if (!string.IsNullOrWhiteSpace(l)) m.Lines.Add(l.Trim()); }
        Grid[book1 - 1, set1 - 1, palette, slot] = m;
        if (!Transient) Save();
    }

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        SeedDefaults();
        var cfg = new ConfigFile();
        if (cfg.Load(Path) != Error.Ok) return;
        _book = Mathf.Clamp((int)cfg.GetValue("current", "book", 1) - 1, 0, Books - 1);
        _set = Mathf.Clamp((int)cfg.GetValue("current", "set", 1) - 1, 0, SetsPerBook - 1);
        for (int b = 0; b < Books; b++)
            for (int t = 0; t < SetsPerBook; t++)
                for (int p = 0; p < Palettes; p++)
                    for (int s = 0; s < Slots; s++)
                    {
                        // Book 1 set 1 keeps the old section names, so a macros.cfg written before books
                        // existed still loads into the book the keys start on.
                        string sec = b == 0 && t == 0 ? $"p{p}" : $"b{b + 1}s{t + 1}p{p}";
                        string key = $"s{s}";
                        if (!cfg.HasSectionKey(sec, key)) continue;
                        var arr = cfg.GetValue(sec, key).AsStringArray();
                        if (arr.Length == 0) continue;
                        var m = new Macro { Name = arr[0] };
                        for (int i = 1; i < arr.Length && m.Lines.Count < MaxLines; i++) m.Lines.Add(arr[i]);
                        Grid[b, t, p, s] = m;
                    }
    }

    // A couple of useful starters so the palette isn't blank on a fresh install.
    private static void SeedDefaults()
    {
        Grid[0, 0, 0, 0] = new Macro { Name = "Attack", Lines = { "/attack" } };
        Grid[0, 0, 0, 1] = new Macro { Name = "Check", Lines = { "/check" } };
        Grid[0, 0, 0, 2] = new Macro { Name = "Heal", Lines = { "/heal" } };
        Grid[0, 0, 1, 0] = new Macro { Name = "Wave", Lines = { "/emote 8" } };
        Grid[0, 0, 1, 1] = new Macro { Name = "Sit", Lines = { "/sit" } };
    }

    private static void Save()
    {
        var cfg = new ConfigFile();
        cfg.SetValue("current", "book", _book + 1);
        cfg.SetValue("current", "set", _set + 1);
        for (int b = 0; b < Books; b++)
            for (int t = 0; t < SetsPerBook; t++)
                for (int p = 0; p < Palettes; p++)
                    for (int s = 0; s < Slots; s++)
                    {
                        var m = Grid[b, t, p, s];
                        if (m is null || (string.IsNullOrEmpty(m.Name) && m.Lines.Count == 0)) continue;
                        var arr = new string[1 + m.Lines.Count];
                        arr[0] = m.Name;
                        m.Lines.CopyTo(arr, 1);
                        cfg.SetValue(b == 0 && t == 0 ? $"p{p}" : $"b{b + 1}s{t + 1}p{p}", $"s{s}", arr);
                    }
        cfg.Save(Path);
    }
}
