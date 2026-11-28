using System;
using System.Runtime.InteropServices;
using Godot;

namespace Vellichor.Addon;

/// A thin wrapper over an embedded LuaJIT (Lua 5.1 + ffi + bit) state. This is the runtime real Windower 4
/// and Ashita addons execute in, so their LuaJIT-only code (ffi, bit, 5.1 semantics) runs unmodified. Only
/// the minimal C API needed to load + run chunks and read results is bound here; the addon API surface is
/// layered on top separately. Native lib: native/<platform>/ (see native/patches/README.md).
public sealed class LuaState : IDisposable
{
    private const string Lib = "luajit";
    private const int LuaMultRet = -1;
    private const int LuaGlobalsIndex = -10002; // 5.1 pseudo-index for the globals table
    private const int LuaRegistryIndex = -10000; // 5.1 pseudo-index for the registry
    private static bool _resolverSet;

    /// A native Lua callback: reads args off the state, pushes results, returns the result count.
    public delegate int LuaCFunction(IntPtr l);

    // Point the "luajit" DllImport at the bundled dylib. Registered once, before the first native call.
    private static void EnsureResolver()
    {
        if (_resolverSet) return;
        _resolverSet = true;
        NativeLibrary.SetDllImportResolver(typeof(LuaState).Assembly, (name, _, _) =>
        {
            if (name != Lib) return IntPtr.Zero;
            // One patched LuaJIT per platform (native/<rid>/). An exported build cannot load a library out of
            // its .pck, so the file ships beside the executable and is looked for there first; the editor and
            // dev runs use the project's native/ folder.
            string file = OperatingSystem.IsWindows() ? "lua51.dll" : OperatingSystem.IsMacOS() ? "libluajit.dylib" : "libluajit.so";
            string rid = OperatingSystem.IsWindows() ? "win-x64" : OperatingSystem.IsMacOS() ? "osx" : "linux-x64";
            foreach (var path in new[]
            {
                System.IO.Path.Combine(System.IO.Path.GetDirectoryName(OS.GetExecutablePath()) ?? "", file),
                ProjectSettings.GlobalizePath($"res://native/{rid}/{file}"),
            })
                if (System.IO.File.Exists(path) && NativeLibrary.TryLoad(path, out var h)) return h;
            return IntPtr.Zero;
        });
    }

    // --- LuaJIT / Lua 5.1 C API (cdecl) ---
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr luaL_newstate();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void luaL_openlibs(IntPtr l);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_close(IntPtr l);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int luaL_loadstring(IntPtr l, [MarshalAs(UnmanagedType.LPUTF8Str)] string s);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int lua_pcall(IntPtr l, int nargs, int nresults, int errfunc);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr lua_tolstring(IntPtr l, int idx, out UIntPtr len);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern double lua_tonumber(IntPtr l, int idx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_settop(IntPtr l, int idx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_pushcclosure(IntPtr l, IntPtr fn, int n);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_setfield(IntPtr l, int idx, [MarshalAs(UnmanagedType.LPUTF8Str)] string k);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_pushinteger(IntPtr l, IntPtr n);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_pushnumber(IntPtr l, double n);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_pushlstring(IntPtr l, byte[] s, UIntPtr len);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern long lua_tointeger(IntPtr l, int idx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int lua_toboolean(IntPtr l, int idx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int lua_type(IntPtr l, int idx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int lua_gettop(IntPtr l);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_rawgeti(IntPtr l, int idx, int n);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int luaL_ref(IntPtr l, int t);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_pushvalue(IntPtr l, int idx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_createtable(IntPtr l, int narr, int nrec);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_pushstring(IntPtr l, [MarshalAs(UnmanagedType.LPUTF8Str)] string s);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_pushnil(IntPtr l);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_pushboolean(IntPtr l, int b);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void lua_rawseti(IntPtr l, int idx, int n);

    private IntPtr _l;
    // Keep delegates we hand to LuaJIT alive for the state's lifetime (else the GC collects the thunk).
    private readonly System.Collections.Generic.List<LuaCFunction> _pinned = new();

    public IntPtr Handle => _l;

    /// Install a global C# function callable from Lua as `name(...)`.
    public void RegisterGlobal(string name, LuaCFunction fn)
    {
        // Every helper below works on _l. Inside a callback that has to be the state that called, which
        // is a coroutine's own thread when Lua code runs in one (Windower's scheduled tasks); pushing onto
        // the main state instead returned whatever sat on the coroutine's stack. So _l follows the caller
        // for the callback's duration and is restored after.
        LuaCFunction bound = l =>
        {
            var outer = _l;
            _l = l;
            try { return fn(l); }
            finally { _l = outer; }
        };
        _pinned.Add(bound); // pin against GC
        lua_pushcclosure(_l, Marshal.GetFunctionPointerForDelegate(bound), 0);
        lua_setfield(_l, LuaGlobalsIndex, name);
    }

    // --- helpers usable inside a callback (idx is 1-based for args) ---
    public int ArgCount() => lua_gettop(_l);
    public long ArgInt(int idx) => lua_tointeger(_l, idx);
    public bool ArgIsFunction(int idx) => lua_type(_l, idx) == 6; // LUA_TFUNCTION
    public bool ArgBool(int idx) => lua_toboolean(_l, idx) != 0;
    public byte[] ArgBytes(int idx)
    {
        var p = lua_tolstring(_l, idx, out var len);
        if (p == IntPtr.Zero) return System.Array.Empty<byte>();
        var b = new byte[(int)len];
        Marshal.Copy(p, b, 0, b.Length);
        return b;
    }
    /// Read a string argument at a callback index. Null when the value is not string-convertible.
    public string? ArgStr(int idx) => ToStr(idx);
    public void PushInt(long n) => lua_pushinteger(_l, (IntPtr)n);
    public void PushNum(double n) => lua_pushnumber(_l, n);
    public void PushBytes(byte[] b) => lua_pushlstring(_l, b, (UIntPtr)b.Length);

    // --- table building (for returning a struct-like table from a callback) ---
    public void NewTable() => lua_createtable(_l, 0, 0);
    public void PushNil() => lua_pushnil(_l);
    public void PushStr(string v) => lua_pushstring(_l, v ?? "");
    public void SetStr(string key, string val) { lua_pushstring(_l, val ?? ""); lua_setfield(_l, -2, key); }
    public void SetInt(string key, long val) { lua_pushinteger(_l, (IntPtr)val); lua_setfield(_l, -2, key); }
    public void SetBool(string key, bool val) { lua_pushboolean(_l, val ? 1 : 0); lua_setfield(_l, -2, key); }
    /// Store the value currently on top of the stack into the table at stack index -2, at array index n
    /// (t[n] = top; pops the value). Use after pushing a value to append it to an outer table.
    public void RawSetIndex(int n) => lua_rawseti(_l, -2, n);
    /// Set table[key] = the value currently on top (pops it); the table is at stack index -2.
    public void SetFieldFromTop(string key) => lua_setfield(_l, -2, key);

    /// Store the function at the top of the stack in the registry and return its ref id (for later calls).
    public int RefTop() => luaL_ref(_l, LuaRegistryIndex);

    /// Ref the argument at a callback index (copies it to the top first). Use to keep a Lua callback.
    public int RefArg(int idx) { lua_pushvalue(_l, idx); return RefTop(); }

    /// Call a stored Lua function (by ref) with (int, bytes). Returns (blocked, bytesOrNull). A Lua return
    /// of false/nil = block; a returned string = rewritten bytes; no return = pass through unchanged.
    public (bool blocked, byte[]? data) CallHook(int fnRef, int id, byte[] data)
    {
        lua_rawgeti(_l, LuaRegistryIndex, fnRef); // push the function
        PushInt(id);
        PushBytes(data);
        if (lua_pcall(_l, 2, 1, 0) != 0) { lua_settop(_l, -2); return (false, data); } // error: pass through
        int t = lua_type(_l, -1);
        (bool, byte[]?) result;
        // Only an explicit false blocks. nil used to block too, so a handler that returned nothing (what most
        // handlers do) would have dropped the packet; nothing relied on that.
        if (t == 1 && !ArgBool(-1)) result = (true, null);                       // false => block
        else if (t == 4) result = (false, ArgBytes(-1));                          // string => rewritten bytes
        else result = (false, data);                                             // anything else => unchanged
        lua_settop(_l, -2); // pop result
        return result;
    }

    public void PushBool(bool b) => lua_pushboolean(_l, b ? 1 : 0);

    /// Hand a whole packet event to a framework dispatcher: `fn(id, original, modified, injected, blocked)`,
    /// which must return `(blocked, modified)`, where modified is a string or nil for "unchanged". Each
    /// framework's prelude translates its own convention onto this, so nothing at this boundary has to guess
    /// what a missing return value means. A Lua error leaves the event untouched.
    public void CallPacketEvent(int fnRef, XiHeadless.Net.PacketEvent e)
    {
        lua_rawgeti(_l, LuaRegistryIndex, fnRef);
        PushInt(e.Id);
        PushBytes(e.Original);
        PushBytes(e.Modified);
        PushBool(e.Injected);
        PushBool(e.Blocked);
        if (lua_pcall(_l, 5, 2, 0) != 0) { lua_settop(_l, -2); return; }
        e.Blocked = ArgBool(-2);
        if (lua_type(_l, -1) == 4) e.Modified = ArgBytes(-1);
        lua_settop(_l, -3);
    }

    /// Call a framework text dispatcher: fn(mode, original, modified, mode_modified, injected, blocked), which
    /// answers (blocked, text|nil, mode|nil). Nil leaves that field as earlier handlers left it.
    public void CallTextEvent(int fnRef, XiHeadless.Net.TextEvent e)
    {
        lua_rawgeti(_l, LuaRegistryIndex, fnRef);
        // Chat text is one byte per character on the wire (Latin-1 here), and addons match on those bytes
        // (0x1E colour codes, 0xFD auto-translate marks), so it crosses as bytes, not re-encoded UTF-8.
        PushInt(e.Mode);
        PushBytes(System.Text.Encoding.Latin1.GetBytes(e.Original));
        PushBytes(System.Text.Encoding.Latin1.GetBytes(e.Modified));
        PushInt(e.ModeModified);
        PushBool(e.Injected);
        PushBool(e.Blocked);
        if (lua_pcall(_l, 6, 3, 0) != 0) { lua_settop(_l, -2); return; }
        e.Blocked = ArgBool(-3);
        if (lua_type(_l, -2) == 4) e.Modified = System.Text.Encoding.Latin1.GetString(ArgBytes(-2));
        if (lua_type(_l, -1) == 3) e.ModeModified = (int)ArgInt(-1);
        lua_settop(_l, -4);
    }

    public LuaState()
    {
        EnsureResolver();
        _l = luaL_newstate();
        if (_l == IntPtr.Zero) throw new InvalidOperationException("luaL_newstate failed (LuaJIT dylib not loaded?)");
        luaL_openlibs(_l);
    }

    /// Compile + run a Lua chunk. Returns null on success (results left on the stack), or the error string.
    public string? DoString(string code)
    {
        if (luaL_loadstring(_l, code) != 0) return PopError();
        if (lua_pcall(_l, 0, LuaMultRet, 0) != 0) return PopError();
        return null;
    }

    /// Read the value at a stack index as a string (idx -1 = top). Null if not convertible.
    public string? ToStr(int idx = -1)
    {
        var p = lua_tolstring(_l, idx, out var len);
        return p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p, (int)len);
    }

    /// Read the value at a stack index as a number (idx -1 = top).
    public double ToNum(int idx = -1) => lua_tonumber(_l, idx);

    /// Call a stored no-argument Lua function (by ref). Errors are swallowed (an addon must not break the loop).
    public void CallVoid(int fnRef)
    {
        lua_rawgeti(_l, LuaRegistryIndex, fnRef);
        if (lua_pcall(_l, 0, 0, 0) != 0) lua_settop(_l, -2); // pop the error
    }

    private string PopError()
    {
        var msg = ToStr(-1) ?? "unknown lua error";
        lua_settop(_l, -2); // pop the error message
        return msg;
    }

    public void Dispose()
    {
        if (_l != IntPtr.Zero) { lua_close(_l); _l = IntPtr.Zero; }
    }
}
