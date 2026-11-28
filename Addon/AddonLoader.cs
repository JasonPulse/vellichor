using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Vellichor.Addon;

/// Scans the runtime addon folders and loads each addon into its OWN sandbox (one AddonHost = one isolated
/// LuaJIT state per addon), the way Windower/Ashita isolate addons from each other. Windower Lua addons live
/// in `addons/<name>/<name>.lua`; Ashita addons in `plugins/<name>/<name>.lua`. Each loaded addon's packet
/// hooks and prerender handlers fire independently. The host loop calls Tick() on all of them each frame.
public sealed class AddonLoader : IDisposable
{
    private readonly List<AddonHost> _hosts = new();
    private readonly Func<XiHeadless.Game.WorldState?> _state;

    public IReadOnlyList<AddonHost> Hosts => _hosts;

    /// Each framework's own Lua libs sit in a `libs` folder beside its addons, as in a Windower or Ashita
    /// install (addons/libs, plugins/libs); addons find files relative to it (logger loads
    /// ../libs/logger.xml). They are not ours to ship, so those folders are local only.
    public const string LibsFolder = "libs";

    public AddonLoader(Func<XiHeadless.Game.WorldState?>? state = null) => _state = state ?? (() => null);

    /// Load every addon under the given absolute folder (each `<name>/<name>.lua`). Returns how many loaded.
    /// Errors in one addon are isolated and logged; they never abort the others.
    public int LoadFolder(string absFolder, string kind)
    {
        int n = 0;
        if (!Directory.Exists(absFolder)) return 0;
        foreach (var dir in InLoadOrder(absFolder, kind))
        {
            var name = Path.GetFileName(dir);
            if (name == LibsFolder) continue; // shared libraries, not an addon
            var main = Path.Combine(dir, name + ".lua");
            if (!File.Exists(main)) continue;
            try
            {
                var host = new AddonHost(_state);
                string libs = AddonLibs.Resolve(absFolder, kind);
                host.UseLibs(absFolder, libs);
                string? err = host.Load(kind == "ashita"
                    ? Ashita.AshitaApi.AddonPrelude(dir, libs)
                    : Windower.WindowerApi.AddonPrelude(dir, libs, AddonLibs.ResolveRes(absFolder)));
                // xpcall with a traceback, so a load failure deep in a library names the addon line that
                // led there instead of only the library line that threw.
                err ??= host.Load($"local ok, e = xpcall(dofile, debug.traceback, [[{main.Replace("\\", "/")}]]) if not ok then error(e, 0) end");
                if (err != null) { GD.Print($"[addon] {kind} '{name}' error: {err}"); host.Dispose(); continue; }
                // Ashita raises 'load' once an addon's file has run; many do their setup there (chatmon loads
                // its settings and rules in it).
                if (kind == "ashita" && host.Load("for _, h in ipairs(_ashita_events['load'] or {}) do h.fn() end") is { } lerr)
                    GD.Print($"[addon] ashita '{name}' load event failed: {lerr}");
                _hosts.Add(host);
                _names[host] = name;
                GD.Print($"[addon] loaded {kind} '{name}'");
                n++;
            }
            catch (Exception e) { GD.Print($"[addon] {kind} '{name}' failed: {e.Message}"); }
        }
        return n;
    }

    /// The addon folders in the order the framework's own startup script names them, then any others in
    /// folder order. Load order decides which addon sees another's packet and text edits first, and the
    /// user sets it there: Windower's scripts/init.txt ("lua load name", "lua l name"), Ashita's
    /// scripts/default.txt ("/addon load name"), looked for beside the addons folder.
    private static IEnumerable<string> InLoadOrder(string absFolder, string kind)
    {
        var dirs = new List<string>(Directory.GetDirectories(absFolder));
        string script = Path.Combine(Path.GetDirectoryName(absFolder.TrimEnd('/', '\\')) ?? absFolder, "scripts",
                                     kind == "ashita" ? "default.txt" : "init.txt");
        var listed = new List<string>();
        if (File.Exists(script))
            foreach (var raw in File.ReadAllLines(script))
            {
                var w = raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                bool load = kind == "ashita"
                    ? w.Length >= 3 && w[0] == "/addon" && w[1] == "load"
                    : w.Length >= 3 && w[0] == "lua" && w[1] is "load" or "l";
                if (load) listed.Add(w[2]);
            }
        foreach (var name in listed)
        {
            int i = dirs.FindIndex(d => Path.GetFileName(d).Equals(name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) { yield return dirs[i]; dirs.RemoveAt(i); }
        }
        foreach (var d in dirs) yield return d;
    }

    /// Load Windower addons from addons/ and Ashita addons from plugins/ (dev: res:// globalized paths).
    public int LoadAll()
    {
        int n = LoadFolder(ProjectSettings.GlobalizePath("res://addons"), "windower");
        n += LoadFolder(ProjectSettings.GlobalizePath("res://plugins"), "ashita");
        return n;
    }

    /// Per-frame tick: run every addon's prerender handlers.
    /// Fire a Windower event at every loaded addon.
    public void RaiseEvent(string name, params object[] args)
    {
        foreach (var h in _hosts) { try { h.RaiseEvent(name, args); } catch { } }
    }

    /// Route one // command: 'addon command' (arguments only) to each addon that owns the first word,
    /// otherwise 'unhandled command' (every word) to all. Returns how many addons owned it.
    public int Command(string[] parts)
    {
        // Windower's console "lua invoke <addon> <function> [args]" (or "lua i"): call a global function in
        // that addon's Lua state. GearSwap re-runs its user environment this way.
        if (parts.Length >= 4 && parts[0] == "lua" && parts[1] is "invoke" or "i")
        {
            foreach (var h in _hosts)
                if (_names.TryGetValue(h, out var n) && n.Equals(parts[2], StringComparison.OrdinalIgnoreCase))
                {
                    var sb = new System.Text.StringBuilder($"local f = _G['{Esc(parts[3])}'] if type(f) == 'function' then f(");
                    for (int i = 4; i < parts.Length; i++) sb.Append(i > 4 ? ", " : "").Append('\'').Append(Esc(parts[i])).Append('\'');
                    sb.Append(") end");
                    try { if (h.Load(sb.ToString()) is { } ierr) GD.Print($"[addon] lua invoke {n}.{parts[3]} failed: {ierr}"); } catch { }
                    return 1;
                }
            return 0;
        }
        int owners = 0;
        var args = parts[1..];
        foreach (var h in _hosts)
            if (h.OwnsCommand(parts[0])) { owners++; try { h.RaiseEvent("addon command", args); } catch { } }
        if (owners == 0) RaiseEvent("unhandled command", parts);
        return owners;
    }

    /// Test hook: evaluate a Lua expression inside one addon's state and return it as text.
    public string Eval(string addon, string expression)
    {
        foreach (var h in _hosts)
            if (_names.TryGetValue(h, out var n) && n.Equals(addon, StringComparison.OrdinalIgnoreCase))
                return h.EvalString("return tostring(" + expression + ")") ?? "nil";
        return $"(no addon '{addon}')";
    }

    private readonly Dictionary<AddonHost, string> _names = new();
    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("'", "\\'");

    public void Tick() { foreach (var h in _hosts) h.Tick(); }

    public void Dispose() { foreach (var h in _hosts) h.Dispose(); _hosts.Clear(); }
}
