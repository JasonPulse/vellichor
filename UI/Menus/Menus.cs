using System.Collections.Generic;
using System.Linq;
using Vellichor.Render;
using XiHeadless.Game;

namespace Vellichor.UI.Menus;

/// Top-level menu — the retail main menu structure. Each row drills into a submenu.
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
        new MenuEntry("Auto-translate", () => Manager.Open(new AutoTranslateMenu(_ctx))),
        new MenuEntry("Trade",     () => Manager.Open(new TradeMenu(_ctx))),
        new MenuEntry("Key items", () => Manager.Open(new KeyItemsMenu(_ctx))),
        new MenuEntry("Currencies",() => Manager.Open(new CurrenciesMenu(_ctx))),
        new MenuEntry("Treasure pool", () => Manager.Open(new TreasurePoolMenu(_ctx))),
        new MenuEntry("Guild shop", () => { _ctx.GuildRequest(true); Manager.Open(new GuildShopMenu(_ctx)); }),
        new MenuEntry("Records of Eminence", () => Manager.Open(new RoeMenu(_ctx))),
        new MenuEntry("Macros",    () => Manager.Open(new MacrosMenu(_ctx))),
        new MenuEntry("Bazaar",    () => Manager.Open(new BazaarMenu(_ctx))),
        new MenuEntry("Auction",   () => { _ctx.AuctionOpen(); Manager.Open(new AuctionMenu(_ctx)); }),
        new MenuEntry("Search",    () => Manager.Open(new SearchMenu(_ctx))),
        new MenuEntry("Merits",    () => Manager.Open(new MeritsMenu(_ctx))),
        new MenuEntry("Job points",() => { _ctx.RequestJobPoints(); Manager.Open(new JobPointsMenu(_ctx)); }),
        new MenuEntry("Job change",() => Manager.Open(new JobChangeMenu(_ctx))),
        new MenuEntry("Delivery",  () => Manager.Open(new DeliveryMenu(_ctx))),
        new MenuEntry("Linkshell", () => Manager.Open(new LinkshellMenu(_ctx))),
        new MenuEntry("Widescan",  () => Manager.Open(new WidescanMenu(_ctx))),
        new MenuEntry("Effects",   () => Manager.Open(new StatusEffectsMenu(_ctx))),
        new MenuEntry("Recast",    () => Manager.Open(new RecastMenu(_ctx))),
        new MenuEntry("Mounts",    () => Manager.Open(new MountsMenu(_ctx))),
        new MenuEntry("Synthesis", () => Manager.Open(new SynthesisMenu(_ctx))),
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
    public MagicMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Magic"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
            foreach (var kv in GameData.Spells)
            {
                if (!ws.KnowsSpell(kv.Key)) continue;
                ushort id = kv.Key;
                // Ally-targetable spells (party/alliance/other-player bits) open a sub-target picker so you
                // can choose who to buff/heal; enemy/self-only spells cast straight on the current target/self.
                bool ally = GameData.SpellTargetsAlly(id);
                list.Add(new MenuEntry(kv.Value, () =>
                {
                    if (ally) Manager.Open(new SubTargetMenu(_ctx, id, kv.Value));
                    else { _ctx.CastSpell(id); Manager.CloseAll(); }
                }));
            }
        list.Sort((a, b) => string.CompareOrdinal(a.Label, b.Label));
        if (list.Count == 0)
            list.Add(new MenuEntry("(no spells known — cast a spell in-game to populate)").Off());
        SetEntries(list);
        SetTitle($"Magic  ({list.Count(e => e.Enabled)} known)");
    }
}

/// Sub-target picker for an ally-targetable spell: self plus in-zone party members. Confirm casts the
/// spell on the chosen entity. Out-of-zone members are shown greyed (can't be targeted).
public partial class SubTargetMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    private readonly ushort _spellId;
    private readonly string _spellName;
    public SubTargetMenu(MenuContext ctx, ushort spellId, string spellName)
    { _ctx = ctx; _spellId = spellId; _spellName = spellName; TitleText = "Target"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
        {
            uint selfId = ws.MyId; ushort sid = _spellId;
            list.Add(new MenuEntry($"{(string.IsNullOrEmpty(ws.MyName) ? "You" : ws.MyName)}  (you)",
                () => { _ctx.CastSpellOn(sid, selfId); Manager.CloseAll(); }));
            var members = System.Array.Empty<XiHeadless.Game.PartyMember>();
            try { members = System.Linq.Enumerable.ToArray(ws.PartyMembers.Values); } catch { }
            foreach (var m in members)
            {
                if (m.Id == ws.MyId) continue;
                bool inZone = m.Zone == 0 && ws.Entities.ContainsKey(m.Id);
                string nm = ws.Entities.TryGetValue(m.Id, out var e) && !string.IsNullOrEmpty(e.Name) ? e.Name : $"Member {(m.Id & 0xFFF):X}";
                uint mid = m.Id;
                var entry = new MenuEntry($"{nm}   {m.Hpp}%{(inZone ? "" : "  (away)")}",
                    () => { _ctx.CastSpellOn(sid, mid); Manager.CloseAll(); });
                if (!inZone) entry.Off();
                list.Add(entry);
            }
        }
        SetEntries(list);
        SetTitle($"{_spellName} on...");
    }
}

/// Job abilities the character can use, inferred from main+subjob and level (the server sends no
/// known-abilities list). Uses Actions.Abilities (job/level/recast/target); confirm fires the ability.
public partial class AbilitiesMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public AbilitiesMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Abilities"; }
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
        SetEntries(list);
        SetTitle($"Abilities  ({list.Count(e => e.Enabled)})");
    }

    private static string AbilityDetail(string name, XiHeadless.Game.AbilityInfo ai)
    {
        string tgt = ai.ValidTarget switch { 1 => "self", 2 => "party", 4 => "enemy", _ => "target" };
        return $"[b]{name}[/b]\n[color=#aaa]{GameData.Job(ai.Job)} Lv{(ai.Level == 0 ? 1 : ai.Level)}  ·  {tgt}  ·  recast {ai.Recast}s[/color]";
    }
}

/// Weapon skills usable with the equipped weapon: filtered by the weapon's skill category and the
/// character's skill level; greyed out until TP >= 1000. Confirm fires the WS on the current target.
public partial class WeaponSkillsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public WeaponSkillsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Weapon Skills"; }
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
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>
        {
            new("Gear sets...", () => Manager.Open(new GearSetsMenu(_ctx)),
                "[b]Gear sets[/b]\n\nSave the current outfit to a numbered set and re-equip it in one step."),
        };
        if (ws is not null)
            for (int slot = 0; slot < 16; slot++)
            {
                ushort itemId = ws.EquippedItemId(slot);
                string name = itemId == 0 ? "—" : GameData.ItemName(itemId);
                int s = slot;
                list.Add(new MenuEntry($"{GameData.SlotName[slot],-6}  {name}",
                    () => Manager.Open(new SlotEquipMenu(_ctx, s)), SlotDetail(slot, itemId)));
            }
        else list.Add(new MenuEntry("(equipment not yet received)").Off());
        SetEntries(list);
        SetTitle("Equipment");
    }

    private static string SlotDetail(int slot, ushort itemId)
    {
        if (itemId == 0) return $"[b]{GameData.SlotName[slot]}[/b]\n[color=#aaa](empty — select to equip)[/color]";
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
                list.Add(new MenuEntry(info.Name, () => { _ctx.EquipGear(_slot, c, sidx); Manager.Back(); },
                    $"[b]{info.Name}[/b]\n[color=#aaa]{info.Type}{lvl}[/color]\n\n{info.Desc}"));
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

/// Party management: invite the targeted player, leave, and the current roster.
public partial class PartyMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public PartyMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Party"; }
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
        if (ws is not null && inParty)
        {
            list.Add(new MenuEntry("— Members —").Off());
            list.Add(new MenuEntry($"  {(string.IsNullOrEmpty(ws.MyName) ? "You" : ws.MyName)}  (you)").Off());
            var members = System.Array.Empty<XiHeadless.Game.PartyMember>();
            try { members = System.Linq.Enumerable.ToArray(ws.PartyMembers.Values); } catch { }
            foreach (var m in members)
            {
                if (m.Id == ws.MyId) continue;
                string nm = ws.Entities.TryGetValue(m.Id, out var e) && !string.IsNullOrEmpty(e.Name) ? e.Name : $"Member {(m.Id & 0xFFF):X}";
                list.Add(new MenuEntry($"  {nm}   {m.Hpp}%{(m.Zone != 0 ? "  (away)" : "")}").Off());
            }
        }
        SetEntries(list);
        SetTitle("Party");
    }
}

/// Common emotes + sit. Confirm plays the emote (0x05D); targeted emotes use the current target.
public partial class EmotesMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public EmotesMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Emotes"; }
    protected override bool UseDetail => true;
    // (label, Emote id) — the common social set from LSB's Emote enum.
    private static readonly (string Name, byte Id)[] Common =
    {
        ("Wave", 8), ("Bow", 1), ("Salute", 2), ("Cheer", 12), ("Clap", 13), ("Laugh", 4),
        ("Cry", 5), ("Joy", 11), ("Smile", 15), ("Yes", 7), ("No", 6), ("Dance", 31),
        ("Point", 0), ("Kneel", 3), ("Poke", 16), ("Comfort", 20), ("Panic", 29), ("Doze", 28),
    };
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry> { new("Sit / Stand", () => { _ctx.Sit(); Manager.CloseAll(); }) };
        foreach (var (name, id) in Common)
        {
            byte e = id;
            list.Add(new MenuEntry(name, () => { _ctx.DoEmote(e); Manager.CloseAll(); }));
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

/// Character status: name, job/level, vitals, gil, location.
/// Key items. The server sends them as eight 512-bit tables (0x055), so a key item id is table * 512 plus
/// the bit, and the names come from the generated table. Only what you actually hold is listed; the
/// "examined" flag rides along as a note, since a few quests check it separately from holding the item.
public partial class KeyItemsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public KeyItemsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Key Items"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        int held = 0;
        if (ws is not null)
        {
            var rows = new List<(string Name, int Id, bool Seen)>();
            for (int t = 0; t < 8; t++)
            {
                if (ws.KeyItemHeld[t] is null) continue;
                for (int bit = 0; bit < 512; bit++)
                {
                    int id = t * 512 + bit;
                    if (!ws.HasKeyItem(id)) continue;
                    held++;
                    rows.Add((GameData.KeyItems.TryGetValue((ushort)id, out var n) ? n : $"key item #{id}",
                              id, ws.SeenKeyItem(id)));
                }
            }
            rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            foreach (var (name, id, seen) in rows)
                list.Add(new MenuEntry(name, null,
                    $"[b]{name}[/b]\n[color=#aaa]id {id}  ·  {(seen ? "examined" : "not yet examined")}[/color]").Off());
        }
        if (held == 0)
            list.Add(new MenuEntry(ws is null ? "(no character)" : "(none, or the server has not sent them yet)").Off());
        SetEntries(list);
        SetTitle($"Key Items  ({held})");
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
                    () => { _ctx.GuildTrade(id, 0, 1, _selling); Manager.Back(); },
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
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>();
        if (ws is not null)
        {
            var rows = new List<(string Name, int Id, int Count)>();
            foreach (var kv in ws.RoeActive)
                rows.Add((GameData.RoeRecords.TryGetValue((ushort)kv.Key, out var n) ? n : $"record #{kv.Key}",
                          kv.Key, kv.Value));
            rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            foreach (var (name, id, count) in rows)
                list.Add(new MenuEntry(count > 0 ? $"{name}   {count}" : name, null,
                    $"[b]{name}[/b]\n[color=#aaa]record {id}  ·  progress {count}[/color]").Off());
        }
        if (list.Count == 0) list.Add(new MenuEntry("(nothing taken, or not sent yet)").Off());
        SetEntries(list);
        SetTitle($"Records of Eminence  ({list.Count})");
    }
}

/// Currencies. The server sends nearly two hundred of them across 0x113 and 0x118, so the field table is
/// generated from its own headers rather than transcribed, and only the non-zero ones are listed: a screen
/// of two hundred zeroes is not a screen.
public partial class CurrenciesMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public CurrenciesMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Currencies"; }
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
            string zone = ZoneCatalog.NameFor(ws.ZoneId) ?? (ws.ZoneId > 0 ? $"Zone {ws.ZoneId}" : "—");
            list.Add(new MenuEntry($"Name:  {ws.MyName}").Off());
            list.Add(new MenuEntry($"Job:   {job}").Off());
            list.Add(new MenuEntry($"HP:    {ws.Hp} / {ws.MaxHp}").Off());
            list.Add(new MenuEntry($"MP:    {ws.Mp} / {ws.MaxMp}").Off());
            list.Add(new MenuEntry($"TP:    {ws.Tp}").Off());
            list.Add(new MenuEntry($"Gil:   {ws.Gil:n0}").Off());
            list.Add(new MenuEntry($"Zone:  {zone}").Off());
            list.Add(new MenuEntry($"Pos:   ({ws.X:0}, {ws.Y:0}, {ws.Z:0})").Off());
        }
        SetEntries(list);
        SetTitle("Status");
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
            list.Add(new MenuEntry($"{k,-34} {val}{(mod ? "  *" : "")}", () =>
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
            list.Add(new MenuEntry($"{k[(_cat.Length + 1)..],-28} {val}{(mod ? "  *" : "")}", () =>
            {
                Cycle(key);
                Populate();
            }, $"[b]{k}[/b]\ncurrent {val}\ndefault {def}" +
               (mod ? "\n\n[color=#ffd76b]changed from default[/color]" : "")));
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
    public WidescanMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Widescan"; }
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry> { new("Rescan", () => { _ctx.Widescan(); Manager.Back(); Manager.Open(new WidescanMenu(_ctx)); }) };
        int n = 0;
        if (ws is not null)
        {
            var mobs = System.Array.Empty<XiHeadless.Game.WorldState.WideScanMob>();
            try { mobs = System.Linq.Enumerable.ToArray(ws.WideScan.Values); } catch { }
            System.Array.Sort(mobs, (a, b) => Dist(a).CompareTo(Dist(b)));
            foreach (var m in mobs)
            {
                list.Add(new MenuEntry($"{m.Name,-20} Lv{(m.Level > 0 ? m.Level.ToString() : "?"),-4} {Dist(m):0}y {Dir(m)}").Off());
                n++;
            }
        }
        if (n == 0) list.Add(new MenuEntry("(no results — Rescan, and note widescan needs a tracking job)").Off());
        SetEntries(list);
        SetTitle($"Widescan  ({n})");
    }

    private static double Dist(XiHeadless.Game.WorldState.WideScanMob m) => System.Math.Sqrt(m.Dx * (double)m.Dx + m.Dz * (double)m.Dz);

    // 8-point compass from the offset the server reported (dx east/west, dz north/south).
    private static string Dir(XiHeadless.Game.WorldState.WideScanMob m)
    {
        if (m.Dx == 0 && m.Dz == 0) return "here";
        double a = System.Math.Atan2(m.Dx, -m.Dz) * 180.0 / System.Math.PI;
        if (a < 0) a += 360;
        string[] pts = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        return pts[(int)System.Math.Round(a / 45.0) % 8];
    }
}

/// Trade window: request a trade with the current target (a player, or an NPC for a quest turn-in), put
/// items in, then confirm. Uses the same three packets for both cases (0x032 request, 0x034 offer,
/// 0x033 accept/confirm/cancel).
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
        list.Add(tgt is not null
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

/// Delivery box (mail). Drives the 0x04D PBX command protocol and lists the box from the long form of
/// 0x04B, which carries one slot per packet.
public partial class DeliveryMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public DeliveryMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Delivery Box"; }
    protected override bool UseDetail => true;
    protected override void Populate()
    {
        var ws = _ctx.State();
        var list = new List<MenuEntry>
        {
            new MenuEntry("Open delivery box", () => { _ctx.Delivery(0x0D); Manager.Back(); Manager.Open(new DeliveryMenu(_ctx)); }),
            new MenuEntry("Open post (send) mode", () => _ctx.Delivery(0x0E)),
        };
        // The box contents come from the long form of 0x04B, one packet per slot. Before that was parsed
        // this menu could only fire commands blind, with "Get item from slot 0" hard-coded because there
        // was no way to know what was in any slot.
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
                    () => { _ctx.DeliverySlot(0x0A, slot); Manager.Back(); Manager.Open(new DeliveryMenu(_ctx)); },
                    $"[b]{nm}[/b]\n[color=#aaa]slot {slot}  ·  from {from}  ·  state 0x{stat:X2}[/color]\n\n" +
                    "Takes this out of the box and into your inventory."));
            }
        if (items == 0)
            list.Add(new MenuEntry("(box empty, or not opened yet)").Off());
        list.Add(new MenuEntry("Accept", () => _ctx.Delivery(0x08)));
        list.Add(new MenuEntry("Reject / return", () => _ctx.Delivery(0x09)));
        list.Add(new MenuEntry("Close box", () => { _ctx.Delivery(0x0F); Manager.CloseAll(); }));
        SetEntries(list);
        SetTitle($"Delivery Box  ({items})");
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
            list.Add(new MenuEntry(ws.EquippedLinkshellNum == 0
                ? "(no linkshell equipped)"
                : $"Equipped: linkshell {ws.EquippedLinkshellNum}  (bag {ws.EquippedLinkshellBag} slot {ws.EquippedLinkshellSlot})").Off());
        list.Add(new MenuEntry("Unequip linkshell", () => { _ctx.EquipLinkshell(0, 0, false); Manager.CloseAll(); }));
        int n = 0;
        if (ws is not null)
            try
            {
                foreach (var kv in ws.Inventory)
                {
                    if (kv.Key.container != 0 || kv.Value == 0 || kv.Key.slot == 0) continue;
                    var info = GameData.Items.TryGetValue(kv.Value, out var ii) ? ii : default;
                    string nm = info.Name ?? "";
                    // Pearls/sacks/pearlsacks are the equippable linkshell items.
                    if (nm.IndexOf("linkshell", System.StringComparison.OrdinalIgnoreCase) < 0
                        && nm.IndexOf("pearl", System.StringComparison.OrdinalIgnoreCase) < 0
                        && nm.IndexOf("sack", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    byte slot = kv.Key.slot;
                    list.Add(new MenuEntry($"Equip {nm}", () => { _ctx.EquipLinkshell(slot, 0, true); Manager.CloseAll(); },
                        $"[b]{nm}[/b]\n\n{info.Desc}"));
                    n++;
                }
            }
            catch { }
        if (n == 0) list.Add(new MenuEntry("(no linkshell pearl in the main bag)").Off());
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
        list.Add(new MenuEntry("Open my bazaar", () => { _ctx.BazaarOpen(); Manager.CloseAll(); }));
        list.Add(new MenuEntry("Close my bazaar", () => { _ctx.BazaarClose(); Manager.CloseAll(); }));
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
        if (n == 0) list.Add(new MenuEntry("(no bazaar items — browse a player first)").Off());
        SetEntries(list);
        SetTitle($"Bazaar  ({n})");
    }
}

/// The world map. FFXI's is a drawn overview per continent; this is the same information the game actually
/// keys off, which is the region tree: every zone grouped under its conquest region, with the controlling
/// nation from the live standings and the zone you are in marked. Region membership comes from the server's
/// own zoneutils::GetCurrentRegion switch, so it is the real grouping rather than a guess.
public partial class WorldMapMenu : MenuPanel
{
    private static readonly string[] Owners = { "San d'Oria", "Bastok", "Windurst", "Beastmen", "unclaimed" };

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
                        owner = o < Owners.Length ? Owners[o] : $"owner {o}";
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
            list.Add(new MenuEntry("Reel (check hook)", () => { _ctx.FishingAction(2); Populate(); },
                "Mini-game mode 2. Tests whether the hook is still set."));
            list.Add(new MenuEntry("Release", () => { _ctx.FishingAction(4); Manager.CloseAll(); },
                "Mini-game mode 4. Lets the catch go without landing it."));
            list.Add(new MenuEntry("Give up", () => { _ctx.FishingAction(3); Manager.CloseAll(); },
                "Mini-game mode 3. Ends the mini-game."));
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
    private static readonly string[] Owners = { "San d'Oria", "Bastok", "Windurst", "Beastmen", "unclaimed" };
    private static string Owner(byte o) => o < Owners.Length ? Owners[o] : $"owner {o}";

    private readonly MenuContext _ctx;
    public ConquestMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Conquest"; }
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
                    bool already = _mats.Exists(m => m.slot == slot);
                    var info = GameData.Items.TryGetValue(id, out var ii)
                        ? ii : new GameData.ItemInfo(GameData.ItemName(id), "", "", 1, "");
                    var e = new MenuEntry($"{info.Name,-26}{(already ? "  (added)" : "")}",
                        already || _mats.Count >= 8 ? null : () => { _mats.Add((id, slot)); Populate(); },
                        $"[b]{info.Name}[/b]\n\n{info.Desc}");
                    if (already || _mats.Count >= 8) e.Off();
                    list.Add(e);
                }
            }
            catch { }

        SetEntries(list);
        SetTitle($"Synthesis  ({_mats.Count}/8 materials)");
    }
}

/// Mounts. The owned set is a bitmask on 0x0AE, so this lists only what the character actually has and
/// says so plainly when the server has not sent the table yet. Summoning is refused in zones that ban it,
/// which the server answers with its own message.
public partial class MountsMenu : MenuPanel
{
    private readonly MenuContext _ctx;
    public MountsMenu(MenuContext ctx) { _ctx = ctx; TitleText = "Mounts"; }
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
            if (cats.Count == 0) list.Add(new MenuEntry("(no merit data — open the merit screen in game)").Off());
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
            if (list.Count <= 1) list.Add(new MenuEntry("(no job point data yet — press Refresh)").Off());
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
public partial class SearchMenu : MenuPanel
{
    private static readonly string[] Races =
        { "Hume M", "Hume F", "Elvaan M", "Elvaan F", "Tarutaru M", "Tarutaru F", "Mithra", "Galka" };
    private static readonly string[] Nations = { "San d'Oria", "Bastok", "Windurst" };

    private readonly MenuContext _ctx;
    private readonly Vellichor.Net.SearchClient.Query _q;
    public SearchMenu(MenuContext ctx, Vellichor.Net.SearchClient.Query? q = null)
    { _ctx = ctx; _q = q ?? new Vellichor.Net.SearchClient.Query(); TitleText = "Search"; }
    protected override bool UseDetail => true;
    protected override int ListWidth => 460; // name + jobs + zone in one row

    private string LevelLabel() =>
        _q.MinLevel is null && _q.MaxLevel is null ? "any" : $"{_q.MinLevel ?? 1}-{_q.MaxLevel ?? 99}";

    protected override void Populate()
    {
        var list = new List<MenuEntry>
        {
            new MenuEntry("Search now", () => { _ctx.RunSearch(_q); Populate(); }),
            new MenuEntry($"Job:    {(_q.Job is byte j ? GameData.Job(j) : "any")}",
                () => Manager.Open(new SearchJobMenu(_ctx, _q))),
            new MenuEntry($"Level:  {LevelLabel()}", () => Manager.Open(new SearchLevelMenu(_ctx, _q))),
            new MenuEntry($"Race:   {(_q.Race is byte rc && rc < Races.Length ? Races[rc] : "any")}", () =>
            {
                _q.Race = _q.Race is null ? (byte)0 : _q.Race == Races.Length - 1 ? null : (byte)(_q.Race + 1);
                Populate();
            }),
            new MenuEntry($"Nation: {(_q.Nation is byte na && na < Nations.Length ? Nations[na] : "any")}", () =>
            {
                _q.Nation = _q.Nation is null ? (byte)0 : _q.Nation == Nations.Length - 1 ? null : (byte)(_q.Nation + 1);
                Populate();
            }),
            new MenuEntry("Clear filters", () =>
            {
                _q.Job = null; _q.MinLevel = null; _q.MaxLevel = null; _q.Race = null; _q.Nation = null; _q.Name = null;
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
                $"race {(r.Race < Races.Length ? Races[r.Race] : r.Race.ToString())}  rank {r.Rank}\n" +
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
        if (_main != 0) list.Insert(0, new MenuEntry($"— support job for {GameData.Job(_main)} —").Off());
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
    protected override void Populate()
    {
        var list = new List<MenuEntry>
        {
            new($"Switch to {Vellichor.Controls.Macros.PaletteName(_palette == 0 ? 1 : 0)} palette",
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
            var e = new MenuEntry($"{key,-8} {label}", () => { _ctx.RunMacro(_palette, slot); Manager.CloseAll(); }, detail);
            if (m.Lines.Count == 0) e.Off();
            list.Add(e);
        }
        SetEntries(list);
        SetTitle($"Macros  ({Vellichor.Controls.Macros.PaletteName(_palette)})");
    }
}
