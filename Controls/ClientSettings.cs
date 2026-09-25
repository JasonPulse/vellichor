using System.Collections.Generic;
using Godot;

namespace Vellichor.Controls;

/// The client settings store. Deliberately a generic string key/value map behind typed helpers, because the
/// goal is the FULL retail-client settings surface exposed as API (addons require settings to exist and be
/// readable/settable even when our UI presents them differently, or not at all). Persisted to
/// user://settings.cfg. Typed helpers exist for the ones the client itself acts on (window size/mode).
public static class ClientSettings
{
    private const string Path = "user://settings.cfg";
    private static readonly Dictionary<string, string> Values = new();   // user overrides (persisted)
    private static bool _loaded;

    /// The retail-client config surface. EVERY key exists and is readable/settable even when the client
    /// itself ignores it, because addons expect the surface to be complete (Jason's directive: how we
    /// display a setting is our choice, the API call must be there). Values here are defaults only; user
    /// changes go to Values and are the only thing persisted.
    private static readonly Dictionary<string, string> Defaults = new()
    {
        // --- window / graphics ---
        ["window.width"] = "1152", ["window.height"] = "648", ["window.mode"] = "0",
        ["graphics.gamma"] = "100", ["graphics.vsync"] = "1", ["graphics.fps_limit"] = "0",
        ["graphics.mipmapping"] = "1", ["graphics.bump_mapping"] = "1", ["graphics.texture_compression"] = "0",
        ["graphics.environment_animation"] = "2", ["graphics.shadows"] = "1", ["graphics.footstep_effects"] = "1",
        ["graphics.weather_effects"] = "1", ["graphics.draw_distance"] = "100", ["graphics.aspect_ratio"] = "0",
        ["graphics.animation_framerate"] = "1", ["graphics.status_icon_style"] = "0",
        // --- sound ---
        ["sound.master"] = "100", ["sound.bgm"] = "100", ["sound.se"] = "100", ["sound.ambient"] = "100",
        ["sound.system"] = "100", ["sound.play_in_background"] = "0",
        // --- ui / hud ---
        ["ui.font_size"] = "12", ["ui.scale"] = "100", ["ui.chat_opacity"] = "90",
        ["ui.log_lines"] = "200", ["ui.timestamps"] = "0", ["ui.name_display"] = "1",
        ["ui.hp_bar_display"] = "1", ["ui.target_cursor"] = "1", ["ui.split_chat_windows"] = "0",
        ["ui.chat_window_count"] = "1", ["ui.show_party_list"] = "1", ["ui.show_radar"] = "1",
        // --- chat filters (retail exposes a large filter surface; addons read these) ---
        ["chat.filter.say"] = "0", ["chat.filter.shout"] = "0", ["chat.filter.yell"] = "0",
        ["chat.filter.tell"] = "0", ["chat.filter.party"] = "0", ["chat.filter.linkshell"] = "0",
        ["chat.filter.linkshell2"] = "0", ["chat.filter.emote"] = "0", ["chat.filter.system"] = "0",
        ["chat.filter.battle_self"] = "0", ["chat.filter.battle_party"] = "0", ["chat.filter.battle_other"] = "0",
        ["chat.filter.item_drops"] = "0", ["chat.filter.exp"] = "0", ["chat.filter.sales"] = "0",
        // --- gameplay / misc ---
        ["misc.auto_target"] = "1", ["misc.auto_sort_inventory"] = "0", ["misc.ignore_invites"] = "0",
        ["misc.ignore_trades"] = "0", ["misc.ignore_help"] = "0", ["misc.region_info"] = "1",
        ["misc.mouse_look_invert"] = "0", ["misc.camera_speed"] = "50", ["misc.walk_toggle"] = "0",
    };

    public const string KeyWindowW = "window.width";
    public const string KeyWindowH = "window.height";
    public const string KeyWindowMode = "window.mode";   // 0 windowed, 1 borderless, 2 fullscreen

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        var cfg = new ConfigFile();
        if (cfg.Load(Path) != Error.Ok) return;
        foreach (var section in cfg.GetSections())
            foreach (var key in cfg.GetSectionKeys(section))
                Values[$"{section}.{key}"] = cfg.GetValue(section, key).AsString();
    }

    /// Value if the user set one, else the documented default, else null (unknown key).
    public static string? Get(string key)
        => Values.TryGetValue(key, out var v) ? v : (Defaults.TryGetValue(key, out var d) ? d : null);
    public static int GetInt(string key, int def) => int.TryParse(Get(key), out var v) ? v : def;
    public static bool GetBool(string key, bool def) => Get(key) is { } s ? s == "1" || s.ToLowerInvariant() == "true" : def;

    public static void Set(string key, string value) { Values[key] = value; if (!Transient) Save(); }
    public static void SetInt(string key, int value) => Set(key, value.ToString());
    public static void SetBool(string key, bool value) => Set(key, value ? "1" : "0");

    /// Every known setting key: the full documented surface plus any user-added keys. Lets an addon or the
    /// settings screen enumerate what exists.
    public static IEnumerable<string> Keys
    {
        get
        {
            var seen = new HashSet<string>(Defaults.Keys);
            foreach (var k in Values.Keys) seen.Add(k);
            return seen;
        }
    }

    /// How many settings the surface documents (sanity/coverage check).
    public static int SurfaceCount => Defaults.Count;

    /// When true, Set and Reset change the in-memory values but never touch the file. The offline menu
    /// demos turn this on: a demo that seeds a setting to make a screenshot interesting must not leave that
    /// value in the player's real config, which is exactly how a stray window.width=2560 got persisted.
    public static bool Transient;

    /// The shipped default for a key, or null if the key is not part of the surface.
    public static string? Default(string key) => Defaults.TryGetValue(key, out var d) ? d : null;

    /// Whether a key has been changed from its default.
    public static bool IsModified(string key) =>
        Values.TryGetValue(key, out var v) && Defaults.TryGetValue(key, out var d) && v != d;

    /// Put one key back to its shipped default.
    public static void Reset(string key)
    {
        if (Values.Remove(key) && !Transient) Save();
    }

    /// Put every key back to its shipped default.
    public static void ResetAll()
    {
        Values.Clear();
        if (!Transient) Save();
    }

    /// Keys whose name or current value contains the query, case-insensitively. An empty query matches all.
    public static System.Collections.Generic.List<string> Search(string query)
    {
        var hits = new System.Collections.Generic.List<string>();
        foreach (var k in Keys)
        {
            if (query.Length == 0
                || k.Contains(query, System.StringComparison.OrdinalIgnoreCase)
                || (Get(k) ?? "").Contains(query, System.StringComparison.OrdinalIgnoreCase))
                hits.Add(k);
        }
        hits.Sort(System.StringComparer.OrdinalIgnoreCase);
        return hits;
    }

    /// Remember the current window size so it is restored next launch.
    public static void SaveWindowSize()
    {
        var s = DisplayServer.WindowGetSize();
        if (s.X > 0 && s.Y > 0) { Values[KeyWindowW] = s.X.ToString(); Values[KeyWindowH] = s.Y.ToString(); if (!Transient) Save(); }
    }

    /// Apply the persisted window size + mode at startup.
    public static void ApplyWindow()
    {
        int w = GetInt(KeyWindowW, 0), h = GetInt(KeyWindowH, 0);
        if (w >= 640 && h >= 360) DisplayServer.WindowSetSize(new Vector2I(w, h));
        switch (GetInt(KeyWindowMode, 0))
        {
            case 1: DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                    DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, true); break;
            case 2: DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen); break;
            default: DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                     DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, false); break;
        }
    }

    /// Common 16:9 presets the settings screen cycles through.
    public static readonly Vector2I[] SizePresets =
    {
        new(1280, 720), new(1366, 768), new(1600, 900), new(1920, 1080), new(2560, 1440),
    };

    public static readonly string[] ModeNames = { "Windowed", "Borderless", "Fullscreen" };

    private static void Save()
    {
        var cfg = new ConfigFile();
        foreach (var kv in Values)
        {
            int dot = kv.Key.IndexOf('.');
            string section = dot > 0 ? kv.Key[..dot] : "general";
            string key = dot > 0 ? kv.Key[(dot + 1)..] : kv.Key;
            cfg.SetValue(section, key, kv.Value);
        }
        cfg.Save(Path);
    }
}
