using System;

namespace Vellichor.Addon.Windower;

/// The Windower 4 API surface (windower.*), installed onto a shared LuaState. Windower Lua addons in the
/// `addons/` folder call this; it is deliberately separate from the Ashita surface so it's clear which
/// framework an addon is invoking. Generic hook primitives (register_incoming/outgoing/prerender) live on
/// the AddonHost; this class adds the windower-specific event shape + windower.ffxi.* + windower.add_to_chat.
public sealed class WindowerApi
{
    private readonly LuaState _lua;
    private readonly Func<XiHeadless.Game.WorldState?> _state;
    // Hold the delegates so the GC never collects the thunks handed to LuaJIT.
    private readonly LuaState.LuaCFunction _getPlayer, _getTarget, _getItems, _addToChat, _injectIn, _injectOut, _setEquip, _resItem, _resSpell, _resAbility, _resStatus, _setGet, _setSet, _winRes, _setKeys, _resAt, _atKey, _chatInput, _bagCount, _parseAction;

    public WindowerApi(LuaState lua, Func<XiHeadless.Game.WorldState?> state)
    {
        _lua = lua;
        _state = state;
        _getPlayer = GetPlayer;
        _getTarget = GetTarget;
        _getItems = GetItems;
        _addToChat = AddToChat;
        _injectIn = InjectIncoming;
        _injectOut = InjectOutgoing;
        _lua.RegisterGlobal("__vellichor_get_player", _getPlayer);
        _lua.RegisterGlobal("__vellichor_get_target", _getTarget);
        _lua.RegisterGlobal("__vellichor_get_items", _getItems);
        _lua.RegisterGlobal("__vellichor_add_to_chat", _addToChat);
        _lua.RegisterGlobal("__vellichor_inject_in", _injectIn);
        _lua.RegisterGlobal("__vellichor_inject_out", _injectOut);
        _setEquip = SetEquip;
        _lua.RegisterGlobal("__vellichor_set_equip", _setEquip);
        _resItem = ResItem;
        _resSpell = ResSpell;
        _lua.RegisterGlobal("__vellichor_res_item", _resItem);
        _lua.RegisterGlobal("__vellichor_res_spell", _resSpell);
        _resAbility = ResAbility;
        _resStatus = ResStatus;
        _lua.RegisterGlobal("__vellichor_res_ability", _resAbility);
        _lua.RegisterGlobal("__vellichor_res_status", _resStatus);
        _setGet = SettingGet; _setSet = SettingSet; _winRes = WindowRes;
        _lua.RegisterGlobal("__vellichor_setting_get", _setGet);
        _lua.RegisterGlobal("__vellichor_setting_set", _setSet);
        _lua.RegisterGlobal("__vellichor_window_res", _winRes);
        _resAt = ResAutoTranslate; _atKey = AutoTranslateKey; _chatInput = ChatInput;
        _lua.RegisterGlobal("__vellichor_res_at", _resAt);
        _lua.RegisterGlobal("__vellichor_at_key", _atKey);
        _lua.RegisterGlobal("__vellichor_chat_input", _chatInput);
        _parseAction = ParseAction;
        _lua.RegisterGlobal("__vellichor_parse_action", _parseAction);
        _bagCount = BagCount;
        _lua.RegisterGlobal("__vellichor_bag_count", _bagCount);
        _setKeys = SettingKeys;
        _lua.RegisterGlobal("__vellichor_setting_keys", _setKeys);
        // Our shim libraries (pack, resources, socket, mime) have to be importable before the prelude
        // installs anything that depends on them, and before any addon runs.
        string libs = Godot.ProjectSettings.GlobalizePath("res://addons/libs").Replace("\\", "/");
        var pathErr = _lua.DoString($"package.path = [[{libs}/?.lua;{libs}/?/init.lua;]] .. package.path");
        if (pathErr != null) throw new InvalidOperationException($"windower package.path failed: {pathErr}");
        var err = _lua.DoString(Prelude);
        if (err != null) throw new InvalidOperationException($"windower prelude failed: {err}");
    }

    // The real Windower 4 event shape over the AddonHost's generic hook primitives, so addons written against
    // windower.register_event('incoming chunk'/'outgoing chunk'/'prerender', fn) run unmodified.
    private const string Prelude = @"
        windower = windower or {}
        do
            -- A general event registry rather than a hardcoded three. Windower addons register a spread of
            -- events and silently do nothing when one is dropped, which is worse than an error because the
            -- addon looks loaded and simply never reacts. GearSwap alone registers eight.
            local inc, out = {}, {}
            local events = {}
            windower._events = events
            function windower.register_event(name, fn)
                if name == 'incoming chunk' then inc[#inc+1] = fn return #inc end
                if name == 'outgoing chunk' then out[#out+1] = fn return #out end
                if name == 'prerender' then __vellichor_register_prerender(fn) return 0 end
                events[name] = events[name] or {}
                local list = events[name]
                list[#list+1] = fn
                return #list
            end
            function windower.unregister_event(id) end
            --- Fire a named event at every handler registered for it. The host calls this for login, zone
            --- change, status change and text, and the command router below uses it for 'addon command'.
            function windower.raise_event(name, ...)
                local list = events[name]
                if not list then return end
                for _, fn in ipairs(list) do
                    local ok, err = pcall(fn, ...)
                    if not ok then __vellichor_add_to_chat(123, 'addon error in ' .. name .. ': ' .. tostring(err)) end
                end
            end
            local function run(list, id, data)
                local cur = data
                for _, fn in ipairs(list) do
                    local r = fn(id, cur, cur, false, false)
                    if r == false then return false elseif type(r) == 'string' then cur = r end
                end
                return cur
            end
            register_incoming(function(id, data) return run(inc, id, data) end)
            register_outgoing(function(id, data) return run(out, id, data) end)
        end
        windower.ffxi = windower.ffxi or {}
        function windower.ffxi.get_player() return __vellichor_get_player() end
        function windower.ffxi.get_mob_by_target(which) return __vellichor_get_target(which or 't') end
        function windower.ffxi.get_mob_by_id(id) return __vellichor_get_target('id:'..tostring(id)) end
        function windower.ffxi.get_items() return __vellichor_get_items() end
        function windower.add_to_chat(mode, text)
            if text == nil then text = mode; mode = 0 end
            __vellichor_add_to_chat(mode, tostring(text))
        end
        windower.packets = windower.packets or {}
        -- The last packet of a given id that arrived, which addons use to re-read state without waiting for
        -- the next one. Filled by the incoming hook below, so it reflects real traffic rather than a stub.
        local _last_in = {}
        function windower.packets.last_incoming(id)
            local d = _last_in[id]
            if not d then return nil end
            return d, id
        end
        function windower.packets.parse_action(data)
            return __vellichor_parse_action(data)
        end
        register_incoming(function(id, data) _last_in[id] = data return data end)
        function windower.packets.inject_incoming(id, data) __vellichor_inject_in(id, data) end
        function windower.packets.inject_outgoing(id, data) __vellichor_inject_out(id, data) end
        function windower.ffxi.set_equip(equip_slot, inventory_slot, bag)
            __vellichor_set_equip(equip_slot, inventory_slot, bag or 0)
        end
        -- Resource tables (GearSwap's `res` library). Lazy by id via metatable so we never build huge tables.
        res = res or {}
        res.items = setmetatable({}, { __index = function(_, k) return __vellichor_res_item(k) end })
        res.spells = setmetatable({}, { __index = function(_, k) return __vellichor_res_spell(k) end })
        res.abilities = setmetatable({}, { __index = function(_, k) return __vellichor_res_ability(k) end })
        res.job_abilities = res.abilities
        res.buffs = setmetatable({}, { __index = function(_, k) return __vellichor_res_status(k) end })
        res.statuses = res.buffs
        res.auto_translates = setmetatable({}, { __index = function(_, k) return __vellichor_res_at(k) end })
        -- GearSwap refuses to start unless nineteen specific res tables exist (the Missing resources check
        -- in gearswap.lua). Windower ships those as generated data files not present in its Lua repo, so
        -- they are built here from the data we do have. The ones below carry real values; the remainder are
        -- present but empty, which makes a lookup return nil instead of crashing, and is recorded as such
        -- rather than pretending they are populated.
        local function byid(t)
            local out = {}
            for id, name in pairs(t) do out[id] = { id = id, en = name, english = name, name = name } end
            return out
        end
        res.jobs = byid({ [1]='WAR',[2]='MNK',[3]='WHM',[4]='BLM',[5]='RDM',[6]='THF',[7]='PLD',[8]='DRK',
                          [9]='BST',[10]='BRD',[11]='RNG',[12]='SAM',[13]='NIN',[14]='DRG',[15]='SMN',
                          [16]='BLU',[17]='COR',[18]='PUP',[19]='DNC',[20]='SCH',[21]='GEO',[22]='RUN' })
        res.elements = byid({ [0]='Fire',[1]='Ice',[2]='Wind',[3]='Earth',[4]='Lightning',[5]='Water',
                              [6]='Light',[7]='Dark' })
        res.slots = byid({ [0]='main',[1]='sub',[2]='range',[3]='ammo',[4]='head',[5]='body',[6]='hands',
                           [7]='legs',[8]='feet',[9]='neck',[10]='waist',[11]='left_ear',[12]='right_ear',
                           [13]='left_ring',[14]='right_ring',[15]='back' })
        -- Bags carry the columns GearSwap filters on: equippable (gear can be worn straight out of it),
        -- command (usable by a text command) and temporary. Inventory and the wardrobes are the equippable
        -- ones; Safe, Storage, Locker, Satchel, Sack and Case are storage only.
        res.bags = byid({ [0]='Inventory',[1]='Safe',[2]='Storage',[3]='Temporary',[4]='Locker',[5]='Satchel',
                          [6]='Sack',[7]='Case',[8]='Wardrobe',[9]='Safe 2',[10]='Wardrobe 2',
                          [11]='Wardrobe 3',[12]='Wardrobe 4',[13]='Wardrobe 5',[14]='Wardrobe 6',
                          [15]='Wardrobe 7',[16]='Wardrobe 8' })
        do
            local equippable = { [0]=true, [8]=true, [10]=true, [11]=true, [12]=true, [13]=true,
                                 [14]=true, [15]=true, [16]=true }
            for id, row in pairs(res.bags) do
                row.equippable = equippable[id] == true
                row.command = (id == 0 or id == 3)
                row.temporary = (id == 3)
            end
        end
        res.races = byid({ [0]='Unknown',[1]='Hume Male',[2]='Hume Female',[3]='Elvaan Male',
                           [4]='Elvaan Female',[5]='Tarutaru Male',[6]='Tarutaru Female',[7]='Mithra',
                           [8]='Galka' })
        res.weather = byid({ [0]='None',[1]='Sunshine',[2]='Clouds',[3]='Fog',[4]='Hot Spell',[5]='Heat Wave',
                             [6]='Rain',[7]='Squall',[8]='Dust Storm',[9]='Sand Storm',[10]='Wind',
                             [11]='Gales',[12]='Snow',[13]='Blizzards',[14]='Thunder',[15]='Thunderstorms',
                             [16]='Auroras',[17]='Stellar Glare',[18]='Gloom',[19]='Darkness' })
        res.moon_phases = byid({ [0]='New Moon',[1]='Waxing Crescent',[2]='First Quarter',[3]='Waxing Gibbous',
                                 [4]='Full Moon',[5]='Waning Gibbous',[6]='Last Quarter',[7]='Waning Crescent' })
        res.skills = byid({ [1]='Hand-to-Hand',[2]='Dagger',[3]='Sword',[4]='Great Sword',[5]='Axe',
                            [6]='Great Axe',[7]='Scythe',[8]='Polearm',[9]='Katana',[10]='Great Katana',
                            [11]='Club',[12]='Staff',[25]='Archery',[26]='Marksmanship',[27]='Throwing',
                            [28]='Guarding',[29]='Evasion',[30]='Shield',[31]='Parrying',[32]='Divine Magic',
                            [33]='Healing Magic',[34]='Enhancing Magic',[35]='Enfeebling Magic',
                            [36]='Elemental Magic',[37]='Dark Magic',[38]='Summoning Magic',[39]='Ninjutsu',
                            [40]='Singing',[41]='String Instrument',[42]='Wind Instrument',[43]='Blue Magic',
                            [44]='Geomancy',[45]='Handbell' })
        -- Present but empty: no data source for these yet. A lookup returns nil rather than erroring.
        res.weapon_skills = res.weapon_skills or {}
        res.monster_skills = res.monster_skills or {}
        res.monster_abilities = res.monster_abilities or {}
        res.action_messages = res.action_messages or {}
        res.monstrosity = res.monstrosity or {}
        windower.chat = windower.chat or {}
        -- Sends a line as if typed. {Phrase} spans become real auto-translate tokens.
        function windower.chat.input(text)
            __vellichor_chat_input(tostring(text))
        end
        -- Token id for a phrase, so an addon can build one itself.
        function windower.auto_translate_key(phrase)
            return __vellichor_at_key(tostring(phrase))
        end
        -- Client settings surface. Addons require these to EXIST and be readable/settable even where our
        -- UI presents them differently. Generic get/set plus the windower.settings shape addons expect.
        function windower.settings_get(key) return __vellichor_setting_get(tostring(key)) end
        function windower.settings_keys() return __vellichor_setting_keys() end
        function windower.settings_set(key, value) __vellichor_setting_set(tostring(key), tostring(value)) end
        function windower.get_windower_settings()
            local r = __vellichor_window_res()
            return { x_res = r.x, y_res = r.y, ui_x_res = r.x, ui_y_res = r.y,
                     fullscreen = (tonumber(__vellichor_setting_get('window.mode')) or 0) == 2 }
        end
        -- Session and zone facts. Windower exposes these as one table and addons read .logged_in and
        -- .language off it constantly, so it reports the real state rather than fixed values.
        function windower.ffxi.get_info()
            local p = windower.ffxi.get_player()
            return {
                logged_in = p ~= nil,
                language = 'english',
                zone = p and p.zone or 0,
                target_arrow = nil,
                mog_house = false,
                menu_open = false,
                chat_open = false,
                know_zone = true,
            }
        end
        -- Which containers exist and how full they are. GearSwap walks this to size its inventory tables,
        -- so the key set matters more than the counts. Only the bags this client actually tracks are
        -- reported, rather than claiming all seventeen exist.
        function windower.ffxi.get_bag_info()
            local out = {}
            for id in pairs(res.bags or {}) do
                local count = __vellichor_bag_count(id)
                if count >= 0 then
                    out[id] = { count = count, max = 80, enabled = true }
                end
            end
            if next(out) == nil then out[0] = { count = 0, max = 80, enabled = true } end
            return out
        end
        windower.settings = windower.get_windower_settings()
        local _require = require
        require = function(name)
            if name == 'resources' or name == 'res' then
                -- Load the resources shim if it is on the path: it wraps these tables in Windower's query
                -- API (res.bags:equippable(true) and friends), which addons use immediately. Returning the
                -- bare table here short-circuited that and left the methods missing.
                local ok, wrapped = pcall(_require, 'resources')
                if ok and type(wrapped) == 'table' then return wrapped end
                return res
            end
            return _require and _require(name) or nil
        end";

    private static string? To(byte[] b) => b.Length == 0 ? null : System.Text.Encoding.UTF8.GetString(b);

    /// How many items sit in one container, or -1 when this client does not track that bag. GearSwap uses
    /// the key set of get_bag_info to decide which inventory tables to build.
    /// Decode a 0x028 action packet into the table Windower hands addons. The layout is a bit stream, not
    /// byte fields: actor(32) target_count(6) 0(4) category(4) param(32) info(32), then per target
    /// id(32) action_count(4), then per action a 85-bit result block. Field names match Windower's, since
    /// that is what an addon reads (act.actor_id, act.category, act.targets[i].actions[j].message).
    private int ParseAction(IntPtr l)
    {
        var data = _lua.ArgBytes(1);
        if (data.Length < 12) { _lua.PushNil(); return 1; }
        // The bit stream starts after the 4-byte sub-packet header, matching the game parser.
        int bit = 32;
        long Bits(int n)
        {
            long v = 0;
            for (int i = 0; i < n; i++)
            {
                int idx = bit >> 3;
                if (idx >= data.Length) { bit += n - i; return v; }
                v = (v << 1) | (uint)((data[idx] >> (7 - (bit & 7))) & 1);
                bit++;
            }
            return v;
        }

        uint actor = (uint)Bits(32);
        int targetCount = (int)Bits(6);
        Bits(4);                              // res_sum, always zero
        int category = (int)Bits(4);
        uint param = (uint)Bits(32);
        uint info = (uint)Bits(32);           // recast for an ability, unused otherwise

        _lua.NewTable();
        _lua.SetInt("actor_id", actor);
        _lua.SetInt("target_count", targetCount);
        _lua.SetInt("category", category);
        _lua.SetInt("param", param);
        _lua.SetInt("recast", info);
        _lua.SetInt("unknown", 0);

        _lua.NewTable();                      // targets
        for (int t = 0; t < targetCount && t < 16; t++)
        {
            uint tid = (uint)Bits(32);
            int actionCount = (int)Bits(4);
            _lua.NewTable();                  // one target
            _lua.SetInt("id", tid);
            _lua.SetInt("action_count", actionCount);
            _lua.NewTable();                  // actions
            for (int a = 0; a < actionCount && a < 8; a++)
            {
                long reaction = Bits(3), animation = Bits(2), effect = Bits(12), stagger = Bits(5), spec = Bits(5);
                long value = Bits(17);
                long message = Bits(10);
                Bits(31);                     // trailing block Windower exposes as .unknown
                _lua.NewTable();
                _lua.SetInt("reaction", reaction);
                _lua.SetInt("animation", animation);
                _lua.SetInt("effect", effect);
                _lua.SetInt("stagger", stagger);
                _lua.SetInt("param", value);
                _lua.SetInt("message", message);
                // Optional proc and reaction blocks, each introduced by a present bit.
                if (Bits(1) != 0)
                {
                    _lua.SetInt("has_add_effect", 1);
                    Bits(6); Bits(4);
                    _lua.SetInt("add_effect_param", Bits(17));
                    _lua.SetInt("add_effect_message", Bits(10));
                }
                if (Bits(1) != 0)
                {
                    _lua.SetInt("has_spike_effect", 1);
                    Bits(6); Bits(4);
                    _lua.SetInt("spike_effect_param", Bits(14));
                    _lua.SetInt("spike_effect_message", Bits(10));
                }
                _lua.RawSetIndex(a + 1);
            }
            _lua.SetFieldFromTop("actions");
            _lua.RawSetIndex(t + 1);
        }
        _lua.SetFieldFromTop("targets");
        return 1;
    }

    private int BagCount(IntPtr l)
    {
        var ws = _state();
        int bag = (int)_lua.ArgInt(1);
        if (ws is null) { _lua.PushInt(bag == 0 ? 0 : -1); return 1; }
        int n = 0; bool known = bag == 0;
        try
        {
            foreach (var kv in ws.Inventory)
                if (kv.Key.container == bag && kv.Value != 0) { n++; known = true; }
        }
        catch { }
        _lua.PushInt(known ? n : -1);
        return 1;
    }

    private int GetPlayer(IntPtr l)
    {
        var ws = _state();
        // Windower returns nil when there is no character in the world, and addons branch on that: GearSwap's
        // config library does `local player = windower.ffxi.get_player() if player then ... player.name`.
        // Handing back an empty table instead made that read a nil name and blow up.
        if (ws is null || string.IsNullOrEmpty(ws.MyName)) { _lua.PushNil(); return 1; }
        _lua.NewTable();
        {
            _lua.SetStr("name", ws.MyName);
            _lua.SetInt("id", ws.MyId);
            _lua.SetInt("index", ws.MyIndex);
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
        string which = _lua.ArgCount() >= 1 ? (To(_lua.ArgBytes(1)) ?? "t") : "t";
        XiHeadless.Game.Entity? e = null;
        if (ws is not null)
        {
            if (which.StartsWith("id:") && uint.TryParse(which.Substring(3), out var wid)) ws.Entities.TryGetValue(wid, out e);
            else if (which == "t" && ws.CurrentTargetId != 0) ws.Entities.TryGetValue(ws.CurrentTargetId, out e);
        }
        if (e is null) { _lua.PushNil(); return 1; }
        _lua.NewTable();
        _lua.SetStr("name", e.Name ?? "");
        _lua.SetInt("id", e.Id);
        _lua.SetInt("index", e.Index);
        _lua.SetInt("hpp", e.Hpp);
        _lua.SetInt("x", (long)e.X); _lua.SetInt("y", (long)e.Y); _lua.SetInt("z", (long)e.Z);
        return 1;
    }

    private int AddToChat(IntPtr l)
    {
        var ws = _state();
        int mode = (int)_lua.ArgInt(1);
        string text = To(_lua.ArgBytes(2)) ?? "";
        ws?.AddChat((byte)mode, "", text, ws.NowMs);
        return 0;
    }

    private int InjectIncoming(IntPtr l) { Addon.AddonBridge.SendIncoming((int)_lua.ArgInt(1), _lua.ArgBytes(2)); return 0; }
    private int InjectOutgoing(IntPtr l) { Addon.AddonBridge.SendOutgoing((int)_lua.ArgInt(1), _lua.ArgBytes(2)); return 0; }
    private int SetEquip(IntPtr l) { Addon.AddonBridge.DoEquip((int)_lua.ArgInt(1), (int)_lua.ArgInt(2), (int)_lua.ArgInt(3)); return 0; }

    private int SettingGet(IntPtr l)
    {
        var v = Vellichor.Controls.ClientSettings.Get(To(_lua.ArgBytes(1)) ?? "");
        if (v is null) _lua.PushNil(); else _lua.PushStr(v);
        return 1;
    }

    private int SettingSet(IntPtr l)
    {
        Vellichor.Controls.ClientSettings.Set(To(_lua.ArgBytes(1)) ?? "", To(_lua.ArgBytes(2)) ?? "");
        return 0;
    }

    private int SettingKeys(IntPtr l)
    {
        _lua.NewTable();
        int i = 1;
        foreach (var k in Vellichor.Controls.ClientSettings.Keys) { _lua.PushStr(k); _lua.RawSetIndex(i++); }
        return 1;
    }

    private int WindowRes(IntPtr l)
    {
        var sz = Godot.DisplayServer.WindowGetSize();
        _lua.NewTable();
        _lua.SetInt("x", sz.X);
        _lua.SetInt("y", sz.Y);
        return 1;
    }

    private static bool _resLoaded;
    private static void EnsureResources()
    {
        if (_resLoaded) return;
        _resLoaded = true;
        try { Vellichor.UI.Menus.GameData.Load(Godot.ProjectSettings.GlobalizePath("res://data")); } catch { }
    }

    private int ResItem(IntPtr l)
    {
        EnsureResources();
        var id = (ushort)_lua.ArgInt(1);
        _lua.NewTable();
        _lua.SetInt("id", id);
        _lua.SetStr("name", Vellichor.UI.Menus.GameData.ItemName(id));
        return 1;
    }

    private int ResAbility(IntPtr l)
    {
        EnsureResources();
        var id = (ushort)_lua.ArgInt(1);
        _lua.NewTable();
        _lua.SetInt("id", id);
        _lua.SetStr("name", Vellichor.UI.Menus.GameData.AbilityName(id));
        return 1;
    }

    // res.auto_translates[id] -> { id = n, en = "phrase" }, the shape Windower's resources library uses.
    private int ResAutoTranslate(IntPtr l)
    {
        EnsureResources();
        var id = (uint)_lua.ArgInt(1);
        var phrase = Vellichor.Net.AutoTranslate.Phrase(id);
        if (phrase is null) { _lua.PushNil(); return 1; }
        _lua.NewTable();
        _lua.SetInt("id", id);
        _lua.SetStr("en", phrase);
        _lua.SetStr("english", phrase);
        return 1;
    }

    private int AutoTranslateKey(IntPtr l)
    {
        EnsureResources();
        var key = Vellichor.Net.AutoTranslate.Key(_lua.ArgStr(1) ?? "");
        if (key is null) _lua.PushNil(); else _lua.PushInt(key.Value);
        return 1;
    }

    /// windower.chat.input: send a line through the same path the client's own chat uses, so tokens encode
    /// and the channel prefixes (/p, /sh, /l) behave identically.
    private int ChatInput(IntPtr l)
    {
        var text = _lua.ArgStr(1) ?? "";
        if (text.Length > 0) AddonBridge.ChatInput?.Invoke(text);
        return 0;
    }

    private int ResStatus(IntPtr l)
    {
        EnsureResources();
        var id = (int)_lua.ArgInt(1);
        _lua.NewTable();
        _lua.SetInt("id", id);
        _lua.SetStr("name", Vellichor.UI.Menus.GameData.StatusName(id));
        return 1;
    }

    private int ResSpell(IntPtr l)
    {
        EnsureResources();
        var id = (ushort)_lua.ArgInt(1);
        _lua.NewTable();
        _lua.SetInt("id", id);
        _lua.SetStr("name", Vellichor.UI.Menus.GameData.Spells.TryGetValue(id, out var n) ? n : $"spell#{id}");
        return 1;
    }

    private int GetItems(IntPtr l)
    {
        var ws = _state();
        _lua.NewTable();       // result
        _lua.NewTable();       // inventory array
        int i = 1;
        if (ws is not null)
        {
            try
            {
                foreach (var kv in ws.Inventory)
                {
                    if (kv.Value == 0 || kv.Key.container != 0 || kv.Key.slot == 0) continue;
                    _lua.NewTable();
                    _lua.SetInt("id", kv.Value);
                    _lua.SetInt("count", ws.InventoryQty.TryGetValue(kv.Key, out var q) ? q : 1);
                    _lua.SetInt("slot", kv.Key.slot);
                    _lua.RawSetIndex(i++);
                }
            }
            catch { }
        }
        _lua.SetFieldFromTop("inventory");
        return 1;
    }
}
