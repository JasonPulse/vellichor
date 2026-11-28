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
        // Modern effects (xi-on-mac's set and defaults), all behind graphics.modern so off is the retail look.
        // Percentages: ambient occlusion strength, bloom intensity and threshold, saturation, contrast.
        ["graphics.modern"] = "0", ["graphics.ao"] = "80", ["graphics.bloom"] = "30",
        ["graphics.bloom_threshold"] = "75", ["graphics.saturation"] = "112", ["graphics.contrast"] = "20",
        ["graphics.god_rays"] = "60",   // god ray strength, percent
        ["graphics.sharpen"] = "30", ["graphics.ao_quality"] = "medium",   // low, medium, high
        ["graphics.gi"] = "0",   // bounce light strength, percent (off by default)
        ["graphics.point_lights"] = "100",   // the zone's own point lights in modern mode, percent (0 = sun only)
        ["graphics.shadow_casters"] = "all",   // all, characters, zone
        ["graphics.blob_shadows"] = "auto",   // auto (only while sun shadows are off), always, never
        ["graphics.sun_shadows"] = "45", ["graphics.indoor_shadows"] = "0",   // shadow strength, percent; indoors scales it
        ["graphics.fog_density"] = "40",   // volumetric fog density in ten-thousandths (xi-on-mac: 0.004)
        ["graphics.character_models"] = "0",   // players drawn as models, nearest first (0 = no limit)
        ["effects.hide_self"] = "0", ["effects.hide_party"] = "0", ["effects.hide_others"] = "0", ["effects.hide_monsters"] = "0",   // 1 hides those actors' action effects
        ["addons.enabled"] = "0",   // 1 loads Windower addons and Ashita addons/plugins on entering the world
        ["install.mod_overlays"] = "",   // XIPivot-style mod roots laid over the install, '|'-separated, first wins
        // chat colour overrides per category (RRGGBB; empty = the default), set with /chatcolor
        ["chat.color.shout"] = "", ["chat.color.tell"] = "", ["chat.color.party"] = "", ["chat.color.linkshell"] = "", ["chat.color.hurt_self"] = "", ["chat.color.hurt_other"] = "", ["chat.color.heal"] = "", ["chat.color.evade"] = "", ["chat.color.buff"] = "", ["chat.color.debuff"] = "", ["chat.color.resist"] = "", ["chat.color.battle"] = "", ["chat.color.system"] = "", ["chat.color.help"] = "", ["chat.color.say"] = "",
        // retail's Hold per category: 1 pins that category's newest line above the log for six seconds
        ["chat.hold.shout"] = "0", ["chat.hold.tell"] = "0", ["chat.hold.party"] = "0", ["chat.hold.linkshell"] = "0", ["chat.hold.hurt_self"] = "0", ["chat.hold.hurt_other"] = "0", ["chat.hold.heal"] = "0", ["chat.hold.evade"] = "0", ["chat.hold.buff"] = "0", ["chat.hold.debuff"] = "0", ["chat.hold.resist"] = "0", ["chat.hold.battle"] = "0", ["chat.hold.system"] = "0", ["chat.hold.help"] = "0", ["chat.hold.say"] = "0",
        ["ui.damage_display"] = "0",   // 0 both, 1 screen (over the target only), 2 log only
        ["ui.names.self"] = "1", ["ui.names.party"] = "1", ["ui.names.others"] = "1", ["ui.names.npcs"] = "1", ["ui.names.monsters"] = "1",
        ["ui.macro_palette"] = "1",   // 1 always shown, 2 only while Ctrl or Alt is held (retail), 0 hidden
        // Retail's second log window: ui.log2 opens it, chat.log2.<category> = 1 sends that category there.
        ["ui.log2"] = "0", ["chat.log2.shout"] = "0", ["chat.log2.tell"] = "0", ["chat.log2.party"] = "0", ["chat.log2.linkshell"] = "0", ["chat.log2.hurt_self"] = "1", ["chat.log2.hurt_other"] = "1", ["chat.log2.heal"] = "1", ["chat.log2.evade"] = "1", ["chat.log2.buff"] = "1", ["chat.log2.debuff"] = "1", ["chat.log2.resist"] = "1", ["chat.log2.battle"] = "1", ["chat.log2.system"] = "0", ["chat.log2.help"] = "0", ["chat.log2.say"] = "0",
        ["ui.chat_idle_fade"] = "0",   // seconds without a new line before the log fades out (0 never)
        ["ui.interface_aspect"] = "0",   // 0 the interface spans the window, 1 a centred 16:9 box
        ["graphics.character_distance"] = "0",   // yalms within which characters draw their model (0 = no limit)
        ["graphics.debug_view"] = "none",   // one effect alone: none, clay, fog, ao, gi, shadow, bloom, unshaded, wireframe, normals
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
        ["chat.language_filter"] = "0", ["chat.term_filter"] = "0",
        // --- gameplay / misc ---
        ["misc.auto_target"] = "1", ["misc.auto_sort_inventory"] = "0", ["misc.ignore_invites"] = "0",
        ["misc.ignore_trades"] = "0", ["misc.ignore_help"] = "0", ["misc.region_info"] = "1",
        ["misc.mouse_look_invert"] = "0", ["misc.camera_speed"] = "50", ["misc.walk_toggle"] = "0",
        // Retail's Mouse option (off leaves the camera and targeting to the keyboard) and its left/right
        // camera direction (1 reverses mouse drag and the arrow keys).
        ["misc.mouse"] = "1", ["misc.camera_invert_x"] = "0",
    };

    /// The keys the client itself reads. Everything else in Defaults exists so the addon API is complete,
    /// but changing it does nothing yet, and the Settings menu says so rather than pretending. Wiring a
    /// key means reading it somewhere in the client and adding it here, in the same change.
    private static readonly HashSet<string> WiredKeys = new()
    {
        "window.width", "window.height", "window.mode", "ui.font_size", "ui.scale", "addons.enabled", "sound.master", "sound.bgm", "sound.se",
        "graphics.vsync", "graphics.fps_limit",
        "graphics.footstep_effects", "graphics.shadows", "graphics.weather_effects", "graphics.modern", "graphics.ao", "graphics.bloom", "graphics.bloom_threshold", "graphics.saturation", "graphics.contrast", "graphics.fog_density", "graphics.draw_distance", "graphics.gamma", "graphics.character_models", "graphics.character_distance", "graphics.debug_view", "ui.interface_aspect", "ui.macro_palette", "ui.chat_idle_fade", "ui.log2", "chat.log2.shout", "chat.log2.tell", "chat.log2.party", "chat.log2.linkshell", "chat.log2.hurt_self", "chat.log2.hurt_other", "chat.log2.heal", "chat.log2.evade", "chat.log2.buff", "chat.log2.debuff", "chat.log2.resist", "chat.log2.battle", "chat.log2.system", "chat.log2.help", "chat.log2.say", "ui.names.self", "ui.names.party", "ui.names.others", "ui.names.npcs", "ui.names.monsters", "ui.damage_display", "install.mod_overlays", "effects.hide_self", "effects.hide_party", "effects.hide_others", "effects.hide_monsters", "graphics.sharpen", "graphics.ao_quality", "graphics.gi", "graphics.point_lights", "graphics.sun_shadows", "graphics.indoor_shadows", "graphics.blob_shadows", "graphics.shadow_casters",
        "ui.chat_opacity", "ui.log_lines", "ui.timestamps", "chat.language_filter", "chat.term_filter",
        "chat.filter.say", "chat.filter.shout", "chat.filter.yell", "chat.filter.tell", "chat.filter.party",
        "chat.filter.linkshell", "chat.filter.linkshell2", "chat.filter.emote", "chat.filter.system", "chat.filter.battle_self", "chat.filter.battle_party", "chat.filter.battle_other", "chat.filter.exp", "chat.filter.item_drops", "ui.show_radar", "ui.show_party_list",
        "misc.camera_speed", "misc.mouse_look_invert", "misc.mouse", "misc.camera_invert_x", "misc.walk_toggle", "misc.auto_sort_inventory",
        "ui.name_display", "ui.hp_bar_display", "ui.target_cursor",
    };

    /// True when the client acts on this key. False means the value is stored and read back faithfully
    /// and nothing else happens.
    public static bool IsWired(string key) => WiredKeys.Contains(key);

    public const string KeyWindowW = "window.width";
    public const string KeyWindowH = "window.height";
    public const string KeyWindowMode = "window.mode";   // 0 windowed, 1 borderless, 2 fullscreen
    public const string KeyAddons = "addons.enabled";

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        ReadFile();
        LoadEnvOverrides();
        // A harness run (render.sh and live.sh always set VELLICHOR_SHOT) never writes back: a walk-toggle test
        // left the player's own client starting in walk mode.
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("VELLICHOR_SHOT"))) Transient = true;
    }

    private static ulong _fileStamp;
    private static ulong _nextCheckMs;

    /// Replace the in-memory values with the file's, so a line removed from the file falls back to its
    /// default instead of keeping its last value.
    private static void ReadFile()
    {
        _fileStamp = FileAccess.FileExists(Path) ? FileAccess.GetModifiedTime(Path) : 0;
        var cfg = new ConfigFile();
        if (cfg.Load(Path) != Error.Ok) return;
        Values.Clear();
        foreach (var section in cfg.GetSections())
            foreach (var key in cfg.GetSectionKeys(section))
                Values[$"{section}.{key}"] = cfg.GetValue(section, key).AsString();
    }

    /// Twice a second, re-read the settings file if something other than this client changed it, so any
    /// value can be tuned in a text editor while the game runs. A test run's env overrides stay on top.
    public static void ReloadIfChanged()
    {
        ulong now = Time.GetTicksMsec();
        if (now < _nextCheckMs) return;
        _nextCheckMs = now + 500;
        ulong stamp = FileAccess.FileExists(Path) ? FileAccess.GetModifiedTime(Path) : 0;
        if (stamp == _fileStamp) return;
        ReadFile();
        _fileStamp = stamp;
        LoadEnvOverrides();
        Version++;
        GD.Print($"[settings] {Path} changed on disk; reloaded {Values.Count} value(s)");
    }

    /// Verification hook: VELLICHOR_SETTINGS="ui.timestamps=2|graphics.fps_limit=30" seeds settings for
    /// one run without touching the player's file, so a live session can prove a setting does something.
    private static void LoadEnvOverrides()
    {
        string env = System.Environment.GetEnvironmentVariable("VELLICHOR_SETTINGS") ?? "";
        if (env.Length == 0) return;
        foreach (var pair in env.Split('|', System.StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            Values[pair[..eq].Trim()] = pair[(eq + 1)..].Trim();
        }
        Transient = true;   // never write a test's values back over the real config
        GD.Print($"[settings] env overrides: {env}");
    }

    /// Value if the user set one, else the documented default, else null (unknown key).
    public static string? Get(string key)
        => Values.TryGetValue(key, out var v) ? v : (Defaults.TryGetValue(key, out var d) ? d : null);
    public static int GetInt(string key, int def) => int.TryParse(Get(key), out var v) ? v : def;
    public static bool GetBool(string key, bool def) => Get(key) is { } s ? s == "1" || s.ToLowerInvariant() == "true" : def;

    public static void Set(string key, string value) { Values[key] = value; Version++; if (!Transient) Save(); }

    /// Bumps on every Set, so a reader can re-apply what it depends on when anything changed.
    public static int Version { get; private set; }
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
        if (!Values.Remove(key)) return;
        Version++;
        if (!Transient) Save();
    }

    /// Put every key back to its shipped default.
    public static void ResetAll()
    {
        Values.Clear();
        Version++;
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
        ApplyFrameRate();
    }

    /// graphics.vsync and graphics.fps_limit. A limit of 0 means uncapped, which is what retail calls off.
    /// Called from ApplyWindow so every path that reopens the window picks the current values up.
    public static void ApplyFrameRate()
    {
        DisplayServer.WindowSetVsyncMode(GetInt("graphics.vsync", 1) != 0
            ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
        int fps = GetInt("graphics.fps_limit", 0);
        Engine.MaxFps = fps > 0 ? fps : 0;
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
        _fileStamp = FileAccess.GetModifiedTime(Path);   // our own write is not an outside edit
    }
}
