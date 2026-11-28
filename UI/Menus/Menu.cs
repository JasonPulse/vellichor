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
    public Action<int>? Adjust;     // Left / Right on the row (-1 / +1), for a value that steps both ways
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
    public Action RequestCurrencies = () => { }; // ask the server for both currency blocks
    public Action RequestConquest = () => { };   // ask the server for the conquest standings
    /// Take the next line typed in the chat box for something other than chat (a search comment), with
    /// a prompt shown in the chat log. The callback gets the line.
    public Action<string, Action<string>> CaptureNextLine = (_, _) => { };
    public Action<string, uint> SetSearchComment = (_, _) => { };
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
    public Action DisbandParty = () => { };    // dissolve the party you lead (trusts are released too)
    public Action<string> KickMember = _ => { }; // remove a player from the party you lead, by name
    public Action RequestPartyList = () => { }; // ask the server to resend the party list
    public Action<uint> ToggleConfig = _ => { }; // flip one PlayerConfig flag (seek party, anon, ...)
    public Action<byte> SetPartyLanguages = _ => { };
    public Action<ushort> CancelBuff = _ => { }; // cancel a cancellable status effect by its id (ids run past 255)
    public Action<byte> DoEmote = _ => { };    // play an emote by id (targets the current target if any)
    public Action<byte> DoJobEmote = _ => { };  // play the job emote for a job id
    public Action Sit = () => { };             // toggle sit / stand
    public Action Widescan = () => { };        // request a widescan/tracking sweep (0x0F4)
    public Action<ushort> TrackStart = _ => { }; // track a Wide Scan entry by its index (0x0F5)
    public Action TrackEnd = () => { };          // stop tracking (0x0F6)
    public Action TradeRequest = () => { };    // open a trade window with the current target (a player)
    public Action<IReadOnlyList<(byte Slot, uint Qty)>> TradeNpc = _ => { }; // hand items to the targeted NPC (0x036)
    public Action<uint> TradeRespond = _ => { }; // 0 accept, 1 cancel, 2 confirm, 3 unconfirm
    public Action<ushort, byte, uint> TradeOffer = (_, _, _) => { }; // (itemId, invSlot, qty) -> next trade slot
    public Action<bool> GuildRequest = _ => { };          // true = sell list, false = buy list
    public Action<ushort, byte, byte, bool> GuildTrade = (_, _, _, _) => { }; // (item, slot, qty, buying)
    public Action<byte, bool> PoolLot = (_, _) => { };   // (pool slot, true = lot / false = pass)
    public Action DeliveryOpen = () => { };           // open the incoming box and pull in new parcels
    public Action<sbyte> DeliveryTake = _ => { };     // take the parcel in this slot into the inventory
    public Action<sbyte> DeliveryReturn = _ => { };   // send the parcel in this slot back to its sender
    public Action DeliveryClose = () => { };
    public Action DeliveryOpenSend = () => { };                      // open and list the outgoing box
    public Action<sbyte> DeliveryTakeBack = _ => { };               // take back an unsent parcel
    public Action<sbyte, byte, int, string> DeliverySend = (_, _, _, _) => { }; // (box slot, inventory slot, qty, recipient)
    public Action<byte, byte, bool, byte> EquipLinkshell = (_, _, _, _) => { }; // (invSlot, container, equip, linkshell 1 or 2)
    public Action<byte, string> CreateLinkshell = (_, _) => { };   // (New Linkshell's slot, name)
    public Action<byte> MakeLinkpearl = _ => { };                  // from linkshell 1 or 2
    public Action<bool, int, string> LinkshellMessage = (_, _, _) => { }; // (set, slot 0 or 1, text)
    public Action BazaarBrowse = () => { };    // browse the current target's bazaar
    public Action<byte> BazaarBuy = _ => { };  // buy one of a browsed bazaar slot
    public Action BazaarOpen = () => { };      // finish setting prices and open your bazaar
    public Action BazaarExit = () => { };      // leave the bazaar being browsed
    public Action BazaarSetPrices = () => { }; // shut your bazaar to set prices
    public Action<byte, uint> BazaarPrice = (_, _) => { };   // (inventory slot, price; 0 removes)
    public Action<string> SetBazaarMessage = _ => { };
    public Action<int> MarkKeyItemSeen = _ => { }; // mark a key item examined
    public Action RequestEmoteList = () => { };    // ask which job and chair emotes are unlocked
    public Action RequestBlacklist = () => { };
    public Action<string, bool> EditBlacklist = (_, _) => { }; // (name, add)
    // (craft 1 Woodworking..8 Cooking, your level in it, mode 1 sample / 2 list / 3 materials, page, index, rank)
    public Action<ushort, ushort, ushort, ushort, ushort, ushort> RequestRecipe = (_, _, _, _, _, _) => { };
    public Action<ushort> RoeTake = _ => { };     // take a Record of Eminence
    public Action<ushort> RoeDrop = _ => { };     // drop a taken record
    public Action<ushort> RoeClaim = _ => { };    // claim a finished record's reward (one the server could not pay out)
    public Action AuctionOpen = () => { };     // open the AH menu + pull your sale slots
    public Action<ushort, uint, bool> AuctionBid = (_, _, _) => { }; // (item id, price, stack) bid/buy out
    public Action<byte, uint, bool> AuctionSell = (_, _, _) => { };  // (inventory slot, ask price, stack)
    public Action<byte> AuctionCancel = _ => { };                    // pull one of your listings back
    public Action<ushort, bool> SpendMerit = (_, _) => { };  // (merit id, raise) buy or refund one merit
    public Action<bool> SetMeritMode = _ => { };
    public Action<int, byte, bool> SetBluSpell = (_, _, _) => { };   // (slot 0-19, spell id - 512, add)
    public Action RequestUnityMenu = () => { };   // ask for the Unity standings (0x116)
    public Action<bool> UnityChat = _ => { };     // join or leave Unity chat (0x118)
    public Action<int, byte, bool> SetAutomatonPart = (_, _, _) => { }; // (0 head, 1 frame, 2-13 attachment; part id; add)             // false = experience, true = limit points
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
    // Mog House. Every one of these is refused by the server unless you are standing in your own room.
    public Action<byte, ushort> MogCommand = (_, _) => { };   // 0x0CB: 1 open, 2 close, 5 remodel (style)
    public Action<byte> MogExit = _ => { };                 // leave the Mog House (0x05E zmrq, exit mode)
    // Place a furnishing: (itemId, container, slot, second floor, col, level, row, rotation).
    public Action<ushort, byte, byte, bool, byte, byte, byte, byte> MogPlace = (_, _, _, _, _, _, _, _) => { };
    public Action<ushort, byte, byte> MogStore = (_, _, _) => { };   // take a placed piece back into the bag
    public Action MogLayoutDone = () => { };                 // tell the server we stopped rearranging
    // Gardening: (pot item, pot container, pot slot) plus, for Add, the seed or crystal being fed.
    public Action<ushort, byte, byte, ushort, byte, byte> MogPlantAdd = (_, _, _, _, _, _) => { };
    public Action<ushort, byte, byte> MogPlantCheck = (_, _, _) => { };
    public Action<ushort, byte, byte, bool> MogPlantCrop = (_, _, _, _) => { };
    public Action<ushort, byte, byte> MogPlantStop = (_, _, _) => { };

    // Mannequins (0x03B): dress one piece from a Storage slot, or strip the whole thing.
    public Action<byte, byte, byte, byte, bool> MannequinDress = (_, _, _, _, _) => { };
    public Action<byte, byte> MannequinStrip = (_, _) => { };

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

    /// Pages that only show state (skills, job levels) opt in to being rebuilt once a second, so a page opened
    /// before the server's data arrived fills in when it does, as retail's do. Menus whose Populate asks the
    /// server for something must not opt in.
    protected virtual bool LiveRefresh => false;
    private double _sinceRefresh;

    public override void _Process(double delta)
    {
        if (!LiveRefresh) return;
        _sinceRefresh += delta;
        if (_sinceRefresh < 1.0) return;
        _sinceRefresh = 0;
        Populate();
    }

    protected void SetTitle(string t) { TitleText = t; if (_title is not null) _title.Text = t; }

    protected void SetEntries(IEnumerable<MenuEntry> entries)
    {
        _entries.Clear(); _entries.AddRange(entries);
        // Every menu's content funnels through here, so the offline menu harness reports what each one
        // actually built. An empty list is the failure this catches: a menu that opens to a blank panel
        // looks identical to a working one in a screenshot.
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_MENU") is { Length: > 0 })
            GD.Print($"[menu] {TitleText}: {_entries.Count} entries");
        // Same rows as before (a refresh): update them in place and keep the cursor where the player left it.
        if (_buttons.Count == _entries.Count && _buttons.Count > 0)
        {
            for (int k = 0; k < _entries.Count; k++)
            {
                _labels[k] = _entries[k].Label;
                _buttons[k].Disabled = !_entries[k].Enabled;
            }
            RefreshCursor();
            UpdateDetail();
            return;
        }
        foreach (var c in _list.GetChildren()) c.QueueFree();
        _buttons.Clear();
        // Labels have to go with their buttons; left in place, a rebuilt menu drew the previous rows' text.
        _labels.Clear();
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
        if (next != Cursor) MenuSound.Play(MenuSound.Move);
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
        if (Cursor >= 0 && Cursor < _entries.Count && _entries[Cursor].Enabled && _entries[Cursor].Confirm is { } act)
        {
            MenuSound.Play(MenuSound.Pick);
            act();
        }
        else MenuSound.Play(MenuSound.Error);
    }

    /// Step the cursor row's value, if it has one. False when the row has no Adjust.
    public bool AdjustCursor(int delta)
    {
        if (Cursor < 0 || Cursor >= _entries.Count || !_entries[Cursor].Enabled || _entries[Cursor].Adjust is not { } adj) return false;
        adj(delta);
        return true;
    }

    public virtual void OnBack() => Manager.Back();

    /// Confirm the first enabled row whose label starts with the text, as Enter on it would. False when
    /// there is none. Used by the live test hook to drive menus the way a player does.
    public bool Pick(string labelStart)
    {
        // "~text" matches anywhere in the label instead of at its start.
        bool anywhere = labelStart.StartsWith('~');
        string want = anywhere ? labelStart[1..] : labelStart;
        for (int i = 0; i < _entries.Count; i++)
        {
            string label = _entries[i].Label.TrimStart();
            bool hit = anywhere ? label.Contains(want, StringComparison.OrdinalIgnoreCase)
                                : label.StartsWith(want, StringComparison.OrdinalIgnoreCase);
            if (_entries[i].Enabled && hit) { Cursor = i; _entries[i].Confirm?.Invoke(); return true; }
        }
        return false;
    }

    /// Every row the top menu is showing, disabled ones marked. Used when a Pick misses, so a test log says
    /// what was actually on screen instead of only that nothing matched.
    public string RowsForDiag()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < _entries.Count; i++)
            sb.Append(i == 0 ? "" : " | ").Append(_entries[i].Enabled ? "" : "(off) ").Append(_entries[i].Label.Trim());
        return sb.ToString();
    }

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
            case Key.Right when top.AdjustCursor(1): break;   // a value row steps instead
            case Key.Left when top.AdjustCursor(-1): break;
            case Key.Right or Key.Enter or Key.KpEnter: top.Confirm(); break;   // Right/Enter = into / confirm
            case Key.Left or Key.Escape or Key.Backspace: MenuSound.Play(MenuSound.Cancel); top.OnBack(); break;  // Left/Esc = back / cancel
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
