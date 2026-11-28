using System.Collections.Generic;
using Godot;

namespace Vellichor.Controls;

/// The rebindable in-game actions. Escape / Enter / Y / N stay fixed (system keys), so they aren't here.
public enum GameAction
{
    MainMenu, Magic, Abilities, WeaponSkill, Items, Attack, RangedAttack, Check, Rest, Target, Sit,
    Follow, AutoRun, Walk, EditHud, Help, Map, HotbarPalette, FirstPerson, LockOn, MoveForward, MoveBack, MoveLeft, MoveRight,
}

/// Loads, stores and persists the key (plus Ctrl modifier) bound to each <see cref="GameAction"/>.
/// Backed by user://keybinds.cfg so a player's remaps survive restarts. HandleGameKey consults Match;
/// the Config menu edits via Set/Reset.
public static class KeyBindings
{
    private const string Path = "user://keybinds.cfg";

    private static readonly Dictionary<GameAction, (Key key, bool ctrl)> Defaults = new()
    {
        [GameAction.MainMenu]    = (Key.Minus, false),
        [GameAction.Magic]       = (Key.M, true),
        [GameAction.Abilities]   = (Key.J, true),
        [GameAction.WeaponSkill] = (Key.W, true),
        [GameAction.Items]       = (Key.I, true),
        [GameAction.Attack]      = (Key.A, true),
        [GameAction.RangedAttack] = (Key.R, true),
        [GameAction.Check]       = (Key.C, true),
        [GameAction.Rest]        = (Key.H, true),
        [GameAction.Target]      = (Key.Tab, false),
        [GameAction.Sit]         = (Key.End, false),
        [GameAction.Follow]      = (Key.F, false),
        [GameAction.AutoRun]     = (Key.Home, false),
        [GameAction.Walk]        = (Key.Backslash, false),
        [GameAction.EditHud]     = (Key.Insert, false),
        [GameAction.Help]        = (Key.F1, false),
        [GameAction.Map]         = (Key.M, false),
        // Ctrl+Tab: plain Tab is target cycling, and Match takes the first binding, so sharing it left the
        // palette unreachable.
        [GameAction.HotbarPalette] = (Key.Tab, true),
        [GameAction.FirstPerson] = (Key.V, false),
        [GameAction.LockOn]      = (Key.L, false),
        [GameAction.MoveForward] = (Key.W, false),
        [GameAction.MoveBack]    = (Key.S, false),
        [GameAction.MoveLeft]    = (Key.A, false),
        [GameAction.MoveRight]   = (Key.D, false),
    };

    private static readonly Dictionary<GameAction, (Key key, bool ctrl)> Map = new(Defaults);

    /// Default bindings that share a key and Ctrl state (only the first would ever fire). Empty is right.
    public static List<string> DefaultClashes()
    {
        var seen = new Dictionary<(Key, bool), GameAction>();
        var clashes = new List<string>();
        foreach (var kv in Defaults)
        {
            if (seen.TryGetValue(kv.Value, out var other)) clashes.Add($"{other} and {kv.Key} on {(kv.Value.ctrl ? "Ctrl+" : "")}{kv.Value.key}");
            else seen[kv.Value] = kv.Key;
        }
        return clashes;
    }

    public static (Key key, bool ctrl) Get(GameAction a) => Map.TryGetValue(a, out var b) ? b : Defaults[a];

    /// Which action a keypress triggers, or null. Ctrl match is exact so `A` and `Ctrl+A` never collide.
    public static GameAction? Match(Key key, bool ctrl)
    {
        foreach (var kv in Map)
            if (kv.Value.key == key && kv.Value.ctrl == ctrl) return kv.Key;
        return null;
    }

    /// Whether a held action's key is down right now (movement is held, not pressed once).
    public static bool Held(GameAction a)
    {
        var (key, ctrl) = Get(a);
        return key != Key.None && Input.IsPhysicalKeyPressed(key) && (!ctrl || Input.IsKeyPressed(Key.Ctrl));
    }

    public static void Set(GameAction a, Key key, bool ctrl)
    {
        // Clear any other action holding this combo so a binding is never ambiguous.
        foreach (var other in new List<GameAction>(Map.Keys))
            if (other != a && Map[other].key == key && Map[other].ctrl == ctrl)
                Map[other] = (Key.None, false);
        Map[a] = (key, ctrl);
        Save();
    }

    public static void ResetDefaults()
    {
        foreach (var kv in Defaults) Map[kv.Key] = kv.Value;
        Save();
    }

    public static readonly (GameAction Action, string Label)[] All =
    {
        (GameAction.MainMenu, "Main menu"), (GameAction.Magic, "Magic"), (GameAction.Abilities, "Abilities"),
        (GameAction.WeaponSkill, "Weapon skill"), (GameAction.Items, "Items"), (GameAction.Attack, "Attack / engage"),
        (GameAction.RangedAttack, "Ranged attack"),
        (GameAction.Check, "Check target"), (GameAction.Rest, "Rest / heal"), (GameAction.Target, "Cycle target"),
        (GameAction.Sit, "Sit / stand"), (GameAction.Follow, "Follow target"), (GameAction.AutoRun, "Auto-run"),
        (GameAction.Walk, "Walk / run toggle"), (GameAction.EditHud, "Edit HUD layout"), (GameAction.Help, "Toggle help"),
        (GameAction.Map, "Zone map"), (GameAction.HotbarPalette, "Next hotbar palette"),
        (GameAction.FirstPerson, "First / third person"),
        (GameAction.LockOn, "Lock on to target"),
        (GameAction.MoveForward, "Move forward"), (GameAction.MoveBack, "Move back"),
        (GameAction.MoveLeft, "Move left"), (GameAction.MoveRight, "Move right"),
    };

    /// Human-readable label for a binding, e.g. "Ctrl+M", "Tab", "(unbound)".
    public static string Label(GameAction a)
    {
        var (key, ctrl) = Get(a);
        if (key == Key.None) return "(unbound)";
        return (ctrl ? "Ctrl+" : "") + KeyName(key);
    }

    private static string KeyName(Key key) => key switch
    {
        Key.Minus => "-", Key.Tab => "Tab", Key.End => "End", _ => OS.GetKeycodeString(key),
    };

    public static void Load()
    {
        var cfg = new ConfigFile();
        if (cfg.Load(Path) != Error.Ok) return;
        foreach (var kv in Defaults)
        {
            string name = kv.Key.ToString();
            if (!cfg.HasSectionKey("keys", name)) continue;
            var arr = cfg.GetValue("keys", name).AsInt32Array();
            if (arr.Length == 2) Map[kv.Key] = ((Key)arr[0], arr[1] != 0);
        }
        DedupeCollisions(); // a hand-edited / stale file could bind two actions to one combo; last wins
    }

    // Ensure no two actions share the same non-None combo (Match would otherwise hide one of them). The
    // earliest action in enum order keeps the combo; a later duplicate falls back to its own default when that
    // is free, else is unbound. A file saved with old defaults put the hotbar palette on plain Tab beside
    // Target, and unbinding it left the palette with no key at all.
    private static void DedupeCollisions()
    {
        var used = new HashSet<(Key, bool)>();
        var losers = new List<GameAction>();
        foreach (GameAction a in System.Enum.GetValues<GameAction>())
        {
            if (!Map.TryGetValue(a, out var b) || b.key == Key.None) continue;
            if (!used.Add(b)) losers.Add(a);
        }
        foreach (var a in losers)
        {
            if (Defaults.TryGetValue(a, out var d) && d.key != Key.None && used.Add(d)) Map[a] = d;
            else Map[a] = (Key.None, false);
        }
    }

    private static void Save()
    {
        var cfg = new ConfigFile();
        foreach (var kv in Map)
            cfg.SetValue("keys", kv.Key.ToString(), new int[] { (int)kv.Value.key, kv.Value.ctrl ? 1 : 0 });
        cfg.Save(Path);
    }
}
