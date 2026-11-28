using System.Collections.Generic;
using Godot;

namespace Vellichor.Controls;

/// The synthesis history and favourites the retail menu keeps: the last ten things you tried to make, and
/// a short list of recipes you want to find again. Both are the client's own lists; the server sends
/// neither. Persisted to user://synthlog.cfg.
public static class SynthLog
{
    private const string Path = "user://synthlog.cfg";
    public const int MaxHistory = 10;

    /// One attempt: what came out (0 when it broke) and whether it worked.
    public readonly record struct Attempt(ushort Item, bool Success);

    /// A recipe worth finding again. The server identifies a recipe by where it sits in a craft's list at
    /// a rank, so that is what gets stored, with the product's name for the row.
    public readonly record struct Favourite(int Craft, int Rank, int Index, string Name);

    private static readonly List<Attempt> History = new();
    private static readonly List<Favourite> Favourites = new();
    private static bool _loaded;

    public static IReadOnlyList<Attempt> RecentAttempts { get { Load(); return History; } }
    public static IReadOnlyList<Favourite> SavedRecipes { get { Load(); return Favourites; } }

    public static void Record(ushort item, bool success)
    {
        Load();
        History.Insert(0, new Attempt(item, success));
        while (History.Count > MaxHistory) History.RemoveAt(History.Count - 1);
        Persist();
    }

    /// Add a recipe to the favourites, or take it off if it is already there.
    public static bool ToggleFavourite(int craft, int rank, int index, string name)
    {
        Load();
        int at = Favourites.FindIndex(f => f.Craft == craft && f.Rank == rank && f.Index == index);
        if (at >= 0) { Favourites.RemoveAt(at); Persist(); return false; }
        Favourites.Add(new Favourite(craft, rank, index, name));
        Persist();
        return true;
    }

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        var cfg = new ConfigFile();
        if (cfg.Load(Path) != Error.Ok) return;
        if (cfg.HasSectionKey("history", "items"))
        {
            var items = cfg.GetValue("history", "items").AsInt32Array();
            var ok = cfg.GetValue("history", "success").AsInt32Array();
            for (int i = 0; i < items.Length; i++)
                History.Add(new Attempt((ushort)items[i], i < ok.Length && ok[i] != 0));
        }
        foreach (var key in cfg.GetSectionKeys("favourites"))
        {
            var v = cfg.GetValue("favourites", key).AsInt32Array();
            if (v.Length == 3) Favourites.Add(new Favourite(v[0], v[1], v[2], key));
        }
    }

    private static void Persist()
    {
        var cfg = new ConfigFile();
        var items = new int[History.Count];
        var ok = new int[History.Count];
        for (int i = 0; i < History.Count; i++) { items[i] = History[i].Item; ok[i] = History[i].Success ? 1 : 0; }
        cfg.SetValue("history", "items", items);
        cfg.SetValue("history", "success", ok);
        foreach (var f in Favourites) cfg.SetValue("favourites", f.Name, new[] { f.Craft, f.Rank, f.Index });
        cfg.Save(Path);
    }
}
