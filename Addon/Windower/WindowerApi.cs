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
    private readonly LuaState.LuaCFunction _getPlayer, _getTarget, _getItems, _addToChat, _injectIn, _injectOut, _setEquip, _resItem, _resSpell, _resAbility, _resStatus, _setGet, _setSet, _winRes, _setKeys, _resAt, _atKey, _chatInput, _bagCount, _parseAction, _sjis, _skillName, _atText, _known, _text;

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
        _sjis = ShiftJis;
        _atText = AutoTranslateText;
        _known = KnownIds;
        _text = TextChange;
        _lua.RegisterGlobal("__vellichor_text", _text);
        _lua.RegisterGlobal("__vellichor_known", _known);
        _lua.RegisterGlobal("__vellichor_at_text", _atText);
        _skillName = SkillName;
        _lua.RegisterGlobal("__vellichor_skill_name", _skillName);
        _lua.RegisterGlobal("__vellichor_sjis", _sjis);
        _lua.RegisterGlobal("__vellichor_setting_keys", _setKeys);
        // Our shim libraries (pack, resources, socket, mime) have to be importable before the prelude
        // installs anything that depends on them, and before any addon runs.
        string libs = AddonHost.ShimLibs("Windower");
        var pathErr = _lua.DoString($"package.path = [[{libs}/?.lua;{libs}/?/init.lua;]] .. package.path");
        if (pathErr != null) throw new InvalidOperationException($"windower package.path failed: {pathErr}");
        var err = _lua.DoString(Prelude);
        if (err != null) throw new InvalidOperationException($"windower prelude failed: {err}");
    }

    /// Everything a Windower addon expects before its first line runs, for the addon in `addonDir`: our shim
    /// libs then Windower's own libs on the require path (shims first, because `pack` is native in
    /// Windower and has no Lua file there), `_addon`, and the two install paths. The real loader and the
    /// GearSwap probe both use this, so a probe pass means a load pass.
    public static string AddonPrelude(string addonDir, string windowerLibs, string resDir)
    {
        string dir = addonDir.Replace("\\", "/").TrimEnd('/');
        string name = System.IO.Path.GetFileName(dir);
        string libs = windowerLibs.Replace("\\", "/").TrimEnd('/');
        string own = AddonHost.ShimLibs("Windower");
        return $@"
            package.path = [[{own}/?.lua;{libs}/?.lua;{libs}/?/init.lua;{dir}/?.lua;]] .. package.path
            _addon = {{ name = '{name}', version = '0', author = '', commands = {{}}, path = [[{dir}/]] }}
            windower.addon_path = _addon.path
            windower.windower_path = [[{dir}/../../]]
            __vellichor_windower_res([[{resDir.Replace("\\", "/").TrimEnd('/')}/]])";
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
            -- Windower's own convention, which real addons depend on: return true to BLOCK, return a string
            -- to rewrite, anything else (nil, false) leaves the packet alone. Battlemod blocks with true in
            -- its incoming chunk handler; GearSwap does the same in outgoing text. Handlers get
            -- (id, original, modified, injected, blocked), and a block does not stop the chain: later
            -- handlers still run and see blocked = true.
            local function run(list, id, original, modified, injected, blocked)
                local cur, blk = modified, blocked
                for _, fn in ipairs(list) do
                    -- One failing handler must not silence the rest, and must say why it failed.
                    local ok, r = pcall(fn, id, original, cur, injected, blk)
                    if not ok then print(('[addon] windower chunk handler failed on 0x%03X: %s'):format(id, tostring(r)))
                    elseif r == true then blk = true
                    elseif type(r) == 'string' then cur = r end
                end
                return blk, cur
            end
            __vellichor_register_incoming_event(function(...) return run(inc, ...) end)
            __vellichor_register_outgoing_event(function(...) return run(out, ...) end)
            -- Text follows the same convention. 'incoming text' handlers get
            -- (original, modified, original_mode, modified_mode, blocked) and answer true to block, or a
            -- string and optionally a new mode (the colour) to rewrite. 'outgoing text' handlers get
            -- (original, modified, blocked) and answer true or a string; GearSwap and Battlemod use both.
            __vellichor_register_text_event('in', function(mode, original, modified, mode_mod, injected, blocked)
                local cur, cm, blk = modified, mode_mod, blocked
                for _, fn in ipairs(events['incoming text'] or {}) do
                    local ok, r, c = pcall(fn, original, cur, mode, cm, blk)
                    if not ok then print('[addon] windower incoming text handler failed: ' .. tostring(r)) end
                    if ok then
                        if r == true then blk = true
                        elseif type(r) == 'string' then cur = r; if type(c) == 'number' then cm = c end end
                    end
                end
                return blk, cur, cm
            end)
            __vellichor_register_text_event('out', function(mode, original, modified, mode_mod, injected, blocked)
                local cur, blk = modified, blocked
                for _, fn in ipairs(events['outgoing text'] or {}) do
                    local ok, r = pcall(fn, original, cur, blk)
                    if not ok then print('[addon] windower outgoing text handler failed: ' .. tostring(r)) end
                    if ok then
                        if r == true then blk = true
                        elseif type(r) == 'string' then cur = r end
                    end
                end
                return blk, cur, nil
            end)
        end
        -- Windower's timers. coroutine.schedule(fn, seconds) runs fn later and returns a handle that
        -- coroutine.close cancels; coroutine.sleep(seconds) pauses the running coroutine. Due work runs
        -- from this addon's per-frame tick, so it lands on the main thread like Windower's.
        do
            local timers = {}
            local function now() return __vellichor_now_us() / 1000000 end
            function coroutine.schedule(fn, delay)
                local co = type(fn) == 'thread' and fn or coroutine.create(fn)
                timers[#timers + 1] = { at = now() + (tonumber(delay) or 0), co = co }
                return co
            end
            local close = coroutine.close
            function coroutine.close(co)
                for i = #timers, 1, -1 do if timers[i].co == co then table.remove(timers, i) end end
                if close then return close(co) end
                return true
            end
            -- Outside a coroutine there is nothing to suspend, so it returns at once; Windower runs every
            -- handler in a coroutine, which ours do not yet (TODO).
            function coroutine.sleep(delay)
                local co, main = coroutine.running()
                if co == nil or main then return end
                timers[#timers + 1] = { at = now() + (tonumber(delay) or 0), co = co }
                coroutine.yield()
            end
            __vellichor_register_prerender(function()
                if #timers == 0 then return end
                local t, due = now(), {}
                for i = #timers, 1, -1 do
                    if timers[i].at <= t then due[#due + 1] = table.remove(timers, i) end
                end
                for i = #due, 1, -1 do
                    local ok, err = coroutine.resume(due[i].co)
                    if not ok then __vellichor_add_to_chat(123, 'addon error in scheduled task: ' .. tostring(err)) end
                end
            end)
        end
        windower.ffxi = windower.ffxi or {}
        -- Windower's player row names the jobs as well as numbering them (main_job 'MNK', main_job_full
        -- 'Monk'); addons read the names directly.
        function windower.ffxi.get_player()
            local p = __vellichor_get_player()
            if p and res and res.jobs then
                local m, s = res.jobs[p.main_job_id], res.jobs[p.sub_job_id]
                p.main_job, p.main_job_full = m and m.ens, m and m.en
                p.sub_job, p.sub_job_full = s and s.ens, s and s.en
            end
            if p and res and res.skills then
                p.skills = {}
                for id, row in pairs(res.skills) do
                    local key = tostring(row.en or ''):lower():gsub(' ', '_'):gsub([[']], '')
                    if #key > 0 then p.skills[key] = (p.skill_levels or {})[id] or 0 end
                end
            end
            return p
        end
        -- Takes Windower's target names bare or bracketed, as GearSwap passes them ('<t>', 'me', '<me>').
        function windower.ffxi.get_mob_by_target(which)
            which = tostring(which or 't'):gsub('^<', ''):gsub('>$', ''):lower()
            if which == 'me' or which == 'self' then
                local p = __vellichor_get_player()
                return p and __vellichor_get_target('index:' .. tostring(p.index)) or nil
            end
            return __vellichor_get_target(which)
        end
        function windower.ffxi.get_mob_by_id(id) return __vellichor_get_target('id:'..tostring(id)) end
        function windower.ffxi.get_mob_by_index(i) return __vellichor_get_target('index:'..tostring(i)) end
        -- What the character can use, from the server's 0x0AC and 0x0AA bitmaps: job abilities and weapon
        -- skills as id lists, spells as a table of known ids.
        function windower.ffxi.get_abilities()
            return { job_abilities = __vellichor_known('abilities'), weapon_skills = __vellichor_known('weapon_skills') }
        end
        function windower.ffxi.get_spells()
            local out = {}
            for _, id in ipairs(__vellichor_known('spells')) do out[id] = true end
            return out
        end
        -- Windower's party table: p0 is the player, p1-p5 the rest of the party, each with its vitals and,
        -- when in range, the member's mob table. Alliance slots (a10-a25) stay empty until the client
        -- tracks the other two parties.
        function windower.ffxi.get_party()
            local party, count = {}, 0
            for slot = 0, 5 do
                local m = __vellichor_party_member(slot)
                if m then
                    count = count + 1
                    party['p' .. slot] = { name = m.name, id = m.id, hp = m.hp, mp = m.mp, tp = m.tp,
                                           hpp = m.hpp, mpp = m.mpp, zone = m.zone,
                                           mob = windower.ffxi.get_mob_by_id(m.id) }
                end
            end
            party.party1_count = count
            party.party1_leader = nil
            party.party2_count, party.party3_count = 0, 0
            return party
        end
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
        -- Rows load on demand by id. Any other key falls back to the table library, as Windower's resource
        -- tables do: its table.it asks a table for an 'it' method, and answering that with an item row
        -- broke Battlemod's load.
        local function lazy(fetch)
            return setmetatable({}, { __index = function(_, k)
                if type(k) == 'number' then return fetch(k) end
                return table[k]
            end })
        end
        -- An item row's slots, jobs and races are Sets in Windower (slots:it(), jobs[id]); the host hands
        -- plain key tables, made into S{} here once the addon has loaded Windower's sets library.
        res.items = lazy(function(id)
            local row = __vellichor_res_item(id)
            if row and rawget(_G, 'S') then
                for _, col in ipairs({ 'slots', 'jobs', 'races' }) do
                    if type(row[col]) == 'table' then
                        local keys = {}
                        for k in pairs(row[col]) do keys[#keys + 1] = k end
                        row[col] = S(keys)
                    end
                end
            end
            return row
        end)
        res.spells = lazy(__vellichor_res_spell)
        res.abilities = lazy(__vellichor_res_ability)
        res.job_abilities = res.abilities
        res.buffs = lazy(__vellichor_res_status)
        res.auto_translates = lazy(__vellichor_res_at)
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
        -- The player's status (0x00D/0x037 status byte): Windower's res/statuses.lua. GearSwap's status change
        -- handler reads res.statuses[new].english (Idle, Engaged); pointing it at the buff table gave buff
        -- names, and nil for the ids no buff has.
        res.statuses = byid({ [0]='Idle',[1]='Engaged',[2]='Dead',[3]='Engaged dead',[4]='Event',[5]='Chocobo',
            [8]='Door Opening',[9]='Door Closing',[10]='Elevator Up',[11]='Elevator Down',[33]='Resting',[34]='Locked',
            [38]='Fishing fighting',[39]='Fishing caught',[40]='Fishing broken rod',[41]='Fishing broken line',
            [42]='Fishing caught monster',[43]='Fishing lost catch',[44]='Crafting',[47]='Sitting',[48]='Kneeling',
            [50]='Fishing',[51]='Fishing fighting center',[52]='Fishing fighting right',[53]='Fishing fighting left',
            [56]='Fishing rod in water',[57]='Fishing fish on hook',[58]='Fishing caught fish',[59]='Fishing rod break',
            [60]='Fishing line break',[61]='Fishing monster catch',[62]='Fishing no catch or lost',
            [63]='Sitchair 0',[64]='Sitchair 1',[65]='Sitchair 2',[66]='Sitchair 3',[67]='Sitchair 4',[68]='Sitchair 5',
            [69]='Sitchair 6',[70]='Sitchair 7',[71]='Sitchair 8',[72]='Sitchair 9',[73]='Sitchair 10',
            [74]='Sitchair 11',[75]='Sitchair 12',[85]='Mount' })
        -- Windower's job rows: en is the full name, ens the three-letter short name.
        res.jobs = {}
        for id, j in pairs({ [1]={'Warrior','WAR'},[2]={'Monk','MNK'},[3]={'White Mage','WHM'},
                             [4]={'Black Mage','BLM'},[5]={'Red Mage','RDM'},[6]={'Thief','THF'},
                             [7]={'Paladin','PLD'},[8]={'Dark Knight','DRK'},[9]={'Beastmaster','BST'},
                             [10]={'Bard','BRD'},[11]={'Ranger','RNG'},[12]={'Samurai','SAM'},[13]={'Ninja','NIN'},
                             [14]={'Dragoon','DRG'},[15]={'Summoner','SMN'},[16]={'Blue Mage','BLU'},
                             [17]={'Corsair','COR'},[18]={'Puppetmaster','PUP'},[19]={'Dancer','DNC'},
                             [20]={'Scholar','SCH'},[21]={'Geomancer','GEO'},[22]={'Rune Fencer','RUN'},
                             [0]={'None','NON'},[23]={'Monipulator','MON'} }) do
            res.jobs[id] = { id = id, en = j[1], english = j[1], name = j[1], ens = j[2], english_short = j[2] }
        end
        res.elements = byid({ [0]='Fire',[1]='Ice',[2]='Wind',[3]='Earth',[4]='Lightning',[5]='Water',
                              [6]='Light',[7]='Dark',[15]='None' })
        res.slots = byid({ [0]='main',[1]='sub',[2]='range',[3]='ammo',[4]='head',[5]='body',[6]='hands',
                           [7]='legs',[8]='feet',[9]='neck',[10]='waist',[11]='left_ear',[12]='right_ear',
                           [13]='left_ring',[14]='right_ring',[15]='back' })
        -- Bags carry the columns GearSwap filters on: equippable (gear can be worn straight out of it),
        -- command (usable by a text command) and temporary. Inventory and the wardrobes are the equippable
        -- ones; Safe, Storage, Locker, Satchel, Sack and Case are storage only.
        res.bags = byid({ [0]='Inventory',[1]='Safe',[2]='Storage',[3]='Temporary',[4]='Locker',[5]='Satchel',
                          [6]='Sack',[7]='Case',[8]='Wardrobe',[9]='Safe 2',[10]='Wardrobe 2',
                          [11]='Wardrobe 3',[12]='Wardrobe 4',[13]='Wardrobe 5',[14]='Wardrobe 6',
                          [15]='Wardrobe 7',[16]='Wardrobe 8',[17]='Recycle' })
        do
            -- Windower's own columns (resources_data/bags.lua): api and command are names, not flags.
            local equippable = { [0]=true, [8]=true, [10]=true, [11]=true, [12]=true, [13]=true,
                                 [14]=true, [15]=true, [16]=true }
            local api = { [0]='inventory',[1]='safe',[2]='storage',[3]='temporary',[4]='locker',[5]='satchel',
                          [6]='sack',[7]='case',[8]='wardrobe',[9]='safe2',[10]='wardrobe2',[11]='wardrobe3',
                          [12]='wardrobe4',[13]='wardrobe5',[14]='wardrobe6',[15]='wardrobe7',[16]='wardrobe8',
                          [17]='recycle' }
            for id, row in pairs(res.bags) do
                row.equippable = equippable[id] == true
                row.api = api[id]
                row.command = id == 1 and 'bank' or id == 9 and 'bank2' or api[id]
                row.access = (id == 1 or id == 2 or id == 4 or id == 9) and 'Mog House' or id == 3 and 'Situational' or 'Everywhere'
            end
        end
        res.races = byid({ [0]='Unknown',[1]='Hume Male',[2]='Hume Female',[3]='Elvaan Male',
                           [4]='Elvaan Female',[5]='Tarutaru Male',[6]='Tarutaru Female',[7]='Mithra',
                           [8]='Galka' })
        res.weather = byid({ [0]='None',[1]='Sunshine',[2]='Clouds',[3]='Fog',[4]='Hot Spell',[5]='Heat Wave',
                             [6]='Rain',[7]='Squall',[8]='Dust Storm',[9]='Sand Storm',[10]='Wind',
                             [11]='Gales',[12]='Snow',[13]='Blizzards',[14]='Thunder',[15]='Thunderstorms',
                             [16]='Auroras',[17]='Stellar Glare',[18]='Gloom',[19]='Darkness' })
        -- Each weather's element (15 is none) and intensity, from Windower's weather.lua.
        for id, e in pairs({ [0]={15,0},[1]={15,0},[2]={15,0},[3]={15,0},[4]={0,1},[5]={0,2},[6]={5,1},
                             [7]={5,2},[8]={3,1},[9]={3,2},[10]={2,1},[11]={2,2},[12]={1,1},[13]={1,2},
                             [14]={4,1},[15]={4,2},[16]={6,1},[17]={6,2},[18]={7,1},[19]={7,2} }) do
            res.weather[id].element, res.weather[id].intensity = e[1], e[2]
        end
        -- Regions (Windower's regions.lua, the first 40: the nations, Jeuno and the base-game regions).
        res.regions = byid({ [0]=[[San d'Oria]],[1]=[[Bastok]],[2]=[[Windurst]],[3]=[[Jeuno]],[4]=[[Ronfaure]],[5]=[[Zulkheim]],[6]=[[Norvallen]],[7]=[[Gustaberg]],[8]=[[Derfland]],[9]=[[Sarutabaruta]],[10]=[[Kolshushu]],[11]=[[Aragoneu]],[12]=[[Fauregandi]],[13]=[[Valdeaunia]],[14]=[[Qufim]],[15]=[[Li'Telor]],[16]=[[Kuzotz]],[17]=[[Vollbow]],[18]=[[Elshimo Lowlands]],[19]=[[Elshimo Uplands]],[20]=[[Tu'Lia]],[21]=[[Dynamis]],[22]=[[Movalpolos]],[23]=[[Tavnazian Marquisate]],[24]=[[Tavnazian Archipelago]],[25]=[[Promyvion]],[26]=[[Lumoria]],[27]=[[Limbus]],[28]=[[Empire of Aht Urhgan]],[29]=[[West Aht Urhgan]],[30]=[[Mamool Ja Savagelands]],[31]=[[Halvung Territory]],[32]=[[Arrapago Islands]],[33]=[[Ruins of Alzadaal]],[34]=[[The Ronfaure Front]],[35]=[[The Norvallen Front]],[36]=[[The Gustaberg Front]],[37]=[[The Derfland Front]],[38]=[[The Sarutabaruta Front]],[39]=[[The Aragoneu Front]] })
        res.moon_phases = byid({ [0]='New Moon',[1]='Waxing Crescent',[2]='First Quarter',[3]='Waxing Gibbous',
                                 [4]='Full Moon',[5]='Waning Gibbous',[6]='Last Quarter',[7]='Waning Crescent' })
        -- Skill names from the client's one table (XiHeadless.Game.Skills).
        do
            local names = {}
            for id = 0, 63 do local n = __vellichor_skill_name(id) if n then names[id] = n end end
            res.skills = byid(names)
        end
        -- No data of our own for these. They fill from Windower's generated resource files when the user's
        -- Windower install provides them (windower_path/res/<name>.lua, where Windower itself reads them),
        -- and otherwise stay empty, so a lookup returns nil rather than a guess.
        res.weapon_skills = res.weapon_skills or {}
        res.monster_skills = res.monster_skills or {}
        res.monster_abilities = res.monster_abilities or {}
        res.action_messages = res.action_messages or {}
        res.monstrosity = res.monstrosity or {}
        do
            -- Windower's row aliases (its resources.lua redict): english reads en, and so on.
            local alias = { english = 'en', japanese = 'ja', english_log = 'enl', japanese_log = 'jal',
                            english_short = 'ens', japanese_short = 'jas', name = 'en' }
            local row_mt = { __index = function(t, k) local a = alias[k] return a and rawget(t, a) or nil end }
            -- One of Windower's generated resource files (resDir/<name>.lua, where Windower itself reads them) as
            -- rows with Windower's aliases, and its bitmask columns as Sets (slots:it(), jobs[id]), as Windower's
            -- resources library makes them. Nil when the file is not there.
            function __vellichor_res_load(name)
                local path = __vellichor_res_dir and (__vellichor_res_dir .. name .. '.lua')
                if not path or not windower.file_exists(path) then return nil end
                local ok, rows = pcall(dofile, path)
                if not ok or type(rows) ~= 'table' then return nil end
                local have_sets = pcall(require, 'sets') and rawget(_G, 'S') ~= nil
                local function bitset(v)
                    local keys = {}
                    for b = 0, 31 do if bit.band(v, bit.lshift(1, b)) ~= 0 then keys[#keys + 1] = b end end
                    return have_sets and S(keys) or keys
                end
                for _, row in pairs(rows) do
                    if type(row) == 'table' then
                        for _, col in ipairs({ 'jobs', 'races', 'slots' }) do
                            if type(row[col]) == 'number' then row[col] = bitset(row[col]) end
                        end
                        setmetatable(row, row_mt)
                    end
                end
                return rows
            end
            function __vellichor_windower_res(dir)
                __vellichor_res_dir = dir
                -- spells, job_abilities, items and buffs come in as the host's lazy tables; when Windower's own
                -- file is there its rows fill the table, so addons can iterate it and find rows by name and
                -- prefix (GearSwap builds its /ma and /ja tables that way), and ids it lacks still resolve.
                -- Any other table an addon asks for and we do not build loads on first use (the resources shim).
                for _, name in ipairs({ 'action_messages', 'weapon_skills', 'monster_skills', 'monster_abilities',
                                        'monstrosity', 'spells', 'job_abilities', 'items', 'buffs' }) do
                    local tbl = res[name]
                    if tbl and next(tbl) == nil then
                        for id, row in pairs(__vellichor_res_load(name) or {}) do rawset(tbl, id, row) end
                    end
                end
            end
        end
        -- Files, over the same filesystem primitive Ashita's fs uses. Windower's get_dir lists folders too.
        windower.file_exists = function(p) return __vellichor_fs('file_exists', p) end
        windower.dir_exists = function(p) return __vellichor_fs('dir_exists', p) end
        windower.create_dir = function(p) return __vellichor_fs('create_dir', p) end
        windower.get_dir = function(p) return __vellichor_fs('get_dir', p, '.*', true) end
        -- A console command. 'input <line>' types the line; anything else is an addon command, which is what
        -- '//cmd' in the chat line reaches, so both go through the one typed-line handler.
        -- Commands run in order, separated by ';'. A leading '@' only silences the echo, and 'wait N' holds the
        -- rest for N seconds (GearSwap sends '@wait 2;lua i gearswap ...').
        function windower.send_command(cmd)
            local parts = {}
            for part in tostring(cmd or ''):gmatch('[^;]+') do parts[#parts + 1] = part:match('^%s*(.-)%s*$') end
            local function run(from)
                for i = from, #parts do
                    local part = parts[i]:gsub('^@', '')
                    local secs = part:match('^wait%s+([%d%.]+)$')
                    if secs then
                        coroutine.schedule(function() run(i + 1) end, tonumber(secs))
                        return
                    elseif part:sub(1, 6) == 'input ' then __vellichor_chat_input(part:sub(7))
                    elseif #part > 0 then __vellichor_chat_input('//' .. part) end
                end
            end
            run(1)
        end
        -- Windower's text conversions between Lua's UTF-8 and the game's Shift-JIS.
        -- Auto-translate tokens in a line become their phrase in braces, {Seeking Party}; the rest is kept.
        function windower.convert_auto_trans(s) return __vellichor_at_text(tostring(s or '')) end
        function windower.to_shift_jis(s) return __vellichor_sjis('to', tostring(s or '')) end
        function windower.from_shift_jis(s) return __vellichor_sjis('from', tostring(s or '')) end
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
        -- On-screen text and primitives (windower.text, windower.prim). Addons create them at load and
        -- GearSwap wraps both, so they have to exist. Each object's settings are kept so the getters answer
        -- (location, extents, visibility); nothing is drawn yet. Any other member is a harmless no-op.
        local function __vellichor_drawables(kind)
            local objs = {}
            local api = {}
            function api.create(name) objs[name] = { x = 0, y = 0, w = 0, h = 0, visible = false, text = '' } end
            function api.delete(name) objs[name] = nil end
            function api.set_location(name, x, y) local o = objs[name]; if o then o.x, o.y = x, y end end
            function api.set_position(name, x, y) local o = objs[name]; if o then o.x, o.y = x, y end end
            function api.set_size(name, w, h) local o = objs[name]; if o then o.w, o.h = w, h end end
            function api.set_visibility(name, v) local o = objs[name]; if o then o.visible = v and true or false end end
            function api.set_text(name, t) local o = objs[name]; if o then o.text = tostring(t or ''); o.w = #o.text * 7; o.h = 14 end end
            function api.get_location(name) local o = objs[name]; if o then return o.x, o.y end return 0, 0 end
            function api.get_position(name) local o = objs[name]; if o then return o.x, o.y end return 0, 0 end
            function api.get_extents(name) local o = objs[name]; if o then return o.w, o.h end return 0, 0 end
            function api.get_visibility(name) local o = objs[name]; return o and o.visible or false end
            api._objects = objs
            -- Text objects are drawn: every change also goes to the host (Addon/TextObjects.cs).
            if kind == 'text' then
                local function fwd(field) return function(name, a, b, c, d)
                    __vellichor_text(tostring(name), field, type(a) == 'string' and a or '',
                        tonumber(a) or 0, tonumber(b) or 0, tonumber(c) or 0, tonumber(d) or 0)
                end end
                local function wrap(fn, field)
                    local f = fwd(field)
                    return function(name, ...) if fn then fn(name, ...) end f(name, ...) end
                end
                api.create = wrap(api.create, 'create')
                api.delete = wrap(api.delete, 'delete')
                api.set_text = wrap(api.set_text, 'text')
                api.set_location = wrap(api.set_location, 'location')
                api.set_visibility = function(name, v) local o = objs[name]; if o then o.visible = v and true or false end
                    __vellichor_text(tostring(name), 'visibility', '', v and 1 or 0, 0, 0, 0) end
                api.set_bg_visibility = function(name, v)
                    __vellichor_text(tostring(name), 'bg_visibility', '', v and 1 or 0, 0, 0, 0) end
                api.set_bold = function(name, v) __vellichor_text(tostring(name), 'bold', '', v and 1 or 0, 0, 0, 0) end
                api.set_font_size = fwd('font_size')
                api.set_color = fwd('color')
                api.set_bg_color = fwd('bg_color')
            elseif kind == 'prim' then
                -- Prims are drawn too, under prim names so they cannot collide with texts.
                local function send(name, field, sv, a, b, c, d)
                    __vellichor_text('prim:' .. tostring(name), field, sv or '', a or 0, b or 0, c or 0, d or 0)
                end
                local c0, d0, pos, sz, vis = api.create, api.delete, api.set_position, api.set_size, api.set_visibility
                api.create = function(name) c0(name) send(name, 'prim') send(name, 'color', '', 255, 255, 255, 255) end
                api.delete = function(name) d0(name) send(name, 'delete') end
                api.set_position = function(name, x, y) pos(name, x, y) send(name, 'location', '', x, y) end
                api.set_size = function(name, w, h) sz(name, w, h) send(name, 'size', '', w, h) end
                api.set_visibility = function(name, v) vis(name, v) send(name, 'visibility', '', v and 1 or 0) end
                api.set_color = function(name, a, r, g, b) send(name, 'color', '', a, r, g, b) end
                api.set_texture = function(name, path) send(name, 'texture', tostring(path or '')) end
            end
            return setmetatable(api, { __index = function() return function() end end })
        end
        windower.text = windower.text or __vellichor_drawables('text')
        windower.prim = windower.prim or __vellichor_drawables('prim')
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
    /// windower.packets.parse_action(data): the shared 0x028 decoder, as the table Windower builds, with
    /// Windower's field names (libs/actions.lua writes the packet back from exactly these).
    private int ParseAction(IntPtr l)
    {
        var data = _lua.ArgBytes(1);
        if (data.Length < 12) { _lua.PushNil(); return 1; }
        var act = XiHeadless.Game.ActionPacket.Decode(data);
        _lua.NewTable();
        _lua.SetInt("size", act.Size);
        _lua.SetInt("actor_id", act.Actor);
        _lua.SetInt("target_count", act.TargetCount);
        _lua.SetInt("category", act.Category);
        _lua.SetInt("param", act.Param);
        _lua.SetInt("unknown", act.Unknown);
        _lua.SetInt("recast", act.Recast);
        _lua.NewTable();                      // targets
        for (int t = 0; t < act.Targets.Length; t++)
        {
            var tg = act.Targets[t];
            _lua.NewTable();
            _lua.SetInt("id", tg.Id);
            _lua.SetInt("action_count", tg.Actions.Length);
            _lua.NewTable();                  // actions
            for (int a = 0; a < tg.Actions.Length; a++)
            {
                var r = tg.Actions[a];
                _lua.NewTable();
                _lua.SetInt("reaction", r.Reaction);
                _lua.SetInt("animation", r.Animation);
                _lua.SetInt("effect", r.Effect);
                _lua.SetInt("stagger", r.Stagger);
                _lua.SetInt("knockback", r.Knockback);
                _lua.SetInt("param", r.Param);
                _lua.SetInt("message", r.Message);
                _lua.SetInt("unknown", r.Unknown);
                // Windower leaves the optional blocks' fields absent when their present bit is clear, and
                // addons test has_add_effect for truth, so it is a boolean.
                _lua.PushBool(r.HasAddEffect); _lua.SetFieldFromTop("has_add_effect");
                if (r.HasAddEffect)
                {
                    _lua.SetInt("add_effect_animation", r.AddEffectAnimation);
                    _lua.SetInt("add_effect_effect", r.AddEffectEffect);
                    _lua.SetInt("add_effect_param", r.AddEffectParam);
                    _lua.SetInt("add_effect_message", r.AddEffectMessage);
                }
                _lua.PushBool(r.HasSpikeEffect); _lua.SetFieldFromTop("has_spike_effect");
                if (r.HasSpikeEffect)
                {
                    _lua.SetInt("spike_effect_animation", r.SpikeEffectAnimation);
                    _lua.SetInt("spike_effect_effect", r.SpikeEffectEffect);
                    _lua.SetInt("spike_effect_param", r.SpikeEffectParam);
                    _lua.SetInt("spike_effect_message", r.SpikeEffectMessage);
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
            // The rest of Windower's player table that GearSwap and friends read. GearSwap's refresh_player
            // skips its whole refresh when vitals is missing.
            string Short(int job) => job is >= 1 and <= 22 ? Vellichor.UI.Menus.GameData.Job((byte)job) : "NON";
            _lua.SetInt("race_id", ws.MyLook.Race); _lua.SetInt("race", ws.MyLook.Race);
            _lua.SetInt("status", ws.ServerStatus);
            _lua.SetInt("nation", ws.NationId == 255 ? 0 : ws.NationId);
            _lua.SetInt("superior_level", 0);
            _lua.SetInt("item_level", 0);
            _lua.NewTable();
            _lua.SetInt("hp", ws.Hp); _lua.SetInt("mp", ws.Mp); _lua.SetInt("tp", ws.Tp);
            _lua.SetInt("hpp", ws.Hpp); _lua.SetInt("mpp", ws.Mpp);
            _lua.SetInt("max_hp", ws.MaxHp); _lua.SetInt("max_mp", ws.MaxMp);
            _lua.SetFieldFromTop("vitals");
            _lua.NewTable();
            for (int j = 1; j <= 22; j++)
            {
                int lv = ws.JobLevels.TryGetValue((byte)j, out var jl) ? jl : 0;
                if (j == ws.MainJob && lv == 0) lv = ws.MainJobLevel;
                _lua.SetInt(Short(j), lv);
            }
            _lua.SetFieldFromTop("jobs");
            _lua.NewTable();
            int b = 1;
            foreach (var icon in ws.StatusIcons) if (icon is not (0 or 255)) { _lua.PushInt(icon); _lua.RawSetIndex(b++); }
            _lua.SetFieldFromTop("buffs");
            _lua.NewTable();   // skill levels by skill id; the prelude names them (skills.hand_to_hand and so on)
            for (int sk = 1; sk < 64; sk++) { _lua.PushInt(ws.SkillLevel(sk)); _lua.RawSetIndex(sk); }
            _lua.SetFieldFromTop("skill_levels");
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
            else if (which.StartsWith("index:") && ushort.TryParse(which.Substring(6), out var widx))
            {
                if (widx == ws.MyIndex) ws.Entities.TryGetValue(ws.MyId, out e);
                else foreach (var en in ws.Entities.Values) if (en.Index == widx) { e = en; break; }
            }
            else if (which == "t" && ws.CurrentTargetId != 0) ws.Entities.TryGetValue(ws.CurrentTargetId, out e);
        }
        if (e is null) { _lua.PushNil(); return 1; }
        _lua.NewTable();
        _lua.SetStr("name", e.Name ?? "");
        _lua.SetInt("id", e.Id);
        _lua.SetInt("index", e.Index);
        _lua.SetInt("hpp", e.Hpp);
        // Positions are fractional in Windower's mob table; truncating them threw away the distance an
        // addon computes from them.
        _lua.PushNum(e.X); _lua.SetFieldFromTop("x");
        _lua.PushNum(e.Y); _lua.SetFieldFromTop("y");
        _lua.PushNum(e.Z); _lua.SetFieldFromTop("z");
        return 1;
    }

    private int AddToChat(IntPtr l)
    {
        var ws = _state();
        int mode = (int)_lua.ArgInt(1);
        // Wire bytes, one per character: the same view the text events give, so colour codes and
        // Shift-JIS bytes an addon built reach the log unchanged.
        string text = System.Text.Encoding.Latin1.GetString(_lua.ArgBytes(2));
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
        string name = Vellichor.UI.Menus.GameData.ItemName(id);
        _lua.NewTable();
        _lua.SetInt("id", id);
        _lua.SetStr("name", name);
        _lua.SetStr("en", name);
        _lua.SetStr("english", name);
        _lua.SetStr("english_log", Vellichor.UI.Menus.GameData.ItemLogName(id));
        if (Vellichor.UI.Menus.GameData.Items.TryGetValue(id, out var info)) _lua.SetStr("category", info.Type);
        // Wearing requirements, the columns GearSwap's check_wearable reads: jobs and races as sets, the
        // slots the item fits as a set of slot ids, level and superior level. The server's table has no
        // race column, so every race is allowed.
        if (Vellichor.UI.Menus.GameData.ItemEquip.TryGetValue(id, out var eq))
        {
            _lua.SetInt("level", eq.Level);
            _lua.SetInt("superior_level", eq.SuperiorLevel);
            _lua.NewTable();
            for (int j = 1; j <= 23; j++) if ((eq.Jobs & (1u << (j - 1))) != 0) { _lua.PushBool(true); _lua.RawSetIndex(j); }
            _lua.SetFieldFromTop("jobs");
            _lua.NewTable();
            for (int r = 1; r <= 8; r++) { _lua.PushBool(true); _lua.RawSetIndex(r); }
            _lua.SetFieldFromTop("races");
            int mask = Vellichor.UI.Menus.GameData.ItemSlotMask.TryGetValue(id, out var m) ? m : 0;
            _lua.NewTable();
            for (int sl = 0; sl < 16; sl++) if ((mask & (1 << sl)) != 0) { _lua.PushBool(true); _lua.RawSetIndex(sl); }
            _lua.SetFieldFromTop("slots");
        }
        return 1;
    }

    private int ResAbility(IntPtr l)
    {
        EnsureResources();
        var id = (ushort)_lua.ArgInt(1);
        _lua.NewTable();
        _lua.SetInt("id", id);
        _lua.SetStr("name", Vellichor.UI.Menus.GameData.AbilityName(id));
        _lua.SetStr("en", Vellichor.UI.Menus.GameData.AbilityName(id)); _lua.SetStr("english", Vellichor.UI.Menus.GameData.AbilityName(id));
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
    private static readonly System.Text.Encoding Sjis = Vellichor.Net.ShiftJis.Encoding;

    /// __vellichor_sjis('to' | 'from', bytes): UTF-8 to Shift-JIS, or back. ASCII is unchanged either way.
    /// Converting to Shift-JIS, a byte that does not start a valid UTF-8 character passes through as it
    /// is: addons convert lines that already carry colour codes (0x1F then a byte up to 0xFF), and
    /// decoding those as UTF-8 would turn the colour byte into '?'.
    private int ShiftJis(IntPtr l)
    {
        var raw = _lua.ArgBytes(2);
        _lua.PushBytes(_lua.ArgStr(1) == "to" ? Utf8ToSjis(raw) : System.Text.Encoding.UTF8.GetBytes(Sjis.GetString(raw)));
        return 1;
    }

    /// __vellichor_text(name, field, s, a, b, c, d): one change to a windower.text object.
    private int TextChange(IntPtr l)
    {
        Addon.TextObjects.Apply(_lua.ArgStr(1) ?? "", _lua.ArgStr(2) ?? "", To(_lua.ArgBytes(3)) ?? "",
                                _lua.ToNum(4), _lua.ToNum(5), _lua.ToNum(6), _lua.ToNum(7));
        return 0;
    }

    /// __vellichor_known('abilities' | 'weapon_skills' | 'spells'): the ids whose bit is set in that bitmap.
    private int KnownIds(IntPtr l)
    {
        var ws = _state();
        byte[] bits = ws is null ? System.Array.Empty<byte>() : _lua.ArgStr(1) switch
        {
            "abilities" => ws.KnownAbilityBits, "weapon_skills" => ws.KnownWeaponSkillBits, _ => ws.KnownSpellBits,
        };
        _lua.NewTable();
        int n = 1;
        for (int i = 0; i < bits.Length * 8; i++)
            if ((bits[i >> 3] & (1 << (i & 7))) != 0) { _lua.PushInt(i); _lua.RawSetIndex(n++); }
        return 1;
    }

    /// __vellichor_at_text(bytes): the line with each auto-translate token replaced by its {Phrase}.
    private int AutoTranslateText(IntPtr l)
    {
        _lua.PushBytes(System.Text.Encoding.Latin1.GetBytes(Vellichor.Net.AutoTranslate.Decode(_lua.ArgBytes(1))));
        return 1;
    }

    private static byte[] Utf8ToSjis(byte[] raw)
    {
        var o = new System.Collections.Generic.List<byte>(raw.Length);
        for (int i = 0; i < raw.Length;)
        {
            byte b = raw[i];
            int n = b < 0x80 ? 1 : (b & 0xE0) == 0xC0 ? 2 : (b & 0xF0) == 0xE0 ? 3 : (b & 0xF8) == 0xF0 ? 4 : 0;
            bool ok = n > 1 && i + n <= raw.Length;
            for (int k = 1; ok && k < n; k++) ok = (raw[i + k] & 0xC0) == 0x80;
            if (n == 1 || !ok) { o.Add(b); i++; continue; }
            o.AddRange(Sjis.GetBytes(System.Text.Encoding.UTF8.GetString(raw, i, n)));
            i += n;
        }
        return o.ToArray();
    }

    private int SkillName(IntPtr l)
    {
        if (XiHeadless.Game.Skills.Names.TryGetValue((int)_lua.ArgInt(1), out var n)) _lua.PushStr(n); else _lua.PushNil();
        return 1;
    }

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
        _lua.SetStr("en", Vellichor.UI.Menus.GameData.StatusName(id)); _lua.SetStr("english", Vellichor.UI.Menus.GameData.StatusName(id));
        return 1;
    }

    private int ResSpell(IntPtr l)
    {
        EnsureResources();
        var id = (ushort)_lua.ArgInt(1);
        _lua.NewTable();
        _lua.SetInt("id", id);
        string sn = Vellichor.UI.Menus.GameData.Spells.TryGetValue(id, out var n) ? n : $"spell#{id}";
        _lua.SetStr("name", sn); _lua.SetStr("en", sn); _lua.SetStr("english", sn);
        return 1;
    }

    private static readonly string[] BagApi =
    {
        "inventory", "safe", "storage", "temporary", "locker", "satchel", "sack", "case", "wardrobe", "safe2",
        "wardrobe2", "wardrobe3", "wardrobe4", "wardrobe5", "wardrobe6", "wardrobe7", "wardrobe8", "recycle",
    };
    private static readonly string[] EquipNames =
    {
        "main", "sub", "range", "ammo", "head", "body", "hands", "legs", "feet", "neck", "waist",
        "left_ear", "right_ear", "left_ring", "right_ring", "back",
    };

    /// windower.ffxi.get_items(), in Windower's shape: one table per bag under its api name, indexed by slot
    /// ({id, count, slot, status, extdata, bazaar}, plus max, count and enabled), the gil, and equipment
    /// (each slot's inventory slot and bag, main and main_bag and so on).
    private int GetItems(IntPtr l)
    {
        var ws = _state();
        _lua.NewTable();       // result
        var byBag = new System.Collections.Generic.Dictionary<byte, System.Collections.Generic.List<(byte slot, ushort id, int qty)>>();
        if (ws is not null)
        {
            try
            {
                foreach (var kv in ws.Inventory)
                {
                    if (kv.Value == 0 || kv.Key.slot == 0) continue;
                    if (!byBag.TryGetValue(kv.Key.container, out var list)) byBag[kv.Key.container] = list = new();
                    list.Add((kv.Key.slot, kv.Value, ws.InventoryQty.TryGetValue(kv.Key, out var q) ? q : 1));
                }
            }
            catch { }
        }
        for (byte bag = 0; bag < BagApi.Length; bag++)
        {
            _lua.NewTable();
            int n = 0;
            if (byBag.TryGetValue(bag, out var list))
                foreach (var (slot, id, qty) in list)
                {
                    _lua.NewTable();
                    _lua.SetInt("id", id);
                    _lua.SetInt("count", qty);
                    _lua.SetInt("slot", slot);
                    _lua.SetInt("status", 0);
                    _lua.SetInt("bazaar", 0);
                    _lua.SetStr("extdata", "");
                    _lua.RawSetIndex(slot);
                    n++;
                }
            _lua.SetInt("max", 80);
            _lua.SetInt("count", n);
            _lua.SetBool("enabled", true);
            _lua.SetFieldFromTop(BagApi[bag]);
        }
        _lua.SetInt("gil", (long)(ws?.Gil ?? 0));
        _lua.NewTable();
        for (int e = 0; e < EquipNames.Length; e++)
        {
            var (cont, slot) = ws?.EquippedFrom[e] ?? ((byte)0, (byte)0);
            _lua.SetInt(EquipNames[e], slot);
            _lua.SetInt(EquipNames[e] + "_bag", cont);
        }
        _lua.SetFieldFromTop("equipment");
        return 1;
    }
}
