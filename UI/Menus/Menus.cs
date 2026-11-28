using System.Collections.Generic;
using System.Linq;
using Vellichor.Render;
using XiHeadless.Game;

namespace Vellichor.UI.Menus;

/// Top-level menu, the retail main menu structure. Each row drills into a submenu.
public partial class MainMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public MainMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Menu"; }
    protected override void Populate() => SetEntries(new[]
    {
        new MenuEntry("Magic",     () => Manager.Open(new MagicMenu(_ctx))),
        new MenuEntry("Abilities", () => Manager.Open(new AbilitiesMenu(_ctx))),
        new MenuEntry("Items",     () => Manager.Open(new ItemsMenu(_ctx))),
        new MenuEntry("Equipment", () => Manager.Open(new EquipmentMenu(_ctx))),
        new MenuEntry("Party",     () => Manager.Open(new PartyMenu(_ctx))),
        new MenuEntry("Emotes",    () => Manager.Open(new EmotesMenu(_ctx))),
        new MenuEntry("Blacklist", () => Manager.Open(new BlacklistMenu(_ctx))),
        new MenuEntry("Auto-translate", () => Manager.Open(new AutoTranslateMenu(_ctx))),
        new MenuEntry("Trade",     () => Manager.Open(new TradeMenu(_ctx))),
        new MenuEntry("Key items", () => Manager.Open(new KeyItemsMenu(_ctx))),
        new MenuEntry("Currencies",() => Manager.Open(new CurrenciesMenu(_ctx))),
        new MenuEntry("Treasure pool", () => Manager.Open(new TreasurePoolMenu(_ctx))),
        new MenuEntry("Guild shop", () => { _ctx.GuildRequest(true); Manager.Open(new GuildShopMenu(_ctx)); }),
        new MenuEntry("Missions",  () => Manager.Open(new MissionsMenu(_ctx))),
        new MenuEntry("Quests",    () => Manager.Open(new QuestsMenu(_ctx))),
        new MenuEntry("Records of Eminence", () => Manager.Open(new RoeMenu(_ctx))),
        new MenuEntry("Macros",    () => Manager.Open(new MacrosMenu(_ctx))),
        new MenuEntry("Bazaar",    () => Manager.Open(new BazaarMenu(_ctx))),
        new MenuEntry("Auction",   () => { _ctx.AuctionOpen(); Manager.Open(new AuctionMenu(_ctx)); }),
        new MenuEntry("Search",    () => Manager.Open(new SearchMenu(_ctx))),
        new MenuEntry("Merits",    () => Manager.Open(new MeritsMenu(_ctx))),
        new MenuEntry("Job points",() => { _ctx.RequestJobPoints(); Manager.Open(new JobPointsMenu(_ctx)); }),
        new MenuEntry("Job change",() => Manager.Open(new JobChangeMenu(_ctx))),
        new MenuEntry("Delivery",  () => Manager.Open(new DeliveryMenu(_ctx))),
        new MenuEntry("Mog House", () => Manager.Open(new MogHouseMenu(_ctx))),
        new MenuEntry("Linkshell", () => Manager.Open(new LinkshellMenu(_ctx))),
        new MenuEntry("Widescan",  () => Manager.Open(new WidescanMenu(_ctx))),
        new MenuEntry("Effects",   () => Manager.Open(new StatusEffectsMenu(_ctx))),
        new MenuEntry("Recast",    () => Manager.Open(new RecastMenu(_ctx))),
        new MenuEntry("Mounts",    () => Manager.Open(new MountsMenu(_ctx))),
        new MenuEntry("Synthesis", () => Manager.Open(new SynthesisMenu(_ctx))),
        new MenuEntry("Recipes",   () => Manager.Open(new RecipesMenu(_ctx))),
        new MenuEntry("Conquest",  () => Manager.Open(new ConquestMenu(_ctx))),
        new MenuEntry("Gathering", () => Manager.Open(new GatheringMenu(_ctx))),
        new MenuEntry("World map", () => Manager.Open(new WorldMapMenu(_ctx))),
        new MenuEntry("Status",    () => Manager.Open(new StatusMenu(_ctx))),
        new MenuEntry("Config",    () => Manager.Open(new ConfigMenu(_ctx))),
        new MenuEntry("Logout",    () => { Manager.CloseAll(); _ctx.Logout(); }),
    });
}

/// Known spells only (filtered by the 0x0AA learned-spell bitmap), alphabetical; cast on confirm.
public partial class MagicMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly byte _group;   // 0 = the category list; otherwise the spells of that group
    private readonly string _name;
    public MagicMenu(MenuContext ctx, byte group = 0, string name = "Magic")
    { _ctx = ctx; _group = group; _name = name; TitleText = name; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (_group == 0)
        {
            // Retail's category page: a category shows once the character knows a spell in it.
            foreach (var (group, name) in GameData.MagicCategories)
            {
                int known = ws is null ? 0 : KnownIn(ws, group).Count();
                if (known == 0) continue;
                byte g = group; string n = name;
                list.Add(new MenuEntry($"{name} ({known})", () => Manager.Open(new MagicMenu(_ctx, g, n))));
            }
            // Blue Magic's set spells, from 0x044, when BLU is the main or support job.
            if (ws is not null && (ws.MainJob == 16 || ws.SubJob == 16))
                list.Add(new MenuEntry($"Set Spells ({ws.BluSetSpells.Count(b => b != 0)}/20)", () => Manager.Open(new BluSetSpellsMenu(_ctx))));
            if (list.Count == 0) list.Add(new MenuEntry("(no spells known yet)").Off());
            SetEntries(list);
            SetTitle("Magic");
            return;
        }
        if (ws is not null)
            foreach (ushort id in KnownIn(ws, _group))
            {
                string spell = GameData.Spells[id];
                // Ally-targetable spells (party/alliance/other-player bits) open a sub-target picker so you
                // can choose who to buff/heal; enemy/self-only spells cast straight on the current target/self.
                bool ally = GameData.SpellTargetsAlly(id);
                list.Add(new MenuEntry(spell, () =>
                {
                    if (ally) { ushort sp = id; Manager.Open(new SubTargetMenu(_ctx, spell, t => _ctx.CastSpellOn(sp, t))); }
                    else { _ctx.CastSpell(id); Manager.CloseAll(); }
                }));
            }
        list.Sort((a, b) => string.CompareOrdinal(a.Label, b.Label));
        if (list.Count == 0) list.Add(new MenuEntry("(none known)").Off());
        SetEntries(list);
        SetTitle($"{_name}  ({list.Count(e => e.Enabled)} known)");
    }

    internal static IEnumerable<ushort> KnownIn(XiHeadless.Game.WorldState ws, byte group)
    {
        foreach (var kv in GameData.Spells)
            if (ws.KnowsSpell(kv.Key) && GameData.SpellGroups.TryGetValue(kv.Key, out var g) && g == group)
                yield return kv.Key;
    }
}

/// Sub-target picker for an ally-targetable spell: self plus in-zone party members. Confirm casts the
/// spell on the chosen entity. Out-of-zone members are shown greyed (can't be targeted).
public partial class SubTargetMenu : MenuPanel
{
    /// Who the cursor offers, as retail's tokens do: <stpc> players (you, the party, players nearby),
    /// <stnpc> NPCs and monsters nearby, <st> both.
    public enum Scope { Players, Others, All }

    private const float Reach = 30f;   // yalms; farther entities are not offered
    private readonly MenuContext _ctx;
    private readonly string _actionName;
    private readonly System.Action<uint> _act;
    private readonly Scope _scope;
    public SubTargetMenu(MenuContext ctx, string actionName, System.Action<uint> act, Scope scope = Scope.Players)
    { _ctx = ctx; _actionName = actionName; _act = act; _scope = scope; TitleText = "Target"; }

    /// The scope a target token asks for, or null when it is not a sub-target token.
    public static Scope? ScopeFor(string token) => token switch
    {
        "<st>" => Scope.All, "<stpc>" => Scope.Players, "<stnpc>" => Scope.Others, _ => null,
    };

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
        {
            System.Action<uint> act = _act;
            if (_scope != Scope.Others)
            {
                uint selfId = ws.MyId;
                list.Add(new MenuEntry($"{(string.IsNullOrEmpty(ws.MyName) ? "You" : ws.MyName)}  (you)",
                    () => { act(selfId); Manager.CloseAll(); }));
                var members = System.Array.Empty<XiHeadless.Game.PartyMember>();
                try { members = System.Linq.Enumerable.ToArray(ws.PartyMembers.Values); } catch { }
                foreach (var m in members)
                {
                    if (m.Id == ws.MyId) continue;
                    bool inZone = m.Zone == 0 && ws.Entities.ContainsKey(m.Id);
                    string nm = ws.Entities.TryGetValue(m.Id, out var e) && !string.IsNullOrEmpty(e.Name) ? e.Name : $"Member {(m.Id & 0xFFF):X}";
                    uint mid = m.Id;
                    var entry = new MenuEntry($"{nm}   {m.Hpp}%{(inZone ? "" : "  (away)")}",
                        () => { act(mid); Manager.CloseAll(); });
                    if (!inZone) entry.Off();
                    list.Add(entry);
                }
            }
            // Everyone else in reach, nearest first: players for <stpc>, NPCs and monsters for <stnpc>.
            var near = new List<(XiHeadless.Game.Entity e, float d)>();
            XiHeadless.Game.Entity[] ents = System.Array.Empty<XiHeadless.Game.Entity>();
            try { ents = System.Linq.Enumerable.ToArray(ws.Entities.Values); } catch { }
            foreach (var e in ents)
            {
                if (e.Id == ws.MyId || ws.PartyMembers.ContainsKey(e.Id) || string.IsNullOrEmpty(e.Name)) continue;
                bool wanted = _scope == Scope.All || (_scope == Scope.Players) == e.IsPc;
                if (!wanted) continue;
                float d = (float)System.Math.Sqrt((e.X - ws.X) * (e.X - ws.X) + (e.Z - ws.Z) * (e.Z - ws.Z));
                if (d <= Reach) near.Add((e, d));
            }
            near.Sort((a, b) => a.d.CompareTo(b.d));
            foreach (var (e, d) in near)
            {
                uint id = e.Id;
                list.Add(new MenuEntry($"{e.Name.Replace('_', ' ')}   {d:0}y", () => { act(id); Manager.CloseAll(); }));
            }
        }
        if (list.Count == 0) list.Add(new MenuEntry("(nobody in reach)").Off());
        SetEntries(list);
        SetTitle($"{_actionName} on...");
    }
}

/// Job abilities the character can use, inferred from main+subjob and level (the server sends no
/// known-abilities list). Uses Actions.Abilities (job/level/recast/target); confirm fires the ability.
public partial class AbilitiesMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public AbilitiesMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Abilities"; }
    protected override bool LiveRefresh => true;
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
        {
            var seen = new HashSet<ushort>();
            foreach (var kv in Actions.Abilities)
            {
                var ai = kv.Value;
                // The server tells us exactly what this character knows (0x0AC). Prefer it: inferring from
                // job and level misses everything granted by merits, job points and quests, and includes
                // things the character has not actually been given. The inference stays as the fallback for
                // before that packet arrives, since an empty bitmap and "knows nothing" look the same.
                if (ws.KnownAbilityBits.Length > 0)
                {
                    if (!ws.KnowsAbility((int)ai.Ability)) continue;
                }
                else
                {
                    bool onMain = ai.Job == ws.MainJob && ai.Level <= ws.MainJobLevel;
                    bool onSub = ai.Job == ws.SubJob && ai.Level > 0 && ai.Level <= ws.SubJobLevel; // subjob gets no 2hr (Level 0)
                    if (!onMain && !onSub) continue;
                }
                ushort id = (ushort)ai.Ability;
                if (!seen.Add(id)) continue;
                string name = MenuNames.Ability(id, ai.Ability.ToString());
                ushort aid = id;
                // Recast readiness: prefer the server's authoritative snapshot (0x119, by recast id),
                // fall back to the client-side clock when the server hasn't sent one for this ability.
                int remain = 0;
                var sr = ai.RecastId < 256 ? ws.AbilityRecast[ai.RecastId] : default;
                if (sr.seconds > 0)
                    remain = sr.seconds - (int)((System.Environment.TickCount64 - sr.recvMs) / 1000);
                else if (ws.AbilityUsedMs.TryGetValue(ai.Ability, out var used) && used > 0)
                    remain = ai.Recast - (int)((System.Environment.TickCount64 - used) / 1000);
                var entry = new MenuEntry(remain > 0 ? $"{name}  ({remain}s)" : name,
                    () => { _ctx.UseAbility(aid); Manager.CloseAll(); }, AbilityDetail(name, ai));
                if (remain > 0) entry.Off();
                list.Add(entry);
            }
        }
        list.Sort((a, b) => string.CompareOrdinal(a.Label, b.Label));
        if (list.Count == 0)
            list.Add(new MenuEntry("(no job abilities at this job/level)").Off());
        // Retail keeps the pet controls on their own page (Ctrl+B) rather than in with everything else.
        list.Insert(0, new MenuEntry("Pet Command", () => Manager.Open(new PetCommandMenu(_ctx))));
        list.Add(new MenuEntry("Job Traits...", () => Manager.Open(new JobTraitsMenu(_ctx))));
        SetEntries(list);
        SetTitle($"Abilities  ({list.Count(e => e.Enabled) - 1})");
    }

    private static string AbilityDetail(string name, XiHeadless.Game.AbilityInfo ai)
    {
        string tgt = ai.ValidTarget switch { 1 => "self", 2 => "party", 4 => "enemy", _ => "target" };
        return $"[b]{name}[/b]\n[color=#aaa]{GameData.Job(ai.Job)} Lv{(ai.Level == 0 ? 1 : ai.Level)}  ·  {tgt}  ·  recast {ai.Recast}s[/color]";
    }
}

/// Job traits: the passive bonuses the server says this character has (0x0AC Traits bitmap), by name.
/// Display only; traits are not used, they just apply.
/// Retail's Abilities > Pet Command: the subset of job abilities that order a pet about, rather than the
/// whole ability list. The ids are the server's own abilities table for the four pet jobs; the page still
/// filters by what the character actually knows, so it is empty on a job without a pet.
public partial class PetCommandMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public PetCommandMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Pet Command"; }
    protected override bool LiveRefresh => true;

    /// Beastmaster, Dragoon, Summoner and Puppetmaster pet controls, by ability id.
    internal static readonly ushort[] Commands =
    {
        69, 70, 78, 73, 72, 251, 71, 225, 281, 282, // BST: Fight, Heel, Reward, Stay, Sic (charmed pet),
                                                    // Ready (jug pet), Leave, Snarl, Spur, Run Wild
        29, 61, 87, 80,                             // DRG: Spirit Surge, Call Wyvern, Dismiss, Spirit Link
        88, 89, 90, 250,                            // SMN: Assault, Retreat, Release, Avatar's Favor
        136, 138, 139, 140, 137, 180, 266,          // PUP: Activate, Deploy, Deactivate, Retrieve, Repair, Ventriloquy, Tactical Switch
    };

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
            foreach (var id in Commands)
            {
                // Same test the Abilities page uses: the server's own list of what this character knows.
                if (ws.KnownAbilityBits.Length > 0 ? !ws.KnowsAbility(id) : true) continue;
                ushort aid = id;
                // Same name source as the Abilities page: the generated Ability enum, not
                // ability_names.json, which is a different id space.
                string nm = MenuNames.Ability(id, ((XiHeadless.Game.Ability)id).ToString());
                list.Add(new MenuEntry(nm, () => { _ctx.UseAbility(aid); Manager.CloseAll(); }));
            }
        if (list.Count == 0) list.Add(new MenuEntry("(this job has no pet commands)").Off());
        SetEntries(list);
        SetTitle($"Pet Command  ({list.Count})");
    }
}

public partial class JobTraitsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public JobTraitsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Job Traits"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
            for (int id = 1; id < ws.KnownTraitBits.Length * 8; id++)
                if (ws.KnowsTrait(id))
                    list.Add(new MenuEntry(GameData.Traits.TryGetValue((ushort)id, out var n) ? n : $"Trait {id}").Off());
        list.Sort((a, b) => string.CompareOrdinal(a.Label, b.Label));
        if (list.Count == 0)
            list.Add(new MenuEntry(ws is null || ws.KnownTraitBits.Length == 0 ? "(traits not received yet)" : "(no job traits)").Off());
        SetEntries(list);
        SetTitle($"Job Traits  ({(ws?.KnownTraitBits.Length > 0 ? list.Count(e => !e.Label.StartsWith('(')) : 0)})");
    }
}

/// Weapon skills usable with the equipped weapon: filtered by the weapon's skill category and the
/// character's skill level; greyed out until TP >= 1000. Confirm fires the WS on the current target.
public partial class WeaponSkillsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public WeaponSkillsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Weapon Skills"; }
    protected override bool LiveRefresh => true;
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        int tp = (int)(ws?.Tp ?? 0);
        bool ready = tp >= 1000;
        var list = new List<MenuEntry> { new MenuEntry($"TP: {tp}   {(ready ? "READY" : "need 1000+")}").Off() };
        int count = 0;
        if (ws is not null && ws.MyLook.Known)
        {
            int wtype = GameData.WeaponSkillType(ws.MyLook.Main & 0x0FFF);
            if (wtype > 0)
            {
                int skill = ws.SkillLevel(wtype);
                var found = new List<(string name, ushort id, XiHeadless.Game.WsInfo wi)>();
                foreach (var kv in Actions.Ws)
                {
                    var wi = kv.Value;
                    if (wi.Type != wtype) continue;
                    // Same as the ability list: the server's own bitmap wins when we have it, and the
                    // skill-level inference is the fallback until then.
                    if (ws.KnownWeaponSkillBits.Length > 0)
                    {
                        if (!ws.KnowsWeaponSkill((int)wi.Ws)) continue;
                    }
                    else if (wi.SkillLevel == 0 || wi.SkillLevel > skill) continue;
                    ushort id = (ushort)wi.Ws;
                    found.Add((MenuNames.Ability(id, wi.Ws.ToString()), id, wi));
                }
                found.Sort((a, b) => a.wi.SkillLevel.CompareTo(b.wi.SkillLevel));
                foreach (var (name, id, wi) in found)
                {
                    ushort wid = id;
                    var e = new MenuEntry(name, () => { _ctx.UseWeaponskill(wid); Manager.CloseAll(); },
                        $"[b]{name}[/b]\n[color=#aaa]skill req {wi.SkillLevel}  ·  needs a target + 1000 TP[/color]");
                    if (!ready) e.Off();
                    list.Add(e);
                    count++;
                }
            }
            else list.Add(new MenuEntry("(no weapon-skill data for the equipped weapon)").Off());
        }
        else list.Add(new MenuEntry("(equip a weapon to see its weapon skills)").Off());
        SetEntries(list);
        SetTitle($"Weapon Skills  ({count})");
    }
}

/// Shared name lookups for menus. The Ability/WeaponSkill enums (from the generated Actions tables) already
/// carry the correct names; ability_names.json is keyed by a different id space (WS/monster-move ids, with
/// '.' placeholders for job abilities), so it gives wrong labels here. Use the enum name split into words
/// (e.g. "ShoulderTackle" -> "Shoulder Tackle").
internal static class MenuNames
{
    public static string Ability(ushort id, string enumName) => Spaced(enumName);

    public static string Spaced(string camel)
    {
        var sb = new System.Text.StringBuilder(camel.Length + 4);
        for (int i = 0; i < camel.Length; i++)
        {
            char c = camel[i];
            if (i > 0 && char.IsUpper(c) && (!char.IsUpper(camel[i - 1]) || (i + 1 < camel.Length && char.IsLower(camel[i + 1])))) sb.Append(' ');
            sb.Append(c);
        }
        return sb.ToString();
    }
}

/// One inventory container with a live detail pane: name, type, level, stack, and the item description.
/// Defaults to the main bag (container 0); "Other bags..." opens the container picker.
public partial class ItemsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly byte _container;
    public ItemsMenu(MenuContext ctx, byte container = 0) { _ctx = ctx; _container = container; TitleText = "Items"; }
    protected override bool LiveRefresh => true;   // the bag listing can land after the window opens
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (_container == 0)
            list.Add(new MenuEntry("Other bags...", () => Manager.Open(new ContainersMenu(_ctx)),
                "[b]Other containers[/b]\n\nSatchel, sack, case, wardrobes, storage."));
        byte thisBag = _container;
        list.Add(new MenuEntry("Sort / merge stacks", () => { _ctx.SortBag(thisBag); Manager.Back(); },
            "[b]Sort this bag[/b]\n\nMerges partial stacks and compacts the container (server-side)."));
        if (_container == 0)
        {
            // Retail's Sort Auto / Sort Manual: auto sorts the inventory whenever an item arrives.
            bool auto = Vellichor.Controls.ClientSettings.GetInt("misc.auto_sort_inventory", 0) == 1;
            list.Add(new MenuEntry(auto ? "Sort: Auto  (Enter for manual)" : "Sort: Manual  (Enter for auto)", () =>
            {
                Vellichor.Controls.ClientSettings.Set("misc.auto_sort_inventory", auto ? "0" : "1");
                Populate();
            }, "[b]Sort Auto / Sort Manual[/b]\n\nAuto sorts the inventory each time an item arrives."));
        }
        int items = 0;
        if (ws is not null)
            try
            {
                foreach (var kv in ws.Inventory)
                {
                    if (kv.Key.container != _container || kv.Value == 0 || kv.Key.slot == 0) continue; // slot 0 = gil
                    ushort itemId = kv.Value;
                    int qty = ws.InventoryQty.TryGetValue(kv.Key, out var q) ? q : 1;
                    var info = GameData.Items.TryGetValue(itemId, out var ii)
                        ? ii : new GameData.ItemInfo($"item#{itemId}", "", "", 1, "");
                    string label = qty > 1 ? $"{info.Name}  x{qty}" : info.Name;
                    ushort id = itemId; byte slot = kv.Key.slot; byte cont = _container; uint qn = (uint)qty; string nm = info.Name;
                    list.Add(new MenuEntry(label, () => Manager.Open(new ItemActionMenu(_ctx, id, cont, slot, qn, nm)), ItemDetail(info, qty)));
                    items++;
                }
            }
            catch { }
        // The bag used to hedge with "empty / not yet received" because it could not tell the two apart.
        // 0x01D says when a listing is COMPLETE, so it can now say which one it means.
        if (items == 0)
            list.Add(new MenuEntry(ws is { InventoryReady: true } ? "(empty)" : "(waiting for the server)").Off());
        SetEntries(list);
        // 0x01C carries the real capacity per container, so the count reads against the bag's own size
        // instead of against nothing.
        int cap = ws is not null && _container < ws.BagMax.Length ? ws.BagMax[_container] : 0;
        SetTitle(cap > 0 ? $"{GameData.Container(_container)}  ({items}/{cap})"
                         : $"{GameData.Container(_container)}  ({items})");
    }

    private static string ItemDetail(GameData.ItemInfo i, int qty)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"[b]{i.Name}[/b]\n");
        var meta = new List<string>();
        if (!string.IsNullOrEmpty(i.Type)) meta.Add(i.Type);
        if (!string.IsNullOrEmpty(i.Level) && i.Level != "0") meta.Add($"Lv{i.Level}");
        if (i.Stack > 1) meta.Add($"stacks to {i.Stack}");
        meta.Add($"have {qty}");
        sb.Append($"[color=#aaa]{string.Join("  ·  ", meta)}[/color]\n\n");
        if (!string.IsNullOrEmpty(i.Desc)) sb.Append(i.Desc);
        return sb.ToString();
    }
}

/// Actions for one inventory item: use (main bag only), move to another bag, or drop.
public partial class ItemActionMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly ushort _id; private readonly byte _container, _slot; private readonly uint _qty; private readonly string _name;
    public ItemActionMenu(MenuContext ctx, ushort id, byte container, byte slot, uint qty, string name)
    { _ctx = ctx; _id = id; _container = container; _slot = slot; _qty = qty; _name = name; TitleText = name; }
    protected override void Populate()
    {
        var list = new List<MenuEntry>();
        if (_container == 0)
            list.Add(new MenuEntry("Use", () => { _ctx.UseItem(_id); Manager.CloseAll(); }));
        list.Add(new MenuEntry("Move to another bag...", () => Manager.Open(new MoveTargetMenu(_ctx, _container, _slot, _qty, _name))));
        list.Add(new MenuEntry(_qty > 1 ? $"Drop all ({_qty})" : "Drop", () => { _ctx.DropItem(_container, _slot, _qty); Manager.CloseAll(); }));
        SetEntries(list);
        SetTitle(_name);
    }
}

/// Destination-container picker for a move: every container except the one the item is in.
public partial class MoveTargetMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly byte _from, _slot; private readonly uint _qty; private readonly string _name;
    public MoveTargetMenu(MenuContext ctx, byte from, byte slot, uint qty, string name)
    { _ctx = ctx; _from = from; _slot = slot; _qty = qty; _name = name; TitleText = "Move to"; }
    protected override void Populate()
    {
        var list = new List<MenuEntry>();
        for (byte c = 0; c < GameData.ContainerName.Length; c++)
        {
            if (c == _from) continue;
            byte to = c;
            list.Add(new MenuEntry(GameData.Container(c), () => { _ctx.MoveItem(_from, _slot, to, _qty); Manager.CloseAll(); }));
        }
        SetEntries(list);
        SetTitle($"Move {_name} to...");
    }
}

/// Picker of the non-main containers that hold items (satchel, sack, case, wardrobes, storage). Each row
/// opens an ItemsMenu for that container. Snapshots Inventory so a network refill can't throw mid-render.
public partial class ContainersMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public ContainersMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Bags"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var counts = new int[GameData.ContainerName.Length];
        if (ws is not null)
            try
            {
                foreach (var kv in System.Linq.Enumerable.ToArray(ws.Inventory))
                {
                    byte c = kv.Key.container;
                    if (kv.Value != 0 && kv.Key.slot != 0 && c > 0 && c < counts.Length) counts[c]++;
                }
            }
            catch { }
        var list = new List<MenuEntry>();
        for (byte c = 1; c < counts.Length; c++)
        {
            if (counts[c] == 0) continue;
            byte cc = c;
            list.Add(new MenuEntry($"{GameData.Container(c)}  ({counts[c]})", () => Manager.Open(new ItemsMenu(_ctx, cc))));
        }
        if (list.Count == 0) list.Add(new MenuEntry("(no items in other bags)").Off());
        SetEntries(list);
        SetTitle("Other bags");
        return;
    }
}

/// The 10 gear-set slots; each row shows how many pieces it holds and opens equip/save actions.
public partial class GearSetsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public GearSetsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Gear Sets"; }
    protected override void Populate()
    {
        var list = new List<MenuEntry>
        {
            new("Lockstyle: off", () => { _ctx.LockstyleOff(); Manager.CloseAll(); },
                "[b]Clear lockstyle[/b]\n\nShow your real equipped gear again."),
        };
        for (int n = 1; n <= Vellichor.Controls.GearSets.Count; n++)
        {
            int sn = n;
            list.Add(new MenuEntry($"Set {n}   {Vellichor.Controls.GearSets.Label(n)}",
                () => Manager.Open(new GearSetActionMenu(_ctx, sn))));
        }
        SetEntries(list);
        SetTitle("Gear Sets");
    }
}

/// Equip or overwrite one gear set.
public partial class GearSetActionMenu : MenuPanel
{
    private readonly MenuContext _ctx; private readonly int _n;
    public GearSetActionMenu(MenuContext ctx, int n) { _ctx = ctx; _n = n; TitleText = $"Set {n}"; }
    protected override void Populate()
    {
        var list = new List<MenuEntry>();
        if (Vellichor.Controls.GearSets.Has(_n))
        {
            list.Add(new MenuEntry("Equip this set", () => { _ctx.EquipGearSet(_n); Manager.CloseAll(); }));
            list.Add(new MenuEntry("Lockstyle to this set", () => { _ctx.LockstyleSet(_n); Manager.CloseAll(); }));
        }
        list.Add(new MenuEntry("Save current gear here", () => { _ctx.SaveGearSet(_n); Manager.Back(); }));
        SetEntries(list);
        SetTitle($"Set {_n}");
    }
}

/// The 16 equipment slots with the real item worn in each (resolved from the 0x050 equip list via the
/// inventory). Select a slot to open a picker of inventory items that fit it (gear swap).
public partial class EquipmentMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public EquipmentMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Equipment"; }
    protected override bool LiveRefresh => true;
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>
        {
            new("Gear sets...", () => Manager.Open(new GearSetsMenu(_ctx)),
                "[b]Gear sets[/b]\n\nSave the current outfit to a numbered set and re-equip it in one step."),
        };
        // Retail's PUP equipment screen has a Master page (this one) and an Automaton page.
        if (ws is not null && (ws.MainJob == 18 || ws.SubJob == 18))
            list.Add(new MenuEntry("Automaton...", () => Manager.Open(new AutomatonMenu(_ctx)),
                "[b]Automaton[/b]\n\nThe automaton's head, frame, attachments and stats."));
        if (ws is not null)
            for (int slot = 0; slot < 16; slot++)
            {
                ushort itemId = ws.EquippedItemId(slot);
                string name = itemId == 0 ? "(empty)" : GameData.ItemName(itemId);
                int s = slot;
                list.Add(new MenuEntry($"{GameData.SlotName[slot]}: {name}",
                    () => Manager.Open(new SlotEquipMenu(_ctx, s)), SlotDetail(slot, itemId)));
            }
        else list.Add(new MenuEntry("(equipment not yet received)").Off());
        SetEntries(list);
        SetTitle("Equipment");
    }

    private static string SlotDetail(int slot, ushort itemId)
    {
        if (itemId == 0) return $"[b]{GameData.SlotName[slot]}[/b]\n[color=#aaa](empty, select to equip)[/color]";
        var i = GameData.Items.TryGetValue(itemId, out var ii) ? ii : new GameData.ItemInfo(GameData.ItemName(itemId), "", "", 1, "");
        return $"[b]{i.Name}[/b]\n[color=#aaa]{i.Type}[/color]\n\n{i.Desc}";
    }
}

/// Inventory items that fit one equipment slot (filtered by the item slot mask); confirm equips it.
public partial class SlotEquipMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly int _slot;
    public SlotEquipMenu(MenuContext ctx, int slot) { _ctx = ctx; _slot = slot; TitleText = "Equip " + GameData.SlotName[slot]; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry> { new MenuEntry("(remove)", () => { _ctx.EquipGear(_slot, 0, 0); Manager.Back(); }) };
        // Snapshot: the network thread mutates Inventory; iterate a copy so a mid-render update can't throw.
        var inv = System.Array.Empty<System.Collections.Generic.KeyValuePair<(byte container, byte slot), ushort>>();
        if (ws is not null) try { inv = System.Linq.Enumerable.ToArray(ws.Inventory); } catch { }
        foreach (var kv in inv)
            {
                ushort itemId = kv.Value;
                if (itemId == 0 || !GameData.CanEquip(itemId, _slot)) continue;
                byte c = kv.Key.container, sidx = kv.Key.slot;
                var info = GameData.Items.TryGetValue(itemId, out var ii) ? ii : new GameData.ItemInfo(GameData.ItemName(itemId), "", "", 1, "");
                string lvl = string.IsNullOrEmpty(info.Level) || info.Level == "0" ? "" : "  ·  Lv" + info.Level;
                // An item with a bazaar price on it is locked, and the server silently refuses to equip it
                // (charutils::EquipItem skips a LOCKED item). Say so instead of offering a row that does
                // nothing: an Onion Sword left priced at 1,000g looked like a client bug for an afternoon.
                bool onSale = ws is not null && ws.InventoryBazaarPrice.TryGetValue((c, sidx), out var bp) && bp > 0;
                var entry = new MenuEntry(onSale ? $"{info.Name}  (on sale)" : info.Name,
                    onSale ? null : () => { _ctx.EquipGear(_slot, c, sidx); Manager.Back(); },
                    $"[b]{info.Name}[/b]\n[color=#aaa]{info.Type}{lvl}[/color]\n\n{info.Desc}"
                    + (onSale ? "\n\n[color=#ff8080]Priced in your bazaar, so it cannot be equipped.[/color]" : ""));
                if (onSale) entry.Off();
                list.Add(entry);
            }
        if (list.Count == 1) list.Add(new MenuEntry("(no items in inventory fit this slot)").Off());
        SetEntries(list);
        SetTitle($"Equip {GameData.SlotName[_slot]}  ({list.Count(e => e.Enabled) - 1})");
    }
}

/// An open NPC shop (from the 0x03C shop list). Lists items + prices; confirm buys one. Back closes the
/// shop and releases the NPC event.
public partial class ShopMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public ShopMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Shop"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        // Snapshot Shop (mutated by the network thread) before ordering/iterating, so a mid-render update can't throw.
        var shop = System.Array.Empty<System.Collections.Generic.KeyValuePair<byte, (ushort itemId, uint price)>>();
        if (ws is not null) try { shop = System.Linq.Enumerable.ToArray(ws.Shop); } catch { }
        foreach (var kv in shop.OrderBy(k => k.Key))
            {
                if (kv.Value.itemId == 0) continue;
                byte slot = kv.Key; ushort itemId = kv.Value.itemId; uint price = kv.Value.price;
                var info = GameData.Items.TryGetValue(itemId, out var ii) ? ii : new GameData.ItemInfo(GameData.ItemName(itemId), "", "", 1, "");
                list.Add(new MenuEntry($"{info.Name,-24} {price,8:N0}g", () => _ctx.BuyItem(slot),
                    $"[b]{info.Name}[/b]\n[color=#ffd76b]{price:N0} gil[/color]  [color=#aaa]{info.Type}[/color]\n\n{info.Desc}"));
            }
        list.Insert(0, new MenuEntry("Sell items...", () => Manager.Open(new SellMenu(_ctx)),
            "[b]Sell to this shop[/b]\n\nPick an item; the vendor appraises it and you confirm the offer."));
        if (list.Count == 1) list.Add(new MenuEntry("(shop is empty)").Off());
        SetEntries(list);
        SetTitle($"Shop  ({list.Count(e => e.Enabled) - 1})  ·  {(ws?.Gil ?? 0):N0} gil");
    }

    public override void OnBack() { _ctx.CloseShop(); base.OnBack(); }
}

/// Pick an inventory item to sell to the open shop. Selecting one fires a 0x084 appraisal; the HUD
/// shows the offered price and confirms with 0x085. Sells the whole stack (confirm shows the total).
public partial class SellMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public SellMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Sell"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
            try
            {
                foreach (var kv in ws.Inventory)
                {
                    if (kv.Key.container != 0 || kv.Value == 0 || kv.Key.slot == 0) continue; // slot 0 = gil
                    ushort itemId = kv.Value;
                    byte slot = kv.Key.slot;
                    int qty = ws.InventoryQty.TryGetValue(kv.Key, out var q) ? q : 1;
                    var info = GameData.Items.TryGetValue(itemId, out var ii)
                        ? ii : new GameData.ItemInfo($"item#{itemId}", "", "", 1, "");
                    string label = qty > 1 ? $"{info.Name}  x{qty}" : info.Name;
                    ushort id = itemId; uint sellQty = (uint)qty;
                    list.Add(new MenuEntry(label, () => { _ctx.SellItem(id, slot, sellQty); Manager.CloseAll(); },
                        $"[b]{info.Name}[/b]\n[color=#aaa]have {qty}[/color]\n\n{info.Desc}"));
                }
            }
            catch { }
        if (list.Count == 0) list.Add(new MenuEntry("(nothing to sell)").Off());
        SetEntries(list);
        SetTitle($"Sell  ({list.Count(e => e.Enabled)})");
    }
}

/// Party management: invite the targeted player, leave, disband, kick, and the current roster.
public partial class PartyMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public PartyMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Party"; }
    protected override bool LiveRefresh => true;   // config flags and the roster land after a pick
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        string? tgt = null;
        if (ws is not null && ws.CurrentTargetId != 0 && ws.Entities.TryGetValue(ws.CurrentTargetId, out var te) && te.Allegiance == 1)
            tgt = te.Name;
        list.Add(tgt is not null
            ? new MenuEntry($"Invite {tgt}", () => { _ctx.InviteTarget(); Manager.CloseAll(); })
            : new MenuEntry("Invite  (target a player first)").Off());
        bool inParty = (ws?.PartyMembers.Count ?? 0) > 0;
        list.Add(inParty
            ? new MenuEntry("Leave Party", () => { _ctx.LeaveParty(); Manager.CloseAll(); })
            : new MenuEntry("Leave Party  (not in a party)").Off());
        bool leader = false;
        if (ws is not null)
            try { leader = System.Linq.Enumerable.Any(ws.Alliance.ToArray(), a => a.Id == ws.MyId && a.PartyLeader); } catch { }
        if (inParty && leader)
            list.Add(new MenuEntry("Disband Party", () => { _ctx.DisbandParty(); Manager.CloseAll(); }));
        list.Add(new MenuEntry("Refresh member list", () => _ctx.RequestPartyList()));
        // Retail's Find Member: a search for players flagged as seeking a party (the search server's 0x8000,
        // set from their Seek Party flag), run straight away.
        list.Add(new MenuEntry("Find Member", () =>
        {
            var q = new Vellichor.Net.SearchClient.Query { Flags = 0x8000 };
            _ctx.RunSearch(q);
            Manager.Open(new SearchMenu(_ctx, q));
        }, "[b]Find Member[/b]\n\nPlayers who have Seek Party on."));
        if (ws is not null && ws.ConfigKnown)
        {
            bool seek = (ws.ConfigFlags & XiHeadless.Game.PlayerConfig.SeekParty) != 0;
            bool auto = (ws.ConfigFlags & XiHeadless.Game.PlayerConfig.AutoGroup) != 0;
            list.Add(new MenuEntry($"Seek Party: {(seek ? "on" : "off")}", () => _ctx.ToggleConfig(XiHeadless.Game.PlayerConfig.SeekParty)));
            list.Add(new MenuEntry($"Autogroup: {(auto ? "on" : "off")}", () => _ctx.ToggleConfig(XiHeadless.Game.PlayerConfig.AutoGroup)));
            list.Add(new MenuEntry($"Languages: {PartyLanguagesMenu.Label(ws.PartyLanguages)}", () => Manager.Open(new PartyLanguagesMenu(_ctx))));
        }
        if (ws is not null && inParty)
        {
            list.Add(new MenuEntry("Members").Off());
            list.Add(new MenuEntry($"  {(string.IsNullOrEmpty(ws.MyName) ? "You" : ws.MyName)}  (you)").Off());
            var members = System.Array.Empty<XiHeadless.Game.PartyMember>();
            try { members = System.Linq.Enumerable.ToArray(ws.PartyMembers.Values); } catch { }
            foreach (var m in members)
            {
                if (m.Id == ws.MyId) continue;
                string nm = ws.Entities.TryGetValue(m.Id, out var e) && !string.IsNullOrEmpty(e.Name) ? e.Name : $"Member {(m.Id & 0xFFF):X}";
                string row = $"  {nm}   {m.Hpp}%{(m.Zone != 0 ? "  (away)" : "")}";
                // A leader can kick a player; the server finds the victim by name and skips trusts.
                bool player = ws.Entities.TryGetValue(m.Id, out var pe) ? pe.Allegiance == 1 : true;
                list.Add(leader && player && e is not null && !string.IsNullOrEmpty(e.Name)
                    ? new MenuEntry(row + "   (kick)", () => { _ctx.KickMember(e.Name); Manager.CloseAll(); })
                    : new MenuEntry(row).Off());
            }
        }
        SetEntries(list);
        SetTitle("Party");
    }
}

/// The languages on your party search entry; each row flips one.
public partial class PartyLanguagesMenu : MenuPanel
{
    private static readonly string[] Names = { "Japanese", "English", "German", "French", "Other" };
    public static string Label(byte mask)
    {
        var on = new List<string>();
        for (int i = 0; i < Names.Length; i++) if ((mask & (1 << i)) != 0) on.Add(Names[i]);
        return on.Count == 0 ? "none" : string.Join(", ", on);
    }
    private readonly MenuContext _ctx;
    public PartyLanguagesMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Languages"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        byte mask = ws?.PartyLanguages ?? 0;
        var list = new List<MenuEntry>();
        for (int i = 0; i < Names.Length; i++)
        {
            byte bit = (byte)(1 << i);
            list.Add(new MenuEntry($"{Names[i]}: {((mask & bit) != 0 ? "on" : "off")}", () => _ctx.SetPartyLanguages((byte)(mask ^ bit))));
        }
        SetEntries(list);
    }
}

/// Common emotes + sit. Confirm plays the emote (0x05D); targeted emotes use the current target.
public partial class EmotesMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public EmotesMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Emotes"; ctx.RequestEmoteList(); }
    protected override bool LiveRefresh => true;   // 0x11A lands after the window opens
    protected override bool UseDetail => true;
    // (label, Emote id): the common social set from LSB's Emote enum.
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry> { new("Sit / Stand", () => { _ctx.Sit(); Manager.CloseAll(); }) };
        foreach (var (name, id) in GameData.Emotes)
        {
            byte e = id;
            list.Add(new MenuEntry(char.ToUpperInvariant(name[0]) + name[1..], () => { _ctx.DoEmote(e); Manager.CloseAll(); }));
        }
        // Job emotes were missing entirely, because the ordinary emote path never wrote the Param field
        // they need. 0x11A says which are unlocked, so the locked ones are greyed rather than hidden: a
        // player wants to see that the emote exists and is not theirs yet.
        list.Add(new MenuEntry("Job emotes").Off());
        for (byte job = 1; job <= 22; job++)
        {
            byte j = job;
            bool have = ws?.JobEmoteUnlocked(job) ?? true;
            var e = new MenuEntry($"  {GameData.Job(job)}", () => { _ctx.DoJobEmote(j); Manager.CloseAll(); },
                have ? null : "[color=#ff8080]Not unlocked on this character.[/color]");
            if (!have) e.Off();
            list.Add(e);
        }
        SetEntries(list);
        SetTitle("Emotes");
    }
}

/// The blacklist: the names the server holds (0x041, asked for on open), adding one by typed name and
/// taking one off by picking it.
public partial class BlacklistMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public BlacklistMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Blacklist"; ctx.RequestBlacklist(); }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>
        {
            new("Add a name...", () =>
            {
                Manager.CloseAll();
                _ctx.CaptureNextLine("Type the name to blacklist.", text => _ctx.EditBlacklist(text, true));
            }),
        };
        string[] names = System.Array.Empty<string>();
        if (ws is not null) lock (ws.Blacklist) names = ws.Blacklist.ToArray();
        foreach (var n in names)
        {
            string who = n;
            list.Add(new MenuEntry($"{n}   (remove)", () => _ctx.EditBlacklist(who, false)));
        }
        if (names.Length == 0) list.Add(new MenuEntry(ws?.BlacklistKnown == true ? "(nobody)" : "(asking the server...)").Off());
        SetEntries(list);
        SetTitle($"Blacklist  ({names.Length})");
    }
}

/// Key-binding config. Each row shows an action and its current key; confirm arms a rebind capture.
public partial class ConfigMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public ConfigMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Config"; }
    protected override void Populate()
    {
        var list = new List<MenuEntry>();
        foreach (var (action, label) in Vellichor.Controls.KeyBindings.All)
        {
            var a = action;
            string key = Vellichor.Controls.KeyBindings.Label(action);
            list.Add(new MenuEntry($"{label,-18} {key}", () => _ctx.BeginRebind(a)));
        }
        list.Add(new MenuEntry("Graphics...", () => Manager.Open(new GraphicsMenu()),
            "[b]Graphics[/b]\n\nThe modern effects, one slider each, and the switch back to the original look."));
        list.Add(new MenuEntry("All settings...", () => Manager.Open(new SettingsMenu(_ctx)),
            "[b]All client settings[/b]\n\nThe full surface by category. Present for addon compatibility even where the client does not act on a value yet."));
        var wsz = Godot.DisplayServer.WindowGetSize();
        int wmode = Vellichor.Controls.ClientSettings.GetInt(Vellichor.Controls.ClientSettings.KeyWindowMode, 0);
        list.Add(new MenuEntry($"Window size        {wsz.X}x{wsz.Y}",
            () => { _ctx.CycleWindowSize(); Manager.Back(); Manager.Open(new ConfigMenu(_ctx)); }));
        list.Add(new MenuEntry($"Window mode        {Vellichor.Controls.ClientSettings.ModeNames[wmode]}",
            () => { _ctx.CycleWindowMode(); Manager.Back(); Manager.Open(new ConfigMenu(_ctx)); }));
        list.Add(new MenuEntry("Edit HUD layout", () => { Manager.CloseAll(); _ctx.EditHud(); }));
        list.Add(new MenuEntry("Reset HUD layout", () => _ctx.ResetHud()));
        list.Add(new MenuEntry("Reset keys to defaults", () => { _ctx.ResetKeybinds(); Manager.Back(); Manager.Open(new ConfigMenu(_ctx)); }));
        SetEntries(list);
        SetTitle("Config  (keys)");
    }
}

/// The modern graphics page: the master switch (off is the original look), one slider per effect
/// (Left / Right step it, Enter steps up and wraps), and a reset to the tuned defaults. Every row writes a
/// ClientSettings key, which MainGraphics re-applies live.
public partial class GraphicsMenu : MenuPanel
{
    private static readonly (string Key, string Label, int Max, int Step, string Help)[] Sliders =
    {
        ("graphics.ao", "Ambient occlusion", 200, 10, "Contact shade where surfaces meet."),
        ("graphics.bloom", "Bloom", 200, 10, "Glow around anything brighter than the threshold."),
        ("graphics.bloom_threshold", "Bloom threshold", 100, 5, "How bright a pixel must be to glow."),
        ("graphics.saturation", "Saturation", 200, 5, "100 is the game's own colour."),
        ("graphics.contrast", "Contrast", 100, 5, "0 is the game's own contrast."),
        ("graphics.fog_density", "Height fog", 400, 10, "Volumetric fog density, ten-thousandths."),
        ("graphics.sharpen", "Sharpening", 100, 10, "Unsharp mask over the scene."),
        ("graphics.god_rays", "God rays", 200, 10, "Light shafts from the sun through gaps against the sky."),
        ("graphics.gi", "Bounce light", 200, 10, "Screen-space indirect light. Off by default."),
        ("graphics.point_lights", "Point lights", 200, 10, "The zone's own lamps and torches (modern mode). 0 is sun only; applies on the next zone load."),
        ("graphics.sun_shadows", "Sun shadows", 100, 5, "Shadow strength outdoors."),
        ("graphics.indoor_shadows", "Indoor shadows", 100, 10, "Indoor shadows, as a share of the outdoor strength. Off by default."),
        ("graphics.draw_distance", "Draw distance", 100, 5, "Percent of the full view distance."),
        ("graphics.character_distance", "Character distance", 100, 5, "Yalms within which characters draw their model. 0 is no limit."),
        ("graphics.gamma", "Brightness", 200, 5, "Retail's brightness slider. 100 is as is."),
    };
    private static readonly string[] Qualities = { "low", "medium", "high" };
    private static readonly string[] Casters = { "all", "characters", "zone" };
    private static readonly string[] Blobs = { "auto", "always", "never" };
    private static readonly string[] Views = { "none", "clay", "fog", "ao", "gi", "shadow", "bloom", "unshaded", "wireframe", "normals" };

    public GraphicsMenu() { TitleText = "Graphics"; }
    protected override bool UseDetail => true;
    protected override int ListWidth => 460;

    private static string Bar(int v, int max)
    {
        int filled = (int)System.Math.Round(10.0 * System.Math.Clamp(v, 0, max) / max);
        return "[" + new string('#', filled) + new string('-', 10 - filled) + "]";
    }

    private static void Step(string key, int delta, int max, int step)
    {
        int v = Vellichor.Controls.ClientSettings.GetInt(key, 0) + delta * step;
        if (delta > 0 && v > max) v = 0;   // Enter wraps; Right stops at the top
        Vellichor.Controls.ClientSettings.SetInt(key, System.Math.Clamp(v, 0, max));
    }

    private static string Cycle(string[] all, string cur, int delta) =>
        all[((System.Array.IndexOf(all, cur) + delta) % all.Length + all.Length) % all.Length];

    protected override void Populate()
    {
        bool modern = Vellichor.Controls.ClientSettings.GetInt("graphics.modern", 0) == 1;
        var list = new List<MenuEntry>
        {
            new($"Modern effects     {(modern ? "on" : "off (original look)")}", () =>
            {
                Vellichor.Controls.ClientSettings.SetInt("graphics.modern", modern ? 0 : 1);
                Populate();
            }, "[b]Modern effects[/b]\n\nOff draws the game as the original client does. The sliders below only act while this is on, except draw distance and brightness."),
        };
        foreach (var (key, label, max, step, help) in Sliders)
        {
            string k = key; int mx = max, st = step;
            int v = Vellichor.Controls.ClientSettings.GetInt(k, 0);
            string def = Vellichor.Controls.ClientSettings.Default(k) ?? "";
            list.Add(new MenuEntry($"{label,-18} {Bar(v, mx)} {v}", () => { Step(k, 1, mx, st); Populate(); },
                $"[b]{label}[/b]\n\n{help}\n\n[color=#aaa]Left / Right to change. Default {def}.[/color]")
            { Adjust = d => { Step(k, d, mx, st); Populate(); } });
        }
        string q = Vellichor.Controls.ClientSettings.Get("graphics.ao_quality") ?? "medium";
        list.Add(new MenuEntry($"{"AO quality",-18} {q}", () => { Vellichor.Controls.ClientSettings.Set("graphics.ao_quality", Cycle(Qualities, q, 1)); Populate(); })
        { Adjust = d => { Vellichor.Controls.ClientSettings.Set("graphics.ao_quality", Cycle(Qualities, q, d)); Populate(); } });
        foreach (var (key, label, all) in new[] { ("graphics.shadow_casters", "Shadow casters", Casters), ("graphics.blob_shadows", "Blob shadows", Blobs) })
        {
            string k = key; string[] opts = all;
            string cur = Vellichor.Controls.ClientSettings.Get(k) ?? opts[0];
            list.Add(new MenuEntry($"{label,-18} {cur}", () => { Vellichor.Controls.ClientSettings.Set(k, Cycle(opts, cur, 1)); Populate(); })
            { Adjust = d => { Vellichor.Controls.ClientSettings.Set(k, Cycle(opts, cur, d)); Populate(); } });
        }
        string view = Vellichor.Controls.ClientSettings.Get("graphics.debug_view") ?? "none";
        list.Add(new MenuEntry($"{"Debug view",-18} {view}", () => { Vellichor.Controls.ClientSettings.Set("graphics.debug_view", Cycle(Views, view, 1)); Populate(); },
            "[b]Debug view[/b]\n\nOne effect alone: clay is the untextured lit scene, fog is clay with the fog, ao and gi are their buffers, bloom is the glow alone.")
        { Adjust = d => { Vellichor.Controls.ClientSettings.Set("graphics.debug_view", Cycle(Views, view, d)); Populate(); } });
        list.Add(new MenuEntry("Reset to defaults", () =>
        {
            foreach (var (key, _, _, _, _) in Sliders) Vellichor.Controls.ClientSettings.Reset(key);
            Vellichor.Controls.ClientSettings.Reset("graphics.ao_quality");
            Vellichor.Controls.ClientSettings.Reset("graphics.shadow_casters");
            Vellichor.Controls.ClientSettings.Reset("graphics.blob_shadows");
            Vellichor.Controls.ClientSettings.Reset("graphics.debug_view");
            Populate();
        }, "[b]Reset to defaults[/b]\n\nEvery slider back to xi-on-mac's tuned values. The modern switch stays as it is."));
        SetEntries(list);
        SetTitle($"Graphics  (modern {(modern ? "on" : "off")})");
    }
}

/// Missions: each storyline with the one it is on, and how many are behind it. The server sends the
/// current mission per storyline in one packet and the completed ones as bitmaps on their own ports
/// (0x056); neither reached the player before. Names come from data/mission-names.json.
public partial class MissionsMenu : MenuPanel
{
    // The server's MissionLog areas, with the completed-bitmap port that covers each (0 = none sent). Assault's
    // completed bitmap rides the Aht Urhgan completed-quests port, 0xC0, which the parser files under it.
    private static readonly (int Area, string Name, ushort DonePort)[] Lines =
    {
        (0, "San d'Oria", 0xD0), (1, "Bastok", 0xD0), (2, "Windurst", 0xD0),
        (3, "Rise of the Zilart", 0), (4, "Treasures of Aht Urhgan", 0xD8), (5, "Wings of the Goddess", 0xD8),
        (6, "Chains of Promathia", 0), (7, "Assault", 0xC0), (8, "Campaign", 0x30),
        (9, "A Crystalline Prophecy", 0), (10, "A Moogle Kupo d'Etat", 0), (11, "A Shantotto Ascension", 0),
        (12, "Seekers of Adoulin", 0), (13, "Rhapsodies of Vana'diel", 0),
    };

    private readonly MenuContext _ctx;
    public MissionsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Missions"; }
    protected override bool LiveRefresh => true;
    protected override int ListWidth => 460;

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null || !ws.MissionLogKnown) { list.Add(new MenuEntry("(not received yet)").Off()); SetEntries(list); return; }
        foreach (var (area, name, donePort) in Lines)
        {
            GameData.MissionNames.TryGetValue(area, out var names);
            // The packet carries your own nation's mission and the expansions, nothing for the other two
            // nations, so those lines say so rather than showing a bare dash.
            string cur = "(not sent for this one)";
            if (ws.CurrentMission.TryGetValue(area, out var id) && id != 65535 && id != 0)
                cur = names is not null && names.TryGetValue(id, out var n) ? n : $"mission {id}";
            else if (ws.CurrentMission.ContainsKey(area)) cur = "none in progress";
            // The nations share one bitmap and ToAU and WoTG share another, so a count is per port, not
            // per storyline; it is shown against the storylines that port covers.
            string done = "";
            if (donePort != 0 && ws.MissionComplete.TryGetValue(donePort, out var map))
            {
                int c = 0;
                for (int i = 0; i < 256; i++) if ((map[i >> 3] & (1 << (i & 7))) != 0) c++;
                done = $"   {c} done";
            }
            list.Add(new MenuEntry($"{name,-26}{cur}{done}").Off());
        }
        SetEntries(list);
        SetTitle($"Missions  ({list.Count})");
    }
}

/// Quests, the way the log groups them: the eleven areas, each listing what is accepted and what is
/// finished. The server sends the state as two bitmaps per area on zone-in (0x056), which nothing read
/// before; names come from data/quest-names.json.
public partial class QuestsMenu : MenuPanel
{
    // Log area -> (the 0x056 port carrying its accepted bitmap, the port carrying its completed one).
    internal static readonly (string Name, ushort Active, ushort Done)[] Areas =
    {
        ("San d'Oria", 0x50, 0x90), ("Bastok", 0x58, 0x98), ("Windurst", 0x60, 0xA0), ("Jeuno", 0x68, 0xA8),
        ("Other Areas", 0x70, 0xB0), ("Outlands", 0x78, 0xB8), ("Aht Urhgan", 0x80, 0xC0),
        ("Crystal War", 0x88, 0xC8), ("Abyssea", 0xE0, 0xE8), ("Adoulin", 0xF0, 0xF8), ("Coalition", 0x100, 0x108),
    };

    private static bool Bit(byte[]? map, int n) => map is not null && n >> 3 < map.Length && (map[n >> 3] & (1 << (n & 7))) != 0;

    private readonly MenuContext _ctx;
    private readonly int _area;   // -1 = the area list
    public QuestsMenu(MenuContext ctx, int area = -1) { _ctx = ctx; _area = area; TitleText = area < 0 ? "Quests" : Areas[area].Name; }
    protected override bool LiveRefresh => true;
    protected override int ListWidth => 420;

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null) { list.Add(new MenuEntry("(no character)").Off()); SetEntries(list); return; }
        if (_area < 0)
        {
            for (int i = 0; i < Areas.Length; i++)
            {
                ws.QuestLog.TryGetValue(Areas[i].Active, out var act);
                ws.QuestLog.TryGetValue(Areas[i].Done, out var done);
                int a = 0, d = 0;
                for (int q = 0; q < 256; q++) { if (Bit(act, q)) a++; if (Bit(done, q)) d++; }
                int ai = i;
                var e = new MenuEntry($"{Areas[i].Name,-14} {a} active, {d} done", () => Manager.Open(new QuestsMenu(_ctx, ai)));
                if (a + d == 0) e.Off();
                list.Add(e);
            }
            SetEntries(list);
            SetTitle("Quests");
            return;
        }
        ws.QuestLog.TryGetValue(Areas[_area].Active, out var active);
        ws.QuestLog.TryGetValue(Areas[_area].Done, out var complete);
        GameData.QuestNames.TryGetValue(_area, out var names);
        int shown = 0;
        for (int q = 0; q < 256; q++)
        {
            bool a = Bit(active, q), d = Bit(complete, q);
            if (!a && !d) continue;
            string nm = names is not null && names.TryGetValue(q, out var n) ? n : $"quest {q}";
            list.Add(new MenuEntry($"{nm,-30} {(d ? "done" : "active")}").Off());
            shown++;
        }
        if (shown == 0) list.Add(new MenuEntry("(nothing here yet)").Off());
        SetEntries(list);
        SetTitle($"{Areas[_area].Name}  ({shown})");
    }
}

/// Key items, retail's way: the categories first (Temporary, Permanent, Mounts...), each with how many are
/// held and how many are new, then the items in one. A new item is one not yet examined; picking it marks it
/// examined on the server (0x064). Categories come from data/keyitem-categories.json.
public partial class KeyItemsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly string? _category;   // null = the category list
    public KeyItemsMenu(MenuContext ctx, string? category = null)
    { _ctx = ctx; _category = category; TitleText = category ?? "Key Items"; }
    protected override bool UseDetail => true;
    protected override bool LiveRefresh => true;

    private static string CategoryOf(int id) =>
        GameData.KeyItemCategory.TryGetValue((ushort)id, out var c) ? c : "Other";

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        int held = 0;
        var rows = new List<(string Name, int Id, bool Seen)>();
        if (ws is not null)
            for (int t = 0; t < 8; t++)
            {
                if (ws.KeyItemHeld[t] is null) continue;
                for (int bit = 0; bit < 512; bit++)
                {
                    int id = t * 512 + bit;
                    if (!ws.HasKeyItem(id)) continue;
                    if (_category is not null && CategoryOf(id) != _category) continue;
                    held++;
                    rows.Add((GameData.KeyItems.TryGetValue((ushort)id, out var n) ? n : $"key item #{id}", id, ws.SeenKeyItem(id)));
                }
            }
        if (_category is null)
        {
            var groups = new SortedDictionary<string, (int Held, int New)>();
            foreach (var (_, id, seen) in rows)
            {
                string c = CategoryOf(id);
                groups.TryGetValue(c, out var g);
                groups[c] = (g.Held + 1, g.New + (seen ? 0 : 1));
            }
            foreach (var (cat, g) in groups)
            {
                string c = cat;
                list.Add(new MenuEntry(g.New > 0 ? $"{cat}  ({g.Held}, {g.New} new)" : $"{cat}  ({g.Held})",
                    () => Manager.Open(new KeyItemsMenu(_ctx, c))));
            }
        }
        else
        {
            rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            foreach (var (name, id, seen) in rows)
            {
                int kid = id;
                list.Add(new MenuEntry(seen ? name : $"{name}  (new)", () => _ctx.MarkKeyItemSeen(kid),
                    $"[b]{name}[/b]\n[color=#aaa]id {id}  ·  {(seen ? "examined" : "new")}[/color]"));
            }
        }
        if (held == 0)
            list.Add(new MenuEntry(ws is null ? "(no character)" : "(none, or the server has not sent them yet)").Off());
        SetEntries(list);
        SetTitle($"{_category ?? "Key Items"}  ({held})");
    }
}

/// The crafting guild shop. Two lists, what the guild SELLS and what it BUYS, and stock matters here in a
/// way it does not at an ordinary vendor: a guild holds only so many of a thing, and an item at zero stock
/// cannot be bought no matter how much gil you have.
public partial class GuildShopMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly bool _selling;
    public GuildShopMenu(MenuContext ctx, bool guildSells = true)
    { _ctx = ctx; _selling = guildSells; TitleText = guildSells ? "Guild: buy" : "Guild: sell"; }
    protected override bool UseDetail => true;
    protected override bool LiveRefresh => true;   // the list (0x083 / 0x085) lands after the menu opens, and changes after each trade
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>
        {
            new MenuEntry(_selling ? "Show what the guild buys" : "Show what the guild sells",
                () => { _ctx.GuildRequest(!_selling); Manager.Back(); Manager.Open(new GuildShopMenu(_ctx, !_selling)); }),
        };
        if (ws is not null)
        {
            if (ws.GuildOpenState == 1) list.Add(new MenuEntry("(the guild is closed)").Off());
            else if (ws.GuildOpenState == 2) list.Add(new MenuEntry("(guild holiday)").Off());
            foreach (var (item, count, max, price) in _selling ? ws.GuildSells : ws.GuildBuys)
            {
                string nm = GameData.Items.TryGetValue(item, out var ii) ? ii.Name : $"item#{item}";
                ushort id = item; byte n = count;
                var e = new MenuEntry($"{nm}   {price:N0}g   stock {count}/{max}",
                    () => _ctx.GuildTrade(id, 0, 1, _selling),   // stays open: the reply updates the stock in place
                    $"[b]{nm}[/b]\n[color=#aaa]{price:N0} gil  ·  guild holds {count} of {max}[/color]");
                if (_selling && n == 0) e.Off();     // out of stock is out of stock
                list.Add(e);
            }
        }
        if (list.Count == 1) list.Add(new MenuEntry("(nothing listed, or not requested yet)").Off());
        SetEntries(list);
        SetTitle(_selling ? "Guild: buy from" : "Guild: sell to");
    }
}

/// The treasure pool. After a party kill the drops land in ten shared slots and every member lots or
/// passes; the server rolls, so there is no number to send. Shows the current high roll and who holds it,
/// which is the only thing that decides whether lotting is worth it.
public partial class TreasurePoolMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public TreasurePoolMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Treasure Pool"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        int n = 0;
        if (ws is not null)
            for (byte i = 0; i < ws.Pool.Length; i++)
            {
                var (item, qty, _, myLot, highLot, highName) = ws.Pool[i];
                if (item == 0) continue;
                n++;
                string nm = GameData.Items.TryGetValue(item, out var ii) ? ii.Name : $"item#{item}";
                string status = myLot >= 0 ? $"you lotted {myLot}" : myLot == -1 ? "not lotted" : "passed";
                string lead = highLot > 0 ? $"  ·  high {highLot}{(highName.Length > 0 ? $" ({highName})" : "")}" : "";
                byte slot = i;
                list.Add(new MenuEntry(qty > 1 ? $"{nm} x{qty}   {status}{lead}" : $"{nm}   {status}{lead}",
                    () => Manager.Open(new PoolActionMenu(_ctx, slot, nm)),
                    $"[b]{nm}[/b]\n[color=#aaa]pool slot {slot}  ·  {status}{lead}[/color]"));
            }
        if (n == 0) list.Add(new MenuEntry("(the pool is empty)").Off());
        SetEntries(list);
        SetTitle($"Treasure Pool  ({n})");
    }
}

/// Lot or pass on one pool slot.
public partial class PoolActionMenu : MenuPanel
{
    private readonly MenuContext _ctx; private readonly byte _slot; private readonly string _name;
    public PoolActionMenu(MenuContext ctx, byte slot, string name)
    { _ctx = ctx; _slot = slot; _name = name; TitleText = name; }
    protected override void Populate()
    {
        SetEntries(new[]
        {
            new MenuEntry("Lot", () => { _ctx.PoolLot(_slot, true); Manager.Back(); }),
            new MenuEntry("Pass", () => { _ctx.PoolLot(_slot, false); Manager.Back(); }),
        });
        SetTitle(_name);
    }
}

/// Records of Eminence: the objectives currently taken, with progress. Names come from the comment the
/// server's own record table carries on each entry, which is the only place they exist.
public partial class RoeMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public RoeMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Records of Eminence"; }
    protected override bool UseDetail => true;
    protected override bool LiveRefresh => true;   // 0x111 resends the list after a take or a drop
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        var take = new MenuEntry("Take a record...", () =>
        {
            Manager.CloseAll();
            _ctx.CaptureNextLine("Type part of the record's name.", text => Manager.Open(new RoeFindMenu(_ctx, text.Trim())));
        });
        if (ws is not null)
        {
            var rows = new List<(string Name, int Id, int Count)>();
            foreach (var kv in ws.RoeActive)
                rows.Add((GameData.RoeRecords.TryGetValue((ushort)kv.Key, out var n) ? n : $"record #{kv.Key}",
                          kv.Key, kv.Value));
            rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            foreach (var (name, id, count) in rows)
            {
                ushort rid = (ushort)id;
                list.Add(new MenuEntry(count > 0 ? $"{name}   {count}" : name,
                    () => Manager.Open(new RoeRecordMenu(_ctx, rid, name)),
                    $"[b]{name}[/b]\n[color=#aaa]record {id}  ·  progress {count}[/color]"));
            }
        }
        int taken = list.Count;
        if (taken == 0) list.Add(new MenuEntry("(nothing taken, or not sent yet)").Off());
        list.Insert(0, take);
        SetEntries(list);
        SetTitle($"Records of Eminence  ({taken})");
    }
}

/// Records whose name contains the typed text; picking one takes it.
public partial class RoeFindMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly string _text;
    public RoeFindMenu(MenuContext ctx, string text) { _ctx = ctx; _text = text; TitleText = "Take a record"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        foreach (var (id, name) in GameData.RoeRecords)
        {
            if (_text.Length == 0 || !name.Contains(_text, System.StringComparison.OrdinalIgnoreCase)) continue;
            if (ws is not null && ws.RoeActive.ContainsKey(id)) continue;
            ushort rid = id;
            list.Add(new MenuEntry(ws is not null && ws.RoeComplete(id) ? $"{name}  (completed)" : name,
                () => { _ctx.RoeTake(rid); Manager.Back(); }));
            if (list.Count >= 60) break;
        }
        list.Sort((a, b) => string.CompareOrdinal(a.Label, b.Label));
        if (list.Count == 0) list.Add(new MenuEntry($"(no record matches \"{_text}\")").Off());
        SetEntries(list);
        SetTitle($"Take a record  ({list.Count(e => e.Enabled)})");
    }
}

/// One taken record: claim its reward or drop it. A record reaches its goal but stays in the list when the server
/// could not hand over its item (a full bag); claiming pays it out. The goal is not in anything the server sends,
/// so the claim is always offered, and the server ignores it until the record is done.
public partial class RoeRecordMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly ushort _id;
    public RoeRecordMenu(MenuContext ctx, ushort id, string name) { _ctx = ctx; _id = id; TitleText = name; }
    protected override void Populate() =>
        SetEntries(new List<MenuEntry>
        {
            new("Claim the reward", () => { _ctx.RoeClaim(_id); Manager.Back(); }),
            new("Drop this record", () => { _ctx.RoeDrop(_id); Manager.Back(); }),
        });
}

/// Currencies. The server sends nearly two hundred of them across 0x113 and 0x118, so the field table is
/// generated from its own headers rather than transcribed, and only the non-zero ones are listed: a screen
/// of two hundred zeroes is not a screen.
public partial class CurrenciesMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public CurrenciesMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Currencies"; ctx.RequestCurrencies(); }
    protected override bool LiveRefresh => true;   // the replies land after the window opens
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
        {
            var rows = new List<(string Name, long Value)>();
            foreach (var kv in ws.Currencies) rows.Add((GameData.CurrencyName(kv.Key), kv.Value));
            // Unity rides its own packet (0x110) rather than the currency blocks, so it is added here
            // rather than being silently absent from a screen that claims to list what you have.
            if (ws.Sparks > 0) rows.Add(("Sparks of Eminence", ws.Sparks));
            if (ws.Deeds > 0) rows.Add(("Unity Deeds", ws.Deeds));
            if (ws.Plaudits > 0) rows.Add(("Unity Plaudits", ws.Plaudits));
            rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            foreach (var (name, value) in rows)
                list.Add(new MenuEntry($"{name}   {value:N0}").Off());
        }
        if (list.Count == 0)
            list.Add(new MenuEntry("(none, or the server has not sent them yet)").Off());
        SetEntries(list);
        SetTitle($"Currencies  ({list.Count})");
    }
}

public partial class StatusMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public StatusMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Status"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
        {
            string job = $"{GameData.Job(ws.MainJob)}{ws.MainJobLevel}" +
                         (ws.SubJob > 0 ? $" / {GameData.Job(ws.SubJob)}{ws.SubJobLevel}" : "");
            string zone = ZoneCatalog.NameFor(ws.ZoneId) ?? (ws.ZoneId > 0 ? $"Zone {ws.ZoneId}" : "unknown");
            list.Add(new MenuEntry($"Name:  {ws.MyName}").Off());
            list.Add(new MenuEntry($"Job:   {job}").Off());
            list.Add(new MenuEntry($"HP:    {ws.Hp} / {ws.MaxHp}").Off());
            list.Add(new MenuEntry($"MP:    {ws.Mp} / {ws.MaxMp}").Off());
            list.Add(new MenuEntry($"TP:    {ws.Tp}").Off());
            list.Add(new MenuEntry($"Gil:   {ws.Gil:n0}").Off());
            list.Add(new MenuEntry($"Zone:  {zone}").Off());
            list.Add(new MenuEntry($"Pos:   ({ws.X:0}, {ws.Y:0}, {ws.Z:0})").Off());
        }
        list.Add(new MenuEntry("Profile", () => Manager.Open(new ProfileMenu(_ctx))));
        list.Add(new MenuEntry("Job Levels", () => Manager.Open(new JobLevelsMenu(_ctx))));
        list.Add(new MenuEntry("Master Levels", () => Manager.Open(new MasterLevelsMenu(_ctx))));
        list.Add(new MenuEntry("Unity", () => Manager.Open(new UnityMenu(_ctx))));
        list.Add(new MenuEntry("Alter Ego Points", () => Manager.Open(new AlterEgoPointsMenu(_ctx))));
        list.Add(new MenuEntry("Combat Skills", () => Manager.Open(new SkillsMenu(_ctx, "Combat Skills", XiHeadless.Game.Skills.Combat))));
        list.Add(new MenuEntry("Magic Skills", () => Manager.Open(new SkillsMenu(_ctx, "Magic Skills", XiHeadless.Game.Skills.Magic))));
        list.Add(new MenuEntry("Craft Skills", () => Manager.Open(new SkillsMenu(_ctx, "Craft Skills", XiHeadless.Game.Skills.Craft))));
        SetEntries(list);
        SetTitle("Status");
    }
}

/// Status > Alter Ego Points, from 0x08E: unspent points and each category's upgrade level and next cost.
/// Upgrading (0x0C1) is not offered: the server's handler only re-sends 0x08E and saves nothing yet.
public partial class AlterEgoPointsMenu : MenuPanel
{
    private static readonly (int index, string name)[] Categories =
    {
        (8, "HP"), (9, "MP"), (10, "STR"), (11, "DEX"), (12, "VIT"), (13, "AGI"), (14, "INT"), (15, "MND"),
        (16, "CHR"), (17, "Combat skills"), (18, "Magic skills"),
    };
    private readonly MenuContext _ctx;
    public AlterEgoPointsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Alter Ego Points"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null || !ws.AlterEgoKnown) list.Add(new MenuEntry("(no Alter Ego Points data from the server yet)").Off());
        else
        {
            list.Add(new MenuEntry($"Alter Ego Points: {ws.AlterEgoPoints}").Off());
            foreach (var (i, name) in Categories)
                list.Add(new MenuEntry($"{name,-14} level {ws.AlterEgoUpgrades[i],2}   next {ws.AlterEgoCosts[i]}").Off());
        }
        SetEntries(list);
        SetTitle("Alter Ego Points");
    }
}

/// Status > Profile: nation, rank, race, home point, title, item level and mastery, from 0x061 CLISTATUS.
public partial class ProfileMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private static readonly string[] Nations = { "San d'Oria", "Bastok", "Windurst" };
    private static readonly string[] Races =
        { "", "Hume (male)", "Hume (female)", "Elvaan (male)", "Elvaan (female)", "Tarutaru (male)",
          "Tarutaru (female)", "Mithra", "Galka" };
    public ProfileMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Profile"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null || ws.NationId == 255) list.Add(new MenuEntry("(profile not received yet)").Off());
        else
        {
            string nation = ws.NationId < Nations.Length ? Nations[ws.NationId] : $"nation {ws.NationId}";
            string race = ws.MyLook.Race < Races.Length ? Races[ws.MyLook.Race] : "";
            string home = ZoneCatalog.NameFor(ws.BindZone) ?? $"zone {ws.BindZone}";
            list.Add(new MenuEntry($"Nation: {nation}").Off());
            list.Add(new MenuEntry($"Rank: {ws.Rank}  (rank points {ws.RankPoints})").Off());
            if (race.Length > 0) list.Add(new MenuEntry($"Race: {race}").Off());
            list.Add(new MenuEntry($"Home Point: {home}").Off());
            list.Add(new MenuEntry($"Title: {GameData.TitleName(ws.Title)}").Off());
            list.Add(new MenuEntry($"Attack: {ws.Attack}  Defense: {ws.Defense}").Off());
            if (ws.ItemLevel > 0) list.Add(new MenuEntry($"Item Level: {ws.ItemLevel}").Off());
            if (ws.MasteryJob > 0)
                list.Add(new MenuEntry($"Master Level: {GameData.Job(ws.MasteryJob)} {ws.MasterLevel}").Off());
        }
        SetEntries(list);
        SetTitle("Profile");
    }
}

/// Status > Job Levels: every job and its level, from 0x01B's per-job table.
public partial class JobLevelsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public JobLevelsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Job Levels"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        for (byte j = 1; j <= 22; j++)
        {
            int lvl = ws is not null && ws.JobLevels.TryGetValue(j, out var l) ? l : 0;
            list.Add(new MenuEntry($"{GameData.Job(j)}: {(lvl > 0 ? "Lv. " + lvl : "-")}").Off());
        }
        SetEntries(list);
        SetTitle("Job Levels");
    }
}

/// Status > Master Levels: every job's master level from 0x01B, and the A.M.A.N. mastery rank. This server
/// sends the rank but leaves the per-job table at zero (0x01b_job_info.cpp), so the current job's level
/// comes from 0x061's mastery_info when the table has none.
public partial class MasterLevelsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public MasterLevelsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Master Levels"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null) list.Add(new MenuEntry($"A.M.A.N. mastery rank: {ws.MasteryRank}").Off());
        for (byte j = 1; j <= 22; j++)
        {
            int ml = ws?.MasterLevels[j] ?? 0;
            if (ml == 0 && ws is not null && ws.MasteryJob == j) ml = ws.MasterLevel;
            list.Add(new MenuEntry($"{GameData.Job(j)}: {(ml > 0 ? "ML " + ml : "-")}").Off());
        }
        SetEntries(list);
        SetTitle("Master Levels");
    }
}

/// Status > Combat / Magic / Craft Skills: each skill's level from 0x062, marked when capped for the current
/// job and level (the 0x8000 bit). Craft entries carry a rank as well.
public partial class SkillsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly string _title;
    private readonly int[] _ids;
    // Craft ranks in order, the low five bits of a craft skill.
    private static readonly string[] CraftRanks =
    {
        "Amateur", "Recruit", "Initiate", "Novice", "Apprentice", "Journeyman", "Craftsman", "Artisan",
        "Adept", "Veteran", "Expert", "Authority", "Luminary", "Master", "Grandmaster", "Legend",
    };
    public SkillsMenu(MenuContext ctx, string title, int[] ids) { _ctx = ctx; _title = title; _ids = ids; TitleText = title; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        foreach (int id in _ids)
        {
            ushort raw = ws?.Skills[id] ?? 0;
            int level = ws?.SkillLevel(id) ?? 0;
            bool capped = (raw & 0x8000) != 0;
            string extra = id is >= 48 and <= 57
                ? $"  {((raw & 0x1F) < CraftRanks.Length ? CraftRanks[raw & 0x1F] : "")}"
                : capped ? "  (capped)" : "";
            // Level 0 with the cap bit set is a skill this job cannot use.
            string shown = level == 0 && capped ? "-" : level + extra;
            list.Add(new MenuEntry($"{XiHeadless.Game.Skills.Name(id)}: {shown}").Off());
        }
        SetEntries(list);
        SetTitle(_title);
    }
}

/// Active status effects; confirm on a row asks the server to cancel that effect (0x0F1). The
/// server rejects effects that can't be cancelled, so we offer every one and let it decide.
public partial class StatusEffectsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public StatusEffectsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Effects"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
        {
            var icons = ws.StatusIcons; // ushort[32]; 0 = none, 255 = empty slot
            for (int i = 0; i < icons.Length; i++)
            {
                ushort id = icons[i];
                if (id == 0 || id == 255) continue;
                ushort fx = id;
                list.Add(new MenuEntry(GameData.StatusName(id), () => { _ctx.CancelBuff(fx); Manager.Back(); }));
            }
        }
        if (list.Count == 0) list.Add(new MenuEntry("No active effects").Off());
        SetEntries(list);
        SetTitle("Effects");
    }
}

/// Settings browser: the whole client settings surface grouped by category. Every documented setting is
/// listed and editable here even when the client itself doesn't act on it yet, because the surface must be
/// complete for addons. Confirm on a row toggles booleans and steps numbers; unknown shapes are display-only.
public partial class SettingsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public SettingsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Settings"; }
    protected override void Populate()
    {
        var cats = new System.Collections.Generic.SortedSet<string>();
        foreach (var k in Vellichor.Controls.ClientSettings.Keys)
        {
            int dot = k.IndexOf('.');
            cats.Add(dot > 0 ? k[..dot] : "general");
        }
        var list = new List<MenuEntry>
        {
            // Typing into a menu is not something this framework does, so search steps through prefixes the
            // keys actually contain. That covers the real use ("where is the chat filter setting") without
            // inventing a text field the rest of the UI has no concept of.
            new MenuEntry($"Search: {(_query.Length == 0 ? "(all)" : _query)}", () =>
            {
                _queryIdx = (_queryIdx + 1) % Probes.Length;
                _query = Probes[_queryIdx];
                if (_query.Length > 0) Manager.Open(new SettingsSearchMenu(_ctx, _query));
                else Populate();
            }, "Cycles common search terms. Choosing one opens the matching keys across every category."),
            new MenuEntry($"Reset all to defaults  ({ModifiedCount()} changed)", () =>
            {
                Vellichor.Controls.ClientSettings.ResetAll();
                Populate();
            }, "Clears every user override. Keys go back to the values the client ships with."),
        };
        foreach (var c in cats)
        {
            string cat = c;
            int n = 0, mod = 0;
            foreach (var k in Vellichor.Controls.ClientSettings.Keys)
                if (k.StartsWith(cat + ".")) { n++; if (Vellichor.Controls.ClientSettings.IsModified(k)) mod++; }
            list.Add(new MenuEntry($"{Title(cat),-16} {n}{(mod > 0 ? $"   {mod} changed" : "")}",
                () => Manager.Open(new SettingsCategoryMenu(_ctx, cat))));
        }
        SetEntries(list);
        SetTitle($"Settings  ({Vellichor.Controls.ClientSettings.SurfaceCount} keys)");
    }

    // Search terms drawn from the key namespaces actually present, so every one of them matches something.
    private static readonly string[] Probes = { "", "window", "chat", "filter", "sound", "graphics", "ui", "misc" };
    private int _queryIdx;
    private string _query = "";

    private static int ModifiedCount()
    {
        int n = 0;
        foreach (var k in Vellichor.Controls.ClientSettings.Keys)
            if (Vellichor.Controls.ClientSettings.IsModified(k)) n++;
        return n;
    }

    internal static string Title(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}

/// One settings category. Confirm toggles a 0/1 value, steps a number, and leaves anything else alone.
/// Settings matching a search term, across every category. Same row behaviour as a category page.
public partial class SettingsSearchMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly string _query;
    public SettingsSearchMenu(MenuContext ctx, string query) { _ctx = ctx; _query = query; TitleText = "Search"; }
    protected override int ListWidth => 420;
    protected override void Populate()
    {
        var hits = Vellichor.Controls.ClientSettings.Search(_query);
        var list = new List<MenuEntry>();
        foreach (var k in hits)
        {
            string key = k;
            string val = Vellichor.Controls.ClientSettings.Get(k) ?? "";
            bool mod = Vellichor.Controls.ClientSettings.IsModified(k);
            bool wired = Vellichor.Controls.ClientSettings.IsWired(k);
            list.Add(new MenuEntry($"{k,-34} {val}{(mod ? "  *" : "")}{(wired ? "" : "   (not wired)")}", () =>
            {
                SettingsCategoryMenu.Cycle(key);
                Populate();
            }));
        }
        if (list.Count == 0) list.Add(new MenuEntry($"(nothing matches '{_query}')").Off());
        SetEntries(list);
        SetTitle($"Settings: '{_query}'  ({hits.Count})");
    }
}

public partial class SettingsCategoryMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly string _cat;
    public SettingsCategoryMenu(MenuContext ctx, string cat) { _ctx = ctx; _cat = cat; TitleText = cat; }
    protected override void Populate()
    {
        var keys = new System.Collections.Generic.List<string>();
        foreach (var k in Vellichor.Controls.ClientSettings.Keys) if (k.StartsWith(_cat + ".")) keys.Add(k);
        keys.Sort();
        var list = new List<MenuEntry>();
        foreach (var k in keys)
        {
            string key = k;
            string val = Vellichor.Controls.ClientSettings.Get(k) ?? "";
            bool mod = Vellichor.Controls.ClientSettings.IsModified(k);
            string def = Vellichor.Controls.ClientSettings.Default(k) ?? "";
            bool wired = Vellichor.Controls.ClientSettings.IsWired(k);
            list.Add(new MenuEntry($"{k[(_cat.Length + 1)..],-28} {val}{(mod ? "  *" : "")}{(wired ? "" : "   (not wired)")}", () =>
            {
                Cycle(key);
                Populate();
            }, $"[b]{k}[/b]\ncurrent {val}\ndefault {def}" +
               (mod ? "\n\n[color=#ffd76b]changed from default[/color]" : "") +
               (wired ? "" : "\n\n[color=#ff8080]The client does not read this yet. It is stored and handed to addons, and changing it changes nothing on screen.[/color]")));
        }
        // Per-setting reset for exactly the keys that were changed, so the list stays short and honest.
        var changed = new System.Collections.Generic.List<string>();
        foreach (var k in keys) if (Vellichor.Controls.ClientSettings.IsModified(k)) changed.Add(k);
        if (changed.Count > 0)
        {
            list.Add(new MenuEntry("- reset one -").Off());
            foreach (var k in changed)
            {
                string key = k;
                list.Add(new MenuEntry($"Reset {k[(_cat.Length + 1)..]}", () =>
                {
                    Vellichor.Controls.ClientSettings.Reset(key);
                    Populate();
                }));
            }
        }
        if (list.Count == 0) list.Add(new MenuEntry("(no settings in this category)").Off());
        SetEntries(list);
        SetTitle($"{SettingsMenu.Title(_cat)}  ({list.Count})");
    }

    // 0/1 toggles flip; numbers step (percent-ish values by 10, else by 1, wrapping at a sane max).
    internal static void Cycle(string key)
    {
        var cur = Vellichor.Controls.ClientSettings.Get(key) ?? "0";
        if (cur == "0" || cur == "1") { Vellichor.Controls.ClientSettings.Set(key, cur == "0" ? "1" : "0"); return; }
        if (int.TryParse(cur, out var n))
        {
            int step = n >= 10 ? 10 : 1;
            int max = key.EndsWith("width") || key.EndsWith("height") ? 4096 : (n > 100 ? 1000 : 100);
            int next = n + step; if (next > max) next = 0;
            Vellichor.Controls.ClientSettings.Set(key, next.ToString());
        }
    }
}

/// Widescan / tracking: the mobs the last sweep returned, nearest first. Confirm on "Rescan" asks the
/// server for a fresh sweep (0x0F4); results stream back as individual 0x0F4 replies.
public partial class WidescanMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    // Opening Wide Scan scans, as retail does; results arrive one 0x0F4 per entity and fill in live.
    public WidescanMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Widescan"; ctx.Widescan(); }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry> { new("Rescan", () => _ctx.Widescan()) };
        if (ws?.Tracked is { State: 1 }) list.Add(new MenuEntry("Stop tracking", () => _ctx.TrackEnd()));
        int n = 0;
        if (ws is not null)
        {
            var mobs = System.Array.Empty<XiHeadless.Game.WorldState.WideScanMob>();
            try { mobs = System.Linq.Enumerable.ToArray(ws.WideScan.Values); } catch { }
            System.Array.Sort(mobs, (a, b) => Dist(a).CompareTo(Dist(b)));
            foreach (var m in mobs)
            {
                ushort idx = m.Index;
                list.Add(new MenuEntry($"{m.Name,-20} Lv{(m.Level > 0 ? m.Level.ToString() : "?"),-4} {Dist(m):0}y {Compass(m.Dx, m.Dz)}",
                    () => { _ctx.TrackStart(idx); Manager.CloseAll(); }));
                n++;
            }
        }
        if (n == 0) list.Add(new MenuEntry("(no results. Rescan, and note widescan needs a tracking job.)").Off());
        SetEntries(list);
        SetTitle($"Widescan  ({n})");
    }

    private static double Dist(XiHeadless.Game.WorldState.WideScanMob m) => System.Math.Sqrt(m.Dx * (double)m.Dx + m.Dz * (double)m.Dz);

    // 8-point compass from an offset in the server's frame (dx east/west, dz north/south). Wide Scan and the
    // tracking readout both use it.
    public static string Compass(double dx, double dz)
    {
        if (dx == 0 && dz == 0) return "here";
        double a = System.Math.Atan2(dx, -dz) * 180.0 / System.Math.PI;
        if (a < 0) a += 360;
        string[] pts = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        return pts[(int)System.Math.Round(a / 45.0) % 8];
    }
}

/// Trade window: request a trade with the targeted player, put items in, then confirm (0x032 request, 0x034
/// offer, 0x033 accept/confirm/cancel). With an NPC targeted it leads to NpcTradeMenu instead.
public partial class TradeMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public TradeMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Trade"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        string? tgt = null;
        if (ws is not null && ws.CurrentTargetId != 0 && ws.Entities.TryGetValue(ws.CurrentTargetId, out var te)) tgt = te.Name;
        // An NPC takes items through its own packet, not the player trade window.
        if (ws is not null && ws.Entities.TryGetValue(ws.CurrentTargetId, out var npc) && npc.IsNpc)
            list.Add(new MenuEntry($"Give items to {npc.Name}...", () => Manager.Open(new NpcTradeMenu(_ctx, npc.Name))));
        else list.Add(tgt is not null
            ? new MenuEntry($"Request trade with {tgt}", () => { _ctx.TradeRequest(); Manager.Back(); Manager.Open(new TradeMenu(_ctx)); })
            : new MenuEntry("Request trade  (target someone first)").Off());
        list.Add(new MenuEntry("Offer an item...", () => Manager.Open(new TradeOfferMenu(_ctx))));
        list.Add(new MenuEntry("Accept incoming request", () => { _ctx.TradeRespond(0); Manager.Back(); Manager.Open(new TradeMenu(_ctx)); }));
        list.Add(new MenuEntry("Confirm trade", () => { _ctx.TradeRespond(2); Manager.CloseAll(); }));
        list.Add(new MenuEntry("Cancel trade", () => { _ctx.TradeRespond(1); Manager.CloseAll(); }));
        SetEntries(list);
        SetTitle("Trade");
    }
}

/// Pick an inventory item to put into the open trade window.
public partial class TradeOfferMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public TradeOfferMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Offer"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
            try
            {
                foreach (var kv in ws.Inventory)
                {
                    if (kv.Key.container != 0 || kv.Value == 0 || kv.Key.slot == 0) continue;
                    ushort id = kv.Value; byte slot = kv.Key.slot;
                    int qty = ws.InventoryQty.TryGetValue(kv.Key, out var q) ? q : 1;
                    var info = GameData.Items.TryGetValue(id, out var ii) ? ii : new GameData.ItemInfo($"item#{id}", "", "", 1, "");
                    uint qn = (uint)qty;
                    list.Add(new MenuEntry(qty > 1 ? $"{info.Name}  x{qty}" : info.Name,
                        () => { _ctx.TradeOffer(id, slot, qn); Manager.Back(); },
                        $"[b]{info.Name}[/b]\n[color=#aaa]have {qty}[/color]\n\n{info.Desc}"));
                }
            }
            catch { }
        if (list.Count == 0) list.Add(new MenuEntry("(nothing to offer)").Off());
        SetEntries(list);
        SetTitle($"Offer  ({list.Count(e => e.Enabled)})");
    }
}

/// Delivery box (mail), the incoming side. Opening runs retail's sequence (enter, list, check, pull in the
/// new parcels) and the box lists from the long form of 0x04B, one packet per slot. A parcel opens a
/// choice of taking it or returning it.
public partial class DeliveryMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public DeliveryMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Delivery Box"; ctx.DeliveryOpen(); }
    protected override bool UseDetail => true;
    protected override bool LiveRefresh => true;   // slots arrive one packet at a time after opening
    public override void OnBack() { _ctx.DeliveryClose(); base.OnBack(); }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        int items = 0;
        if (ws is not null)
            for (sbyte i = 0; i < 8; i++)
            {
                var (item, qty, from, stat) = ws.DboxIn[i];
                if (item == 0) continue;
                items++;
                string nm = GameData.Items.TryGetValue(item, out var ii) ? ii.Name : $"item#{item}";
                sbyte slot = i;
                list.Add(new MenuEntry(qty > 1 ? $"{nm} x{qty}  from {from}" : $"{nm}  from {from}",
                    () => Manager.Open(new DeliveryParcelMenu(_ctx, slot, nm)),
                    $"[b]{nm}[/b]\n[color=#aaa]slot {slot}  ·  from {from}[/color]"));
            }
        if (items == 0) list.Add(new MenuEntry("(no parcels)").Off());
        list.Add(new MenuEntry("Send...", () => Manager.Open(new DeliverySendMenu(_ctx))));
        list.Add(new MenuEntry("Close box", () => { _ctx.DeliveryClose(); Manager.CloseAll(); }));
        SetEntries(list);
        SetTitle($"Delivery Box  ({items})");
    }
}

/// The outgoing box: what is waiting or already sent, taking back what has not gone yet, and mailing an
/// inventory stack to someone. Stat in the slot is the server's: 0x01 set, 0x03 sent, 0x05 cancelled.
public partial class DeliverySendMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public DeliverySendMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Send"; ctx.DeliveryOpenSend(); }
    protected override bool LiveRefresh => true;
    public override void OnBack() { _ctx.DeliveryOpen(); base.OnBack(); }   // back to the incoming box
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        int used = 0;
        if (ws is not null)
            for (sbyte i = 0; i < 8; i++)
            {
                var (item, qty, to, stat) = ws.DboxOut[i];
                if (item == 0) continue;
                used++;
                string nm = item == 0xFFFF ? "gil" : GameData.Items.TryGetValue(item, out var ii) ? ii.Name : $"item#{item}";
                string row = $"{(qty > 1 ? $"{nm} x{qty}" : nm)}  to {to}  ({(stat == 0x03 ? "sent" : "not sent")})";
                sbyte slot = i;
                list.Add(stat == 0x03 ? new MenuEntry(row).Off()
                                      : new MenuEntry(row + "   (take back)", () => _ctx.DeliveryTakeBack(slot)));
            }
        list.Add(used < 8 ? new MenuEntry("Send an item...", () => Manager.Open(new DeliveryPickItemMenu(_ctx)))
                          : new MenuEntry("Send an item  (outgoing box full)").Off());
        SetEntries(list);
        SetTitle($"Send  ({used}/8)");
    }
}

/// Pick the inventory stack to mail; the recipient is the next line typed in the chat box.
public partial class DeliveryPickItemMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public DeliveryPickItemMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Send which item?"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
        {
            var rows = new List<(byte slot, ushort id)>();
            try { foreach (var kv in ws.Inventory) if (kv.Key.container == 0 && kv.Key.slot != 0 && kv.Value != 0) rows.Add((kv.Key.slot, kv.Value)); } catch { }
            rows.Sort((a, b) => a.slot.CompareTo(b.slot));
            foreach (var (slot, id) in rows)
            {
                int qty = ws.InventoryQty.TryGetValue((0, slot), out var q) ? q : 1;
                string nm = GameData.ItemName(id);
                byte s = slot;
                list.Add(new MenuEntry(qty > 1 ? $"{nm} x{qty}" : nm, () =>
                {
                    sbyte post = -1;
                    for (sbyte i = 0; i < 8; i++) if (ws.DboxOut[i].Item == 0) { post = i; break; }
                    if (post < 0) return;
                    Manager.CloseAll();
                    _ctx.CaptureNextLine($"Send {nm} to whom? Type the name.", name =>
                    {
                        if (name.Trim().Length > 0) _ctx.DeliverySend(post, s, qty, name.Trim());
                    });
                }));
            }
        }
        if (list.Count == 0) list.Add(new MenuEntry("(nothing in your inventory)").Off());
        SetEntries(list);
    }
}

/// One parcel in the delivery box: take it, or send it back.
public partial class DeliveryParcelMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly sbyte _slot;
    public DeliveryParcelMenu(MenuContext ctx, sbyte slot, string name) { _ctx = ctx; _slot = slot; TitleText = name; }
    protected override void Populate()
    {
        SetEntries(new List<MenuEntry>
        {
            new("Take", () => { _ctx.DeliveryTake(_slot); Manager.Back(); }),
            new("Return to sender", () => { _ctx.DeliveryReturn(_slot); Manager.Back(); }),
        });
    }
}

/// Linkshell: equip a pearl/sack from the bags, or unequip the current one (0x0C4).
public partial class LinkshellMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public LinkshellMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Linkshell"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        // The message of the day (0x0CC) had nowhere to appear before. It goes at the top, where the
        // retail client puts it, and only when there is one.
        if (ws is not null)
            for (int lsi = 0; lsi < 2; lsi++)
                if (ws.LinkshellMessage[lsi].Length > 0)
                    list.Add(new MenuEntry(
                        (ws.LinkshellName[lsi].Length > 0 ? $"[{ws.LinkshellName[lsi]}] " : "") + ws.LinkshellMessage[lsi],
                        null,
                        $"[b]{(ws.LinkshellName[lsi].Length > 0 ? ws.LinkshellName[lsi] : "Linkshell")} message[/b]\n\n{ws.LinkshellMessage[lsi]}").Off());
        // 0x0E0 is the server's answer to "am I wearing a pearl". Before it was parsed the menu could only
        // offer Unequip and hope.
        if (ws is not null)
        {
            if (!ws.LinkshellWornIn(1) && !ws.LinkshellWornIn(2)) list.Add(new MenuEntry("(no linkshell equipped)").Off());
            for (byte ls = 1; ls <= 2; ls++)
            {
                if (!ws.LinkshellWornIn(ls)) continue;
                var (eb, es) = ws.LinkshellWorn[ls - 1];
                byte en = ls;
                string nm = ws.LinkshellName[ls - 1].Length > 0 ? ws.LinkshellName[ls - 1] : $"linkshell {ls}";
                list.Add(new MenuEntry($"Unequip {nm} (linkshell {ls})", () => { _ctx.EquipLinkshell(es, eb, false, en); Manager.CloseAll(); }));
                list.Add(new MenuEntry($"Make a linkpearl from {nm}", () => { _ctx.MakeLinkpearl(en); Manager.CloseAll(); }));
                list.Add(new MenuEntry($"Read {nm}'s message", () => _ctx.LinkshellMessage(false, en - 1, "")));
            }
            // Only linkshell 1's message can be set (0x0E2 looks at the first slot only).
            if (ws.LinkshellWornIn(1))
                list.Add(new MenuEntry("Set the linkshell 1 message", () =>
                {
                    Manager.CloseAll();
                    _ctx.CaptureNextLine("Type the linkshell message.", text => _ctx.LinkshellMessage(true, 0, text));
                }));
        }
        int n = 0;
        if (ws is not null)
            try
            {
                foreach (var kv in ws.Inventory)
                {
                    if (kv.Key.container != 0 || kv.Value == 0 || kv.Key.slot == 0) continue;
                    byte slot = kv.Key.slot;
                    var info = GameData.Items.TryGetValue(kv.Value, out var ii) ? ii : default;
                    string nm = info.Name ?? "";
                    // 512 New Linkshell becomes a linkshell once named; 513 linkshell, 514 pearlsack and 515
                    // linkpearl are worn.
                    if (kv.Value == 512)
                    {
                        list.Add(new MenuEntry("Create a linkshell (New Linkshell)", () =>
                        {
                            Manager.CloseAll();
                            _ctx.CaptureNextLine("Name the linkshell (letters and digits, up to 20).", name => _ctx.CreateLinkshell(slot, name));
                        }));
                        n++;
                        continue;
                    }
                    if (kv.Value is < 513 or > 515) continue;
                    if (ws.LinkshellWorn[0] == (kv.Key.container, slot) || ws.LinkshellWorn[1] == (kv.Key.container, slot)) continue;   // already worn
                    list.Add(new MenuEntry($"Equip {nm} as linkshell 1", () => { _ctx.EquipLinkshell(slot, 0, true, 1); Manager.CloseAll(); },
                        $"[b]{nm}[/b]\n\n{info.Desc}"));
                    list.Add(new MenuEntry($"Equip {nm} as linkshell 2", () => { _ctx.EquipLinkshell(slot, 0, true, 2); Manager.CloseAll(); }));
                    n++;
                }
            }
            catch { }
        if (n == 0) list.Add(new MenuEntry("(no linkshell, pearlsack or linkpearl in the main bag)").Off());
        SetEntries(list);
        SetTitle($"Linkshell  ({n})");
    }
}

/// Bazaar: browse the targeted player's bazaar and buy from it, or open/close your own.
public partial class BazaarMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public BazaarMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Bazaar"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        string? tgt = null;
        if (ws is not null && ws.CurrentTargetId != 0 && ws.Entities.TryGetValue(ws.CurrentTargetId, out var te)) tgt = te.Name;
        list.Add(tgt is not null
            ? new MenuEntry($"Browse {tgt}'s bazaar", () => { _ctx.BazaarBrowse(); Manager.Back(); Manager.Open(new BazaarMenu(_ctx)); })
            : new MenuEntry("Browse bazaar  (target a player first)").Off());
        list.Add(new MenuEntry("Set prices...", () => { _ctx.BazaarSetPrices(); Manager.Open(new BazaarPricesMenu(_ctx)); }));
        list.Add(new MenuEntry("Edit comment", () =>
        {
            Manager.CloseAll();
            _ctx.CaptureNextLine("Type your bazaar comment and press Enter.", text => _ctx.SetBazaarMessage(text));
        }));
        int n = 0;
        if (ws is not null)
        {
            var items = System.Array.Empty<System.Collections.Generic.KeyValuePair<byte, (ushort item, uint price, uint num)>>();
            try { items = System.Linq.Enumerable.ToArray(ws.BazaarList); } catch { }
            foreach (var kv in items.OrderBy(k => k.Key))
            {
                byte slot = kv.Key; var (id, price, num) = kv.Value;
                if (id == 0) continue;
                var info = GameData.Items.TryGetValue(id, out var ii) ? ii : new GameData.ItemInfo(GameData.ItemName(id), "", "", 1, "");
                list.Add(new MenuEntry($"{info.Name,-22} {price,8:N0}g  x{num}", () => { _ctx.BazaarBuy(slot); Manager.CloseAll(); },
                    $"[b]{info.Name}[/b]\n[color=#ffd76b]{price:N0} gil[/color]  x{num}\n\n{info.Desc}"));
                n++;
            }
        }
        if (n == 0) list.Add(new MenuEntry("(no bazaar items. Browse a player first.)").Off());
        SetEntries(list);
        SetTitle($"Bazaar  ({n})");
    }
}

/// Setting your own bazaar's prices. The bazaar is shut while this is open (0x10B); each item takes its
/// price from the next line typed in the chat box (0x10A, 0 takes it off), and Done opens it again (0x109).
/// Prices shown are the server's, from the item attribute updates.
public partial class BazaarPricesMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public BazaarPricesMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Bazaar prices"; }
    protected override bool LiveRefresh => true;
    public override void OnBack() { _ctx.BazaarOpen(); base.OnBack(); }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry> { new("Done (open the bazaar)", () => { _ctx.BazaarOpen(); Manager.CloseAll(); }) };
        if (ws is not null)
        {
            var rows = new List<(byte slot, ushort id)>();
            try { foreach (var kv in ws.Inventory) if (kv.Key.container == 0 && kv.Key.slot != 0 && kv.Value != 0) rows.Add((kv.Key.slot, kv.Value)); } catch { }
            rows.Sort((a, b) => a.slot.CompareTo(b.slot));
            foreach (var (slot, id) in rows)
            {
                string nm = GameData.ItemName(id);
                uint price = ws.InventoryBazaarPrice.TryGetValue((0, slot), out var bp) ? bp : 0;
                byte s = slot;
                list.Add(new MenuEntry(price > 0 ? $"{nm,-24} {price,10:N0}g" : nm, () =>
                {
                    Manager.CloseAll();
                    _ctx.CaptureNextLine($"Price for {nm}? Type a number (0 takes it off).", text =>
                    {
                        if (uint.TryParse(text.Trim().Replace(",", ""), out var p)) _ctx.BazaarPrice(s, p);
                        _ctx.BazaarOpen();
                    });
                }));
            }
        }
        SetEntries(list);
    }
}

/// The world map. FFXI's is a drawn overview per continent; this is the same information the game actually
/// keys off, which is the region tree: every zone grouped under its conquest region, with the controlling
/// nation from the live standings and the zone you are in marked. Region membership comes from the server's
/// own zoneutils::GetCurrentRegion switch, so it is the real grouping rather than a guess.
public partial class WorldMapMenu : MenuPanel
{

    private readonly MenuContext _ctx;
    private readonly int _region;   // -1 = the region list
    public WorldMapMenu(MenuContext ctx, int region = -1)
    { _ctx = ctx; _region = region; TitleText = "World map"; }
    protected override bool UseDetail => true;
    protected override int ListWidth => 400;

    protected override void Populate()
    {
        var ws = _ctx.State();
        int hereZone = ws?.ZoneId ?? 0;
        int hereRegion = GameData.ZoneRegion.TryGetValue(hereZone, out var hr) ? hr : -1;
        var list = new List<MenuEntry>();

        if (_region < 0)
        {
            // Regions that actually contain zones, in id order (which follows the world roughly west to east).
            var counts = new System.Collections.Generic.SortedDictionary<int, int>();
            foreach (var kv in GameData.ZoneRegion)
            {
                counts.TryGetValue(kv.Value, out int n);
                counts[kv.Value] = n + 1;
            }
            foreach (var kv in counts)
            {
                int rid = kv.Key;
                string name = GameData.Regions.TryGetValue(rid, out var rn) ? rn : $"region {rid}";
                string owner = "";
                if (ws is not null && ws.ConquestKnown && rid < ws.ConquestRegions.Length)
                {
                    byte o = ws.ConquestRegions[rid].owner;
                    if (ws.ConquestRegions[rid].influence > 0 || o != 0)
                        owner = ConquestMenu.Owner(o);
                }
                string here = rid == hereRegion ? "  <" : "";
                list.Add(new MenuEntry($"{name,-26}{kv.Value,3}{(owner.Length > 0 ? "  " + owner : "")}{here}",
                    () => Manager.Open(new WorldMapMenu(_ctx, rid)),
                    $"[b]{name}[/b]\n{kv.Value} zone(s)" +
                    (owner.Length > 0 ? $"\ncontrolled by {owner}" : "") +
                    (rid == hereRegion ? "\n\n[color=#ffd76b]you are here[/color]" : "")));
            }
            SetEntries(list);
            SetTitle($"World map  ({counts.Count} regions, {GameData.ZoneRegion.Count} zones)");
            return;
        }

        string regionName = GameData.Regions.TryGetValue(_region, out var n2) ? n2 : $"region {_region}";
        var zones = new System.Collections.Generic.List<int>();
        foreach (var kv in GameData.ZoneRegion) if (kv.Value == _region) zones.Add(kv.Key);
        zones.Sort();
        foreach (int z in zones)
        {
            string zn = Vellichor.Render.ZoneCatalog.NameFor(z) ?? $"zone {z}";
            list.Add(new MenuEntry($"{zn,-30}{(z == hereZone ? "  <  you are here" : "")}").Off());
        }
        if (list.Count == 0) list.Add(new MenuEntry("(no zones in this region)").Off());
        SetEntries(list);
        SetTitle($"{regionName}  ({zones.Count} zones)");
    }
}

/// Gathering. Fishing is a cast then a mini-game the server drives (it sends 0x115 when something bites);
/// HELM is not its own packet at all, it is a trade of the right tool to the point, so those rows route
/// through the existing trade verb rather than inventing a protocol that does not exist.
public partial class GatheringMenu : MenuPanel
{
    // Tool item ids: pickaxe (mining), hatchet (logging), sickle (harvesting), shovel (excavating),
    // gysahl green (chocobo digging).
    private static readonly (string Name, ushort Tool, string What)[] Helm =
    {
        ("Mining", 605, "Trades a pickaxe to a mining point."),
        ("Logging", 1020, "Trades a hatchet to a logging point."),
        ("Harvesting", 1022, "Trades a sickle to a harvesting point."),
        ("Excavating", 605, "Trades a pickaxe to an excavation point."),
    };

    private readonly MenuContext _ctx;
    public GatheringMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Gathering"; }
    protected override bool UseDetail => true;
    protected override int ListWidth => 340;

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();

        bool hooked = ws?.FishOnLine == true;
        list.Add(new MenuEntry("Cast", () => { _ctx.FishCast(); Manager.CloseAll(); },
            "Casts the equipped rod. The server answers with the mini-game parameters when something bites."));
        if (hooked && ws is not null)
        {
            var g = ws.FishGame;
            list.Add(new MenuEntry($"Hooked  stamina {g.stamina}  {g.time}s").Off());
            list.Add(new MenuEntry("Release", () => { _ctx.FishingAction(4); Manager.CloseAll(); },
                "Mini-game mode 4. Lets the catch go without landing it. The fight itself runs on the arrow keys."));
        }
        else list.Add(new MenuEntry("(nothing on the line)").Off());

        list.Add(new MenuEntry("Chocobo dig", () => { _ctx.Dig(); Manager.CloseAll(); },
            "0x063 DIG. Only works while mounted on a chocobo in a diggable zone."));

        list.Add(new MenuEntry("- HELM -").Off());
        foreach (var (name, tool, what) in Helm)
        {
            ushort t = tool;
            bool have = false;
            if (ws is not null)
                try { foreach (var kv in ws.Inventory) if (kv.Value == t) { have = true; break; } }
                catch { }
            var e = new MenuEntry($"{name}{(have ? "" : "   (no tool)")}",
                have ? () => { _ctx.TradeRequest(); Manager.CloseAll(); } : null,
                $"[b]{name}[/b]\n{what}\n\nTarget the point, then trade the tool.");
            if (!have) e.Off();
            list.Add(e);
        }

        SetEntries(list);
        SetTitle(hooked ? "Gathering  (fish on the line)" : "Gathering");
    }
}

/// Conquest. 0x05E carries the whole standings table: per-region influence and owner for the 27 conquest
/// regions, each nation's share, conquest points, days to the next tally, and Besieged's imperial standing.
public partial class ConquestMenu : MenuPanel
{
    // The server writes the owner as its nation number plus one (0x05e_conquest.cpp), so 0 is nobody.
    private static readonly string[] Owners = { "unclaimed", "San d'Oria", "Bastok", "Windurst", "Beastmen" };
    public static string Owner(byte o) => o < Owners.Length ? Owners[o] : $"owner {o}";

    private readonly MenuContext _ctx;
    public ConquestMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Conquest"; ctx.RequestConquest(); }
    protected override bool LiveRefresh => true;   // the 0x05E reply lands after the window opens
    protected override bool UseDetail => true;
    protected override int ListWidth => 400;

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null || !ws.ConquestKnown)
        {
            list.Add(new MenuEntry("(conquest standings not received yet)").Off());
            SetEntries(list);
            return;
        }
        list.Add(new MenuEntry("Colonization (Adoulin)...", () => Manager.Open(new ColonizationMenu(_ctx))));
        list.Add(new MenuEntry("Besieged (Aht Urhgan)...", () => Manager.Open(new BesiegedMenu(_ctx))));
        list.Add(new MenuEntry($"Conquest points: {ws.ConquestPoints:N0}").Off());
        list.Add(new MenuEntry($"Next tally in {ws.ConquestNextTally} day(s)").Off());
        // Split rather than one wide row: the panel clips, and a clipped percentage sign reads as a wrong number.
        list.Add(new MenuEntry($"San d'Oria {ws.ConquestSandoriaPct}%    Bastok {ws.ConquestBastokPct}%").Off());
        list.Add(new MenuEntry($"Windurst {ws.ConquestWindurstPct}%").Off());
        if (ws.ImperialStanding > 0)
            list.Add(new MenuEntry($"Imperial standing: {ws.ImperialStanding:N0}").Off());
        list.Add(new MenuEntry("- regions -").Off());
        for (int i = 0; i < ws.ConquestRegions.Length; i++)
        {
            var (inf, infNoBst, _, owner) = ws.ConquestRegions[i];
            if (owner == 0 && inf == 0 && infNoBst == 0) continue;   // region not in play
            string name = GameData.Regions.TryGetValue(i, out var n) ? n : $"region {i}";
            list.Add(new MenuEntry($"{name,-24} {Owner(owner)}", null,
                $"[b]{name}[/b]\ncontrolled by {Owner(owner)}\n\ninfluence {inf}\n" +
                $"influence excluding beastmen {infNoBst}").Off());
        }
        SetEntries(list);
        SetTitle($"Conquest  ({ws.ConquestPoints:N0} points)");
    }
}

/// Adoulin colonization and the coalitions, from the 0x071 the conquest request also brings back.
/// Besieged, from 0x05E's besieged block: the Astral Candescence, the Empire's orders and each beastman
/// stronghold's orders, forces, level, mirrors and prisoners (Region Info > Besieged).
public partial class BesiegedMenu : MenuPanel
{
    // besieged_system.h: the strongholds in order, the Empire's orders and the beastmen's.
    private static readonly string[] Holders = { "Al Zahbi", "Mamook (Mamool Ja)", "Halvung (Trolls)", "Arrapago (Undead Swarm)" };
    private static readonly string[] Strongholds = { "Mamook (Mamool Ja)", "Halvung (Trolls)", "Arrapago (Undead Swarm)" };
    private static readonly string[] EmpireOrders = { "Defend Al Zahbi", "Intercept enemy forces", "Infiltrate enemy base" };
    private static readonly string[] BeastmenOrders = { "Training", "Advancing", "Attacking", "Retreating", "Defending", "Preparing" };
    private static string Name(string[] names, int i) => i < names.Length ? names[i] : $"({i})";

    private readonly MenuContext _ctx;
    public BesiegedMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Besieged"; ctx.RequestConquest(); }
    protected override bool LiveRefresh => true;
    protected override int ListWidth => 420;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null || !ws.BesiegedKnown)
            list.Add(new MenuEntry("(not received yet)").Off());
        else
        {
            list.Add(new MenuEntry($"Astral Candescence: {Name(Holders, ws.AstralCandescence)}").Off());
            list.Add(new MenuEntry($"Orders: {Name(EmpireOrders, ws.AlZahbiOrders)}").Off());
            list.Add(new MenuEntry($"Imperial standing: {ws.ImperialStanding:N0}").Off());
            for (int i = 0; i < 3; i++)
            {
                var s = ws.Strongholds[i];
                list.Add(new MenuEntry($"- {Strongholds[i]} -").Off());
                list.Add(new MenuEntry($"Level {s.Level}, {Name(BeastmenOrders, s.Orders)}, forces {s.Forces}").Off());
                list.Add(new MenuEntry($"Mirrors {s.Mirrors}{(s.MirrorDestroyed ? " (one destroyed)" : "")}, prisoners {s.Prisoners}").Off());
            }
        }
        SetEntries(list);
    }
}

public partial class ColonizationMenu : MenuPanel
{
    private static readonly string[] Coalitions = { "Pioneers", "Peacekeepers", "Couriers", "Scouts", "Inventors", "Mummers" };
    private static readonly string[] Zones =
        { "Yahse Hunting Grounds", "Ceizak Battlegrounds", "Foret de Hennetiel", "Yorcia Weald",
          "Morimar Basalt Fields", "Marjami Ravine", "Kamihr Drifts", "Ra'Kaznar" };
    private readonly MenuContext _ctx;
    public ColonizationMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Colonization"; ctx.RequestConquest(); }
    protected override bool LiveRefresh => true;
    protected override int ListWidth => 420;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null || !ws.ColonizationKnown)
            list.Add(new MenuEntry("(not received yet)").Off());
        else
        {
            list.Add(new MenuEntry($"Bayld: {ws.Bayld:N0}").Off());
            list.Add(new MenuEntry("- coalition ranks -").Off());
            for (int i = 0; i < 6; i++) list.Add(new MenuEntry($"{Coalitions[i],-14} {ws.CoalitionRanks[i]}").Off());
            list.Add(new MenuEntry("- colonization -").Off());
            for (int z = 0; z < 8; z++)
            {
                var (rate, biv, max) = ws.Colonization[z];
                list.Add(new MenuEntry($"{Zones[z],-22} {rate}%  bivouacs {biv}/{max}").Off());
            }
        }
        SetEntries(list);
    }
}

/// Synthesis. FFXI's flow is crystal first, then up to eight materials, then combine; the server matches
/// the recipe and answers 0x06F with the outcome, so the client does not need the recipe book to craft.
/// Crystals are recognised by item id (4096 to 4103 are the eight elemental crystals plus clusters).
public partial class SynthesisMenu : MenuPanel
{
    // Fire, Ice, Wind, Earth, Lightning, Water, Light, Dark crystals, then the eight clusters.
    private static bool IsCrystal(ushort id) => id is >= 4096 and <= 4111;

    private readonly MenuContext _ctx;
    private readonly List<(ushort itemId, byte slot)> _mats = new();
    private ushort _crystal;
    private byte _crystalSlot;

    /// Optionally start with a crystal already chosen, which is what a repeat synthesis wants.
    public SynthesisMenu(MenuContext ctx, ushort crystal = 0, byte crystalSlot = 0)
    { _ctx = ctx; _crystal = crystal; _crystalSlot = crystalSlot; TitleText = "Synthesis"; }
    protected override bool UseDetail => true;
    protected override int ListWidth => 400;

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();

        if (_crystal == 0)
        {
            list.Add(new MenuEntry("History and favourites...", () => Manager.Open(new SynthLogMenu(_ctx))));
            list.Add(new MenuEntry("- choose a crystal -").Off());
            int n = 0;
            if (ws is not null)
                try
                {
                    foreach (var kv in ws.Inventory)
                    {
                        if (kv.Key.container != 0 || !IsCrystal(kv.Value)) continue;
                        ushort id = kv.Value; byte slot = kv.Key.slot;
                        int qty = ws.InventoryQty.TryGetValue(kv.Key, out var q) ? q : 1;
                        list.Add(new MenuEntry($"{GameData.ItemName(id),-24} x{qty}",
                            () => { _crystal = id; _crystalSlot = slot; Populate(); }));
                        n++;
                    }
                }
                catch { }
            if (n == 0) list.Add(new MenuEntry("(no crystals in your main bag)").Off());
            SetEntries(list);
            SetTitle("Synthesis: crystal");
            return;
        }

        list.Add(new MenuEntry("History and favourites...", () => Manager.Open(new SynthLogMenu(_ctx))));
        list.Add(new MenuEntry($"Crystal: {GameData.ItemName(_crystal)}  (Enter to change)",
            () => { _crystal = 0; _mats.Clear(); Populate(); }));
        list.Add(_mats.Count > 0
            ? new MenuEntry($"Combine {_mats.Count} material(s)", () =>
              {
                  _ctx.Synthesize(_crystal, _crystalSlot, _mats.ToArray());
                  Manager.CloseAll();
              }, "Sends the synthesis. The server matches the recipe and answers with the result.")
            : new MenuEntry("Combine  (add materials first)").Off());
        if (_mats.Count > 0)
            list.Add(new MenuEntry("Clear materials", () => { _mats.Clear(); Populate(); }));

        foreach (var (id, slot) in _mats)
            list.Add(new MenuEntry($"  + {GameData.ItemName(id)}  (slot {slot})").Off());

        list.Add(new MenuEntry("- add a material -").Off());
        if (ws is not null)
            try
            {
                foreach (var kv in ws.Inventory)
                {
                    if (kv.Key.container != 0 || kv.Value == 0 || kv.Key.slot == 0) continue;
                    if (IsCrystal(kv.Value)) continue;
                    ushort id = kv.Value; byte slot = kv.Key.slot;
                    // A recipe can take several of one item from the same stack (four beastcoins for a
                    // bronze ingot), so a stack stays available until all of it is in.
                    int used = _mats.Count(m => m.slot == slot);
                    int have = ws.InventoryQty.TryGetValue(kv.Key, out var hq) ? hq : 1;
                    bool spent = used >= have;
                    var info = GameData.Items.TryGetValue(id, out var ii)
                        ? ii : new GameData.ItemInfo(GameData.ItemName(id), "", "", 1, "");
                    var e = new MenuEntry($"{info.Name,-26}{(used > 0 ? $"  ({used}/{have} added)" : "")}",
                        spent || _mats.Count >= 8 ? null : () => { _mats.Add((id, slot)); Populate(); },
                        $"[b]{info.Name}[/b]\n\n{info.Desc}");
                    if (spent || _mats.Count >= 8) e.Off();
                    list.Add(e);
                }
            }
            catch { }

        SetEntries(list);
        SetTitle($"Synthesis  ({_mats.Count}/8 materials)");
    }
}

/// The guild recipe book (0x058 out, 0x031 back): the crafts you have any skill in, then a page of what
/// you can make at your rank, then one recipe's materials. The server holds the recipes, so nothing here
/// is a local table.
public partial class RecipesMenu : MenuPanel
{
    // Packet craft number -> the skill id that holds your level in it (Woodworking 1 is skill 49).
    private static readonly string[] Crafts =
        { "", "Woodworking", "Smithing", "Goldsmithing", "Clothcraft", "Leathercraft", "Bonecraft", "Alchemy", "Cooking" };

    private readonly MenuContext _ctx;
    private readonly int _craft;      // 0 = the craft list
    private readonly int _recipe;     // -1 = the recipe list, else which one on the page
    public RecipesMenu(MenuContext ctx, int craft = 0, int recipe = -1)
    {
        _ctx = ctx; _craft = craft; _recipe = recipe;
        TitleText = craft == 0 ? "Recipes" : Crafts[craft];
        if (craft != 0) Ask();
    }
    protected override bool LiveRefresh => true;
    protected override int ListWidth => 420;

    private (int level, int rank) Skill()
    {
        var ws = _ctx.State();
        ushort raw = ws?.Skills[48 + _craft] ?? 0;      // craft skills run 49..57 for crafts 1..9
        return (ws?.SkillLevel(48 + _craft) ?? 0, raw & 0x1F);
    }

    private void Ask()
    {
        var (level, rank) = Skill();
        if (_recipe < 0) _ctx.RequestRecipe((ushort)_craft, (ushort)level, 2, 0, 0, (ushort)rank);
        else _ctx.RequestRecipe((ushort)_craft, (ushort)level, 3, 0, (ushort)_recipe, (ushort)rank);
    }

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (_craft == 0)
        {
            for (int c = 1; c < Crafts.Length; c++)
            {
                int cc = c;
                ushort raw = ws?.Skills[48 + c] ?? 0;
                int lvl = ws?.SkillLevel(48 + c) ?? 0;
                var e = new MenuEntry($"{Crafts[c],-14} {(raw == 0 ? "-" : lvl.ToString())}",
                                      () => Manager.Open(new RecipesMenu(_ctx, cc)));
                if (raw == 0) e.Off();      // a craft you have never touched has no recipes to show
                list.Add(e);
            }
            SetEntries(list);
            return;
        }
        if (ws is null) { list.Add(new MenuEntry("(no character)").Off()); SetEntries(list); return; }
        if (_recipe < 0)
        {
            ushort[] ids;
            lock (ws.RecipeList) ids = ws.RecipeList.ToArray();
            for (int i = 0; i < ids.Length; i++)
            {
                int idx = i;
                list.Add(new MenuEntry(GameData.ItemName(ids[i]), () => Manager.Open(new RecipesMenu(_ctx, _craft, idx))));
            }
            if (ids.Length == 0) list.Add(new MenuEntry("(nothing at your rank, or no reply yet)").Off());
            SetTitle($"{Crafts[_craft]}  ({ids.Length})");
        }
        else
        {
            (ushort Item, ushort Count)[] mats;
            ushort product;
            lock (ws.RecipeList) { mats = ws.RecipeMaterials.ToArray(); product = ws.RecipeProduct; }
            list.Add(new MenuEntry($"Makes: {(product == 0 ? "(waiting)" : GameData.ItemName(product))}").Off());
            if (product != 0)
            {
                var (_, rank) = Skill();
                string pname = GameData.ItemName(product);
                int craft = _craft, idx = _recipe;
                list.Add(new MenuEntry("Add to / remove from favourites",
                    () => Vellichor.Controls.SynthLog.ToggleFavourite(craft, rank, idx, pname)));
            }
            foreach (var (item, count) in mats)
                list.Add(new MenuEntry($"  {GameData.ItemName(item)}{(count > 1 ? $" x{count}" : "")}").Off());
            if (mats.Length == 0) list.Add(new MenuEntry("(no materials sent yet)").Off());
            SetTitle(Crafts[_craft]);
        }
        SetEntries(list);
    }
}

/// What you have tried to make lately and the recipes you keep coming back to. Retail's synthesis menu has
/// both; the server sends neither, so they are the client's own lists (Vellichor.Controls.SynthLog).
public partial class SynthLogMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public SynthLogMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Synthesis history"; }
    protected override bool LiveRefresh => true;
    protected override int ListWidth => 400;
    protected override void Populate()
    {
        var list = new List<MenuEntry> { new MenuEntry("- last ten attempts -").Off() };
        foreach (var a in Vellichor.Controls.SynthLog.RecentAttempts)
            list.Add(new MenuEntry($"{(a.Item == 0 ? "(lost)" : GameData.ItemName(a.Item)),-26}{(a.Success ? "made" : "failed")}").Off());
        if (Vellichor.Controls.SynthLog.RecentAttempts.Count == 0) list.Add(new MenuEntry("(nothing yet)").Off());
        list.Add(new MenuEntry("- favourites -").Off());
        foreach (var f in Vellichor.Controls.SynthLog.SavedRecipes)
        {
            var fav = f;
            list.Add(new MenuEntry(f.Name, () => Manager.Open(new RecipesMenu(_ctx, fav.Craft, fav.Index))));
        }
        if (Vellichor.Controls.SynthLog.SavedRecipes.Count == 0) list.Add(new MenuEntry("(none saved)").Off());
        SetEntries(list);
    }
}

/// Mounts. The owned set is a bitmask on 0x0AE, so this lists only what the character actually has and
/// says so plainly when the server has not sent the table yet. Summoning is refused in zones that ban it,
/// which the server answers with its own message.
public partial class MountsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public MountsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Mounts"; }
    protected override bool LiveRefresh => true;   // 0x0AE can land after the window opens
    protected override int ListWidth => 320;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry> { new MenuEntry("Dismount", () => { _ctx.Dismount(); Manager.CloseAll(); }) };
        int owned = 0;
        if (ws is not null)
        {
            for (int i = 0; i < 38; i++)
            {
                if (!ws.HasMount(i)) continue;
                byte id = (byte)i;
                string name = GameData.Mounts.TryGetValue(i, out var n) ? n : $"mount #{i}";
                list.Add(new MenuEntry(name, () => { _ctx.Mount(id); Manager.CloseAll(); }));
                owned++;
            }
            if (owned == 0)
                list.Add(new MenuEntry(ws.MountDataKnown ? "(no mounts unlocked)" : "(mount list not received yet)").Off());
        }
        SetEntries(list);
        SetTitle($"Mounts  ({owned})");
    }
}

/// Recast timers. The 0x119 packet is the server's own view of every job ability on cooldown, keyed by
/// recast id rather than ability id, so the names come from the abilities table's recastId column. Counts
/// down live from the arrival time instead of trusting a stale snapshot.
public partial class RecastMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public RecastMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Recast"; }
    protected override int ListWidth => 340;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        int active = 0;
        if (ws is not null)
        {
            long now = System.Environment.TickCount64;
            var rows = new List<(string name, int left, int total)>();
            for (int id = 0; id < ws.AbilityRecast.Length; id++)
            {
                var (seconds, recvMs) = ws.AbilityRecast[id];
                if (seconds == 0) continue;
                int left = seconds - (int)((now - recvMs) / 1000);
                if (left <= 0) continue;
                string name = GameData.RecastIds.TryGetValue(id, out var r) ? r.Name : $"recast #{id}";
                int total = GameData.RecastIds.TryGetValue(id, out var r2) && r2.Seconds > 0 ? r2.Seconds : seconds;
                rows.Add((name, left, total));
            }
            rows.Sort((a, b) => a.left.CompareTo(b.left));
            foreach (var (name, left, total) in rows)
            {
                // A 20-cell bar reads as a cooldown at a glance without needing a texture.
                int filled = total > 0 ? System.Math.Clamp(20 - left * 20 / total, 0, 20) : 0;
                string bar = new string('=', filled) + new string('.', 20 - filled);
                list.Add(new MenuEntry($"{name,-20} {Mmss(left)}  [{bar}]").Off());
                active++;
            }
        }
        if (active == 0) list.Add(new MenuEntry("(nothing on cooldown)").Off());
        SetEntries(list);
        SetTitle($"Recast  ({active} on cooldown)");
    }

    private static string Mmss(int s) => s >= 3600 ? $"{s / 3600}h{s / 60 % 60:00}m" : $"{s / 60}:{s % 60:00}";
}

/// The auto-translate picker, the retail Communication menu's most-used page. Categories come from the
/// token table itself: index 0 of each category is its own display name. Choosing a phrase drops
/// {Phrase} into the chat line, which SendChat then encodes as a real token, so a player running a
/// Japanese client reads it in Japanese.
public partial class AutoTranslateMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public AutoTranslateMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Auto-translate"; }
    protected override int ListWidth => 360;
    protected override void Populate()
    {
        var cats = Vellichor.Net.AutoTranslate.Categories();
        var list = new List<MenuEntry>();
        foreach (var (cat, name) in cats)
        {
            byte c = cat; string n = name;
            int count = Vellichor.Net.AutoTranslate.InCategory(cat).Count;
            list.Add(new MenuEntry($"{n,-24} {count}", () => Manager.Open(new AutoTranslateCategoryMenu(_ctx, c, n))));
        }
        if (list.Count == 0) list.Add(new MenuEntry("(auto-translate table not loaded)").Off());
        SetEntries(list);
        SetTitle($"Auto-translate  ({cats.Count} categories, {Vellichor.Net.AutoTranslate.Count} phrases)");
    }
}

/// The phrases in one auto-translate category.
public partial class AutoTranslateCategoryMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly byte _cat;
    private readonly string _name;
    public AutoTranslateCategoryMenu(MenuContext ctx, byte cat, string name)
    { _ctx = ctx; _cat = cat; _name = name; TitleText = name; }
    protected override int ListWidth => 360;
    protected override void Populate()
    {
        var rows = Vellichor.Net.AutoTranslate.InCategory(_cat);
        var list = new List<MenuEntry>();
        foreach (var (_, phrase) in rows)
        {
            string p = phrase;
            list.Add(new MenuEntry(p, () => { _ctx.InsertChat("{" + p + "}"); Manager.CloseAll(); }));
        }
        if (list.Count == 0) list.Add(new MenuEntry("(empty category)").Off());
        SetEntries(list);
        SetTitle($"{_name}  ({rows.Count})");
    }
}

/// The death menu. FFXI puts you here the moment HP hits 0: wait for a Raise, or give up and take the
/// home point warp with its experience loss. The server rejects all of these unless you are really dead,
/// so the menu simply offers them and lets it answer.
public partial class DeathMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public DeathMenu(MenuContext ctx) { _ctx = ctx; TitleText = "KO"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        // 0x0F9 tells us WHICH offer is actually on the table (1 raise, 2 tractor). Before it was parsed
        // every option was always listed, so the menu offered an "Accept Raise" that the server would
        // refuse and gave no sign when a real raise had landed. The offer is now the first entry and the
        // ones that are not on the table are greyed rather than removed, so the menu keeps its shape.
        int offer = ws?.ResOffer ?? -1;
        var list = new List<MenuEntry>();
        if (offer == 1) list.Add(new MenuEntry("A Raise has been cast on you.").Off());
        else if (offer == 2) list.Add(new MenuEntry("A Tractor has been cast on you.").Off());

        list.Add(new MenuEntry("Wait for a Raise", () => Manager.CloseAll(),
            "Stay down. A Raise or Reraise revives you where you fell, with Weakness for a few minutes."));

        var accept = new MenuEntry("Accept Raise", () => { _ctx.RespondRaise(true); Manager.CloseAll(); },
            "Take a Raise that has been cast on you. Revives in place with Weakness.");
        var decline = new MenuEntry("Decline Raise", () => { _ctx.RespondRaise(false); Manager.CloseAll(); },
            "Refuse the Raise. You stay down and the caster's spell is spent.");
        if (offer != 1 && offer != -1) { accept.Off(); decline.Off(); }
        list.Add(accept);
        list.Add(decline);

        var tractor = new MenuEntry("Accept Tractor", () => { _ctx.RespondTractor(true); Manager.CloseAll(); },
            "Let a Tractor drag your body to the caster before you are raised.");
        if (offer != 2 && offer != -1) tractor.Off();
        list.Add(tractor);

        list.Add(new MenuEntry("Return to Home Point", () => { _ctx.Homepoint(); Manager.CloseAll(); },
            "[color=#ff8080]Gives up on a Raise.[/color] Warps you to your home point and takes the\n" +
            "experience penalty for the death."));
        if (ws is not null) list.Add(new MenuEntry($"HP {ws.Hpp}%  ({ws.MyName})").Off());
        SetEntries(list);
        SetTitle("You fall to the ground");
    }
}

/// Merit points. The pool comes from 0x063 MISCDATA and the per-merit counts from 0x08C, so the rows show
/// exactly what the server has recorded. Merits are grouped the way the retail screen groups them.
public partial class MeritsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly string? _category;   // null = the category list
    public MeritsMenu(MenuContext ctx, string? category = null)
    { _ctx = ctx; _category = category; TitleText = category ?? "Merits"; }
    protected override bool UseDetail => true;
    protected override int ListWidth => 380;
    // The mode switch and merit purchases come back from the server a moment later; redraw when they do.
    protected override bool LiveRefresh => true;

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null) { SetEntries(new List<MenuEntry> { new MenuEntry("(no world state)").Off() }); return; }

        var rows = System.Array.Empty<System.Collections.Generic.KeyValuePair<ushort, (byte next, byte count)>>();
        try { rows = System.Linq.Enumerable.ToArray(ws.Merits); } catch { }

        if (_category is null)
        {
            list.Add(new MenuEntry($"Merit points: {ws.MeritPoints} / {ws.MaxMeritPoints}").Off());
            list.Add(new MenuEntry($"Limit points: {ws.LimitPoints} / 10000").Off());
            // The server only reports limit-point mode when the character can use it (level 75 and the Limit
            // Breaker key item), so without that the switch would be sent and read back as experience.
            if (!ws.CanUseMeritMode)
                list.Add(new MenuEntry("Mode: experience  (needs level 75 and the Limit Breaker key item)").Off());
            else
                list.Add(new MenuEntry(ws.MeritModeEnabled ? "Mode: limit points  (Enter for experience)"
                                                           : "Mode: experience  (Enter for limit points)",
                    () => { _ctx.SetMeritMode(!ws.MeritModeEnabled); Populate(); }));
            var cats = new System.Collections.Generic.SortedDictionary<string, int>(System.StringComparer.Ordinal);
            foreach (var kv in rows)
            {
                if (!GameData.Merits.TryGetValue(kv.Key, out var m)) continue;
                cats.TryGetValue(m.Category, out int n);
                cats[m.Category] = n + kv.Value.count;
            }
            foreach (var kv in cats)
            {
                string cat = kv.Key;
                list.Add(new MenuEntry($"{cat,-24} {kv.Value} spent", () => Manager.Open(new MeritsMenu(_ctx, cat))));
            }
            if (cats.Count == 0) list.Add(new MenuEntry("(no merits yet: the server sends them from level 75)").Off());
            SetEntries(list);
            SetTitle($"Merits  ({ws.MeritPoints}/{ws.MaxMeritPoints})");
            return;
        }

        foreach (var kv in rows.OrderBy(k => k.Key))
        {
            if (!GameData.Merits.TryGetValue(kv.Key, out var m) || m.Category != _category) continue;
            ushort id = kv.Key;
            var (next, count) = kv.Value;
            bool affordable = next > 0 && ws.MeritPoints >= next;
            var e = new MenuEntry($"{m.Name,-24} {count}  (next {next})",
                affordable ? () => { _ctx.SpendMerit(id, true); Populate(); } : null,
                $"[b]{m.Name}[/b]\n{_category}\n\nupgrades bought: {count}\nnext costs {next} merit point(s)\n" +
                $"you have {ws.MeritPoints}\n\n[color=#777]Enter buys one. Merit id {id}.[/color]");
            if (!affordable) e.Off();
            list.Add(e);
        }
        if (list.Count == 0) list.Add(new MenuEntry("(nothing in this category)").Off());
        SetEntries(list);
        SetTitle($"{_category}  ({ws.MeritPoints}/{ws.MaxMeritPoints} merits)");
    }
}

/// Job points. The per-job pools come from 0x063 MISCDATA and the gift levels from 0x08D.
public partial class JobPointsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly byte _job;   // 0 = the job list
    public JobPointsMenu(MenuContext ctx, byte job = 0) { _ctx = ctx; _job = job; TitleText = "Job points"; }
    protected override bool UseDetail => true;
    protected override int ListWidth => 380;

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null) { SetEntries(new List<MenuEntry> { new MenuEntry("(no world state)").Off() }); return; }

        if (_job == 0)
        {
            list.Add(new MenuEntry("Refresh", () => { _ctx.RequestJobPoints(); Populate(); }));
            if (!ws.JobPointsUnlocked) list.Add(new MenuEntry("(job points are locked on this character)").Off());
            for (byte j = 1; j <= 22; j++)
            {
                if (!ws.JobPointPools.TryGetValue(j, out var pool)) continue;
                if (pool.capacity == 0 && pool.current == 0 && pool.spent == 0) continue;
                byte job = j;
                list.Add(new MenuEntry($"{GameData.Job(j),-5} {pool.current,4} JP   {pool.spent} spent",
                    () => Manager.Open(new JobPointsMenu(_ctx, job)),
                    $"[b]{GameData.Job(j)}[/b]\ncapacity points {pool.capacity}/30000\n" +
                    $"unspent job points {pool.current}\ntotal spent {pool.spent}"));
            }
            if (list.Count <= 1) list.Add(new MenuEntry("(no job point data yet. Press Refresh.)").Off());
            SetEntries(list);
            SetTitle("Job points");
            return;
        }

        ws.JobPointPools.TryGetValue(_job, out var p);
        var gifts = System.Array.Empty<System.Collections.Generic.KeyValuePair<ushort, (byte job, ushort next, byte level)>>();
        try { gifts = System.Linq.Enumerable.ToArray(ws.JobPoints); } catch { }
        list.Add(new MenuEntry($"{p.current} unspent  ({p.spent} spent, capacity {p.capacity})").Off());
        foreach (var kv in gifts.OrderBy(k => k.Key))
        {
            if (kv.Value.job != _job) continue;
            ushort id = kv.Key;
            var (_, next, level) = kv.Value;
            string name = GameData.JobPointGifts.TryGetValue(id, out var g) ? g.Name : $"gift #{id}";
            bool affordable = next > 0 && p.current >= next;
            var e = new MenuEntry($"{name,-24} lv{level}  (next {next})",
                affordable ? () => { _ctx.SpendJobPoint(id); Populate(); } : null,
                $"[b]{name}[/b]\n{GameData.Job(_job)}\n\nlevel {level}\nnext costs {next} JP\n" +
                $"you have {p.current}\n\n[color=#777]Enter buys one level. Type {id}.[/color]");
            if (!affordable) e.Off();
            list.Add(e);
        }
        if (list.Count == 1) list.Add(new MenuEntry("(no gifts recorded for this job)").Off());
        SetEntries(list);
        SetTitle($"Job points: {GameData.Job(_job)}");
    }
}

/// The auction-house category tree. Ids are the item_basic.aH column the search server filters on; the
/// names were matched to the live listing each id returns from this server, not copied from a wiki.
internal static class AuctionCategories
{
    public static readonly (byte Id, string Name)[] All =
    {
        (1, "Hand-to-Hand"), (2, "Dagger"), (3, "Sword"), (4, "Great Sword"), (5, "Axe"), (6, "Great Axe"),
        (7, "Scythe"), (8, "Polearm"), (9, "Katana"), (10, "Great Katana"), (11, "Club"), (12, "Staff"),
        (13, "Archery & Marksmanship"), (14, "Instruments"), (15, "Ammo & Quivers"), (16, "Shields"),
        (17, "Head"), (18, "Body"), (19, "Hands"), (20, "Legs"), (21, "Feet"), (22, "Neck"), (23, "Waist"),
        (24, "Earrings"), (25, "Rings"), (26, "Back"),
        (28, "White Magic"), (29, "Black Magic"), (30, "Summoning"), (31, "Ninjutsu"), (32, "Songs"),
        (33, "Medicines"), (34, "Furnishings"), (35, "Crystals"), (36, "Tarot Cards"), (37, "Cursed Gear"),
        (38, "Ores"), (39, "Ingots"), (40, "Cloth & Thread"), (41, "Leather"), (42, "Bones & Scales"),
        (43, "Lumber"), (44, "Alchemy Ingredients"), (45, "Geomancy"), (46, "Liquids"), (47, "Fishing Gear"),
        (48, "Grasses & Herbs"), (49, "Ninja Tools"), (50, "Beastmen Items"), (51, "Seafood & Kelp"),
        (52, "Meat Dishes"), (53, "Seafood Dishes"), (54, "Vegetable Dishes"), (55, "Soups & Curries"),
        (56, "Breads & Rice"), (57, "Sweets"), (58, "Drinks"), (59, "Cooking Ingredients"),
        (60, "Corsair Dice"), (61, "Automaton Attachments"), (62, "Grips"), (63, "Fireworks"),
        (64, "Monstrosity Faces"), (65, "Shells & Currency"),
    };
}

/// Browse the auction house by category. The category list, the item rows and the sale history all come
/// from the search server, so this works whether or not you are standing at an auction counter.
public partial class AuctionBrowseMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public AuctionBrowseMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Auction browse"; }
    protected override void Populate()
    {
        var list = new List<MenuEntry>();
        foreach (var (id, name) in AuctionCategories.All)
        {
            byte cat = id;
            list.Add(new MenuEntry(name, () => { _ctx.AhBrowse(cat); Manager.Open(new AuctionCategoryMenu(_ctx, cat, name)); }));
        }
        SetEntries(list);
        SetTitle("Auction browse");
    }
}

/// The items listed in one auction category, with how many singles and stacks are up.
public partial class AuctionCategoryMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly byte _cat;
    private readonly string _name;
    public AuctionCategoryMenu(MenuContext ctx, byte cat, string name)
    { _ctx = ctx; _cat = cat; _name = name; TitleText = name; }
    protected override bool UseDetail => true;
    protected override int ListWidth => 400;
    protected override void Populate()
    {
        var rows = _ctx.AhItems();
        var list = new List<MenuEntry>
        {
            new MenuEntry("Refresh", () => { _ctx.AhBrowse(_cat); Populate(); }),
            new MenuEntry($"[ {_ctx.AhStatus()} ]").Off(),
        };
        foreach (var row in rows)
        {
            ushort id = row.ItemId;
            var info = GameData.Items.TryGetValue(id, out var ii) ? ii : new GameData.ItemInfo(GameData.ItemName(id), "", "", 1, "");
            string counts = row.Stackable ? $"{row.SingleCount} single, {row.StackCount} stack" : $"{row.SingleCount} listed";
            list.Add(new MenuEntry($"{info.Name,-26} {counts}",
                () => { _ctx.AhHistory(id, false); Manager.Open(new AuctionItemMenu(_ctx, id, row.Stackable)); },
                $"[b]{info.Name}[/b]\n[color=#aaa]{counts}[/color]\n\n{info.Desc}"));
        }
        SetEntries(list);
        SetTitle($"{_name}  ({rows.Count})");
    }
}

/// One auction item: its recent sale prices, and the bid that buys it. The server never quotes an asking
/// price, so the history is the only guide to what a winning bid costs.
public partial class AuctionItemMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly ushort _id;
    private readonly bool _stackable;
    private bool _stack;
    public AuctionItemMenu(MenuContext ctx, ushort id, bool stackable)
    { _ctx = ctx; _id = id; _stackable = stackable; TitleText = GameData.ItemName(id); }
    protected override bool UseDetail => true;
    protected override int ListWidth => 400;
    protected override void Populate()
    {
        var sales = _ctx.AhSales();
        uint last = sales.Count > 0 ? sales[0].Price : 0;
        var list = new List<MenuEntry>();
        if (_stackable)
            list.Add(new MenuEntry(_stack ? "Unit: stack  (Enter for single)" : "Unit: single  (Enter for stack)",
                () => { _stack = !_stack; _ctx.AhHistory(_id, _stack); Populate(); }));
        list.Add(last > 0
            ? new MenuEntry($"Bid {last:N0} gil  (last sale price)", () => { _ctx.AuctionBid(_id, last, _stack); Manager.CloseAll(); })
            : new MenuEntry("Bid at last sale price  (no history yet)").Off());
        list.Add(new MenuEntry("Bid another amount...",
            () => Manager.Open(new AuctionPriceMenu(_ctx, $"Bid on {GameData.ItemName(_id)}", _stackable,
                (price, stack) => { _ctx.AuctionBid(_id, price, stack); Manager.CloseAll(); }))));
        list.Add(new MenuEntry($"[ {_ctx.AhStatus()} ]").Off());
        foreach (var sale in sales)
            list.Add(new MenuEntry($"{sale.Price,10:N0} gil   {sale.Seller} -> {sale.Buyer}", null,
                $"[b]{sale.Price:N0} gil[/b]\nsold by {sale.Seller}\nbought by {sale.Buyer}").Off());
        if (sales.Count == 0) list.Add(new MenuEntry("(no recorded sales)").Off());
        SetEntries(list);
        SetTitle($"{GameData.ItemName(_id)}  ({(_stack ? "stack" : "single")})");
    }
}

/// Player search (/sea and /who). Filters are held on the menu, the query runs on a background thread
/// against the search server, and the result rows refresh as they arrive. Race and nation ids follow the
/// same numbering the wire uses.
/// Search > Edit Comment: pick what the comment is about, then type it in the chat line (or leave it
/// empty to clear). The categories are the server's comment types.
public partial class SearchCommentMenu : MenuPanel
{
    internal static readonly (string Name, uint Type)[] Kinds =
    {
        ("Exp. party: seeking a party", 0x11), ("Exp. party: looking for members", 0x12), ("Exp. party: other", 0x13),
        ("Battle content: seeking a party", 0x21), ("Battle content: looking for members", 0x22), ("Battle content: other", 0x23),
        ("Missions and quests: seeking a party", 0x31), ("Missions and quests: looking for members", 0x32), ("Missions and quests: other", 0x33),
        ("Items: want to sell", 0x41), ("Items: want to buy", 0x42), ("Items: other", 0x43),
        ("Linkshell: looking for one", 0x51), ("Linkshell: recruiting", 0x52), ("Linkshell: other", 0x53),
        ("Looking for friends", 0x61), ("Others", 0x73),
    };
    private readonly MenuContext _ctx;
    public SearchCommentMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Search comment"; }
    protected override int ListWidth => 380;
    protected override void Populate()
    {
        var list = new List<MenuEntry>
        {
            new MenuEntry("Clear comment", () => { _ctx.SetSearchComment("", 0); Manager.CloseAll(); }),
        };
        foreach (var (name, type) in Kinds)
        {
            uint t = type;
            list.Add(new MenuEntry(name, () =>
            {
                _ctx.CaptureNextLine("Type your search comment and press Enter.", text => _ctx.SetSearchComment(text, t));
                Manager.CloseAll();
            }));
        }
        SetEntries(list);
        SetTitle("Search comment");
    }
}

public partial class SearchMenu : MenuPanel
{
    // The race filter is by people, 0 to 4 (the search server's own grouping); a result's race is the
    // model race, 1 to 8.
    private static readonly string[] RaceFilters = { "Hume", "Elvaan", "Tarutaru", "Mithra", "Galka" };
    private static readonly string[] Races =
        { "Hume M", "Hume F", "Elvaan M", "Elvaan F", "Tarutaru M", "Tarutaru F", "Mithra", "Galka" };
    private static readonly string[] Nations = { "San d'Oria", "Bastok", "Windurst" };

    private readonly MenuContext _ctx;
    private readonly Vellichor.Net.SearchClient.Query _q;
    public SearchMenu(MenuContext ctx, Vellichor.Net.SearchClient.Query? q = null)
    { _ctx = ctx; _q = q ?? new Vellichor.Net.SearchClient.Query(); TitleText = "Search"; }
    protected override bool UseDetail => true;
    protected override bool LiveRefresh => true;   // results land after the search is sent
    protected override int ListWidth => 460; // name + jobs + zone in one row

    // A comment category is named after its first comment type ("Items: want to sell" -> "Items").
    private string CommentLabel()
    {
        if (_q.CommentType is not uint ct) return "any";
        foreach (var (name, type) in SearchCommentMenu.Kinds)
            if ((type & 0xF0) == ct) { int c = name.IndexOf(':'); return c > 0 ? name[..c] : name; }
        return $"0x{ct:X2}";
    }

    private string LevelLabel() =>
        _q.MinLevel is null && _q.MaxLevel is null ? "any" : $"{_q.MinLevel ?? 1}-{_q.MaxLevel ?? 99}";

    protected override void Populate()
    {
        var list = new List<MenuEntry>
        {
            new MenuEntry("Search now", () => { _ctx.RunSearch(_q); Populate(); }),
            new MenuEntry("Edit comment...", () => Manager.Open(new SearchCommentMenu(_ctx)),
                "[b]Search comment[/b]\n\nWhat other players see next to your name in a search."),
            new MenuEntry($"Job:    {(_q.Job is byte j ? GameData.Job(j) : "any")}",
                () => Manager.Open(new SearchJobMenu(_ctx, _q))),
            new MenuEntry($"Level:  {LevelLabel()}", () => Manager.Open(new SearchLevelMenu(_ctx, _q))),
            new MenuEntry($"Race:   {(_q.Race is byte rc && rc < RaceFilters.Length ? RaceFilters[rc] : "any")}", () =>
            {
                _q.Race = _q.Race is null ? (byte)0 : _q.Race == RaceFilters.Length - 1 ? null : (byte)(_q.Race + 1);
                Populate();
            }),
            new MenuEntry($"Nation: {(_q.Nation is byte na && na < Nations.Length ? Nations[na] : "any")}", () =>
            {
                _q.Nation = _q.Nation is null ? (byte)0 : _q.Nation == Nations.Length - 1 ? null : (byte)(_q.Nation + 1);
                Populate();
            }),
            new MenuEntry($"Name:   {_q.Name ?? "any"}", () =>
            {
                Manager.CloseAll();
                _ctx.CaptureNextLine("Type the name (or its first letters) to search for.", text =>
                {
                    _q.Name = text.Trim().Length > 0 ? text.Trim() : null;
                    Manager.Open(new SearchMenu(_ctx, _q));
                });
            }),
            new MenuEntry($"Area:   {(_q.Areas.Length > 0 ? Vellichor.Render.ZoneCatalog.NameFor(_q.Areas[0]) ?? $"zone {_q.Areas[0]}" : "any")}", () =>
            {
                ushort here = _ctx.State()?.ZoneId ?? 0;
                _q.Areas = _q.Areas.Length > 0 || here == 0 ? System.Array.Empty<ushort>() : new[] { here };
                Populate();
            }),
            new MenuEntry($"Rank:   {(_q.MinRank is byte r0 ? $"{r0}-{_q.MaxRank}" : "any")}", () =>
            {
                (byte? lo, byte? hi) next = _q.MinRank switch
                {
                    null => (1, 3), 1 => (4, 6), 4 => (7, 10), _ => (null, null),
                };
                (_q.MinRank, _q.MaxRank) = next;
                Populate();
            }),
            new MenuEntry($"Linkshell: {(_q.LinkshellId is uint li ? $"#{li}" : "any")}", () =>
            {
                // Cycle through the linkshells worn (retail's "LS" and "LS2" search), then back to any.
                var ws = _ctx.State();
                var ids = new List<uint>();
                if (ws is not null)
                    foreach (var w in ws.LinkshellWorn)
                        if (w.Slot != 0 && ws.InventoryLinkshellId.TryGetValue((w.Bag, w.Slot), out var id) && !ids.Contains(id)) ids.Add(id);
                int at = _q.LinkshellId is uint cur ? ids.IndexOf(cur) : -1;
                _q.LinkshellId = at + 1 < ids.Count ? ids[at + 1] : null;
                Populate();
            }),
            new MenuEntry($"Unity:  {(_q.Flags is uint uf && uf >> 22 is > 0 and <= 11 ? UnityMenu.Leaders[(uf >> 22) - 1] : "any")}", () =>
            {
                // The server matches a unity in the flags entry's top bits (flags >> 22 against the member's
                // leader, 1 Pieuje to 11 Sylvie); cycle the eleven, then back to any.
                uint leader = _q.Flags is uint f ? f >> 22 : 0;
                _q.Flags = leader >= 11 ? null : (leader + 1) << 22;
                Populate();
            }),
            new MenuEntry($"Comment: {CommentLabel()}", () =>
            {
                // Cycle the categories the comment types fall in (0x10 to 0x70), then back to any.
                _q.CommentType = _q.CommentType is null ? 0x10u : _q.CommentType >= 0x70 ? null : _q.CommentType + 0x10;
                Populate();
            }),
            new MenuEntry("Clear filters", () =>
            {
                _q.Job = null; _q.MinLevel = null; _q.MaxLevel = null; _q.Race = null; _q.Nation = null; _q.Name = null;
                _q.Areas = System.Array.Empty<ushort>(); _q.MinRank = null; _q.MaxRank = null; _q.CommentType = null;
                _q.LinkshellId = null;
                Populate();
            }),
            new MenuEntry($"[ {_ctx.SearchStatus()} ]").Off(),
        };
        var found = _ctx.SearchResults();
        foreach (var r in found)
        {
            string zone = Vellichor.Render.ZoneCatalog.NameFor(r.Zone) ?? $"zone {r.Zone}";
            string jobs = r.SubJob > 0 ? $"{GameData.Job(r.MainJob)}{r.MainLvl}/{GameData.Job(r.SubJob)}{r.SubLvl}"
                                       : $"{GameData.Job(r.MainJob)}{r.MainLvl}";
            list.Add(new MenuEntry($"{r.Name,-16} {jobs,-14} {zone}", null,
                $"[b]{r.Name}[/b]\n{jobs}\n[color=#aaa]{zone}[/color]\n" +
                $"race {(r.Race is >= 1 and <= 8 ? Races[r.Race - 1] : r.Race.ToString())}  rank {r.Rank}\n" +
                $"[color=#777]id {r.Id}  flags {r.Flags1:X4}/{r.Flags2:X8}[/color]"));
        }
        SetEntries(list);
        SetTitle($"Search  ({found.Count} found)");
    }
}

/// Job filter for the player search. Job 0 clears the filter.
public partial class SearchJobMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly Vellichor.Net.SearchClient.Query _q;
    public SearchJobMenu(MenuContext ctx, Vellichor.Net.SearchClient.Query q) { _ctx = ctx; _q = q; TitleText = "Job filter"; }
    protected override void Populate()
    {
        var list = new List<MenuEntry> { new MenuEntry("Any job", () => { _q.Job = null; Manager.Back(); }) };
        for (byte j = 1; j <= 22; j++)
        {
            byte job = j;
            list.Add(new MenuEntry(GameData.Job(j), () => { _q.Job = job; Manager.Back(); }));
        }
        SetEntries(list);
        SetTitle("Search: job");
    }
}

/// Level-range filter. The ranges are the ones party searches actually use.
public partial class SearchLevelMenu : MenuPanel
{
    private static readonly (byte lo, byte hi)[] Bands =
    {
        (1, 10), (10, 20), (20, 30), (30, 40), (40, 50), (50, 60), (60, 70), (70, 80), (80, 90), (90, 99),
    };
    private readonly MenuContext _ctx;
    private readonly Vellichor.Net.SearchClient.Query _q;
    public SearchLevelMenu(MenuContext ctx, Vellichor.Net.SearchClient.Query q) { _ctx = ctx; _q = q; TitleText = "Level filter"; }
    protected override void Populate()
    {
        var list = new List<MenuEntry>
        {
            new MenuEntry("Any level", () => { _q.MinLevel = null; _q.MaxLevel = null; Manager.Back(); }),
        };
        foreach (var (lo, hi) in Bands)
        {
            byte a = lo, b = hi;
            list.Add(new MenuEntry($"{lo} - {hi}", () => { _q.MinLevel = a; _q.MaxLevel = b; Manager.Back(); }));
        }
        SetEntries(list);
        SetTitle("Search: level");
    }
}

/// Auction house. The server answers a WorkCheck with one packet per sale slot, so the seven listing rows
/// come straight out of WorldState.AuctionSales. Bidding on an arbitrary listing needs the category tree
/// the retail client ships in its DATs, which we do not have, so a bid is placed by item id against
/// something you already know: pick it out of your inventory, then pick a price.
public partial class AuctionMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public AuctionMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Auction"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>
        {
            new MenuEntry("Sell an item...", () => Manager.Open(new AuctionSellMenu(_ctx))),
            new MenuEntry("Browse and bid...", () => Manager.Open(new AuctionBrowseMenu(_ctx))),
            new MenuEntry("Bid on an item I own...", () => Manager.Open(new AuctionBidMenu(_ctx))),
            new MenuEntry("Refresh sales status", () => { _ctx.AuctionOpen(); Populate(); }),
        };
        int listed = 0;
        if (ws is not null)
        {
            var sales = System.Array.Empty<System.Collections.Generic.KeyValuePair<byte, (ushort item, byte qty, uint price, byte stat)>>();
            try { sales = System.Linq.Enumerable.ToArray(ws.AuctionSales); } catch { }
            foreach (var kv in sales.OrderBy(k => k.Key))
            {
                byte slot = kv.Key; var (id, qty, price, stat) = kv.Value;
                if (id == 0) continue;
                var info = GameData.Items.TryGetValue(id, out var ii) ? ii : new GameData.ItemInfo(GameData.ItemName(id), "", "", 1, "");
                string state = stat switch { 1 => "on sale", 2 => "SOLD", 3 => "expired", _ => $"stat {stat}" };
                list.Add(new MenuEntry($"{info.Name,-20} {price,9:N0}g  {state}",
                    () => { _ctx.AuctionCancel(slot); Manager.CloseAll(); },
                    $"[b]{info.Name}[/b]\n[color=#ffd76b]{price:N0} gil[/color]  x{qty}\n[color=#aaa]{state}[/color]\n\nEnter takes this listing back."));
                listed++;
            }
        }
        if (listed == 0) list.Add(new MenuEntry("(no active listings)").Off());
        SetEntries(list);
        SetTitle($"Auction  ({listed}/7 listed)");
    }
}

/// Pick an inventory item to put up for sale, then a price.
public partial class AuctionSellMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public AuctionSellMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Auction sell"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
            try
            {
                foreach (var kv in ws.Inventory)
                {
                    if (kv.Key.container != 0 || kv.Value == 0 || kv.Key.slot == 0) continue; // slot 0 = gil
                    ushort itemId = kv.Value;
                    byte slot = kv.Key.slot;
                    int qty = ws.InventoryQty.TryGetValue(kv.Key, out var q) ? q : 1;
                    var info = GameData.Items.TryGetValue(itemId, out var ii)
                        ? ii : new GameData.ItemInfo(GameData.ItemName(itemId), "", "", 1, "");
                    string label = qty > 1 ? $"{info.Name}  x{qty}" : info.Name;
                    bool stackable = qty > 1;
                    list.Add(new MenuEntry(label,
                        () => Manager.Open(new AuctionPriceMenu(_ctx, $"Sell {info.Name}", stackable,
                            (price, stack) => { _ctx.AuctionSell(slot, price, stack); Manager.CloseAll(); })),
                        $"[b]{info.Name}[/b]\n[color=#aaa]have {qty}[/color]\n\n{info.Desc}"));
                }
            }
            catch { }
        if (list.Count == 0) list.Add(new MenuEntry("(nothing to sell)").Off());
        SetEntries(list);
        SetTitle($"Auction sell  ({list.Count(e => e.Enabled)})");
    }
}

/// Pick an item id to bid on. Sourced from your inventory, which is the set of ids we can name reliably.
public partial class AuctionBidMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public AuctionBidMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Auction bid"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        var seen = new System.Collections.Generic.HashSet<ushort>();
        if (ws is not null)
            try
            {
                foreach (var kv in ws.Inventory)
                {
                    ushort itemId = kv.Value;
                    if (itemId == 0 || kv.Key.slot == 0 || !seen.Add(itemId)) continue;
                    var info = GameData.Items.TryGetValue(itemId, out var ii)
                        ? ii : new GameData.ItemInfo(GameData.ItemName(itemId), "", "", 1, "");
                    ushort id = itemId;
                    list.Add(new MenuEntry(info.Name,
                        () => Manager.Open(new AuctionPriceMenu(_ctx, $"Bid on {info.Name}", true,
                            (price, stack) => { _ctx.AuctionBid(id, price, stack); Manager.CloseAll(); })),
                        $"[b]{info.Name}[/b]\n[color=#aaa]item {id}[/color]\n\n{info.Desc}"));
                }
            }
            catch { }
        if (list.Count == 0) list.Add(new MenuEntry("(no known items to bid on)").Off());
        SetEntries(list);
        SetTitle($"Auction bid  ({list.Count(e => e.Enabled)})");
    }
}

/// A gil ladder. The retail client types a number on a keypad; a ladder is the same set of choices without
/// a text field, and every rung is a price a real listing actually uses.
public partial class AuctionPriceMenu : MenuPanel
{
    private static readonly uint[] Ladder =
        { 100, 500, 1_000, 5_000, 10_000, 25_000, 50_000, 100_000, 250_000, 500_000, 1_000_000, 5_000_000 };
    private readonly MenuContext _ctx;
    private readonly string _what;
    private readonly bool _stackable;
    private readonly System.Action<uint, bool> _commit;
    private bool _stack;
    public AuctionPriceMenu(MenuContext ctx, string what, bool stackable, System.Action<uint, bool> commit)
    { _ctx = ctx; _what = what; _stackable = stackable; _commit = commit; TitleText = what; }
    protected override void Populate()
    {
        var list = new List<MenuEntry>();
        if (_stackable)
            list.Add(new MenuEntry(_stack ? "Unit: stack  (Enter for single)" : "Unit: single  (Enter for stack)",
                () => { _stack = !_stack; Populate(); }));
        foreach (uint price in Ladder)
        {
            uint p = price;
            list.Add(new MenuEntry($"{p,11:N0} gil", () => _commit(p, _stack)));
        }
        SetEntries(list);
        SetTitle($"{_what}  ({(_stack ? "stack" : "single")})");
    }
}

/// Job change: pick the main job, then the support job. The server only allows this in a Mog House or at
/// a nomad moogle, and rejects it elsewhere.
public partial class JobChangeMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly byte _main;   // 0 = choosing main, else choosing sub for this main
    public JobChangeMenu(MenuContext ctx, byte main = 0) { _ctx = ctx; _main = main; TitleText = "Job"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        for (byte j = 1; j <= 22; j++)
        {
            byte job = j;
            int lvl = ws is not null && ws.JobLevels.TryGetValue(j, out var l) ? l : 0;
            string label = $"{GameData.Job(j),-5} {(lvl > 0 ? "Lv" + lvl : "-")}";
            if (_main == 0)
                list.Add(new MenuEntry(label, () => Manager.Open(new JobChangeMenu(_ctx, job))));
            else
                list.Add(new MenuEntry(label, () => { _ctx.ChangeJob(_main, job); Manager.CloseAll(); }));
        }
        if (_main != 0) list.Insert(0, new MenuEntry($"Support job for {GameData.Job(_main)}").Off());
        SetEntries(list);
        SetTitle(_main == 0 ? "Change job: main" : $"Change job: {GameData.Job(_main)} / sub");
    }
}

/// Macro palettes (retail-style): Ctrl and Alt books of ten slots. Confirm fires the macro; the same
/// slots are bound to Ctrl+1..0 and Alt+1..0 in game.
public partial class MacrosMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly int _palette;
    public MacrosMenu(MenuContext ctx, int palette = 0) { _ctx = ctx; _palette = palette; TitleText = "Macros"; }
    protected override bool UseDetail => true;
    protected override bool LiveRefresh => true;   // editing a slot changes rows under us
    protected override void Populate()
    {
        var M = typeof(Vellichor.Controls.Macros);
        int book = Vellichor.Controls.Macros.CurrentBook, set = Vellichor.Controls.Macros.CurrentSet;
        var list = new List<MenuEntry>
        {
            new($"Book {book}, set {set}  (change...)", () => Manager.Open(new MacroBookMenu(_ctx))),
            new($"Switch to {Vellichor.Controls.Macros.PaletteName(_palette == 0 ? 1 : 0)} bar",
                () => { Manager.Back(); Manager.Open(new MacrosMenu(_ctx, _palette == 0 ? 1 : 0)); }),
        };
        for (int i = 0; i < Vellichor.Controls.Macros.Slots; i++)
        {
            int slot = i;
            var m = Vellichor.Controls.Macros.Get(_palette, i);
            string key = $"{Vellichor.Controls.Macros.PaletteName(_palette)}+{(i + 1) % 10}";
            string label = string.IsNullOrEmpty(m.Name) ? "(empty)" : m.Name;
            string detail = m.Lines.Count == 0 ? "[color=#888](empty slot)[/color]"
                : $"[b]{m.Name}[/b]\n[color=#aaa]{key}[/color]\n\n" + string.Join("\n", m.Lines);
            list.Add(new MenuEntry($"{key,-8} {label}", () => Manager.Open(new MacroSlotMenu(_ctx, _palette, slot)), detail));
        }
        SetEntries(list);
        SetTitle($"Macros  (book {book} set {set}, {Vellichor.Controls.Macros.PaletteName(_palette)})");
    }
}

/// Which macro book and set the keys are bound to. Retail has 40 books of 10 sets; changing the set swaps
/// both bars at once.
public partial class MacroBookMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly int _book;   // 0 = the book list
    public MacroBookMenu(MenuContext ctx, int book = 0) { _ctx = ctx; _book = book; TitleText = book == 0 ? "Macro books" : $"Book {book}"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var list = new List<MenuEntry>();
        if (_book == 0)
        {
            for (int b = 1; b <= Vellichor.Controls.Macros.Books; b++)
            {
                int bb = b, used = 0;
                for (int t = 1; t <= Vellichor.Controls.Macros.SetsPerBook; t++) used += Vellichor.Controls.Macros.FilledIn(b, t);
                string mark = b == Vellichor.Controls.Macros.CurrentBook ? "  (in use)" : "";
                list.Add(new MenuEntry($"Book {b,-3}{(used > 0 ? $"{used} macros" : "empty"),-12}{mark}",
                                       () => Manager.Open(new MacroBookMenu(_ctx, bb))));
            }
            SetEntries(list);
            return;
        }
        for (int t = 1; t <= Vellichor.Controls.Macros.SetsPerBook; t++)
        {
            int tt = t;
            int used = Vellichor.Controls.Macros.FilledIn(_book, t);
            bool here = _book == Vellichor.Controls.Macros.CurrentBook && t == Vellichor.Controls.Macros.CurrentSet;
            list.Add(new MenuEntry($"Set {t,-3}{(used > 0 ? $"{used} macros" : "empty"),-12}{(here ? "  (in use)" : "")}",
                () =>
                {
                    Vellichor.Controls.Macros.UseBook(_book);
                    Vellichor.Controls.Macros.UseSet(tt);
                    Manager.Back();
                }));
        }
        SetEntries(list);
    }
}

/// One macro slot: run it, rename it, add a line, or clear it. Retail's editor is a grid of text boxes;
/// this types one line at a time through the chat box, which is the text entry this client has.
public partial class MacroSlotMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly int _palette, _slot;
    public MacroSlotMenu(MenuContext ctx, int palette, int slot)
    {
        _ctx = ctx; _palette = palette; _slot = slot;
        TitleText = $"{Vellichor.Controls.Macros.PaletteName(palette)}+{(slot + 1) % 10}";
    }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var m = Vellichor.Controls.Macros.Get(_palette, _slot);
        var list = new List<MenuEntry>();
        if (m.Lines.Count > 0)
            list.Add(new MenuEntry($"Run \"{m.Name}\"", () => { _ctx.RunMacro(_palette, _slot); Manager.CloseAll(); }));
        list.Add(new MenuEntry("Rename...", () =>
        {
            Manager.CloseAll();
            _ctx.CaptureNextLine("Type a name for this macro.", text =>
                Vellichor.Controls.Macros.Set(_palette, _slot, text.Trim(), m.Lines));
        }));
        if (m.Lines.Count < Vellichor.Controls.Macros.MaxLines)
            list.Add(new MenuEntry("Add a line...", () =>
            {
                Manager.CloseAll();
                _ctx.CaptureNextLine("Type the command line to add (for example /echo hello).", text =>
                {
                    var lines = new List<string>(m.Lines) { text.Trim() };
                    Vellichor.Controls.Macros.Set(_palette, _slot, m.Name.Length > 0 ? m.Name : text.Trim(), lines);
                });
            }));
        if (m.Lines.Count > 0 || m.Name.Length > 0)
            list.Add(new MenuEntry("Clear this slot", () =>
            {
                Vellichor.Controls.Macros.Set(_palette, _slot, "", System.Array.Empty<string>());
                Manager.Back();
            }));
        list.Add(new MenuEntry("- lines -").Off());
        foreach (var l in m.Lines) list.Add(new MenuEntry($"  {l}").Off());
        if (m.Lines.Count == 0) list.Add(new MenuEntry("  (none)").Off());
        SetEntries(list);
    }
}

/// The Mog House services the moogle offers: rearranging furniture, gardening, and the three things the
/// 0x0CB command covers (opening the room to visitors, closing it, and remodelling the second floor).
/// The server refuses every one of them unless the character is standing in their own Mog House.
public partial class MogHouseMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public MogHouseMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Mog House"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        bool inside = ws is not null && ws.MogHouseModel != 0;
        var list = new List<MenuEntry>
        {
            new("Layout", () => Manager.Open(new MogLayoutMenu(_ctx))),
            new("Gardening", () => Manager.Open(new MogGardenMenu(_ctx))),
            new("Remodel", () => Manager.Open(new MogRemodelMenu(_ctx))),
            new("Open Mog House", () => { _ctx.MogCommand(1, 0); Manager.Back(); }),
            new("Close Mog House", () => { _ctx.MogCommand(2, 1); Manager.Back(); }),
        };
        if (!inside) { foreach (var e in list) e.Off(); list.Insert(0, new MenuEntry("(stand in your Mog House)").Off()); }
        SetEntries(list);
    }
}

/// Second-floor decoration style. The server stores it in two bits of mhflag and forces a rezone when it
/// changes while you are upstairs. The Patio needs its design document key item.
public partial class MogRemodelMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public MogRemodelMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Remodel"; }
    protected override void Populate() => SetEntries(new[]
    {
        new MenuEntry("San d'Orian style", () => { _ctx.MogCommand(5, 615); Manager.CloseAll(); }),
        new MenuEntry("Bastokan style",    () => { _ctx.MogCommand(5, 616); Manager.CloseAll(); }),
        new MenuEntry("Windurstian style", () => { _ctx.MogCommand(5, 617); Manager.CloseAll(); }),
        new MenuEntry("Mog Patio",         () => { _ctx.MogCommand(5, 618); Manager.CloseAll(); }),
    });
}

/// Item ids the Mog House cares about. The server keeps the same three lists: the pots gardening runs in,
/// the seeds that can be planted, and the crystal range a sprout can be fed.
internal static class MogItems
{
    internal static readonly ushort[] Pots = { 216, 217, 218, 219, 220, 221, 3744, 3745, 3746, 3747 };
    internal static readonly ushort[] Seeds = { 572, 573, 574, 575, 1236, 1237, 1238, 2235 };
    internal static bool IsPot(ushort id) => System.Array.IndexOf(Pots, id) >= 0;
    internal static bool IsSeed(ushort id) => System.Array.IndexOf(Seeds, id) >= 0;
    internal static bool IsCrystal(ushort id) => id is >= 4096 and <= 4111;
    /// Furniture lives in the two Mog Safes and nowhere else.
    internal static readonly byte[] Safes = { 1, 9 };

    /// Every furnishing in the Mog Safes, newest bag first, as (container, slot, item id).
    internal static List<(byte container, byte slot, ushort id)> Furniture(XiHeadless.Game.WorldState? ws)
    {
        var found = new List<(byte, byte, ushort)>();
        if (ws is null) return found;
        try
        {
            foreach (var kv in System.Linq.Enumerable.ToArray(ws.Inventory))
            {
                if (System.Array.IndexOf(Safes, kv.Key.container) < 0 || kv.Key.slot == 0) continue;
                string type = GameData.Items.TryGetValue(kv.Value, out var i) ? i.Type : "";
                if (type is "Furnishing" or "Flowerpot" or "Mannequin" || IsPot(kv.Value))
                    found.Add((kv.Key.container, kv.Key.slot, kv.Value));
            }
        }
        catch { }
        found.Sort((a, b) => a.Item1 != b.Item1 ? a.Item1 - b.Item1 : a.Item2 - b.Item2);
        return found;
    }

    /// The eleven gardening stages, by the server's FLOWERPOT_STAGE_TYPE order.
    internal static string Stage(byte stage) => stage switch
    {
        0 => "empty",
        1 => "just planted",
        2 or 3 => "first sprouts",
        4 => "first sprouts (feed a crystal)",
        5 or 6 => "second sprouts",
        7 => "second sprouts (feed a crystal)",
        8 or 9 => "third sprouts",
        10 => "ready to harvest",
        11 => "wilted",
        _ => $"stage {stage}",
    };
}

/// Furnishings in the Mog Safes, each showing whether it is out on the floor and where. Picking one opens
/// the placement editor.
public partial class MogLayoutMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public MogLayoutMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Layout"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        foreach (var (c, s, id) in MogItems.Furniture(ws))
        {
            var p = ws?.FurnitureAt(c, s);
            string where = p is null ? "" : p.Value.Installed
                ? $"  (out: {(p.Value.SecondFloor ? "2F" : "1F")} col {p.Value.Col} row {p.Value.Row} level {p.Value.Level})"
                : "  (in the bag)";
            byte cc = c, ss = s; ushort iid = id;
            bool mannequin = GameData.Items.TryGetValue(id, out var fi) && fi.Type == "Mannequin";
            list.Add(new MenuEntry($"{GameData.ItemName(id)}{where}",
                () => Manager.Open(mannequin
                    ? new MogMannequinMenu(_ctx, iid, cc, ss)
                    : (MenuPanel)new MogFurnitureMenu(_ctx, iid, cc, ss))));
        }
        if (list.Count == 0) list.Add(new MenuEntry("(no furnishings in your Mog Safe)").Off());
        else list.Add(new MenuEntry("Finished rearranging", () => { _ctx.MogLayoutDone(); Manager.Back(); }));
        SetEntries(list);
    }
}

/// Put one furnishing down or take it back. The grid rows each advance by one on Enter and wrap, which is
/// the whole placement UI: retail drags the piece around the room, and we have no room model to drag in.
public partial class MogFurnitureMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly ushort _id; private readonly byte _container, _slot;
    private byte _col, _level, _row, _rot; private bool _second;
    private bool _loaded;

    public MogFurnitureMenu(MenuContext ctx, ushort id, byte container, byte slot)
    { _ctx = ctx; _id = id; _container = container; _slot = slot; TitleText = GameData.ItemName(id); }

    /// The three rectangles the server accepts on the ground floor, and the one upstairs.
    private bool CellValid() => _second
        ? _row <= 25 && _col <= 91
        : (_row <= 23 && _col <= 5) || (_row is >= 18 and <= 23 && _col is >= 6 and <= 13) || (_row <= 23 && _col is >= 14 and <= 19);

    protected override void Populate()
    {
        var ws = _ctx.State();
        var p = ws?.FurnitureAt(_container, _slot);
        if (!_loaded && p is not null)
        {
            // Start from where the piece already sits, so nudging one axis keeps the rest.
            _loaded = true; _col = p.Value.Col; _level = p.Value.Level; _row = p.Value.Row;
            _rot = p.Value.Rotation; _second = p.Value.SecondFloor;
        }
        bool placed = p?.Installed == true;
        var list = new List<MenuEntry>
        {
            new($"Floor: {(_second ? "2nd" : "1st")}", () => { _second = !_second; Populate(); }),
            new($"Column: {_col}", () => { _col = (byte)((_col + 1) % (_second ? 92 : 20)); Populate(); }),
            new($"Row: {_row}", () => { _row = (byte)((_row + 1) % (_second ? 26 : 24)); Populate(); }),
            new($"Level: {_level}", () => { _level = (byte)((_level + 1) % 10); Populate(); }),
            new($"Rotation: {_rot}", () => { _rot = (byte)((_rot + 1) % 4); Populate(); }),
        };
        var place = new MenuEntry(placed ? "Move it here" : "Put it here",
            () => { _ctx.MogPlace(_id, _container, _slot, _second, _col, _level, _row, _rot); Manager.Back(); });
        if (!CellValid()) { place = new MenuEntry("Put it here  (no space there)"); place.Off(); }
        list.Add(place);
        if (placed) list.Add(new MenuEntry("Back into the bag",
            () => { _ctx.MogStore(_id, _container, _slot); Manager.Back(); }));
        SetEntries(list);
        SetTitle($"{GameData.ItemName(_id)}  ({(placed ? "out" : "in the bag")})");
    }
}

/// The flowerpots you own, with what is growing in each.
public partial class MogGardenMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public MogGardenMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Gardening"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        foreach (var (c, s, id) in MogItems.Furniture(ws))
        {
            if (!MogItems.IsPot(id)) continue;
            var pot = ws?.PotAt(c, s);
            string state = pot is null ? "" : $"  ({MogItems.Stage(pot.Value.Stage)}{(pot.Value.Dried ? ", dried" : "")})";
            byte cc = c, ss = s; ushort iid = id;
            list.Add(new MenuEntry($"{GameData.ItemName(id)}{state}",
                () => Manager.Open(new MogPotMenu(_ctx, iid, cc, ss))));
        }
        if (list.Count == 0) list.Add(new MenuEntry("(no flowerpots in your Mog Safe)").Off());
        SetEntries(list);
    }
}

/// One pot: examine it, feed it a seed or a crystal, harvest it, or dry it out.
public partial class MogPotMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly ushort _id; private readonly byte _container, _slot;
    public MogPotMenu(MenuContext ctx, ushort id, byte container, byte slot)
    { _ctx = ctx; _id = id; _container = container; _slot = slot; TitleText = GameData.ItemName(id); }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var pot = ws?.PotAt(_container, _slot);
        byte stage = pot?.Stage ?? 0;
        var list = new List<MenuEntry>
        {
            new("Examine", () => _ctx.MogPlantCheck(_id, _container, _slot)),
        };
        if (stage == 0)
            list.Add(new MenuEntry("Plant a seed", () => Manager.Open(new MogFeedMenu(_ctx, _id, _container, _slot, seeds: true))));
        else
        {
            list.Add(new MenuEntry("Feed a crystal", () => Manager.Open(new MogFeedMenu(_ctx, _id, _container, _slot, seeds: false))));
            var harvest = new MenuEntry("Harvest", () => { _ctx.MogPlantCrop(_id, _container, _slot, false); Manager.Back(); });
            if (stage != 10) { harvest = new MenuEntry("Harvest  (not ready)"); harvest.Off(); }
            list.Add(harvest);
            list.Add(new MenuEntry("Throw the crop away", () => { _ctx.MogPlantCrop(_id, _container, _slot, true); Manager.Back(); }));
            if (pot?.Dried == false && stage is > 1 and < 11)
                list.Add(new MenuEntry("Dry the plant", () => { _ctx.MogPlantStop(_id, _container, _slot); Manager.Back(); }));
        }
        SetEntries(list);
        SetTitle($"{GameData.ItemName(_id)}  ({MogItems.Stage(stage)})");
    }
}

/// Picker of the seeds (or crystals) you are carrying, to hand the moogle for one pot.
public partial class MogFeedMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly ushort _pot; private readonly byte _container, _slot; private readonly bool _seeds;
    public MogFeedMenu(MenuContext ctx, ushort pot, byte container, byte slot, bool seeds)
    { _ctx = ctx; _pot = pot; _container = container; _slot = slot; _seeds = seeds; TitleText = seeds ? "Seeds" : "Crystals"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
            try
            {
                var rows = new List<(byte c, byte s, ushort id)>();
                foreach (var kv in System.Linq.Enumerable.ToArray(ws.Inventory))
                {
                    if (kv.Key.slot == 0) continue;
                    if (_seeds ? MogItems.IsSeed(kv.Value) : MogItems.IsCrystal(kv.Value))
                        rows.Add((kv.Key.container, kv.Key.slot, kv.Value));
                }
                rows.Sort((a, b) => a.c != b.c ? a.c - b.c : a.s - b.s);
                foreach (var (c, s, id) in rows)
                {
                    byte cc = c, ss = s; ushort iid = id;
                    ushort qty = ws.InventoryQty.TryGetValue((c, s), out var q) ? q : (ushort)1;
                    list.Add(new MenuEntry($"{GameData.ItemName(id)} x{qty}  ({GameData.Container(c)})",
                        () => { _ctx.MogPlantAdd(_pot, _container, _slot, iid, cc, ss); Manager.Back(); }));
                }
            }
            catch { }
        if (list.Count == 0) list.Add(new MenuEntry(_seeds ? "(no seeds)" : "(no crystals)").Off());
        SetEntries(list);
    }
}

/// A mannequin's eight pieces. The server dresses one only from Storage and records the Storage slot it
/// took each piece from in the mannequin's own extra data, byte 10 + piece, which is what this reads.
public partial class MogMannequinMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly ushort _id; private readonly byte _container, _slot;
    /// The 0x03B piece order, and the equipment slot each one matches for the fits-this-slot filter.
    internal static readonly (string name, int equipSlot)[] Pieces =
    {
        ("Main", 0), ("Sub", 1), ("Ranged", 2), ("Head", 4),
        ("Body", 5), ("Hands", 6), ("Legs", 7), ("Feet", 8),
    };
    public MogMannequinMenu(MenuContext ctx, ushort id, byte container, byte slot)
    { _ctx = ctx; _id = id; _container = container; _slot = slot; TitleText = GameData.ItemName(id); }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        byte[]? ex = ws is not null && ws.ItemExtra.TryGetValue((_container, _slot), out var e) ? e : null;
        var list = new List<MenuEntry>();
        for (int i = 0; i < Pieces.Length; i++)
        {
            int piece = i;
            byte storageSlot = ex is not null && ex.Length > 10 + i ? ex[10 + i] : (byte)0;
            ushort worn = storageSlot != 0 && ws is not null && ws.Inventory.TryGetValue((2, storageSlot), out var wid) ? wid : (ushort)0;
            string shown = worn != 0 ? GameData.ItemName(worn) : "(empty)";
            list.Add(new MenuEntry($"{Pieces[i].name,-7} {shown}",
                () => Manager.Open(new MogMannequinPieceMenu(_ctx, _id, _container, _slot, piece))));
        }
        list.Add(new MenuEntry("Take everything off",
            () => { _ctx.MannequinStrip(_container, _slot); Manager.Back(); }));
        SetEntries(list);
        SetTitle(GameData.ItemName(_id));
    }
}

/// Storage items that fit one mannequin piece. Storage is the only container the server will dress from.
public partial class MogMannequinPieceMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly ushort _id; private readonly byte _container, _slot; private readonly int _piece;
    public MogMannequinPieceMenu(MenuContext ctx, ushort id, byte container, byte slot, int piece)
    { _ctx = ctx; _id = id; _container = container; _slot = slot; _piece = piece;
      TitleText = MogMannequinMenu.Pieces[piece].name; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        int equipSlot = MogMannequinMenu.Pieces[_piece].equipSlot;
        var list = new List<MenuEntry>
        {
            new("(take this piece off)", () => { _ctx.MannequinDress(_container, _slot, (byte)_piece, 0, false); Manager.Back(); }),
        };
        if (ws is not null)
            try
            {
                foreach (var kv in System.Linq.Enumerable.ToArray(ws.Inventory))
                {
                    if (kv.Key.container != 2 || kv.Key.slot == 0) continue;   // Storage only
                    if (!GameData.CanEquip(kv.Value, equipSlot)) continue;
                    byte ss = kv.Key.slot;
                    list.Add(new MenuEntry(GameData.ItemName(kv.Value),
                        () => { _ctx.MannequinDress(_container, _slot, (byte)_piece, ss, true); Manager.Back(); }));
                }
            }
            catch { }
        if (list.Count == 1) list.Add(new MenuEntry("(nothing in Storage fits this piece)").Off());
        SetEntries(list);
        SetTitle($"{MogMannequinMenu.Pieces[_piece].name}  ({list.Count - 1})");
    }
}

/// What /check told us about another player: their jobs, their linkshell, and every piece they wear.
/// The server sends it in two packets (the general page and the gear), so this page fills in as they land.
public partial class CheckMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly string _name;
    public CheckMenu(MenuContext ctx, string name) { _ctx = ctx; _name = name; TitleText = $"Check {name}"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null || ws.InspectId == 0) { list.Add(new MenuEntry("(waiting for the server)").Off()); SetEntries(list); return; }
        string main = GameData.Job(ws.InspectMainJob), sub = GameData.Job(ws.InspectSubJob);
        list.Add(new MenuEntry(ws.InspectMainLevel == 0
            ? "Job: hidden (anonymous)"
            : $"Job: {main}{ws.InspectMainLevel}" + (ws.InspectSubJob != 0 ? $" / {sub}{ws.InspectSubLevel}" : "")).Off());
        if (ws.InspectMasterLevel > 0) list.Add(new MenuEntry($"Master level: {ws.InspectMasterLevel}").Off());
        if (ws.InspectLinkshell.Length > 0) list.Add(new MenuEntry($"Linkshell: {ws.InspectLinkshell}").Off());
        list.Add(new MenuEntry("- equipment -").Off());
        for (byte slot = 0; slot < 16; slot++)
            if (ws.InspectGear.TryGetValue(slot, out var item))
                list.Add(new MenuEntry($"{GameData.SlotName[slot],-7} {GameData.ItemName(item)}").Off());
        if (ws.InspectGear.Count == 0) list.Add(new MenuEntry("  (nothing visible)").Off());
        SetEntries(list);
        SetTitle($"Check {_name}");
    }
}

/// Walking into a Mog House door asks where to go, as retail does. "The area you came in from" always
/// works; the server also offers the floor change and the Mog Garden when they are unlocked.
public partial class MogExitMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly string _town;
    public MogExitMenu(MenuContext ctx, string town) { _ctx = ctx; _town = town; TitleText = "Leave the Mog House?"; }
    protected override void Populate() => SetEntries(new[]
    {
        new MenuEntry($"Exit to {_town}", () => { _ctx.MogExit(0); Manager.CloseAll(); }),
        new MenuEntry("Mog Garden", () => { _ctx.MogExit(127); Manager.CloseAll(); },
            "Needs the Mog Garden unlocked; the server ignores the request otherwise."),
        new MenuEntry("Stay", () => Manager.CloseAll()),
    });
}

/// <summary>
/// An NPC's question, labelled the way the event script labels it: the dialog entry's first line is the
/// prompt, the rest are the options. Picking one answers with its index; backing out answers with -1,
/// which the event reads as a cancel. Options the script masked off stay listed but cannot be picked, so
/// every index still means what the script expects.
/// </summary>
public partial class EventMenu : MenuPanel
{
    private readonly string[] _options;
    private readonly int _mask;
    private readonly System.Action<int> _answer;
    private bool _answered;

    public EventMenu(string prompt, string[] options, int mask, System.Action<int> answer)
    {
        TitleText = prompt;
        _options = options;
        _mask = mask;
        _answer = answer;
    }

    protected override void Populate()
    {
        var rows = new MenuEntry[_options.Length];
        for (int i = 0; i < _options.Length; i++)
        {
            int n = i;
            rows[i] = new MenuEntry(_options[i], () => Answer(n));
            if (i < 31 && (_mask & (1 << i)) != 0) rows[i].Off();
        }
        SetEntries(rows);
    }

    private void Answer(int n)
    {
        if (_answered) return;
        _answered = true;
        Manager.Back();
        _answer(n);
    }

    public override void OnBack() => Answer(-1);
}

/// Handing items to an NPC, as a quest turn-in: pick up to eight stacks (Enter on a stack adds one more of
/// it, up to what you hold; on an offered row it takes one back), and gil if the NPC wants it, then hand
/// them over in one 0x036. Gil travels as inventory slot 0 with the amount as its quantity.
public partial class NpcTradeMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly string _npc;
    private readonly List<(byte Slot, ushort Item, uint Qty)> _offer;
    private uint _gil;
    public NpcTradeMenu(MenuContext ctx, string npc) : this(ctx, npc, new(), 0) { }
    private NpcTradeMenu(MenuContext ctx, string npc, List<(byte, ushort, uint)> offer, uint gil)
    { _ctx = ctx; _npc = npc; _offer = offer; _gil = gil; TitleText = $"Give to {npc}"; }
    protected override bool UseDetail => true;

    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        for (int i = 0; i < _offer.Count; i++)
        {
            int k = i;
            var o = _offer[i];
            list.Add(new MenuEntry($"> {GameData.ItemName(o.Item)}  x{o.Qty}", () => Take(k), "Offered. Enter takes one back."));
        }
        list.Add(new MenuEntry(_gil > 0 ? $"> {_gil:N0} gil" : $"Gil...  (have {ws?.Gil ?? 0:N0})", () =>
        {
            // The amount is typed in the chat box, which needs the menus closed; the offer comes back with it.
            var mgr = Manager;
            mgr.CloseAll();
            _ctx.CaptureNextLine("How much gil? (0 for none)", text =>
            {
                uint have = _ctx.State()?.Gil ?? 0;
                uint amount = uint.TryParse(text.Trim().Replace(",", ""), out var g) ? System.Math.Min(g, have) : _gil;
                mgr.Open(new NpcTradeMenu(_ctx, _npc, _offer, amount));
            });
        }, "Gil to hand over with the items. Enter, then type the amount."));
        int count = _offer.Count + (_gil > 0 ? 1 : 0);
        list.Add(count > 0
            ? new MenuEntry($"Hand over {count} item{(count == 1 ? "" : "s")}", () =>
            {
                var items = new List<(byte Slot, uint Qty)>();
                if (_gil > 0) items.Add((0, _gil));
                items.AddRange(_offer.Select(o => (o.Slot, o.Qty)));
                _ctx.TradeNpc(items);
                Manager.CloseAll();
            })
            : new MenuEntry("Hand over  (pick items below)").Off());
        if (ws is not null)
            try
            {
                foreach (var kv in ws.Inventory.OrderBy(kv => kv.Key.slot))
                {
                    if (kv.Key.container != 0 || kv.Value == 0 || kv.Key.slot == 0) continue;
                    ushort id = kv.Value; byte slot = kv.Key.slot;
                    uint have = ws.InventoryQty.TryGetValue(kv.Key, out var q) ? (uint)q : 1;
                    int at = _offer.FindIndex(o => o.Slot == slot);
                    uint offered = at >= 0 ? _offer[at].Qty : 0;
                    var row = new MenuEntry(have > 1 ? $"{GameData.ItemName(id)}  x{have}" : GameData.ItemName(id),
                        () => Add(slot, id, have), $"[b]{GameData.ItemName(id)}[/b]\n[color=#aaa]have {have}, offered {offered}[/color]");
                    if (offered >= have || (at < 0 && _offer.Count >= 8)) row.Off();
                    list.Add(row);
                }
            }
            catch { }
        SetEntries(list);
        SetTitle($"Give to {_npc}  ({_offer.Count}/8)");
    }

    private void Add(byte slot, ushort item, uint have)
    {
        int at = _offer.FindIndex(o => o.Slot == slot);
        if (at >= 0) { if (_offer[at].Qty < have) _offer[at] = _offer[at] with { Qty = _offer[at].Qty + 1 }; }
        else if (_offer.Count < 8) _offer.Add((slot, item, 1));
        Populate();
    }

    private void Take(int k)
    {
        if (_offer[k].Qty > 1) _offer[k] = _offer[k] with { Qty = _offer[k].Qty - 1 };
        else _offer.RemoveAt(k);
        Populate();
    }
}

/// PUP's Automaton page: head, frame, the twelve attachment slots, then HP/MP, skills and stats, as the
/// server last sent them (0x044). Enter on the head or frame lists the owned ones to swap in; on an empty
/// attachment slot it lists the owned attachments not yet attached; on an attachment it removes it (0x102).
public partial class AutomatonMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public AutomatonMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Automaton"; }
    protected override bool LiveRefresh => true;

    protected override void Populate()
    {
        var list = new List<MenuEntry>();
        if (_ctx.State()?.Automaton is not { } a)
        {
            list.Add(new MenuEntry("(the server has not sent the automaton yet)").Off());
            SetEntries(list);
            return;
        }
        string Part(int item, int id) => id == 0 ? "(none)" : GameData.ItemName((ushort)item);
        list.Add(new MenuEntry($"Name: {a.Name}").Off());
        list.Add(new MenuEntry($"Head: {Part(0x2000 + a.Head, a.Head)}", () => Manager.Open(new AutomatonPartMenu(_ctx, 0))));
        list.Add(new MenuEntry($"Frame: {Part(0x2000 + a.Frame, a.Frame)}", () => Manager.Open(new AutomatonPartMenu(_ctx, 1))));
        for (int i = 0; i < 12; i++)
        {
            int slot = i + 2; byte cur = a.Attachments[i];
            list.Add(cur == 0
                ? new MenuEntry($"Attachment {i + 1}: (none)", () => Manager.Open(new AutomatonPartMenu(_ctx, slot)))
                : new MenuEntry($"Attachment {i + 1}: {Part(0x2100 + cur, cur)}", () => _ctx.SetAutomatonPart(slot, cur, false), "Enter removes it."));
        }
        list.Add(new MenuEntry($"HP {a.Hp}/{a.MaxHp}   MP {a.Mp}/{a.MaxMp}").Off());
        list.Add(new MenuEntry($"Melee {a.Skills[0]}/{a.Skills[1]}   Ranged {a.Skills[2]}/{a.Skills[3]}   Magic {a.Skills[4]}/{a.Skills[5]}").Off());
        string[] stat = { "STR", "DEX", "VIT", "AGI", "INT", "MND", "CHR" };
        for (int i = 0; i < 7; i++)
        {
            int bonus = a.Stats[2 * i + 1];
            list.Add(new MenuEntry($"{stat[i]} {a.Stats[2 * i]}{(bonus != 0 ? $" +{bonus}" : "")}").Off());
        }
        SetEntries(list);
        SetTitle(a.Name.Length > 0 ? $"Automaton: {a.Name}" : "Automaton");
    }
}

/// Blue Magic > Set Spells: the twenty slots as the server last sent them (0x044), each a spell id minus 512.
/// Enter on a set spell removes it; on an empty slot it lists the known blue magic to set there (0x102).
public partial class BluSetSpellsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public BluSetSpellsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Set Spells"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var set = _ctx.State()?.BluSetSpells ?? System.Array.Empty<byte>();
        var list = new List<MenuEntry>();
        if (set.Length == 0) list.Add(new MenuEntry("(the server has not sent the set spells yet)").Off());
        for (int i = 0; i < set.Length; i++)
        {
            ushort id = (ushort)(512 + set[i]);
            string name = set[i] == 0 ? "(empty)" : GameData.Spells.TryGetValue(id, out var n) ? n : $"spell #{id}";
            int slot = i; byte cur = set[i];
            list.Add(cur == 0
                ? new MenuEntry($"{i + 1}. {name}", () => Manager.Open(new BluSpellPickMenu(_ctx, slot)))
                : new MenuEntry($"{i + 1}. {name}", () => _ctx.SetBluSpell(slot, cur, false), "Enter removes it."));
        }
        SetEntries(list);
        var ws = _ctx.State();
        SetTitle(ws is null ? $"Set Spells ({set.Count(b => b != 0)}/20)"
                            : $"Set Spells ({set.Count(b => b != 0)}/20, points {PointsUsed(set)}/{PointsMax(ws)})");
    }

    /// The set points the spells in the slots cost together.
    public static int PointsUsed(byte[] set)
        => set.Where(b => b != 0).Sum(b => GameData.BluePoints.TryGetValue((ushort)(512 + b), out var p) ? p : 0);

    /// The points a character has to spend, as the server counts them (blueutils GetTotalBlueMagicPoints): 10, and 5
    /// more every ten levels to 55, at the BLU level (main job, else support job); from 75 the Assimilation merit
    /// (3014) adds its level, and from 99 the Blue Magic Point Bonus job points (513) add theirs.
    public static int PointsMax(XiHeadless.Game.WorldState ws)
    {
        const byte Blu = 16;
        int level = ws.MainJob == Blu ? ws.MainJobLevel : ws.SubJob == Blu ? ws.SubJobLevel : 0;
        if (level == 0) return 0;
        int points = System.Math.Clamp((level - 1) / 10 * 5 + 10, 0, 55);
        if (level >= 75 && ws.Merits.TryGetValue(3014, out var m)) points += m.count;
        if (level >= 99 && ws.JobPoints.TryGetValue(513, out var jp)) points += jp.level;
        return points;
    }
}

/// The blue magic the character knows that is not already set, to put in one empty slot.
public partial class BluSpellPickMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly int _slot;
    public BluSpellPickMenu(MenuContext ctx, int slot) { _ctx = ctx; _slot = slot; TitleText = $"Set in slot {slot + 1}"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
            foreach (ushort id in MagicMenu.KnownIn(ws, 3).OrderBy(x => x))
            {
                if (id < 512 || id > 767 || ws.BluSetSpells.Contains((byte)(id - 512))) continue;
                byte v = (byte)(id - 512);
                // Its cost, and greyed out when it does not fit in the points left (the server refuses it then).
                int cost = GameData.BluePoints.TryGetValue(id, out var c) ? c : 0;
                var e = new MenuEntry($"{GameData.Spells[id]}   {cost} pt", () => { _ctx.SetBluSpell(_slot, v, true); Manager.Back(); });
                if (BluSetSpellsMenu.PointsUsed(ws.BluSetSpells) + cost > BluSetSpellsMenu.PointsMax(ws)) e.Off();
                list.Add(e);
            }
        if (list.Count == 0) list.Add(new MenuEntry("(no other blue magic known)").Off());
        SetEntries(list);
    }
}

/// The owned automaton parts that can go in one slot: heads (slot 0), frames (slot 1), or attachments not
/// already attached (slots 2-13).
public partial class AutomatonPartMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly int _slot;
    public AutomatonPartMenu(MenuContext ctx, int slot)
    { _ctx = ctx; _slot = slot; TitleText = slot == 0 ? "Head" : slot == 1 ? "Frame" : $"Attachment {slot - 1}"; }
    protected override void Populate()
    {
        var list = new List<MenuEntry>();
        if (_ctx.State()?.Automaton is { } a)
        {
            void Add(int id, int item)
            {
                byte part = (byte)id;
                list.Add(new MenuEntry(GameData.ItemName((ushort)item), () => { _ctx.SetAutomatonPart(_slot, part, true); Manager.Back(); }));
            }
            if (_slot == 0)
            {
                for (int bit = 1; bit < 16; bit++)
                    if ((a.UnlockedHeads & (1u << bit)) != 0 && bit != a.Head) Add(bit, 0x2000 + bit);
            }
            else if (_slot == 1)
            {
                for (int bit = 0; bit < 16; bit++)
                    if ((a.UnlockedFrames & (1u << bit)) != 0 && 0x20 + bit != a.Frame) Add(0x20 + bit, 0x2020 + bit);
            }
            else
                for (int id = 1; id < 256; id++)
                    if (a.OwnsAttachment(id) && !a.Attachments.Contains((byte)id)) Add(id, 0x2100 + id);
        }
        if (list.Count == 0) list.Add(new MenuEntry("(nothing else owned for this slot)").Off());
        SetEntries(list);
    }
}

/// Status > Unity: our unity, its rank and our accolades (0x061), Unity chat on or off (0x118), and the
/// standings of all eleven unities this week and last (0x116, answered with 0x063 type 7).
public partial class UnityMenu : MenuPanel
{
    public static readonly string[] Leaders =
    {
        "Pieuje", "Ayame", "Invincible Shield", "Apururu", "Maat", "Aldo",
        "Jakoh Wahcondalo", "Naja Salaheem", "Flaviria", "Yoran-Oran", "Sylvie",
    };
    private readonly MenuContext _ctx;
    private static bool _chatOn = true;   // the server does not report it; what we last asked for
    public UnityMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Unity"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null || ws.UnityLeader is 0 or > 11)
            list.Add(new MenuEntry("(not in a unity)").Off());
        else
        {
            list.Add(new MenuEntry($"Unity: {Leaders[ws.UnityLeader - 1]}").Off());
            list.Add(new MenuEntry($"Unity rank: {ws.UnityRank}").Off());
            list.Add(new MenuEntry($"Accolades: {ws.UnityAccolades:N0}").Off());
            list.Add(new MenuEntry(_chatOn ? "Unity chat: on  (Enter to leave)" : "Unity chat: off  (Enter to join)",
                () => { _chatOn = !_chatOn; _ctx.UnityChat(_chatOn); Populate(); }));
        }
        list.Add(new MenuEntry("Standings, this week", () => { _ctx.RequestUnityMenu(); Manager.Open(new UnityStandingsMenu(_ctx, 1)); }));
        list.Add(new MenuEntry("Standings, last week", () => { _ctx.RequestUnityMenu(); Manager.Open(new UnityStandingsMenu(_ctx, 0)); }));
        SetEntries(list);
    }
}

/// The eleven unities ranked by points for one week, with their contributing members.
public partial class UnityStandingsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly int _week;
    public UnityStandingsMenu(MenuContext ctx, int week) { _ctx = ctx; _week = week; TitleText = week == 1 ? "This week" : "Last week"; }
    protected override bool LiveRefresh => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is null || ws.UnityRankingSeq == 0) list.Add(new MenuEntry("(waiting for the server)").Off());
        else
        {
            var pts = ws.UnityPoints[_week];
            var mem = ws.UnityMembers[_week];
            int place = 1;
            foreach (int i in Enumerable.Range(0, 11).OrderByDescending(i => pts[i]))
                list.Add(new MenuEntry($"{place++}. {UnityMenu.Leaders[i]}: {pts[i]:N0} point{(pts[i] == 1 ? "" : "s")}, {mem[i]:N0} member{(mem[i] == 1 ? "" : "s")}").Off());
        }
        SetEntries(list);
    }
}
