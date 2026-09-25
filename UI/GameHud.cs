using System;
using Godot;
using XiHeadless.Game;

namespace Vellichor.UI;

/// <summary>
/// In-world HUD (phase 1): HP/MP/TP bars + name/job/level (bottom-left), a live chat window
/// (all channels, color-coded), and a target readout. Fed each frame from the live WorldState.
/// Styling is deliberately minimal — flagged for visual review. All data is real (verified headless).
/// </summary>
public partial class GameHud : CanvasLayer
{
    private Label _name = null!, _job = null!, _hp = null!, _mp = null!, _tp = null!, _target = null!, _event = null!, _location = null!, _invite = null!;
    private ProgressBar _hpBar = null!, _mpBar = null!, _tpBar = null!, _xpBar = null!;
    private Label _xp = null!;
    private RichTextLabel _chat = null!;
    private HBoxContainer _chatTabs = null!;
    private readonly System.Collections.Generic.List<Button> _chatTabBtns = new();
    private int _chatFilter;   // 0=All, 1=Party, 2=Tell, 3=Linkshell, 4=Say/area
    private static readonly string[] ChatFilters = { "All", "Party", "Tell", "LS", "Say" };
    private LineEdit _chatInput = null!;
    private Radar _radar = null!;
    private int _lastChatCount = -1;
    private PanelContainer _partyPanel = null!;
    private VBoxContainer _partyBox = null!;
    private string _lastPartySig = "";
    /// Hand the status bar its icon sheet. Called once the DAT archive exists; without it the bar keeps
    /// showing effect names only.
    public void SetBuffIcons(System.Collections.Generic.Dictionary<string, Vellichor.Dat.ImgTexture> sheet)
    {
        _buffIconTex = new System.Collections.Generic.Dictionary<string, ImageTexture>();
        foreach (var (name, img) in sheet)
        {
            var im = Image.CreateFromData(img.Width, img.Height, false, Image.Format.Rgba8, img.Rgba);
            _buffIconTex[name] = ImageTexture.CreateFromImage(im);
        }
        _lastBuffSig = ""; // force a rebuild on the next tick now that textures exist
    }

    // Slot index -> the countdown label drawn on that icon. Rebuilt with the icons, ticked every frame.
    private readonly System.Collections.Generic.List<(int Slot, Label Text)> _buffTimers = new();

    /// Rebuild the icon row for the current effect list. Only effects with a mapped icon appear here; the
    /// name line underneath still lists every effect, mapped or not.
    private void RefreshBuffIcons(ushort[] icons)
    {
        foreach (var child in _buffIcons.GetChildren()) child.QueueFree();
        _buffTimers.Clear();
        if (_buffIconTex.Count == 0) return;
        for (int slot = 0; slot < icons.Length; slot++)
        {
            ushort id = icons[slot];
            if (id is 0 or 255) continue;
            string? iconName = Vellichor.Dat.StatusIcons.IconNameFor(id);
            if (iconName is null || !_buffIconTex.TryGetValue(iconName, out var tex)) continue;
            var r = new TextureRect
            {
                Texture = tex,
                CustomMinimumSize = new Vector2(24, 24),
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TooltipText = Vellichor.UI.Menus.GameData.StatusName(id),
            };
            // Countdown sits on the icon, as retail does. Only effects the server timed get one; the rest
            // have no duration on the wire at all, so no number is invented for them.
            var t = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Right };
            t.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
            t.OffsetTop = -11;
            t.AddThemeFontSizeOverride("font_size", 9);
            t.AddThemeColorOverride("font_color", new Color(1f, 1f, 0.75f));
            t.AddThemeConstantOverride("outline_size", 3);
            t.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0));
            r.AddChild(t);
            _buffTimers.Add((slot, t));
            _buffIcons.AddChild(r);
        }
    }

    /// Tick the buff countdowns. Separate from the signature-gated rebuild above, because the effect list
    /// does not change while a timer runs down but the number on it has to.
    private void UpdateBuffTimers(XiHeadless.Game.WorldState ws)
    {
        foreach (var (slot, label) in _buffTimers)
        {
            int left = ws.StatusSecondsLeft(slot);
            label.Text = left < 0 ? ""
                       : left >= 3600 ? $"{left / 3600}h"
                       : left >= 60 ? $"{left / 60}m"
                       : $"{left}";
        }
    }

    private Label _buffs = null!;
    private GridContainer _buffIcons = null!;
    // icon name -> texture, decoded once from the spell/ability sheet. Empty when the DATs are not present.
    private System.Collections.Generic.Dictionary<string, ImageTexture> _buffIconTex = new();
    private string _lastBuffSig = "";
    private Label _sellPrompt = null!;
    private Label _rebindHint = null!;

    // Logout button + on-screen countdown (so you never need the terminal to know it's logging out).
    private Control _logoutOverlay = null!;
    private Label _logoutLabel = null!;
    private double _logoutRemaining = -1; // seconds left in the graceful-logout hold; <0 = inactive
    public System.Action? OnLogout;       // wired by Main to the graceful RequestQuit path
    public System.Action<uint>? OnTargetEntity; // click a party-window row to target that member

    private static Color AllegianceColor(byte a) => a switch
    {
        0 => new Color(0.9f, 0.3f, 0.25f),      // mob (red)
        1 => new Color(0.35f, 0.7f, 1f),        // player (blue)
        >= 2 and <= 4 => new Color(0.4f, 0.9f, 0.45f), // npc (green)
        _ => new Color(0.95f, 0.65f, 0.15f),    // beastmen/other (orange)
    };

    /// Wired by Main to actually send (channel byte, text). Send is flagged for live test.
    public Action<byte, string>? OnSend;
    /// Wired by Main to send a tell: (recipient name, message). From "/tell name msg" or "/t name msg".
    public Action<string, string>? OnTell;
    /// True while the chat box has keyboard focus — Main pauses movement so WASD types, not walks.
    public bool ChatFocused => _chatInput is not null && _chatInput.HasFocus();
    public void FocusChat() => _chatInput?.GrabFocus();
    /// Append text to the chat line and put the caret at the end, then focus it. Used by the auto-translate
    /// picker so a chosen phrase lands where the player was typing.
    public void InsertChat(string text)
    {
        if (_chatInput is null || string.IsNullOrEmpty(text)) return;
        _chatInput.Text += text;
        _chatInput.CaretColumn = _chatInput.Text.Length;
        _chatInput.GrabFocus();
    }
    public void ReleaseChatFocus() { if (_chatInput is not null && _chatInput.HasFocus()) _chatInput.ReleaseFocus(); }

    private static readonly string[] JobAbbr =
        { "—", "WAR", "MNK", "WHM", "BLM", "RDM", "THF", "PLD", "DRK", "BST", "BRD", "RNG",
          "SAM", "NIN", "DRG", "SMN", "BLU", "COR", "PUP", "DNC", "SCH", "GEO", "RUN" };
    private static string Job(byte id) => id < JobAbbr.Length ? JobAbbr[id] : $"job{id}";

    // FFXI /check difficulty (0..6) -> the familiar con label.
    private static string ConName(int d) => d switch
    {
        0 => "Too Weak", 1 => "Easy Prey", 2 => "Decent Challenge", 3 => "Even Match",
        4 => "Tough", 5 => "Very Tough", 6 => "Incredibly Tough", _ => $"con{d}",
    };

    private static Color KindColor(byte k) => k switch
    {
        1 => new Color(1f, 0.6f, 0.2f),   // shout
        3 => new Color(1f, 0.5f, 0.8f),   // tell
        4 or 15 => new Color(0.4f, 0.8f, 1f), // party
        5 => new Color(0.5f, 1f, 0.5f),   // linkshell
        _ => new Color(0.9f, 0.9f, 0.9f), // say/area/system
    };

    private Label _help = null!;

    /// F1: toggle the on-screen controls cheat-sheet.
    public void ToggleHelp() => _help.Visible = !_help.Visible;

    /// Apply the global ui.scale setting (percent) to the whole HUD layer. Per-element scale (Phase 8)
    /// multiplies on top of this.
    public void ApplyUiScale()
    {
        Vellichor.Controls.ClientSettings.Load();
        _uiScale = Mathf.Clamp(Vellichor.Controls.ClientSettings.GetInt("ui.scale", 100) / 100f, 0.5f, 2.0f);
        // Applied per element (not to the whole layer) so anchored panels scale in place instead of
        // sliding off-screen. Per-element scale from the HUD editor multiplies on top of this.
        foreach (var (c, name, basePos) in _movables)
            ApplyLayout(c, basePos, Vellichor.Controls.HudLayout.Get(name));
    }

    private static float _uiScale = 1f;

    // --- WoW-style movable HUD ---------------------------------------------------------------------
    private readonly System.Collections.Generic.List<(Control c, string name, Vector2 basePos)> _movables = new();
    private readonly System.Collections.Generic.List<Control> _handles = new();
    private bool _hudEdit;
    private Label _editBanner = null!;

    /// Register a HUD element as movable. Applies any saved offset now; edit mode drags update + persist it.
    private HBoxContainer? _hotbar;
    private readonly System.Collections.Generic.List<Button> _hotbarSlots = new();
    private Label? _hotbarPalette;
    private int _hotPalette;

    /// Fires a macro slot. Set by the host to the same RunMacro the number keys use.
    public System.Action<int, int>? RunMacro;

    private void BuildHotbar()
    {
        var box = new VBoxContainer();
        box.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        // Sits above the bottom-left stats panel rather than across it. Both are movable in HUD edit mode,
        // but the default should not ship overlapping.
        box.Position = new Vector2(-220, -128);
        box.CustomMinimumSize = new Vector2(600, 0);

        _hotbarPalette = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _hotbarPalette.AddThemeFontSizeOverride("font_size", 11);
        _hotbarPalette.AddThemeColorOverride("font_color", new Color(0.72f, 0.78f, 0.88f));
        box.AddChild(_hotbarPalette);

        _hotbar = new HBoxContainer();
        _hotbar.AddThemeConstantOverride("separation", 4);
        box.AddChild(_hotbar);

        for (int i = 0; i < Vellichor.Controls.Macros.Slots; i++)
        {
            int slot = i;
            var b = new Button { CustomMinimumSize = new Vector2(56, 42), ClipText = true };
            b.AddThemeFontSizeOverride("font_size", 10);
            // Pressed rather than a lambda on Pressed with a captured loop variable read later: the slot is
            // captured by value here so every button keeps its own.
            b.Pressed += () => RunMacro?.Invoke(_hotPalette, slot);
            _hotbar.AddChild(b);
            _hotbarSlots.Add(b);
        }
        AddChild(box);
        RegisterMovable(box, "hotbar");
        RefreshHotbar();
    }

    /// Slot label text, for verification harnesses.
    public string HotbarLabel(int slot) =>
        slot >= 0 && slot < _hotbarSlots.Count ? _hotbarSlots[slot].Text.Replace("\n", " ") : "";

    /// Whether a slot is disabled (empty), for verification harnesses.
    public bool HotbarDisabled(int slot) =>
        slot >= 0 && slot < _hotbarSlots.Count && _hotbarSlots[slot].Disabled;

    /// Fire a slot exactly as a click does, for verification harnesses.
    public void FireHotbarSlot(int slot) => RunMacro?.Invoke(_hotPalette, slot);

    /// Cycle to the next macro palette. The number keys stay bound to Ctrl and Alt regardless.
    public void CycleHotbarPalette()
    {
        _hotPalette = (_hotPalette + 1) % Vellichor.Controls.Macros.Palettes;
        RefreshHotbar();
    }

    /// Redraw the slot labels from the macro store. Called on build, on a palette change, and after the
    /// macro editor writes, so the bar never shows a stale name.
    public void RefreshHotbar()
    {
        if (_hotbarPalette is null) return;
        _hotbarPalette.Text = $"{Vellichor.Controls.Macros.PaletteName(_hotPalette)} palette   " +
                              $"({Vellichor.Controls.Macros.PaletteName(_hotPalette)}+1..0, or click)";
        for (int i = 0; i < _hotbarSlots.Count; i++)
        {
            var m = Vellichor.Controls.Macros.Get(_hotPalette, i);
            string key = i == 9 ? "0" : (i + 1).ToString();
            string label = !string.IsNullOrWhiteSpace(m.Name) ? m.Name
                         : m.Lines.Count > 0 ? m.Lines[0]
                         : "";
            _hotbarSlots[i].Text = label.Length > 0 ? $"{key}\n{label}" : key;
            _hotbarSlots[i].Disabled = label.Length == 0;
            _hotbarSlots[i].TooltipText = m.Lines.Count > 0
                ? string.Join("\n", m.Lines)
                : "empty slot";
        }
    }

    private void RegisterMovable(Control c, string name)
    {
        var basePos = c.Position;
        var e = Vellichor.Controls.HudLayout.Get(name);
        ApplyLayout(c, basePos, e);
        _movables.Add((c, name, basePos));
    }

    // Apply a saved entry (offset + scale + opacity) to an element.
    private static void ApplyLayout(Control c, Vector2 basePos, Vellichor.Controls.HudLayout.Entry e)
    {
        c.Position = basePos + e.Offset;
        float sc = e.Scale * _uiScale;
        c.Scale = new Vector2(sc, sc);
        var m = c.Modulate; c.Modulate = new Color(m.R, m.G, m.B, e.Alpha);
    }

    private const float SnapGrid = 8f; // drag snaps to this pixel grid

    public bool HudEditActive => _hudEdit;

    /// Toggle layout-edit mode: overlays a draggable handle on every movable element. Drag to reposition;
    /// the offset persists to user://hudlayout.cfg on release. Toggling off removes the handles.
    public void ToggleHudEdit()
    {
        _hudEdit = !_hudEdit;
        if (_hudEdit) BuildEditHandles(); else ClearEditHandles();
        _editBanner.Visible = _hudEdit;
    }

    public void ResetHudLayout()
    {
        Vellichor.Controls.HudLayout.ResetAll();
        foreach (var (c, _, basePos) in _movables)
            ApplyLayout(c, basePos, new Vellichor.Controls.HudLayout.Entry(Vector2.Zero, 1f, 1f));
        if (_hudEdit) { ClearEditHandles(); BuildEditHandles(); }
    }

    private void ClearEditHandles()
    {
        foreach (var h in _handles) h.QueueFree();
        _handles.Clear();
    }

    private void BuildEditHandles()
    {
        ClearEditHandles();
        foreach (var (c, name, _) in _movables)
        {
            var rect = c.GetRect();
            var handle = new Panel { Position = rect.Position, CustomMinimumSize = new Vector2(Mathf.Max(60, rect.Size.X), Mathf.Max(24, rect.Size.Y)) };
            handle.Size = handle.CustomMinimumSize;
            handle.MouseFilter = Control.MouseFilterEnum.Stop;
            var sb = new StyleBoxFlat { BgColor = new Color(0.2f, 0.6f, 1f, 0.28f), BorderColor = new Color(0.5f, 0.85f, 1f, 0.95f) };
            sb.SetBorderWidthAll(2);
            handle.AddThemeStyleboxOverride("panel", sb);
            var tag = new Label { Text = name, Position = new Vector2(4, 2) };
            tag.AddThemeFontSizeOverride("font_size", 12);
            handle.AddChild(tag);
            Control target = c; string nm = name; Vector2 basePos = _movables.Find(m => m.c == c).basePos;
            bool dragging = false;
            handle.GuiInput += e =>
            {
                if (e is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
                {
                    dragging = mb.Pressed;
                    if (!mb.Pressed)
                    {
                        // Snap the final offset to the grid, then persist it.
                        var off = target.Position - basePos;
                        off = new Vector2(Mathf.Round(off.X / SnapGrid) * SnapGrid, Mathf.Round(off.Y / SnapGrid) * SnapGrid);
                        target.Position = basePos + off;
                        handle.Position = target.GetRect().Position;
                        Vellichor.Controls.HudLayout.SetOffset(nm, off);
                    }
                }
                else if (e is InputEventMouseMotion mm && dragging)
                {
                    target.Position += mm.Relative;
                    handle.Position += mm.Relative;
                }
                else if (e is InputEventMouseButton w && w.Pressed
                         && w.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
                {
                    // Wheel = scale, Shift+wheel = opacity. Both persist immediately.
                    float dir = w.ButtonIndex == MouseButton.WheelUp ? 1f : -1f;
                    var cur = Vellichor.Controls.HudLayout.Get(nm);
                    if (w.ShiftPressed) Vellichor.Controls.HudLayout.SetAlpha(nm, cur.Alpha + dir * 0.1f);
                    else Vellichor.Controls.HudLayout.SetScale(nm, cur.Scale + dir * 0.1f);
                    ApplyLayout(target, basePos, Vellichor.Controls.HudLayout.Get(nm));
                    handle.Position = target.GetRect().Position;
                }
            };
            AddChild(handle);
            _handles.Add(handle);
        }
    }

    /// Select a chat channel tab and force a rebuild of the log next frame.
    private void SetChatFilter(int idx)
    {
        _chatFilter = Mathf.Clamp(idx, 0, ChatFilters.Length - 1);
        RefreshChatTabs();
        _lastChatCount = -1; // force re-render with the new filter
    }

    // Highlight the active tab so it reads as a tab strip, not five buttons.
    private void RefreshChatTabs()
    {
        for (int i = 0; i < _chatTabBtns.Count; i++)
        {
            bool on = i == _chatFilter;
            _chatTabBtns[i].Modulate = on ? new Color(1f, 1f, 1f) : new Color(0.62f, 0.66f, 0.72f);
            _chatTabBtns[i].Text = on ? $"[{ChatFilters[i]}]" : ChatFilters[i];
        }
    }

    // Whether a chat line's FFXI channel passes the active filter. Kinds: 0=Say,1=Shout,3=Tell,
    // 4/15=Party,5=Linkshell,6=Say(area),26=Emote.
    private bool ChatLinePasses(byte kind) => _chatFilter switch
    {
        1 => kind is 4 or 15,
        2 => kind == 3,
        3 => kind == 5,
        4 => kind is 0 or 1 or 6 or 26,
        _ => true,
    };
    public void SetRebindHint(string text) { if (_rebindHint is not null) _rebindHint.Text = text; }

    /// Show the graceful-logout countdown overlay (called when a logout / window-close begins). The
    /// ~40s hold is the server clearing the session; closing early orphans it and crashes the next login.
    public void StartLogoutCountdown(double seconds)
    {
        _logoutRemaining = seconds;
        _logoutOverlay.Visible = true;
    }

    public override void _Process(double delta)
    {
        if (_logoutRemaining < 0) return;
        _logoutRemaining -= delta;
        int s = System.Math.Max(0, (int)System.Math.Ceiling(_logoutRemaining));
        _logoutLabel.Text = s > 0
            ? $"Logging out…\n\nSaving your character with the server.\nPlease wait {s}s — do not force-quit.\n(closing early orphans the session)"
            : "Logout complete. Closing…";
    }

    public override void _Ready()
    {
        Vellichor.Controls.HudLayout.Load(); // saved element offsets, applied in RegisterMovable
        ApplyUiScale();                       // global ui.scale setting (per-element scale is separate)
        // Controls cheat-sheet (F1), hidden by default.
        _help = new Label
        {
            Text = "Controls (keyboard)\n" +
                   "WASD move · Shift sprint · ←/→ camera · PageUp/Dn zoom · F follow · Home auto-run\n" +
                   "-  (minus): main menu     Esc: cancel / deselect / leave event\n" +
                   "Tab: cycle target · Enter: talk to NPC / chat\n" +
                   "Ctrl+M magic · Ctrl+J abilities · Ctrl+W weapon skill\n" +
                   "Ctrl+I items · Ctrl+A attack · Ctrl+R ranged · Ctrl+C check · Ctrl+H rest\n" +
                   "menu: Magic/Abilities/Items/Equipment/Party/Effects/Status\n" +
                   "in menus: ↑↓ move · →/Enter select · ←/Esc back\n" +
                   "chat: /p party · /l linkshell · /sh shout · /y yell · /tell name msg",
            Visible = false,
        };
        _help.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _help.OffsetLeft = -220; _help.OffsetRight = 220; _help.OffsetTop = 80;
        _help.AddThemeFontSizeOverride("font_size", 15);
        _help.AddThemeColorOverride("font_color", new Color(0.95f, 0.95f, 0.8f));
        AddChild(_help);

        // --- stats panel (bottom-left) ---
        var panel = new PanelContainer();
        panel.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        panel.Position = new Vector2(16, -176);
        panel.CustomMinimumSize = new Vector2(280, 0);
        AddChild(panel);
        RegisterMovable(panel, "stats");
        var vb = new VBoxContainer(); vb.AddThemeConstantOverride("separation", 3);
        var mc = new MarginContainer();
        foreach (var s in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) mc.AddThemeConstantOverride(s, 10);
        mc.AddChild(vb); panel.AddChild(mc);

        _name = new Label { Text = "—" }; _name.AddThemeFontSizeOverride("font_size", 18); vb.AddChild(_name);
        _job = new Label { Text = "" }; vb.AddChild(_job);
        (_hpBar, _hp) = Bar(vb, "HP", new Color(0.85f, 0.25f, 0.2f));
        (_mpBar, _mp) = Bar(vb, "MP", new Color(0.3f, 0.5f, 0.95f));
        (_tpBar, _tp) = Bar(vb, "TP", new Color(0.2f, 0.8f, 0.5f));
        (_xpBar, _xp) = Bar(vb, "XP", new Color(0.8f, 0.7f, 0.2f));

        // --- hotbar (bottom-center) ---
        // Backed by the SAME macro store the Ctrl/Alt number keys use, so a slot means one thing whatever
        // fires it. Retail FFXI has no clickable bar, only the keyboard macro palettes; this is the modern
        // element on top of them, not a second parallel system.
        BuildHotbar();

        // --- target readout (top-center) ---
        _target = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Center };
        _target.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _target.Position = new Vector2(-100, 24); _target.CustomMinimumSize = new Vector2(200, 0);
        _target.AddThemeFontSizeOverride("font_size", 16);
        AddChild(_target);
        RegisterMovable(_target, "target");

        // Cutscene/event banner (top-center). Phase 1: indicator only; full playback is a milestone.
        _event = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Center };
        _event.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _event.Position = new Vector2(-220, 52); _event.CustomMinimumSize = new Vector2(440, 0);
        _event.AddThemeColorOverride("font_color", new Color(1f, 0.9f, 0.5f));
        _event.AddThemeFontSizeOverride("font_size", 15);
        AddChild(_event);

        // Party-invite prompt (top-center, below the event banner).
        _invite = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Center };
        _invite.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _invite.Position = new Vector2(-260, 80); _invite.CustomMinimumSize = new Vector2(520, 0);
        _invite.AddThemeColorOverride("font_color", new Color(0.5f, 1f, 0.6f));
        _invite.AddThemeFontSizeOverride("font_size", 16);
        AddChild(_invite);

        // Zone name + coordinates, top-right (below the radar).
        _location = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Right };
        _location.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _location.OffsetLeft = -320; _location.OffsetRight = -16; _location.OffsetTop = 210;
        _location.AddThemeFontSizeOverride("font_size", 14);
        _location.AddThemeColorOverride("font_color", new Color(0.9f, 0.92f, 0.8f));
        AddChild(_location);
        RegisterMovable(_location, "location");

        // Sell-confirm prompt (center, below the invite prompt). Shown when a shop appraisal is in.
        _sellPrompt = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Center };
        _sellPrompt.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _sellPrompt.Position = new Vector2(-280, 110); _sellPrompt.CustomMinimumSize = new Vector2(560, 0);
        _sellPrompt.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.4f));
        _sellPrompt.AddThemeFontSizeOverride("font_size", 16);
        AddChild(_sellPrompt);

        // Rebind-capture hint (center screen), shown while the Config menu is waiting for a key.
        _rebindHint = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Center };
        _rebindHint.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _rebindHint.Position = new Vector2(-280, 160); _rebindHint.CustomMinimumSize = new Vector2(560, 0);
        _rebindHint.AddThemeColorOverride("font_color", new Color(0.6f, 0.9f, 1f));
        _rebindHint.AddThemeFontSizeOverride("font_size", 18);
        AddChild(_rebindHint);

        // Active status effects, top-right under the location line (wraps; names, not icons yet).
        _buffs = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Right, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _buffs.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _buffs.OffsetLeft = -320; _buffs.OffsetRight = -16; _buffs.OffsetTop = 292;
        _buffs.AddThemeFontSizeOverride("font_size", 13);
        _buffs.AddThemeColorOverride("font_color", new Color(0.7f, 0.9f, 1f));
        AddChild(_buffs);
        RegisterMovable(_buffs, "buffs");

        // Icon row sits directly above the name line: mapped effects show as icons, the rest stay as text,
        // so an unmapped effect is never invisible.
        _buffIcons = new GridContainer { Columns = 11 };
        _buffIcons.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _buffIcons.OffsetLeft = -304; _buffIcons.OffsetRight = -16; _buffIcons.OffsetTop = 232;
        _buffIcons.AddThemeConstantOverride("h_separation", 2);
        _buffIcons.AddThemeConstantOverride("v_separation", 2);
        AddChild(_buffIcons);
        RegisterMovable(_buffIcons, "bufficons");

        // Logout button, top-right corner.
        var logoutBtn = new Button { Text = "Logout" };
        logoutBtn.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        logoutBtn.OffsetLeft = -104; logoutBtn.OffsetRight = -16; logoutBtn.OffsetTop = 12;
        logoutBtn.FocusMode = Control.FocusModeEnum.None; // keyboard nav shouldn't land here
        logoutBtn.Pressed += () => OnLogout?.Invoke();
        AddChild(logoutBtn);

        // Full-screen logout countdown overlay (hidden until a graceful logout starts).
        _logoutOverlay = new ColorRect { Color = new Color(0, 0, 0, 0.75f), Visible = false };
        _logoutOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _logoutOverlay.MouseFilter = Control.MouseFilterEnum.Stop;
        AddChild(_logoutOverlay);
        _logoutLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _logoutLabel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _logoutLabel.AddThemeFontSizeOverride("font_size", 26);
        _logoutLabel.AddThemeColorOverride("font_color", new Color(1f, 0.95f, 0.7f));
        _logoutOverlay.AddChild(_logoutLabel);

        // --- chat window (bottom, above stats) ---
        var chatPanel = new PanelContainer();
        chatPanel.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        chatPanel.Position = new Vector2(16, -430); chatPanel.CustomMinimumSize = new Vector2(460, 250);
        chatPanel.Modulate = new Color(1, 1, 1, 0.9f);
        AddChild(chatPanel);
        RegisterMovable(chatPanel, "chat");
        _chat = new RichTextLabel { BbcodeEnabled = true, ScrollFollowing = true, FitContent = false };
        var cm = new MarginContainer();
        foreach (var s in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) cm.AddThemeConstantOverride(s, 8);
        cm.AddChild(_chat); chatPanel.AddChild(cm);

        // Chat filter toggle (top-right of the chat panel): cycles which channels the log shows.
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_CHATFILTER") is { } cf && int.TryParse(cf, out var cfi))
            _chatFilter = Math.Clamp(cfi, 0, ChatFilters.Length - 1);
        // Channel tabs across the top of the chat window: click one to filter the log to that channel.
        _chatTabs = new HBoxContainer();
        _chatTabs.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _chatTabs.Position = new Vector2(18, -456);
        _chatTabs.AddThemeConstantOverride("separation", 2);
        for (int i = 0; i < ChatFilters.Length; i++)
        {
            int idx = i;
            var b = new Button { Text = ChatFilters[i], FocusMode = Control.FocusModeEnum.None };
            b.AddThemeFontSizeOverride("font_size", 12);
            b.Pressed += () => SetChatFilter(idx);
            _chatTabs.AddChild(b);
            _chatTabBtns.Add(b);
        }
        AddChild(_chatTabs);
        RegisterMovable(_chatTabs, "chattabs");
        RefreshChatTabs();

        // Chat input (Enter to focus/send). Prefix /p party, /sh shout, else say.
        _chatInput = new LineEdit { PlaceholderText = "Press Enter to chat  (/p party, /l linkshell, /sh shout)" };
        _chatInput.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _chatInput.Position = new Vector2(16, -202); _chatInput.CustomMinimumSize = new Vector2(460, 26);
        _chatInput.Size = new Vector2(460, 26);
        _chatInput.TextSubmitted += t =>
        {
            t = t.Trim();
            if (t.Length > 0)
            {
                // "/tell name msg" (or "/t name msg") sends a tell; other prefixes pick a channel.
                if ((t.StartsWith("/tell ") || t.StartsWith("/t ")) && OnTell is not null)
                {
                    string rest = t[(t.IndexOf(' ') + 1)..].TrimStart();
                    int sp = rest.IndexOf(' ');
                    if (sp > 0) OnTell(rest[..sp], rest[(sp + 1)..]);
                }
                else if (OnSend is not null)
                {
                    byte mode = 0; string msg = t;
                    if (t.StartsWith("/p ")) { mode = 4; msg = t[3..]; }
                    else if (t.StartsWith("/sh ")) { mode = 1; msg = t[4..]; }
                    else if (t.StartsWith("/l2 ")) { mode = 27; msg = t[4..]; } // linkshell 2
                    else if (t.StartsWith("/l ")) { mode = 5; msg = t[3..]; }   // linkshell 1
                    else if (t.StartsWith("/y ")) { mode = 26; msg = t[3..]; }  // yell
                    else if (t.StartsWith("/s ")) { mode = 0; msg = t[3..]; }
                    OnSend(mode, msg);
                }
            }
            _chatInput.Clear();
            _chatInput.ReleaseFocus();
        };
        AddChild(_chatInput);
        RegisterMovable(_chatInput, "chatinput");

        _radar = new Radar();
        AddChild(_radar);
        RegisterMovable(_radar, "radar");

        // --- party window (top-left) --- shown only while in a party; self + members with HP%/MP%.
        _partyPanel = new PanelContainer { Visible = false };
        _partyPanel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        _partyPanel.Position = new Vector2(16, 16);
        _partyPanel.CustomMinimumSize = new Vector2(210, 0);
        AddChild(_partyPanel);
        _partyBox = new VBoxContainer(); _partyBox.AddThemeConstantOverride("separation", 4);
        var pm = new MarginContainer();
        foreach (var s in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) pm.AddThemeConstantOverride(s, 8);
        pm.AddChild(_partyBox); _partyPanel.AddChild(pm);
        RegisterMovable(_partyPanel, "party");

        // HUD edit-mode banner (hidden until edit mode is toggled).
        _editBanner = new Label { Text = "HUD EDIT MODE   drag to move (snaps to grid)  ·  wheel: scale  ·  shift+wheel: opacity  ·  Insert: done", HorizontalAlignment = HorizontalAlignment.Center, Visible = false };
        _editBanner.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _editBanner.Position = new Vector2(-320, 4); _editBanner.CustomMinimumSize = new Vector2(640, 0);
        _editBanner.AddThemeColorOverride("font_color", new Color(0.6f, 0.9f, 1f));
        _editBanner.AddThemeFontSizeOverride("font_size", 16);
        AddChild(_editBanner);
    }

    // One compact party row: name + HP%/MP% mini-bars. Rebuilt when the party updates (roster is tiny).
    // In-zone rows are click-to-target (so you can select a party member to heal without cycling).
    /// One side of the trade window as a readable list. Both sides are shown: a trade where you can only
    /// see what the other person put up is a trade you should not be accepting.
    private static string TradeSide((ushort Item, uint Qty)[] slots)
    {
        var parts = new System.Collections.Generic.List<string>();
        foreach (var (item, qty) in slots)
        {
            if (item == 0) continue;
            string nm = Vellichor.UI.Menus.GameData.Items.TryGetValue(item, out var ii) ? ii.Name : $"item#{item}";
            parts.Add(qty > 1 ? $"{nm} x{qty}" : nm);
        }
        return parts.Count > 0 ? string.Join(", ", parts) : "nothing";
    }

    /// The trade partner's name, from the entity list when it is in zone, else their id.
    private static string TradePartnerName(XiHeadless.Game.WorldState ws)
        => ws.Entities.TryGetValue(ws.TradePartnerId, out var e) && !string.IsNullOrEmpty(e.Name)
            ? e.Name : $"Player {(ws.TradePartnerId & 0xFFF):X}";

    private Control PartyRow(string name, int hpp, int mpp, bool sameZone, uint entityId, string job = "",
                            ushort[]? effects = null)
    {
        var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", 1);
        if (sameZone && entityId != 0 && OnTargetEntity is not null)
        {
            box.MouseFilter = Control.MouseFilterEnum.Stop;
            box.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) OnTargetEntity(entityId); };
        }
        var nl = new Label { Text = job.Length > 0 ? $"{name}  {job}" : name };
        nl.AddThemeFontSizeOverride("font_size", 13);
        if (!sameZone) nl.AddThemeColorOverride("font_color", new Color(0.6f, 0.6f, 0.6f)); // out of zone = dimmed
        box.AddChild(nl);
        var bars = new HBoxContainer(); bars.AddThemeConstantOverride("separation", 4);
        ProgressBar Mini(int pct, Color col)
        {
            var b = new ProgressBar { MinValue = 0, MaxValue = 100, Value = pct, ShowPercentage = false, CustomMinimumSize = new Vector2(90, 8), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            b.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = col });
            return b;
        }
        bars.AddChild(Mini(hpp, new Color(0.85f, 0.25f, 0.2f)));
        bars.AddChild(Mini(mpp, new Color(0.3f, 0.5f, 0.95f)));
        box.AddChild(bars);
        // A party member's own effects (0x076). Knowing that the healer is silenced is the whole basis of
        // playing a support job, and it was not on screen anywhere. Icons only, at half size, and only the
        // ones the sheet has: an unmapped effect is left off rather than shown as a blank square.
        if (effects is not null && _buffIconTex.Count > 0)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 1);
            foreach (ushort id in effects)
            {
                if (id is 0 or 255) continue;
                string? icon = Vellichor.Dat.StatusIcons.IconNameFor(id);
                if (icon is null || !_buffIconTex.TryGetValue(icon, out var tex)) continue;
                row.AddChild(new TextureRect
                {
                    Texture = tex,
                    CustomMinimumSize = new Vector2(14, 14),
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    TooltipText = Vellichor.UI.Menus.GameData.StatusName(id),
                });
            }
            if (row.GetChildCount() > 0) box.AddChild(row);
            else row.QueueFree();
        }
        return box;
    }

    private static (ProgressBar, Label) Bar(VBoxContainer parent, string tag, Color col)
    {
        var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 6);
        var t = new Label { Text = tag, CustomMinimumSize = new Vector2(28, 0) }; row.AddChild(t);
        var bar = new ProgressBar { CustomMinimumSize = new Vector2(160, 14), ShowPercentage = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var sb = new StyleBoxFlat { BgColor = col }; bar.AddThemeStyleboxOverride("fill", sb);
        row.AddChild(bar);
        var val = new Label { Text = "0", CustomMinimumSize = new Vector2(90, 0) }; row.AddChild(val);
        parent.AddChild(row);
        return (bar, val);
    }

    public void Update(WorldState ws, Vector3 playerGodot)
    {
        // radar: nearby entities relative to the player, in Godot world XZ
        var dots = new System.Collections.Generic.List<(Vector2, Color)>();
        try
        {
            foreach (var e in System.Linq.Enumerable.ToArray(ws.Entities.Values))
            {
                if (!string.IsNullOrEmpty(ws.MyName) && e.Name == ws.MyName) continue;
                var g = new Vector3(-e.X, Vellichor.Render.EntityRenderer.YSign * e.Y, e.Z);
                dots.Add((new Vector2(g.X - playerGodot.X, g.Z - playerGodot.Z), AllegianceColor(e.Allegiance)));
            }
        }
        catch { }
        _radar.SetDots(dots);

        _name.Text = string.IsNullOrEmpty(ws.MyName) ? "—" : ws.MyName;
        _job.Text = ws.MainJob > 0
            ? $"Lv{ws.MainJobLevel} {Job(ws.MainJob)}/{Job(ws.SubJob)} · {ws.Gil:N0} gil"
            : "";
        _hpBar.MaxValue = Math.Max(1, ws.MaxHp); _hpBar.Value = ws.Hp; _hp.Text = $"{ws.Hp}/{ws.MaxHp}";
        _mpBar.MaxValue = Math.Max(1, ws.MaxMp); _mpBar.Value = ws.Mp; _mp.Text = $"{ws.Mp}/{ws.MaxMp}";
        _tpBar.MaxValue = 3000; _tpBar.Value = ws.Tp; _tp.Text = $"{ws.Tp}";
        _xpBar.MaxValue = Math.Max(1, (int)ws.ExpNext); _xpBar.Value = Math.Min((int)ws.ExpNow, (int)ws.ExpNext);
        _xp.Text = ws.ExpNext > 0 ? $"{ws.ExpNow}/{ws.ExpNext}" : "—";

        // target
        _target.Text = "";
        if (ws.CurrentTargetId != 0)
        {
            try
            {
                foreach (var e in System.Linq.Enumerable.ToArray(ws.Entities.Values))
                    if (e.Id == ws.CurrentTargetId)
                    {
                        string con = ws.ConTargetId == e.Id && ws.ConDifficulty >= 0
                            ? $"  Lv{ws.ConMobLevel} ({ConName(ws.ConDifficulty)})" : "";
                        // Target of target: who our target is fighting. Only shown when the server actually
                        // reports it, so nothing appears against a server that leaves BtTargetID at 0.
                        string tot = "";
                        if (e.BtTargetId != 0)
                        {
                            string totName = e.BtTargetId == ws.MyId ? "you" : $"#{e.BtTargetId:X}";
                            foreach (var o in System.Linq.Enumerable.ToArray(ws.Entities.Values))
                                if (o.Id == e.BtTargetId && !string.IsNullOrEmpty(o.Name)) { totName = o.Name; break; }
                            tot = $"\n   → {totName}";
                        }
                        // A player's own inspect line (0x0CA), which is what /check on a player actually
                        // returns and had nowhere to appear. The bazaar flag is the useful half: it is how
                        // you know there is something to buy before walking over.
                        string insp = "";
                        if (!string.IsNullOrEmpty(e.Name)
                            && ws.InspectMessages.TryGetValue(e.Name, out var im))
                        {
                            if (im.Bazaar) insp += "\n   [bazaar]";
                            if (im.Message.Length > 0) insp += $"\n   \"{im.Message}\"";
                        }
                        _target.Text = $"» {e.Name}  {e.Hpp}%{con}{tot}{insp}";
                        break;
                    }
            }
            catch { }
        }

        // party window: self + members. Names for in-zone members resolve from Entities. Rebuild only when
        // the roster or vitals change (a signature), so it isn't churned every frame.
        try
        {
            if (ws.PartyMembers.Count > 0)
            {
                int selfHpp = ws.MaxHp > 0 ? (int)(100L * ws.Hp / ws.MaxHp) : ws.Hpp;
                int selfMpp = ws.MaxMp > 0 ? (int)(100L * ws.Mp / ws.MaxMp) : ws.Mpp;
                var members = System.Linq.Enumerable.ToArray(ws.PartyMembers.Values);
                var sig = new System.Text.StringBuilder($"{ws.MyName}:{selfHpp}:{selfMpp}");
                foreach (var a in ws.Alliance) sig.Append($"~{a.Id}:{a.PartyNo}:{(a.PartyLeader ? 1 : 0)}");
                foreach (var m in members)
                {
                    sig.Append($"|{m.Id}:{m.Hpp}:{m.Mpp}:{m.Zone}:{m.Name}:{m.MainJob}/{m.MainJobLevel}/{m.SubJob}/{m.SubJobLevel}");
                    foreach (ushort fx in m.StatusIcons) if (fx is not (0 or 255)) sig.Append('.').Append(fx);
                }
                if (sig.ToString() != _lastPartySig)
                {
                    _lastPartySig = sig.ToString();
                    foreach (var c in _partyBox.GetChildren()) c.QueueFree();
                    _partyBox.AddChild(PartyRow(string.IsNullOrEmpty(ws.MyName) ? "You" : ws.MyName, selfHpp, selfMpp, true, ws.MyId));
                    foreach (var m in members)
                    {
                        if (m.Id == ws.MyId) continue;
                        // Prefer the name the party packet itself carries: an out-of-zone member has no
                        // entity to look up, which is exactly when the id fallback used to show.
                        string nm = !string.IsNullOrEmpty(m.Name) ? m.Name
                                  : ws.Entities.TryGetValue(m.Id, out var e) && !string.IsNullOrEmpty(e.Name) ? e.Name
                                  : $"Member {(m.Id & 0xFFF):X}";
                        // The alliance table (0x0C8) is the only place the leader flag lives; the party
                        // roster packet says nothing about it.
                        bool leader = false;
                        foreach (var a in ws.Alliance) if (a.Id == m.Id) { leader = a.PartyLeader; break; }
                        string job = m.MainJob == 0 ? ""
                                   : m.SubJob == 0 ? $"{Vellichor.UI.Menus.GameData.Job(m.MainJob)}{m.MainJobLevel}"
                                   : $"{Vellichor.UI.Menus.GameData.Job(m.MainJob)}{m.MainJobLevel}/{Vellichor.UI.Menus.GameData.Job(m.SubJob)}{m.SubJobLevel}";
                        _partyBox.AddChild(PartyRow((leader ? "\u2605 " : "") + nm, m.Hpp, m.Mpp,
                                                    m.Zone == 0, m.Id, job, m.StatusIcons));
                    }
                }
                _partyPanel.Visible = true;
            }
            else { _partyPanel.Visible = false; _lastPartySig = ""; }
        }
        catch { }

        // active status effects (top-right). Signature-gated so we only rebuild the string on change.
        try
        {
            var icons = ws.StatusIcons;
            var names = new System.Collections.Generic.List<string>();
            var sig = new System.Text.StringBuilder();
            for (int i = 0; i < icons.Length; i++)
            {
                ushort id = icons[i];
                if (id == 0 || id == 255) continue;
                sig.Append(id).Append(',');
                // Icons carry the mapped effects; the text line is the fallback for the rest, so nothing is
                // silently dropped and the two do not say the same thing twice.
                if (Vellichor.Dat.StatusIcons.IconNameFor(id) is null || _buffIconTex.Count == 0)
                    names.Add(Vellichor.UI.Menus.GameData.StatusName(id));
            }
            if (sig.ToString() != _lastBuffSig)
            {
                _lastBuffSig = sig.ToString();
                _buffs.Text = names.Count > 0 ? "Effects: " + string.Join(", ", names) : "";
                RefreshBuffIcons(icons);
            }
            UpdateBuffTimers(ws);
        }
        catch { }

        _event.Text = ws.EventActive
            ? $"In event #{ws.EventId}   press 0-9 to answer, Esc to leave   (option text needs the event script)"
            : "";
        // One prompt line, shared. A party invite and a trade cannot both be pending in a way that matters,
        // and two overlapping banners would be worse than one.
        if (ws.PartyInvitePending)
            _invite.Text = $"{(string.IsNullOrEmpty(ws.PartyInviterName) ? "Someone" : ws.PartyInviterName)} invites you to a party.   [Y] accept    [N] decline";
        else if (ws.TradeRequested)
            _invite.Text = $"{TradePartnerName(ws)} wants to trade.   [Y] accept    [N] decline";
        else if (ws.TradeOpen)
        {
            _invite.Text = $"Trading with {TradePartnerName(ws)}   they offer: {TradeSide(ws.TradeTheirs)}" +
                           $"   you offer: {TradeSide(ws.TradeMine)}" +
                           (ws.TradePartnerConfirmed ? "   [they have accepted]" : "") +
                           "   [Y] accept    [N] cancel";
        }
        else _invite.Text = "";
        if (ws.SellConfirmReady)
        {
            string nm = Vellichor.UI.Menus.GameData.ItemName(ws.PendingSellItemId);
            long total = (long)ws.SellAppraisePrice * Math.Max(1, (int)ws.PendingSellQty);
            string qty = ws.PendingSellQty > 1 ? $" x{ws.PendingSellQty}" : "";
            _sellPrompt.Text = $"Sell {nm}{qty} for {total:N0} gil?   [Enter] confirm    [Esc] cancel";
        }
        else _sellPrompt.Text = "";

        string zname = Vellichor.Render.ZoneCatalog.NameFor(ws.ZoneId) ?? (ws.ZoneId > 0 ? $"Zone {ws.ZoneId}" : "");
        _location.Text = zname.Length == 0 ? "" : $"{zname}\n({ws.X:0}, {ws.Y:0}, {ws.Z:0})";

        // chat — rebuild only when it changed
        int count;
        try { count = ws.ChatLog.Count; } catch { return; }
        if (count == _lastChatCount) return;
        _lastChatCount = count;
        ChatLine[] lines;
        try { lines = System.Linq.Enumerable.ToArray(ws.ChatLog); } catch { return; }
        var shown = new System.Collections.Generic.List<ChatLine>();
        foreach (var l in lines) if (ChatLinePasses(l.Kind)) shown.Add(l);
        var sb = new System.Text.StringBuilder();
        int start = Math.Max(0, shown.Count - 200); // scrollback depth (RichTextLabel scrolls)
        for (int i = start; i < shown.Count; i++)
        {
            var l = shown[i];
            var c = KindColor(l.Kind);
            string who = string.IsNullOrEmpty(l.Sender) ? "" : $"{l.Sender}: ";
            sb.Append($"[color=#{c.ToRgba32():x8}]{who}{l.Message.Replace("[", "(")}[/color]\n");
        }
        _chat.Text = sb.ToString();
    }
}
