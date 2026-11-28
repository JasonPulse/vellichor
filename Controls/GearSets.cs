using Godot;

namespace Vellichor.Controls;

/// Named gear presets (like GearSwap sets). Each set is 16 equip-slot item ids (0 = leave/empty), stored
/// by item id so it survives inventory slots shuffling. Persisted to user://gearsets.cfg. Applying a set
/// finds each item in the bags and equips it; the caller (Main) does the inventory lookup + equip.
public static class GearSets
{
    private const string Path = "user://gearsets.cfg";
    public const int Count = 200;   // retail's Equip. Set count

    private static readonly ushort[]?[] Sets = new ushort[]?[Count + 1]; // 1..Count used
    private static bool _loaded;

    public static bool Has(int n) => n >= 1 && n <= Count && Sets[n] is { } s && System.Array.Exists(s, id => id != 0);

    public static ushort[]? Get(int n) => n >= 1 && n <= Count ? Sets[n] : null;

    public static void Save(int n, ushort[] items16)
    {
        if (n < 1 || n > Count || items16.Length != 16) return;
        Sets[n] = (ushort[])items16.Clone();
        Persist();
    }

    /// A short label for a set row: how many pieces it holds, or "(empty)".
    public static string Label(int n)
    {
        if (Get(n) is not { } s) return "(empty)";
        int pieces = 0;
        foreach (var id in s) if (id != 0) pieces++;
        return pieces == 0 ? "(empty)" : $"{pieces} pieces";
    }

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        var cfg = new ConfigFile();
        if (cfg.Load(Path) != Error.Ok) return;
        for (int n = 1; n <= Count; n++)
        {
            if (!cfg.HasSectionKey("sets", n.ToString())) continue;
            var arr = cfg.GetValue("sets", n.ToString()).AsInt32Array();
            if (arr.Length != 16) continue;
            var s = new ushort[16];
            for (int i = 0; i < 16; i++) s[i] = (ushort)arr[i];
            Sets[n] = s;
        }
    }

    private static void Persist()
    {
        var cfg = new ConfigFile();
        for (int n = 1; n <= Count; n++)
        {
            if (Sets[n] is not { } s) continue;
            var arr = new int[16];
            for (int i = 0; i < 16; i++) arr[i] = s[i];
            cfg.SetValue("sets", n.ToString(), arr);
        }
        cfg.Save(Path);
    }
}
