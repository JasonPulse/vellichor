using System;

namespace Vellichor.Addon.Ashita;

/// The Ashita v4 API surface (ashita.*, AshitaCore), installed onto the shared LuaState, kept separate from
/// the Windower surface so it is clear which framework an addon invokes. Ashita addons live in `plugins/`.
///
/// STATUS: structural stub. It establishes ashita.events.register('packet_in'/'packet_out'/'d3d_present', ...)
/// mapped onto the AddonHost's generic hook primitives, plus a minimal AshitaCore skeleton. Full fidelity
/// (the event object with e.blocked / e.data_modified, AshitaCore:GetMemoryManager() etc.) is a follow-up
/// tracked in TODO Phase 10; this gives Ashita addons a home and the right invocation path.
public sealed class AshitaApi
{
    private readonly LuaState _lua;
    private readonly Func<XiHeadless.Game.WorldState?> _state;
    // Ashita's own state-read primitives, deliberately separate from the Windower ones.
    private readonly LuaState.LuaCFunction _player, _target, _userPath;

    public AshitaApi(LuaState lua, Func<XiHeadless.Game.WorldState?> state)
    {
        _lua = lua;
        _state = state;
        _player = GetPlayer;
        _userPath = UserPath;
        _lua.RegisterGlobal("__vellichor_user_path", _userPath);
        _target = GetTarget;
        _lua.RegisterGlobal("__vellichor_ashita_player", _player);
        _lua.RegisterGlobal("__vellichor_ashita_target", _target);
        var err = _lua.DoString(Prelude);
        if (err != null) throw new InvalidOperationException($"ashita prelude failed: {err}");
    }

    // Ashita v4 addons register via ashita.events.register(event, alias, fn). We map packet events onto the
    // same generic hook primitives Windower uses. Ashita's real model passes a mutable event object
    // (e.id / e.data / e.blocked); here we adapt a return-based callback for now and normalise both the
    // (event, alias, fn) and (event, fn) call forms. Full event-object semantics: TODO Phase 10.
    private const string Prelude = @"
        ashita = ashita or {}
        ashita.events = ashita.events or {}
        -- Every registration is recorded by name, not just the three that map to hooks. An Ashita addon that
        -- registers 'command' or 'text_in' and silently never fires looks loaded while doing nothing, which
        -- is harder to notice than an outright error.
        _ashita_events = _ashita_events or {}
        function ashita.events.register(event, alias, fn)
            if fn == nil then fn = alias end          -- allow register(event, fn)
            if type(fn) ~= 'function' then return end
            _ashita_events[event] = _ashita_events[event] or {}
            local list = _ashita_events[event]
            list[#list+1] = fn
            if event == 'packet_in' then
                register_incoming(function(id, data)
                    local e = { id = id, data = data, blocked = false }
                    fn(e)
                    if e.blocked then return false end
                    return e.data
                end)
            elseif event == 'packet_out' then
                register_outgoing(function(id, data)
                    local e = { id = id, data = data, blocked = false }
                    fn(e)
                    if e.blocked then return false end
                    return e.data
                end)
            elseif event == 'd3d_present' or event == 'prerender' then
                __vellichor_register_prerender(fn)
            end
        end
        -- AshitaCore memory-manager reads, in Ashita's method-call shape:
        -- AshitaCore:GetMemoryManager():GetPlayer():GetMainJob() / GetHPP() / GetName() etc.
        local function playerObj()
            local p = __vellichor_ashita_player()
            return {
                GetName        = function() return p.name end,
                GetServerId    = function() return p.id end,
                -- Ashita's login status: 0 not logged in, 1 loading, 2 in game. Addons gate their setup on
                -- this, so it reports the real state rather than a constant.
                GetLoginStatus = function() return (p.name ~= nil and p.name ~= '') and 2 or 0 end,
                GetHP          = function() return p.hp end,
                GetHPP         = function() return p.hpp end,
                GetMP          = function() return p.mp end,
                GetMPP         = function() return p.mpp end,
                GetTP          = function() return p.tp end,
                GetMainJob     = function() return p.main_job_id end,
                GetMainJobLevel= function() return p.main_job_level end,
                GetSubJob      = function() return p.sub_job_id end,
                GetSubJobLevel = function() return p.sub_job_level end,
                GetZoneId      = function() return p.zone end,
            }
        end
        local function targetObj()
            local t = __vellichor_ashita_target()
            if t == nil then return nil end
            return {
                GetName     = function() return t.name end,
                GetServerId = function() return t.id end,
                GetHPP      = function() return t.hpp end,
            }
        end
        local memoryManager = {
            GetPlayer = function() return playerObj() end,
            GetTarget = function() return targetObj() end,
            GetEntity = function() return targetObj() end,
        }
        -- Configuration manager: the same client settings store the Windower surface exposes (settings are
        -- client-wide, not framework-specific). Ashita addons need these to exist and be get/settable.
        local configManager = {
            GetString = function(_, section, key) return __vellichor_setting_get(section .. '.' .. key) end,
            GetInt32  = function(_, section, key) return tonumber(__vellichor_setting_get(section .. '.' .. key)) end,
            GetBool   = function(_, section, key) local v = __vellichor_setting_get(section .. '.' .. key); return v == '1' or v == 'true' end,
            SetValue  = function(_, section, key, v) __vellichor_setting_set(section .. '.' .. key, tostring(v)) end,
        }
        AshitaCore = AshitaCore or {}
        AshitaCore.GetMemoryManager = function() return memoryManager end
        AshitaCore.GetConfigurationManager = function() return configManager end
        -- Ashita's settings library asks where the client is installed so it can place per-addon config
        -- files. Point it at our own user directory rather than a fabricated Windows path.
        AshitaCore.GetInstallPath = function() return __vellichor_user_path() end
        -- Ashita renders addon UI through ImGui, which this client does not host. The manager exists so an
        -- addon that pulls in the imgui library still loads, and every draw call is a no-op returning false
        -- rather than a value an addon would act on. Addons whose whole purpose is an ImGui window will
        -- load and draw nothing, which is the honest outcome.
        local guiManager = setmetatable({}, {
            __index = function(_, k)
                return function() return false end
            end,
        })
        AshitaCore.GetGuiManager = function() return guiManager end
        -- High-resolution timing. Ashita exposes Windows' QueryPerformanceCounter pair; addons use them for
        -- interval work, so they only need to be a consistent counter and its frequency.
        ashita.time = ashita.time or {}
        ashita.time.qpf = function() return 1000000 end
        ashita.time.qpc = function() return math.floor(os.clock() * 1000000) end

        -- ashita.fs, used by the settings library before it writes anything.
        ashita.fs = ashita.fs or {}
        ashita.fs.exists = function(p) local f = io.open(p, 'r') if f then f:close() return true end return false end
        ashita.fs.create_dir = function() return true end
        ashita.fs.get_dir = function() return {} end
        -- Ashita addons call with ':' (method syntax), which passes self as arg 1; the closures ignore it.
        setmetatable(AshitaCore, { __index = function(_, k) return rawget(AshitaCore, k) end })";

    /// Where an Ashita addon should keep its files. Ashita hands out the FFXI install path; we hand out our
    /// own user directory, which is the equivalent writable location and does not pretend a Windows install
    /// exists.
    private int UserPath(IntPtr l)
    {
        _lua.PushStr(Godot.ProjectSettings.GlobalizePath("user://").Replace("\\", "/"));
        return 1;
    }

    private int GetPlayer(IntPtr l)
    {
        var ws = _state();
        _lua.NewTable();
        if (ws is not null)
        {
            _lua.SetStr("name", ws.MyName ?? "");
            _lua.SetInt("id", ws.MyId);
            _lua.SetInt("hp", ws.Hp); _lua.SetInt("hpp", ws.Hpp);
            _lua.SetInt("mp", ws.Mp); _lua.SetInt("mpp", ws.Mpp);
            _lua.SetInt("tp", ws.Tp);
            _lua.SetInt("main_job_id", ws.MainJob); _lua.SetInt("main_job_level", ws.MainJobLevel);
            _lua.SetInt("sub_job_id", ws.SubJob); _lua.SetInt("sub_job_level", ws.SubJobLevel);
            _lua.SetInt("zone", ws.ZoneId);
        }
        return 1;
    }

    private int GetTarget(IntPtr l)
    {
        var ws = _state();
        if (ws is null || ws.CurrentTargetId == 0 || !ws.Entities.TryGetValue(ws.CurrentTargetId, out var e))
        { _lua.PushNil(); return 1; }
        _lua.NewTable();
        _lua.SetStr("name", e.Name ?? "");
        _lua.SetInt("id", e.Id);
        _lua.SetInt("hpp", e.Hpp);
        return 1;
    }
}
