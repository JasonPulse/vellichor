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

    public AddonLoader(Func<XiHeadless.Game.WorldState?>? state = null) => _state = state ?? (() => null);

    /// Load every addon under the given absolute folder (each `<name>/<name>.lua`). Returns how many loaded.
    /// Errors in one addon are isolated and logged; they never abort the others.
    public int LoadFolder(string absFolder, string kind)
    {
        int n = 0;
        if (!Directory.Exists(absFolder)) return 0;
        foreach (var dir in Directory.GetDirectories(absFolder))
        {
            var name = Path.GetFileName(dir);
            var main = Path.Combine(dir, name + ".lua");
            if (!File.Exists(main)) continue;
            try
            {
                var host = new AddonHost(_state);
                var err = host.Load(File.ReadAllText(main));
                if (err != null) { GD.Print($"[addon] {kind} '{name}' error: {err}"); host.Dispose(); continue; }
                _hosts.Add(host);
                GD.Print($"[addon] loaded {kind} '{name}'");
                n++;
            }
            catch (Exception e) { GD.Print($"[addon] {kind} '{name}' failed: {e.Message}"); }
        }
        return n;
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
    public void RaiseEvent(string name, params string[] args)
    {
        foreach (var h in _hosts) { try { h.RaiseEvent(name, args); } catch { } }
    }

    public void Tick() { foreach (var h in _hosts) h.Tick(); }

    public void Dispose() { foreach (var h in _hosts) h.Dispose(); _hosts.Clear(); }
}
