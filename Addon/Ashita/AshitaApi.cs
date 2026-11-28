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
    private readonly LuaState.LuaCFunction _player, _target, _userPath, _regex, _inv;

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
        _regex = Regex;
        _lua.RegisterGlobal("__vellichor_regex", _regex);
        _inv = Inventory;
        _lua.RegisterGlobal("__vellichor_ashita_inv", _inv);
        // Ashita's stand-in modules (struct) have to be importable before any addon runs.
        string libs = AddonHost.ShimLibs("Ashita");
        var pathErr = _lua.DoString($"package.path = [[{libs}/?.lua;]] .. package.path");
        if (pathErr != null) throw new InvalidOperationException($"ashita package.path failed: {pathErr}");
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
        -- A handler that throws must not break the chain, but it must not vanish either: report it on the
        -- client log (raw print, which Ashita addons do not see as chat), naming the event and alias.
        local _rawprint = print
        local function call(name, h, e)
            local ok, err = pcall(h.fn, e)
            if not ok then _rawprint(('[addon] ashita %s handler %s failed: %s'):format(name, tostring(h.alias), tostring(err))) end
        end
        -- Every registration is recorded by name, not just the three that map to hooks. An Ashita addon that
        -- registers 'command' or 'text_in' and silently never fires looks loaded while doing nothing, which
        -- is harder to notice than an outright error.
        _ashita_events = _ashita_events or {}
        -- Every registration is recorded by name (and alias), not just the events that map to hooks. An
        -- addon that registers 'command' or 'text_in' and silently never fires looks loaded while doing
        -- nothing, which is harder to notice than an outright error.
        function ashita.events.register(event, alias, fn)
            if fn == nil then fn, alias = alias, nil end      -- allow register(event, fn)
            if type(fn) ~= 'function' then return false end
            local list = _ashita_events[event] or {}
            _ashita_events[event] = list
            list[#list+1] = { alias = alias, fn = fn }
            if event == 'd3d_present' or event == 'prerender' then __vellichor_register_prerender(fn) end
            return true
        end
        function ashita.events.unregister(event, alias)
            local list = _ashita_events[event]
            if not list then return false end
            for i = #list, 1, -1 do if list[i].alias == alias then table.remove(list, i) end end
            return true
        end
        -- Ashita hands every handler ONE event object per packet. Real addons rewrite through
        -- e.data_modified_raw, a byte pointer into the live buffer (singlerace and sexchange cast it with
        -- ffi and poke bytes; none assign a string), so the buffer is a real ffi array. e.data_modified reads
        -- it live, and assigning a string to it copies in, for addons that do. data_raw is the original's
        -- pointer. blocked is visible to every later handler (tokens returns early on it). The chain gets
        -- (blocked, the buffer's bytes).
        local ffi = require('ffi')
        local function packet_dispatch(name)
            return function(id, original, modified, injected, blocked)
                local list = _ashita_events[name]
                if not list or #list == 0 then return blocked, nil end
                local size = #modified
                local buf = ffi.new('uint8_t[?]', size)
                ffi.copy(buf, modified, size)
                local orig = ffi.new('uint8_t[?]', #original)
                ffi.copy(orig, original, #original)
                local e = setmetatable({ id = id, size = #original, data = original, data_raw = orig,
                                         data_modified_raw = buf, injected = injected, blocked = blocked }, {
                    __index = function(_, k) if k == 'data_modified' then return ffi.string(buf, size) end end,
                    __newindex = function(t, k, v)
                        if k == 'data_modified' and type(v) == 'string' then ffi.copy(buf, v, math.min(#v, size))
                        else rawset(t, k, v) end
                    end,
                })
                for _, h in ipairs(list) do call(name, h, e) end
                return e.blocked == true, ffi.string(buf, size)
            end
        end
        -- ashita.bits: the game's bit packing (LSB-first within each byte, fields running upward), over a
        -- string or a byte pointer. unpack_be(data, bit, len) or unpack_be(data, byte, bit, len); pack_be
        -- writes value the same way; nokb reading the action category at bit 82 pins that order. The _le
        -- forms (MSB-first) are a reading of the name, not yet checked against Ashita's source.
        ashita.bits = ashita.bits or {}
        do
            local function args(a, b, c) if c == nil then return a, b end return a * 8 + b, c end
            local function byte_at(d, i) if type(d) == 'string' then return d:byte(i + 1) or 0 end return d[i] end
            function ashita.bits.unpack_be(d, a, b, c)
                local off, len = args(a, b, c)
                local v = 0
                for k = 0, len - 1 do
                    local o = off + k
                    if bit.band(bit.rshift(byte_at(d, bit.rshift(o, 3)), bit.band(o, 7)), 1) == 1 then v = v + 2 ^ k end
                end
                return v
            end
            function ashita.bits.pack_be(d, value, a, b, c)
                local off, len = args(a, b, c)
                for k = 0, len - 1 do
                    local o, bitv = off + k, math.floor(value / 2 ^ k) % 2
                    local i, m = bit.rshift(o, 3), bit.lshift(1, bit.band(o, 7))
                    d[i] = bitv == 1 and bit.bor(d[i], m) or bit.band(d[i], bit.bnot(m))
                end
            end
            function ashita.bits.unpack_le(d, a, b, c)
                local off, len = args(a, b, c)
                local v = 0
                for k = 0, len - 1 do
                    local o = off + k
                    if bit.band(bit.rshift(byte_at(d, bit.rshift(o, 3)), 7 - bit.band(o, 7)), 1) == 1 then
                        v = v * 2 + 1 else v = v * 2 end
                end
                return v
            end
            function ashita.bits.pack_le(d, value, a, b, c)
                local off, len = args(a, b, c)
                for k = 0, len - 1 do
                    local o, bitv = off + k, math.floor(value / 2 ^ (len - 1 - k)) % 2
                    local i, m = bit.rshift(o, 3), bit.lshift(1, 7 - bit.band(o, 7))
                    d[i] = bitv == 1 and bit.bor(d[i], m) or bit.band(d[i], bit.bnot(m))
                end
            end
        end
        __vellichor_register_incoming_event(packet_dispatch('packet_in'))
        __vellichor_register_outgoing_event(packet_dispatch('packet_out'))
        -- text_in gets one shared event per line: message is the original, message_modified the working
        -- copy, mode_modified the colour. Handlers edit it in place and blocked carries down the chain.
        __vellichor_register_text_event('in', function(mode, original, modified, mode_mod, injected, blocked)
            local list = _ashita_events['text_in']
            if not list or #list == 0 then return blocked, nil, nil end
            local e = { mode = mode, mode_modified = mode_mod, message = original, message_modified = modified,
                        indent = false, indent_modified = false, injected = injected, blocked = blocked }
            for _, h in ipairs(list) do call('text_in', h, e) end
            local mm = e.message_modified
            return e.blocked == true, (type(mm) == 'string') and mm or nil,
                   (type(e.mode_modified) == 'number') and e.mode_modified or nil
        end)
        -- A typed line reaches 'command' first, the way Ashita routes /commands to addons; an addon that
        -- owns the command sets blocked so the line goes no further. Whatever is left reaches text_out.
        __vellichor_register_text_event('out', function(mode, original, modified, mode_mod, injected, blocked)
            local cur, blk = modified, blocked
            local cmds = _ashita_events['command']
            if cmds and #cmds > 0 and cur:sub(1, 1) == '/' then
                local e = { mode = mode, command = original, command_modified = cur, injected = injected, blocked = blk }
                for _, h in ipairs(cmds) do call('command', h, e) end
                blk = e.blocked == true
                if type(e.command_modified) == 'string' then cur = e.command_modified end
            end
            local outs = _ashita_events['text_out']
            if outs and #outs > 0 then
                local e = { mode = mode, mode_modified = mode, message = original, message_modified = cur,
                            injected = injected, blocked = blk }
                for _, h in ipairs(outs) do call('text_out', h, e) end
                blk = e.blocked == true
                if type(e.message_modified) == 'string' then cur = e.message_modified end
            end
            return blk, cur, nil
        end)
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
        -- Ashita's party view: slot 0 is the player, 1-5 the other members. Every getter takes the slot and
        -- reads one field; an empty slot reads as zero or empty, as Ashita's does.
        local function member(i, k, empty)
            local m = __vellichor_party_member(tonumber(i) or 0)
            local v = m and m[k]
            if v == nil then return empty end
            return v
        end
        local partyObj = {
            GetMemberName           = function(_, i) return member(i, 'name', '') end,
            GetMemberServerId       = function(_, i) return member(i, 'id', 0) end,
            GetMemberTargetIndex    = function(_, i) return member(i, 'index', 0) end,
            GetMemberHP             = function(_, i) return member(i, 'hp', 0) end,
            GetMemberMP             = function(_, i) return member(i, 'mp', 0) end,
            GetMemberTP             = function(_, i) return member(i, 'tp', 0) end,
            GetMemberHPPercent      = function(_, i) return member(i, 'hpp', 0) end,
            GetMemberMPPercent      = function(_, i) return member(i, 'mpp', 0) end,
            GetMemberZone           = function(_, i) return member(i, 'zone', 0) end,
            GetMemberMainJob        = function(_, i) return member(i, 'mjob', 0) end,
            GetMemberMainJobLevel   = function(_, i) return member(i, 'mjoblvl', 0) end,
            GetMemberSubJob         = function(_, i) return member(i, 'sjob', 0) end,
            GetMemberSubJobLevel    = function(_, i) return member(i, 'sjoblvl', 0) end,
            GetMemberIsActive       = function(_, i) return __vellichor_party_member(tonumber(i) or 0) ~= nil and 1 or 0 end,
        }
        -- Ashita's global for the player's entity. Its settings library calls it at load to find whose
        -- config to open, and tokens reads the position off it. Nil until we are in a zone, as in Ashita.
        function GetPlayerEntity()
            local p = __vellichor_ashita_player()
            if p.id == nil or p.id == 0 then return nil end
            return { ServerId = p.id, Name = p.name, TargetIndex = p.index, HPPercent = p.hpp,
                     Movement = { LocalPosition = { X = p.x, Y = p.y, Z = p.z } } }
        end
        -- IInventory: container counts and capacity, items by container and index, equipped items. Index 0
        -- of the inventory is gil in the game's own table, so items start at 1 as in Ashita.
        local inventoryObj = {
            GetContainerCount    = function(_, c) return __vellichor_ashita_inv('count', c or 0, 0) end,
            GetContainerCountMax = function(_, c) return __vellichor_ashita_inv('max', c or 0, 0) end,
            GetContainerItem     = function(_, c, i) return __vellichor_ashita_inv('item', c or 0, i or 0) end,
            GetEquippedItem      = function(_, slot) return __vellichor_ashita_inv('equip', slot or 0, 0) end,
        }
        local memoryManager = {
            GetInventory = function() return inventoryObj end,
            GetParty  = function() return partyObj end,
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
        -- Chat manager. Lines reach the log through the same path windower.add_to_chat uses, so they pass
        -- the text chain like any other line; commands go through the one typed-line handler.
        local chatManager = {
            -- Expand any auto-translate tokens still in raw 0xFD form. Lines from the server arrive already
            -- expanded, so for those this returns the text unchanged.
            ParseAutoTranslate = function(_, msg, brackets)
                if type(msg) ~= 'string' then return msg end
                return (msg:gsub('\xFD(....)\xFD', function(k)
                    local a, b, c, d = k:byte(1, 4)
                    local r = __vellichor_res_at(a + b * 256 + c * 65536 + d * 16777216)
                    if r == nil then return '{?}' end
                    return brackets == false and r.en or ('{' .. r.en .. '}')
                end))
            end,
            AddChatMessage = function(_, mode, indent, msg) __vellichor_add_to_chat(mode, tostring(msg)) end,
            QueueCommand = function(_, mode, cmd) __vellichor_chat_input(tostring(cmd)) end,
        }
        AshitaCore.GetChatManager = function() return chatManager end
        -- ashita.regex is std::regex in ECMAScript mode. .NET's engine accepts the same syntax for the
        -- patterns addons use, and writes groups in replacements the same way ($1).
        ashita.regex = ashita.regex or {}
        ashita.regex.search  = function(s, p) return __vellichor_regex('search', s, p) end
        ashita.regex.match   = function(s, p) return __vellichor_regex('match', s, p) end
        ashita.regex.replace = function(s, p, r) return __vellichor_regex('replace', s, p, r) end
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
        -- ashita.misc: play_sound has nothing to play through until sound exists (see the sound items), so it
        -- reports false, which addons treat as 'no sound', rather than pretending it played.
        ashita.misc = ashita.misc or {}
        ashita.misc.play_sound = ashita.misc.play_sound or function() return false end
        ashita.time = ashita.time or {}
        ashita.time.qpf = function() return 1000000 end
        ashita.time.qpc = function() return math.floor(__vellichor_now_us()) end

        -- ashita.fs over the real filesystem. Ashita addons build Windows paths with backslashes; the host
        -- side turns those into this machine's separators, so a settings file lands in a folder instead of
        -- in a file whose name contains backslashes. Both of Ashita's spellings of each call exist.
        ashita.fs = ashita.fs or {}
        ashita.fs.exists = function(p) return __vellichor_fs('exists', p) end
        ashita.fs.create_dir = function(p) return __vellichor_fs('create_dir', p) end
        ashita.fs.create_directory = ashita.fs.create_dir
        ashita.fs.remove = function(p) return __vellichor_fs('remove', p) end
        ashita.fs.rename = function(a, b) return __vellichor_fs('rename', a, b) end
        ashita.fs.size = function(p) return __vellichor_fs('size', p) end
        ashita.fs.get_dir = function(p, filter) return __vellichor_fs('get_dir', p, filter or '.*', false) end
        ashita.fs.get_directory = ashita.fs.get_dir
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

    /// __vellichor_regex(op, text, pattern[, replacement]). search finds the pattern anywhere, match needs
    /// the whole string; both return the groups as a 1-based table (whole match first) or nil. replace
    /// returns the rewritten string. A bad pattern returns nil, the way a failed search does.
    private int Regex(IntPtr l)
    {
        // Same byte view as the text events: one char per byte, so a rewrite cannot mangle bytes above 0x7F.
        var latin = System.Text.Encoding.Latin1;
        string op = _lua.ArgStr(1) ?? "", text = latin.GetString(_lua.ArgBytes(2)), pat = latin.GetString(_lua.ArgBytes(3));
        try
        {
            var re = new System.Text.RegularExpressions.Regex(pat, System.Text.RegularExpressions.RegexOptions.ECMAScript);
            if (op == "replace") { _lua.PushBytes(latin.GetBytes(re.Replace(text, latin.GetString(_lua.ArgBytes(4))))); return 1; }
            var m = re.Match(text);
            if (!m.Success || (op == "match" && (m.Index != 0 || m.Length != text.Length))) { _lua.PushNil(); return 1; }
            _lua.NewTable();
            for (int i = 0; i < m.Groups.Count; i++) { _lua.PushBytes(latin.GetBytes(m.Groups[i].Value)); _lua.RawSetIndex(i + 1); }
            return 1;
        }
        catch (ArgumentException) { _lua.PushNil(); return 1; }
    }

    /// Everything an Ashita addon expects before its first line runs, for the addon in `addonDir`: Ashita's
    /// own libs on the require path (they sit in a `libs` folder next to the addons, as in an Ashita
    /// install), the `addon` table it fills in, Ashita's constant enums, and print writing to the chat log
    /// the way Ashita's does. The real loader and the probe both use this, so a probe pass means a load pass.
    public static string AddonPrelude(string addonDir, string? ashitaLibs = null)
    {
        string dir = addonDir.Replace("\\", "/").TrimEnd('/');
        string name = System.IO.Path.GetFileName(dir);
        string libs = (ashitaLibs ?? System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, "..", "libs"))).Replace("\\", "/").TrimEnd('/');
        string own = AddonHost.ShimLibs("Ashita");
        return $@"
            package.path = [[{own}/?.lua;{libs}/?.lua;{dir}/?.lua;]] .. package.path
            addon = {{ name = '{name}', author = '', version = '0', desc = '', link = '', path = [[{dir}/]] }}
            -- Ashita's constant enums (FrameAnchor, LogLevel, FontDrawFlags, ...) are core globals its
            -- libraries index directly. Its own annotations file defines them as plain tables with no
            -- requires and no side effects, so running that is exact where transcribing would risk a
            -- wrong value.
            pcall(dofile, [[{libs}/annotations/constants.lua]])
            -- lua-struct, which Ashita provides as a global (its settings library reads 0x00A with it).
            struct = require('struct')
            print = function(...)
                local parts = {{}}
                for i = 1, select('#', ...) do parts[#parts+1] = tostring((select(i, ...))) end
                __vellichor_add_to_chat(1, table.concat(parts, ' '))
            end";
    }

    /// __vellichor_ashita_inv(op, a, b): 'count' and 'max' for container a, 'item' a container and b an index
    /// ({Id, Count, Index, Flags, Price, Extra}), 'equip' a an equipment slot ({Index = bag * 256 + slot, Slot}).
    private int Inventory(IntPtr l)
    {
        var ws = _state();
        string op = _lua.ArgStr(1) ?? "";
        int a = (int)_lua.ArgInt(2), b = (int)_lua.ArgInt(3);
        if (ws is null) { _lua.PushInt(0); return 1; }
        switch (op)
        {
            case "count":
            {
                int n = 0;
                try { foreach (var kv in ws.Inventory) if (kv.Key.container == a && kv.Key.slot != 0 && kv.Value != 0) n++; } catch { }
                _lua.PushInt(n);
                return 1;
            }
            case "max":
                _lua.PushInt(a is >= 0 and < 18 && ws.BagMax[a] > 0 ? ws.BagMax[a] : 80);
                return 1;
            case "item":
            {
                var key = ((byte)a, (byte)b);
                ushort id = ws.Inventory.TryGetValue(key, out var v) ? v : (ushort)0;
                _lua.NewTable();
                _lua.SetInt("Id", id);
                _lua.SetInt("Count", id == 0 ? 0 : ws.InventoryQty.TryGetValue(key, out var q) ? q : 1);
                _lua.SetInt("Index", b);
                _lua.SetInt("Flags", 0);
                _lua.SetInt("Price", 0);
                _lua.SetStr("Extra", "");
                return 1;
            }
            case "equip":
            {
                var (cont, slot) = a is >= 0 and < 16 ? ws.EquippedFrom[a] : ((byte)0, (byte)0);
                _lua.NewTable();
                _lua.SetInt("Index", cont * 256 + slot);
                _lua.SetInt("Slot", a);
                return 1;
            }
        }
        _lua.PushInt(0);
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
            _lua.SetInt("index", ws.MyIndex);
            // Number fields, not ints: positions are fractional.
            _lua.PushNum(ws.X); _lua.SetFieldFromTop("x");
            _lua.PushNum(ws.Y); _lua.SetFieldFromTop("y");
            _lua.PushNum(ws.Z); _lua.SetFieldFromTop("z");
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
