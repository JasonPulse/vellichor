using System;
using System.Collections.Generic;
using Godot;
using XiHeadless.Game;

namespace Vellichor.UI.Menus;

/// <summary>One selectable row in a menu.</summary>
public sealed class MenuEntry
{
    public string Label = "";
    public string? Detail;          // BBCode shown in the detail pane while highlighted
    public Action? Confirm;         // invoked on Enter / click
    public bool Enabled = true;

    public MenuEntry() { }
    public MenuEntry(string label, Action? confirm = null, string? detail = null)
    { Label = label; Confirm = confirm; Detail = detail; }
    public MenuEntry Off() { Enabled = false; return this; } // convenience for info rows
}

/// <summary>Shared references the menus need (live/offline world state + action hooks + the manager).</summary>
public sealed class MenuContext
{
    public Func<WorldState?> State = () => null;
    public Action<ushort> CastSpell = _ => { };
    public Action<ushort, uint> CastSpellOn = (_, _) => { }; // cast a spell on a specific entity id (sub-target)
    public Action<ushort> UseAbility = _ => { };
    public Action<ushort> UseWeaponskill = _ => { };
    public Action<ushort> UseItem = _ => { };
    public Action<byte, byte, uint> DropItem = (_, _, _) => { };        // (container, slot, qty): discard
    public Action<byte, byte, byte, uint> MoveItem = (_, _, _, _) => { }; // (fromContainer, fromSlot, toContainer, qty)
    public Action<byte> SortBag = _ => { };   // sort + merge stacks in a container
    // Equip an inventory item into an equipment slot: (equipSlot 0-15, container id, inventory slot).
    public Action<int, byte, byte> EquipGear = (_, _, _) => { };
    public Action<int> SaveGearSet = _ => { };   // capture current gear into set N
    public Action<int> EquipGearSet = _ => { };  // equip every piece of set N found in the bags
    public Action<int> LockstyleSet = _ => { };  // lock cosmetic appearance to set N's visible pieces
    public Action LockstyleOff = () => { };      // clear the cosmetic lockstyle
    public Action<byte> BuyItem = _ => { };   // buy one of a shop slot (WorldState.Shop key)
    // Request an appraisal to sell an inventory item: (item id, inventory slot, quantity). The HUD then
    // shows a confirm prompt when the server replies with a price.
    public Action<ushort, byte, uint> SellItem = (_, _, _) => { };
    public Action CloseShop = () => { };       // clear the shop + release the NPC event
    public Action InviteTarget = () => { };    // invite the current target (a player) to the party
    public Action LeaveParty = () => { };      // leave the current party
    public Action<ushort> CancelBuff = _ => { }; // cancel a cancellable status effect by its id (ids run past 255)
    public Action<byte> DoEmote = _ => { };    // play an emote by id (targets the current target if any)
    public Action<byte> DoJobEmote = _ => { };  // play the job emote for a job id
    public Action Sit = () => { };             // toggle sit / stand
    public Action Widescan = () => { };        // request a widescan/tracking sweep (0x0F4)
    public Action TradeRequest = () => { };    // open a trade with the current target (player or NPC)
    public Action<uint> TradeRespond = _ => { }; // 0 accept, 1 cancel, 2 confirm, 3 unconfirm
    public Action<ushort, byte, uint> TradeOffer = (_, _, _) => { }; // (itemId, invSlot, qty) -> next trade slot
    public Action<bool> GuildRequest = _ => { };          // true = sell list, false = buy list
    public Action<ushort, byte, byte, bool> GuildTrade = (_, _, _, _) => { }; // (item, slot, qty, buying)
    public Action<byte, bool> PoolLot = (_, _) => { };   // (pool slot, true = lot / false = pass)
    public Action<byte> Delivery = _ => { };          // delivery-box command (see EntityBridge.DeliveryCommand)
    public Action<byte, sbyte> DeliverySlot = (_, _) => { };  // (command, slot): the same, aimed at one slot
    public Action<byte, byte, bool> EquipLinkshell = (_, _, _) => { }; // (invSlot, container, equip)
    public Action BazaarBrowse = () => { };    // browse the current target's bazaar
    public Action<byte> BazaarBuy = _ => { };  // buy one of a browsed bazaar slot
    public Action BazaarOpen = () => { };      // open your own bazaar
    public Action BazaarClose = () => { };     // close your own bazaar
    public Action AuctionOpen = () => { };     // open the AH menu + pull your sale slots
    public Action<ushort, uint, bool> AuctionBid = (_, _, _) => { }; // (item id, price, stack) bid/buy out
    public Action<byte, uint, bool> AuctionSell = (_, _, _) => { };  // (inventory slot, ask price, stack)
    public Action<byte> AuctionCancel = _ => { };                    // pull one of your listings back
    public Action<ushort, bool> SpendMerit = (_, _) => { };  // (merit id, raise) buy or refund one merit
    public Action<bool> SetMeritMode = _ => { };             // false = experience, true = limit points
    public Action<ushort> SpendJobPoint = _ => { };          // buy one level of a job point gift
    public Action RequestJobPoints = () => { };              // ask the server for the job point tables

    // Auction house browsing, which lives on the search server rather than the map server.
    public Action<byte> AhBrowse = _ => { };                   // list one category
    public Action<ushort, bool> AhHistory = (_, _) => { };     // last sales of one item (single or stack)
    public Func<System.Collections.Generic.List<Vellichor.Net.AuctionListing>> AhItems =
        () => new System.Collections.Generic.List<Vellichor.Net.AuctionListing>();
    public Func<System.Collections.Generic.List<Vellichor.Net.AuctionSale>> AhSales =
        () => new System.Collections.Generic.List<Vellichor.Net.AuctionSale>();
    public Func<string> AhStatus = () => "idle";

    // Player search (/sea, /who). RunSearch kicks off a background query; the menu polls SearchResults.
    public Action<Vellichor.Net.SearchClient.Query> RunSearch = _ => { };
    public Func<System.Collections.Generic.List<Vellichor.Net.SearchResult>> SearchResults =
        () => new System.Collections.Generic.List<Vellichor.Net.SearchResult>();
    public Func<string> SearchStatus = () => "idle";
    public Action<string> InsertChat = _ => { };        // append text to the chat input and focus it

    // Synthesis: (crystal item id, crystal slot, materials as (itemId, slot) pairs).
    public Action<ushort, byte, (ushort itemId, byte slot)[]> Synthesize = (_, _, _) => { };

    public Action FishCast = () => { };                 // cast the equipped rod
    public Action<sbyte> FishingAction = _ => { };      // 2 check hook, 3 end, 4 release, 5 timeout
    public Action Dig = () => { };                      // chocobo dig at the current spot

    public Action<byte> Mount = _ => { };               // summon a mount by MOUNTTYPE id (0 = chocobo)
    public Action Dismount = () => { };

    public Action Homepoint = () => { };                 // give up, return to the home point (dead only)
    public Action<bool> RespondRaise = _ => { };        // accept or reject a Raise cast on our corpse
    public Action<bool> RespondTractor = _ => { };      // accept or reject a Tractor cast on our corpse

    public Action<byte, byte> ChangeJob = (_, _) => { }; // (mainJob, subJob)
    public Action<int, int> RunMacro = (_, _) => { };   // (palette, slot) fire a macro
    public Action<Vellichor.Controls.GameAction> BeginRebind = _ => { }; // arm key-capture for an action
    public Action ResetKeybinds = () => { };   // restore default key bindings
    public Action EditHud = () => { };          // toggle WoW-style HUD layout edit mode
    public Action CycleWindowSize = () => { };  // next window-size preset (persisted)
    public Action CycleWindowMode = () => { };  // windowed / borderless / fullscreen (persisted)
    public Action ResetHud = () => { };         // reset all HUD element positions to default
    public Action Logout = () => { };
    public MenuManager Manager = null!;
}

/// <summary>
/// A titled list menu with a keyboard/mouse cursor and an optional right-hand detail pane. Subclasses
/// override <see cref="Populate"/> to fill entries via <see cref="SetEntries"/>. Navigation + confirm/back
/// are driven by <see cref="MenuManager"/>, so every menu behaves identically.
/// </summary>
public partial class MenuPanel : PanelContainer
{
    protected MenuManager Manager = null!;
    protected string TitleText = "Menu";
    protected virtual bool UseDetail => false;

    private Label _title = null!;
    private VBoxContainer _list = null!;
    private RichTextLabel? _detail;
    private readonly List<Button> _buttons = new();
    private readonly List<string> _labels = new();
    private readonly List<MenuEntry> _entries = new();
    public int Cursor { get; private set; }

    public void Init(MenuManager mgr) => Manager = mgr;

    public override void _Ready()
    {
        AddThemeConstantOverride("margin_left", 10);
        var outer = new VBoxContainer();
        AddChild(outer);
        _title = new Label { Text = TitleText };
        _title.AddThemeFontSizeOverride("font_size", 20);
        outer.AddChild(_title);
        outer.AddChild(new HSeparator());

        var body = new HBoxContainer();
        outer.AddChild(body);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(ListWidth, 440), SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddChild(scroll);
        _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(_list);
        if (UseDetail)
        {
            _detail = new RichTextLabel { BbcodeEnabled = true, CustomMinimumSize = new Vector2(340, 440), FitContent = false };
            body.AddChild(_detail);
        }

        Populate();
    }

    /// Width of the entry column. Menus whose rows carry several columns (a search result list) widen it.
    protected virtual int ListWidth => 300;

    protected virtual void Populate() { }

    protected void SetTitle(string t) { TitleText = t; if (_title is not null) _title.Text = t; }

    protected void SetEntries(IEnumerable<MenuEntry> entries)
    {
        _entries.Clear(); _entries.AddRange(entries);
        // Every menu's content funnels through here, so the offline menu harness reports what each one
        // actually built. An empty list is the failure this catches: a menu that opens to a blank panel
        // looks identical to a working one in a screenshot.
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_MENU") is { Length: > 0 })
            GD.Print($"[menu] {TitleText}: {_entries.Count} entries");
        foreach (var c in _list.GetChildren()) c.QueueFree();
        _buttons.Clear();
        int idx = 0;
        foreach (var e in _entries)
        {
            var b = new Button
            {
                Text = "     " + e.Label,
                Alignment = HorizontalAlignment.Left,
                Disabled = !e.Enabled,
                FocusMode = e.Enabled ? Control.FocusModeEnum.All : Control.FocusModeEnum.None,
            };
            int i = idx;
            b.Pressed += () => SetCursor(i);
            b.FocusEntered += () => SetCursor(i);
            _list.AddChild(b);
            _buttons.Add(b);
            _labels.Add(e.Label);
            idx++;
        }
        Cursor = FirstEnabled(0, 1);
        FocusCursor();
        RefreshCursor();
        UpdateDetail();
    }

    public void Move(int delta)
    {
        if (_buttons.Count == 0) return;
        int next = FirstEnabled(Cursor + delta, delta == 0 ? 1 : delta);
        if (next < 0) return;
        SetCursor(next);
        FocusCursor();
    }

    /// Focus the cursor row on the next idle frame, but only if the panel is still parented. Focus has to be
    /// deferred because the buttons are built during _Ready, and it has to be re-checked at that point
    /// because a panel can be pushed behind another in the same frame (a KO replacing whatever was open).
    /// Calling grab_focus on a detached Control is a Godot error, not a no-op.
    private void FocusCursor()
    {
        if (Cursor < 0 || Cursor >= _buttons.Count) return;
        var b = _buttons[Cursor];
        Callable.From(() => { if (IsInsideTree() && GodotObject.IsInstanceValid(b)) b.GrabFocus(); }).CallDeferred();
    }

    private void SetCursor(int i)
    {
        if (i < 0 || i >= _buttons.Count) return;
        Cursor = i;
        RefreshCursor();
        UpdateDetail();
    }

    // Draw the keyboard cursor (▶) on the current row so keyboard-only players can see the selection.
    private void RefreshCursor()
    {
        for (int i = 0; i < _buttons.Count; i++)
            _buttons[i].Text = (i == Cursor ? "▶  " : "     ") + _labels[i];
    }

    public void Confirm()
    {
        if (Cursor >= 0 && Cursor < _entries.Count && _entries[Cursor].Enabled) _entries[Cursor].Confirm?.Invoke();
    }

    public virtual void OnBack() => Manager.Back();

    private int FirstEnabled(int start, int dir)
    {
        if (_entries.Count == 0) return -1;
        for (int step = 0; step < _entries.Count; step++)
        {
            int i = Mathf.PosMod(start + step * dir, _entries.Count);
            if (_entries[i].Enabled) return i;
        }
        return -1;
    }

    private void UpdateDetail()
    {
        if (_detail is null) return;
        _detail.Text = Cursor >= 0 && Cursor < _entries.Count ? _entries[Cursor].Detail ?? "" : "";
    }
}

/// <summary>
/// Owns a stack of <see cref="MenuPanel"/>s (breadcrumb navigation), dims the game behind, and routes
/// Up/Down/Enter/Escape to the top panel. One instance lives for the session; open/close is cheap.
/// </summary>
public partial class MenuManager : CanvasLayer
{
    private ColorRect _dim = null!;
    private CenterContainer _center = null!;
    private readonly List<MenuPanel> _stack = new();

    public bool AnyOpen => _stack.Count > 0;
    /// Whether a panel of this type is anywhere in the stack. Auto-opened modals (the death menu) check
    /// this so they never stack a second copy behind one that is already up.
    public bool HasOpen<T>() where T : MenuPanel
    {
        foreach (var p in _stack) if (p is T) return true;
        return false;
    }

    /// The panel currently on top of the stack, or null. Lets callers avoid closing someone else's menu.
    public MenuPanel? Top => _stack.Count > 0 ? _stack[^1] : null;

    public override void _Ready()
    {
        Layer = 20;
        _dim = new ColorRect { Color = new Color(0, 0, 0, 0.5f), Visible = false };
        _dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _dim.MouseFilter = Control.MouseFilterEnum.Stop;
        AddChild(_dim);
        _center = new CenterContainer();
        _center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_center);
    }

    // Only the top of the stack is parented; the rest are held detached. Both of these guard on the actual
    // parent because callers legitimately close and reopen in one frame (a KO closing whatever was open and
    // pushing the death menu), and a blind RemoveChild on a detached panel logs a tree error.
    public void Open(MenuPanel p)
    {
        if (_stack.Count > 0 && _stack[^1].GetParent() == _center) _center.RemoveChild(_stack[^1]);
        p.Init(this);
        _stack.Add(p);
        _center.AddChild(p);
        _dim.Visible = true;
    }

    public void Back()
    {
        if (_stack.Count == 0) return;
        var top = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        if (top.GetParent() == _center) _center.RemoveChild(top);
        top.QueueFree();
        if (_stack.Count > 0 && _stack[^1].GetParent() != _center) _center.AddChild(_stack[^1]);
        if (_stack.Count == 0) _dim.Visible = false;
    }

    public void CloseAll() { while (_stack.Count > 0) Back(); }

    public override void _Input(InputEvent e)
    {
        if (_stack.Count == 0 || e is not InputEventKey k || !k.Pressed || k.Echo) return;
        var top = _stack[^1];
        switch (k.Keycode)
        {
            case Key.Up: top.Move(-1); break;
            case Key.Down: top.Move(1); break;
            case Key.Right or Key.Enter or Key.KpEnter: top.Confirm(); break;   // Right/Enter = into / confirm
            case Key.Left or Key.Escape or Key.Backspace: top.OnBack(); break;  // Left/Esc = back / cancel
            default: return;
        }
        GetViewport().SetInputAsHandled(); // keyboard-only: fully consume nav so the game never also reacts
    }

    /// Close the whole stack (the `-` menu toggle / a confirmed action calls this).
    public void Toggle(MenuPanel rootIfClosed)
    {
        if (AnyOpen) CloseAll();
        else Open(rootIfClosed);
    }
}
