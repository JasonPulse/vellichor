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
    /// Our own Lua modules for one framework: stand-ins for what it ships natively (Windower's pack, Ashita's
    /// struct) or generates (Windower's resources). Each framework's sit beside its surface code
    /// (Addon/Windower/LuaLibs, Addon/Ashita/LuaLibs), so it is clear which framework a module serves.
    public static string ShimLibs(string framework) =>
        Godot.ProjectSettings.GlobalizePath($"res://Addon/{framework}/LuaLibs").Replace("\\", "/");

    private readonly LuaState _lua = new();
    // Per direction, this addon's handlers in registration order. `isEvent` marks a framework dispatcher
    // that takes the whole event; the rest are the older (id, data) primitive kept for self-tests.
    private readonly List<(int fnRef, bool isEvent)> _incoming = new();
    private readonly List<(int fnRef, bool isEvent)> _outgoing = new();
    private readonly List<int> _prerender = new();
    // Text dispatchers, one per framework surface that registered, in the same shared order as packets.
    private readonly List<int> _textIn = new();
    private readonly List<int> _textOut = new();
    private readonly Func<XiHeadless.Game.WorldState?> _state;
    // Keep the generic-primitive delegates alive for the state's lifetime.
    private readonly LuaState.LuaCFunction _regIn, _regOut, _regPre, _regInEvt, _regOutEvt, _regText, _fs, _nowUs, _partyMember;
    // Framework API surfaces (each holds its own delegates + installs its globals/prelude).
    // This host's entries in the shared chains, kept so Dispose can take them out again. Without that, an
    // addon that failed to load left hooks pointing at a freed Lua state and the next packet crashed.
    private readonly PacketEventHook _pktIn, _pktOut;
    private readonly TextEventHook _txtIn, _txtOut;
    private bool _disposed;
    private readonly Windower.WindowerApi _windower;
    private readonly Ashita.AshitaApi _ashita;

    public AddonHost(Func<XiHeadless.Game.WorldState?>? state = null)
    {
        _state = state ?? (() => null);
        _regIn = RegisterIncoming;
        _regOut = RegisterOutgoing;
        _regPre = RegisterPrerender;
        _regInEvt = RegisterIncomingEvent;
        _regOutEvt = RegisterOutgoingEvent;
        _regText = RegisterTextEvent;
        _fs = Fs;
        _nowUs = NowUs;
        _partyMember = PartyMember;
        // Generic hook primitives (shared by every framework surface). Registered before the surfaces so
        // their preludes can call them. The *_event pair is what the Windower and Ashita surfaces use: their
        // dispatcher gets the whole event and answers (blocked, modified).
        _lua.RegisterGlobal("register_incoming", _regIn);
        _lua.RegisterGlobal("register_outgoing", _regOut);
        _lua.RegisterGlobal("__vellichor_register_incoming_event", _regInEvt);
        _lua.RegisterGlobal("__vellichor_register_outgoing_event", _regOutEvt);
        _lua.RegisterGlobal("__vellichor_register_prerender", _regPre);
        _lua.RegisterGlobal("__vellichor_register_text_event", _regText);
        _lua.RegisterGlobal("__vellichor_fs", _fs);
        _lua.RegisterGlobal("__vellichor_now_us", _nowUs);
        _lua.RegisterGlobal("__vellichor_party_member", _partyMember);
        // One entry per addon per direction in the shared chain, so addons run in load order and each sees
        // what earlier ones did, blocks included.
        _pktIn = e => Run(_incoming, e);
        _pktOut = e => Run(_outgoing, e);
        _txtIn = e => RunText(_textIn, e);
        _txtOut = e => RunText(_textOut, e);
        // Addons from both frameworks build Windows paths (data\settings.xml). Every file call maps them
        // to this machine's separators, so a file lands in a folder rather than in a name with backslashes.
        var pathErr = _lua.DoString(PathPrelude);
        if (pathErr != null) throw new InvalidOperationException($"path prelude failed: {pathErr}");
        // Install both framework surfaces on the shared state (windower.* and ashita.* don't collide).
        _windower = new Windower.WindowerApi(_lua, _state);
        _ashita = new Ashita.AshitaApi(_lua, _state);
        // Join the shared chains only now. The preludes above run outside the gate, and the Windower one
        // registers an incoming hook partway through; joining first let the network thread call into the
        // state mid-prelude, which corrupted it ("attempt to index a boolean value" at res.jobs[id]).
        PacketHooks.OnIncomingEvent(_pktIn);
        PacketHooks.OnOutgoingEvent(_pktOut);
        TextHooks.OnIncoming(_txtIn);
        TextHooks.OnOutgoing(_txtOut);
    }

    private const string PathPrelude = @"
        do
            local function localpath(p)
                if type(p) ~= 'string' then return p end
                return __vellichor_fs('path', p)
            end
            local open, lines, lf, df, rm, mv = io.open, io.lines, loadfile, dofile, os.remove, os.rename
            io.open = function(p, m) return open(localpath(p), m) end
            io.lines = function(p, ...) if p == nil then return lines() end return lines(localpath(p), ...) end
            loadfile = function(p, ...) return lf(localpath(p), ...) end
            dofile = function(p) return df(localpath(p)) end
            os.remove = function(p) return rm(localpath(p)) end
            os.rename = function(a, b) return mv(localpath(a), localpath(b)) end
        end";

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
            // A chain snapshot taken just before Dispose can still call in; the state is gone by then.
            if (_disposed) return default!;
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
    /// Raise a Windower event. Each argument reaches Lua as the type it has here: a number for an int or double
    /// (Windower's status change, zone change and buff ids are numbers, and GearSwap indexes res tables with them),
    /// a string otherwise (command words stay strings even when they look like numbers, as in Windower).
    public void RaiseEvent(string name, params object[] args) => Locked<object?>(() =>
    {
        var sb = new System.Text.StringBuilder("windower.raise_event('").Append(Escape(name)).Append('\'');
        foreach (var a in args)
            if (a is int or long or double or float) sb.Append(", ").Append(System.Convert.ToString(a, System.Globalization.CultureInfo.InvariantCulture));
            else sb.Append(", '").Append(Escape(a?.ToString() ?? "")).Append('\'');
        sb.Append(')');
        _lua.DoString(sb.ToString());
        return null;
    });

    /// True if this addon lists `word` in _addon.commands (Windower's command aliases, case-insensitive).
    public bool OwnsCommand(string word) => EvalString($@"
        local w = ('{Escape(word)}'):lower()
        for _, c in ipairs(_addon and _addon.commands or {{}}) do
            if tostring(c):lower() == w then return 'yes' end
        end
        return 'no'") == "yes";

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n");

    /// Call every registered 'prerender' handler once. The host loop calls this each frame.
    public void Tick() => Locked<object?>(() =>
    {
        foreach (var r in _prerender) _lua.CallVoid(r);
        return null;
    });

    private int RegisterIncoming(IntPtr l) { if (_lua.ArgIsFunction(1)) _incoming.Add((_lua.RefArg(1), false)); return 0; }
    private int RegisterOutgoing(IntPtr l) { if (_lua.ArgIsFunction(1)) _outgoing.Add((_lua.RefArg(1), false)); return 0; }
    private int RegisterIncomingEvent(IntPtr l) { if (_lua.ArgIsFunction(1)) _incoming.Add((_lua.RefArg(1), true)); return 0; }
    private int RegisterOutgoingEvent(IntPtr l) { if (_lua.ArgIsFunction(1)) _outgoing.Add((_lua.RefArg(1), true)); return 0; }
    /// __vellichor_register_text_event('in' | 'out', fn).
    private int RegisterTextEvent(IntPtr l)
    {
        if (!_lua.ArgIsFunction(2)) return 0;
        (_lua.ArgStr(1) == "out" ? _textOut : _textIn).Add(_lua.RefArg(2));
        return 0;
    }
    private int RegisterPrerender(IntPtr l) { if (_lua.ArgIsFunction(1)) _prerender.Add(_lua.RefArg(1)); return 0; }

    private void Run(List<(int fnRef, bool isEvent)> handlers, PacketEvent e) => Locked<object?>(() =>
    {
        foreach (var (r, isEvent) in handlers)
        {
            if (isEvent) { _lua.CallPacketEvent(r, e); continue; }
            // The older primitive stops at a block, as it always did.
            if (e.Blocked) continue;
            var (blocked, nd) = _lua.CallHook(r, e.Id, e.Modified);
            if (blocked) e.Blocked = true;
            else if (nd is not null) e.Modified = nd;
        }
        return null;
    });

    /// __vellichor_fs(op, path[, arg, dirs]): the one filesystem implementation behind ashita.fs and
    /// windower's file calls. Paths may use either slash. get_dir returns the names (not paths) in a folder
    /// that match the ECMAScript filter: files only, or files and folders when `dirs` is true (Windower).
    private int Fs(IntPtr l)
    {
        string op = _lua.ArgStr(1) ?? "", path = LocalPath(_lua.ArgStr(2));
        try
        {
            switch (op)
            {
                case "path": _lua.PushStr(path); return 1;
                case "exists": _lua.PushBool(System.IO.File.Exists(path) || System.IO.Directory.Exists(path)); return 1;
                case "file_exists": _lua.PushBool(System.IO.File.Exists(path)); return 1;
                case "dir_exists": _lua.PushBool(System.IO.Directory.Exists(path)); return 1;
                case "create_dir": System.IO.Directory.CreateDirectory(path); _lua.PushBool(true); return 1;
                case "remove":
                    if (System.IO.Directory.Exists(path)) System.IO.Directory.Delete(path, true);
                    else System.IO.File.Delete(path);
                    _lua.PushBool(true); return 1;
                case "rename": System.IO.File.Move(path, LocalPath(_lua.ArgStr(3)), true); _lua.PushBool(true); return 1;
                case "size": _lua.PushInt(System.IO.File.Exists(path) ? new System.IO.FileInfo(path).Length : 0); return 1;
                case "get_dir":
                {
                    _lua.NewTable();
                    if (!System.IO.Directory.Exists(path)) return 1;
                    var re = new System.Text.RegularExpressions.Regex(_lua.ArgStr(3) ?? ".*", System.Text.RegularExpressions.RegexOptions.ECMAScript);
                    int i = 0;
                    bool dirs = _lua.ArgBool(4);
                    foreach (var f in dirs ? System.IO.Directory.GetFileSystemEntries(path) : System.IO.Directory.GetFiles(path))
                    {
                        string n = System.IO.Path.GetFileName(f);
                        if (re.IsMatch(n)) { _lua.PushStr(n); _lua.RawSetIndex(++i); }
                    }
                    return 1;
                }
            }
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { }
        _lua.PushBool(false);
        return 1;
    }

    // Where an addon's "../libs/" points when the framework's libs come from the user's install rather than a
    // folder beside the addons (AddonLibs.Resolve). Windower's logger loads ../libs/logger.xml that way.
    private string? _siblingLibs, _libs;

    /// Tell the host which libs folder its addons run against, so "../libs/" from an addon reaches it.
    public void UseLibs(string addonsFolder, string libs)
    {
        string sibling = System.IO.Path.GetFullPath(System.IO.Path.Combine(addonsFolder, AddonLoader.LibsFolder));
        string full = System.IO.Path.GetFullPath(libs);
        if (sibling.TrimEnd('/') == full.TrimEnd('/')) return;
        _siblingLibs = sibling.TrimEnd('/') + "/";
        _libs = full.TrimEnd('/') + "/";
    }

    /// An addon's path in this machine's form: backslashes become slashes, doubled separators collapse, and
    /// a path into the addons' libs folder goes to the libs actually in use.
    private string LocalPath(string? p)
    {
        if (string.IsNullOrEmpty(p)) return "";
        var s = p.Replace('\\', '/');
        while (s.Contains("//")) s = s.Replace("//", "/");
        if (_siblingLibs != null && System.IO.Path.IsPathRooted(s))
        {
            string full = System.IO.Path.GetFullPath(s);
            if (full.StartsWith(_siblingLibs, StringComparison.OrdinalIgnoreCase)) return _libs + full[_siblingLibs.Length..];
        }
        return s;
    }

    // One wall clock for every addon timer (Windower's coroutine.schedule, Ashita's qpc). os.clock is CPU
    // time, which stalls while the process waits and so made timers run slow.
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    /// __vellichor_now_us(): microseconds on a monotonic wall clock.
    private int NowUs(IntPtr l) { _lua.PushNum(Clock.Elapsed.TotalMilliseconds * 1000.0); return 1; }

    /// __vellichor_party_member(slot): one party slot for both frameworks (Ashita GetParty, Windower
    /// get_party). Slot 0 is the player, 1-5 the other members ordered by server
    /// id (our party table does not keep the server's slot order yet). Nil for an empty slot. Vitals of a
    /// member in another zone are what the server sent, which is zero.
    private int PartyMember(IntPtr l)
    {
        var ws = _state();
        int slot = (int)_lua.ArgInt(1);
        if (ws is null || slot < 0 || slot > 5) { _lua.PushNil(); return 1; }
        if (slot == 0)
        {
            _lua.NewTable();
            _lua.SetStr("name", ws.MyName ?? ""); _lua.SetInt("id", ws.MyId); _lua.SetInt("index", ws.MyIndex);
            _lua.SetInt("hp", ws.Hp); _lua.SetInt("mp", ws.Mp); _lua.SetInt("tp", ws.Tp);
            _lua.SetInt("hpp", ws.Hpp); _lua.SetInt("mpp", ws.Mpp); _lua.SetInt("zone", ws.ZoneId);
            _lua.SetInt("mjob", ws.MainJob); _lua.SetInt("mjoblvl", ws.MainJobLevel);
            _lua.SetInt("sjob", ws.SubJob); _lua.SetInt("sjoblvl", ws.SubJobLevel);
            return 1;
        }
        XiHeadless.Game.PartyMember[] others;
        try { others = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.OrderBy(
                  System.Linq.Enumerable.Where(ws.PartyMembers.Values, m => m.Id != ws.MyId), m => m.Id)); }
        catch (InvalidOperationException) { others = Array.Empty<XiHeadless.Game.PartyMember>(); }
        if (slot > others.Length) { _lua.PushNil(); return 1; }
        var p = others[slot - 1];
        _lua.NewTable();
        _lua.SetStr("name", p.Name); _lua.SetInt("id", p.Id);
        _lua.SetInt("index", ws.Entities.TryGetValue(p.Id, out var e) ? e.Index : 0);
        _lua.SetInt("hpp", p.Hpp); _lua.SetInt("mpp", p.Mpp);
        _lua.SetInt("zone", p.Zone == 0 ? ws.ZoneId : p.Zone);
        _lua.SetInt("mjob", p.MainJob); _lua.SetInt("mjoblvl", p.MainJobLevel);
        _lua.SetInt("sjob", p.SubJob); _lua.SetInt("sjoblvl", p.SubJobLevel);
        return 1;
    }

    private void RunText(List<int> handlers, TextEvent e) => Locked<object?>(() =>
    {
        foreach (var r in handlers) _lua.CallTextEvent(r, e);
        return null;
    });

    public void Dispose()
    {
        PacketHooks.RemoveIncomingEvent(_pktIn);
        PacketHooks.RemoveOutgoingEvent(_pktOut);
        TextHooks.RemoveIncoming(_txtIn);
        TextHooks.RemoveOutgoing(_txtOut);
        Locked<object?>(() => { _lua.Dispose(); _disposed = true; return null; });
    }
}
