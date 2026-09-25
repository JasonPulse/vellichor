using System;
using System.Collections.Generic;
using XiHeadless.Net;

namespace Vellichor.Addon;

/// Owns the LuaJIT state addons run in and the framework-agnostic plumbing: the generic packet-hook
/// primitives (register_incoming/outgoing/prerender), the wiring into the client's PacketHooks pipeline,
/// and per-frame Tick. The framework-specific surfaces are installed on top and kept in their own folders
/// so it is clear what invokes what: Addon/Windower/WindowerApi (windower.*) and Addon/Ashita/AshitaApi
/// (ashita.* / AshitaCore). Windower Lua addons load from `addons/`, Ashita addons from `plugins/`.
///
/// Threading: PacketHooks fire on the network thread. LuaJIT states are not thread-safe, so a live client
/// must marshal these calls onto one Lua thread (TODO Phase 7). The offline self-test drives them single-threaded.
public sealed class AddonHost : IDisposable
{
    private readonly LuaState _lua = new();
    private readonly List<int> _incoming = new();
    private readonly List<int> _outgoing = new();
    private readonly List<int> _prerender = new();
    private readonly Func<XiHeadless.Game.WorldState?> _state;
    // Keep the generic-primitive delegates alive for the state's lifetime.
    private readonly LuaState.LuaCFunction _regIn, _regOut, _regPre;
    // Framework API surfaces (each holds its own delegates + installs its globals/prelude).
    private readonly Windower.WindowerApi _windower;
    private readonly Ashita.AshitaApi _ashita;

    public AddonHost(Func<XiHeadless.Game.WorldState?>? state = null)
    {
        _state = state ?? (() => null);
        _regIn = RegisterIncoming;
        _regOut = RegisterOutgoing;
        _regPre = RegisterPrerender;
        // Generic hook primitives (shared by every framework surface). Registered before the surfaces so
        // their preludes can call them.
        _lua.RegisterGlobal("register_incoming", _regIn);
        _lua.RegisterGlobal("register_outgoing", _regOut);
        _lua.RegisterGlobal("__vellichor_register_prerender", _regPre);
        PacketHooks.OnIncoming((id, data) => Run(_incoming, id, data));
        PacketHooks.OnOutgoing((id, data) => Run(_outgoing, id, data));
        // Install both framework surfaces on the shared state (windower.* and ashita.* don't collide).
        _windower = new Windower.WindowerApi(_lua, _state);
        _ashita = new Ashita.AshitaApi(_lua, _state);
    }

    // A LuaJIT state is single-threaded: two threads inside it at once corrupts it. Packet hooks fire on
    // the network thread while prerender handlers and console evaluation fire on the main thread, so every
    // entry into this state goes through one gate. C# Monitor is reentrant, so Lua code that sends a packet
    // (and re-enters through the outgoing hook on the same thread) is fine; a genuine cross-thread overlap
    // waits instead of racing. Windower semantics require a hook's block/rewrite answer synchronously, so
    // this serialises rather than deferring to the main thread.
    private readonly object _gate = new();

    /// True while some thread is inside this Lua state. Only for diagnostics and the self-test.
    public bool Busy { get; private set; }

    /// Longest a hook has ever waited at the gate, in milliseconds. Surfaces contention if an addon's
    /// prerender handler is slow enough to stall the network thread.
    public double MaxGateWaitMs { get; private set; }

    private T Locked<T>(Func<T> body)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        lock (_gate)
        {
            double waited = sw.Elapsed.TotalMilliseconds;
            if (waited > MaxGateWaitMs) MaxGateWaitMs = waited;
            bool outer = !Busy;
            Busy = true;
            try { return body(); }
            finally { if (outer) Busy = false; }
        }
    }

    /// Load + run an addon chunk (its top level registers events). Returns an error string or null.
    public string? Load(string luaSource) => Locked(() => _lua.DoString(luaSource));

    /// Run a chunk and return its top result as a string (for tests). Prefixes "ERR:" on a Lua error.
    public string? EvalString(string luaSource) => Locked(() =>
    {
        var e = _lua.DoString(luaSource);
        return e != null ? $"ERR:{e}" : _lua.ToStr(-1);
    });

    /// Fire a named Windower event at this addon's handlers, e.g. 'addon command', 'login', 'status change'.
    /// Arguments are passed as strings, which covers every event the client raises. Errors inside an addon
    /// are swallowed by the Lua side so one misbehaving addon cannot break the client.
    public void RaiseEvent(string name, params string[] args) => Locked<object?>(() =>
    {
        var sb = new System.Text.StringBuilder("windower.raise_event('").Append(Escape(name)).Append('\'');
        foreach (var a in args) sb.Append(", '").Append(Escape(a)).Append('\'');
        sb.Append(')');
        _lua.DoString(sb.ToString());
        return null;
    });

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n");

    /// Call every registered 'prerender' handler once. The host loop calls this each frame.
    public void Tick() => Locked<object?>(() =>
    {
        foreach (var r in _prerender) _lua.CallVoid(r);
        return null;
    });

    private int RegisterIncoming(IntPtr l) { if (_lua.ArgIsFunction(1)) _incoming.Add(_lua.RefArg(1)); return 0; }
    private int RegisterOutgoing(IntPtr l) { if (_lua.ArgIsFunction(1)) _outgoing.Add(_lua.RefArg(1)); return 0; }
    private int RegisterPrerender(IntPtr l) { if (_lua.ArgIsFunction(1)) _prerender.Add(_lua.RefArg(1)); return 0; }

    private byte[]? Run(List<int> refs, int id, byte[] data) => Locked(() =>
    {
        foreach (var r in refs)
        {
            var (blocked, nd) = _lua.CallHook(r, id, data);
            if (blocked) return (byte[]?)null;
            if (nd is not null) data = nd;
        }
        return data;
    });

    public void Dispose() => Locked<object?>(() => { _lua.Dispose(); return null; });
}
