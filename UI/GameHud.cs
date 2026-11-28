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
    /// Show the Vana'diel day and time under the location (/clock on, /clock off).
    public bool ShowClock;

    /// What the running event shows (its current line, or that it waits on the server); null when the event
    /// VM is not running one, which leaves the numbered prompt.
    public string? EventHint;
    /// The event line waiting for Enter (speaker, text), shown in the dialog box; null hides it.
    public (string Speaker, string Text)? DialogLine;
    private PanelContainer _dialog = null!;
    private Label _dialogName = null!, _dialogText = null!;
    private Label _name = null!, _job = null!, _hp = null!, _mp = null!, _tp = null!, _target = null!, _event = null!, _location = null!, _invite = null!;
    private ProgressBar _hpBar = null!, _mpBar = null!, _tpBar = null!, _xpBar = null!;
    private Label _xp = null!;
    private RichTextLabel _chat = null!;
    // Retail's second log window (ui.log2): categories routed to it (chat.log2.<category>) show there instead.
    private RichTextLabel _chat2 = null!;
    private PanelContainer? _chat2Panel;
    private HBoxContainer _chatTabs = null!;
    private readonly System.Collections.Generic.List<Button> _chatTabBtns = new();
    private int _chatFilter;   // 0=All, 1=Party, 2=Tell, 3=Linkshell, 4=Say/area, 5=Battle
    private static readonly string[] ChatFilters = { "All", "Party", "Tell", "LS", "Say", "Battle" };
    private LineEdit _chatInput = null!;
    private Radar _radar = null!;
    private long _lastChatCount = -1;
    private PanelContainer _partyPanel = null!;
    private VBoxContainer _partyBox = null!;
    private string _lastPartySig = "";
    /// Hand the status bar its icon sheet. Called once the DAT archive exists; without it the bar keeps
    /// showing effect names only.
    /// The icon texture for a status id, from the status DAT or else the mapped spell-sheet icon.
    private bool TryBuffIcon(ushort id, out ImageTexture tex)
    {
        foreach (var key in Vellichor.Dat.StatusIcons.KeysFor(id))
            if (_buffIconTex.TryGetValue(key, out tex!)) return true;
        tex = null!;
        return false;
    }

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
            if (!TryBuffIcon(id, out var tex)) continue;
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

    /// Wired by Main to the one typed-line handler. Every line from the chat box goes there whole, so a
    /// channel prefix, a command such as /ma, and an addon's outgoing-text hook all see the same line.
    public Action<string>? OnLine;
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

    private static string Job(byte id) => Vellichor.UI.Menus.GameData.Job(id);

    // FFXI /check difficulty (0..6) -> the familiar con label.
    private static string ConName(int d) => d switch
    {
        0 => "Too Weak", 1 => "Easy Prey", 2 => "Decent Challenge", 3 => "Even Match",
        4 => "Tough", 5 => "Very Tough", 6 => "Incredibly Tough", _ => $"con{d}",
    };

    /// One message as BBCode with its inline colour codes applied. 0x1F n is the colour of message kind n
    /// and 0x1E n a palette colour (ChatPalette has retail's tables); either lasts until the next code.
    internal static string InlineColors(string msg, Color line)
    {
        var sb = new System.Text.StringBuilder();
        bool open = false;
        for (int i = 0; i < msg.Length; i++)
        {
            char ch = msg[i];
            if ((ch == '\x1E' || ch == '\x1F') && i + 1 < msg.Length)
            {
                int n = msg[++i];
                if (open) { sb.Append("[/color]"); open = false; }
                if (ch == '\x1E' && ChatPalette.Inline(n) is { } fc)
                { sb.Append($"[color=#{fc.ToRgba32():x8}]"); open = true; }
                else if (ch == '\x1F')
                { sb.Append($"[color=#{KindColor((byte)n).ToRgba32():x8}]"); open = true; }
                continue;
            }
            if (ch == '\x7F' && i + 1 < msg.Length) { i++; continue; } // 0x7F n: game line markers, no glyph
            // The log keeps wire bytes; a Shift-JIS pair (Battlemod's arrow 0x81 0xA8, Japanese names) is one
            // character on screen, not two junk ones.
            if (Vellichor.Net.ShiftJis.DecodeAt(msg, i) is { } sj)
            {
                sb.Append(sj.text.Replace("[", "[lb]"));
                i += sj.used - 1;
                continue;
            }
            if (ch == '[') { sb.Append("[lb]"); continue; }
            if (ch < ' ' && ch != '\n') continue; // other control bytes (0x07 line hints, padding) draw nothing
            sb.Append(ch);
        }
        if (open) sb.Append("[/color]");
        return sb.ToString();
    }

    /// The colour category a log mode belongs to, as the Font Colors menu groups them. Each has a default
    /// below and can be overridden with chat.color.<category> = RRGGBB (/chatcolor).
    public static string KindCategory(byte mode) => mode switch
    {
        ChatModes.Shout or ChatModes.OwnShout or ChatModes.Yell or ChatModes.OwnYell => "shout",
        ChatModes.Tell or ChatModes.OwnTell => "tell",
        ChatModes.Party or ChatModes.OwnParty => "party",
        ChatModes.Linkshell or ChatModes.OwnLinkshell or ChatModes.Linkshell2 or ChatModes.OwnLinkshell2 => "linkshell",
        28 => "hurt_self",
        20 => "hurt_other",
        30 or 22 => "heal",
        29 or 21 => "evade",
        56 or 60 => "buff",
        57 or 61 => "debuff",
        59 or 63 => "resist",
        0x32 => "battle",
        0x79 or ChatModes.System => "system",
        0x08 => "help",
        _ => "say",
    };

    /// The categories /chatcolor can override, one per Font Colors group above.
    public static readonly string[] KindCategories =
        { "say", "shout", "tell", "party", "linkshell", "hurt_self", "hurt_other", "heal", "evade", "buff",
          "debuff", "resist", "battle", "system", "help" };

    /// A mode's colour: the player's /chatcolor override for its category, else retail's default.
    private static Color KindColor(byte mode)
    {
        string hex = Vellichor.Controls.ClientSettings.Get("chat.color." + KindCategory(mode)) ?? "";
        return hex.Length == 6 && Color.HtmlIsValid(hex) ? Color.FromHtml(hex) : ChatPalette.Kind(mode);
    }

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
        var box = _hotbarBox = new VBoxContainer();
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
        _frame.AddChild(box);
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
        GD.Print($"[hotbar] palette {_hotPalette + 1}");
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
            _frame.AddChild(handle);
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
    // Tabs and colours key on retail log modes (XiHeadless.Game.ChatModes), own lines and others' alike.
    private bool ChatLinePasses(byte mode) => !HiddenByFilter(mode) && _chatFilter switch
    {
        1 => mode is ChatModes.Party or ChatModes.OwnParty,
        2 => mode is ChatModes.Tell or ChatModes.OwnTell,
        3 => mode is ChatModes.Linkshell or ChatModes.OwnLinkshell or ChatModes.Linkshell2 or ChatModes.OwnLinkshell2,
        4 => mode is ChatModes.Say or ChatModes.OwnSay or ChatModes.Shout or ChatModes.OwnShout
                  or ChatModes.Yell or ChatModes.OwnYell or ChatModes.Emote or ChatModes.OwnEmote,
        5 => IsBattleMode(mode),
        _ => true,
    };

    /// Retail's per-type chat filters (chat.filter.*), for other players' conversation and system lines, by
    /// retail log mode. The battle, item drop, experience and sales filters are not mapped to modes yet.
    private static bool HiddenByFilter(byte mode)
    {
        string? key = mode switch
        {
            9 => "say", 10 => "shout", 11 => "yell", 12 => "tell", 13 => "party", 14 => "linkshell",
            214 => "linkshell2", 15 => "emote", 200 => "system", _ => null,
        };
        return key is not null && Vellichor.Controls.ClientSettings.GetInt("chat.filter." + key, 0) == 1;
    }

    /// Combat and effect lines, by retail log mode (Windower's chat table): 20 to 149 and 160 to 199, which
    /// leaves out conversation (1 to 15), NPC dialog (150, 151) and system lines (200 and up). Retail keeps
    /// these apart with its second log window; here it is a tab.
    private static bool IsBattleMode(byte mode) => mode is (>= 20 and <= 149) or (>= 160 and <= 199);
    public void SetRebindHint(string text) { if (_rebindHint is not null) _rebindHint.Text = text; }

    /// Show the graceful-logout countdown overlay (called when a logout / window-close begins). The
    /// ~40s hold is the server clearing the session; closing early orphans it and crashes the next login.
    public void StartLogoutCountdown(double seconds)
    {
        _logoutRemaining = seconds;
        _logoutOverlay.Visible = true;
    }

    private VBoxContainer? _hotbarBox;

    /// Retail's macro palette display (ui.macro_palette): 1 always shown (ours, the default), 2 shown only
    /// while Ctrl or Alt is held (retail), 0 hidden. The keys fire their macros either way.
    private void PaletteTick()
    {
        if (_hotbarBox is null) return;
        int mode = Vellichor.Controls.ClientSettings.GetInt("ui.macro_palette", 1);
        _hotbarBox.Visible = mode == 1 || (mode == 2 && (Input.IsKeyPressed(Key.Ctrl) || Input.IsKeyPressed(Key.Alt)));
    }

    private Label _held = new() { Visible = false, AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private long _heldSeq;
    private ulong _heldUntil;

    private PanelContainer? _chatPanel;
    private ulong _lastChatMs;

    /// The log's opacity (ui.chat_opacity), and retail's idle hide: with ui.chat_idle_fade above 0, the
    /// log fades out that many seconds after its last new line, and comes back with the next line or when
    /// the chat box takes focus.
    private void ChatFadeTick(double delta)
    {
        if (_held.Visible && Time.GetTicksMsec() > _heldUntil) _held.Visible = false;
        if (_chatPanel is null) return;
        float full = Mathf.Clamp(Vellichor.Controls.ClientSettings.GetInt("ui.chat_opacity", 90) / 100f, 0.1f, 1f);
        int idle = Vellichor.Controls.ClientSettings.GetInt("ui.chat_idle_fade", 0);
        bool hide = idle > 0 && !ChatFocused && Time.GetTicksMsec() - _lastChatMs > (ulong)idle * 1000;
        var m = _chatPanel.Modulate;
        m.A = Mathf.MoveToward(m.A, hide ? 0f : full, (float)delta * 2f);
        _chatPanel.Modulate = m;
        if (_chat2Panel is not null) _chat2Panel.Modulate = m;   // the second window fades with the first
    }

    public override void _Process(double delta)
    {
        LayoutFrame();
        ChatFadeTick(delta);
        PaletteTick();
        if (_logoutRemaining < 0) return;
        _logoutRemaining -= delta;
        int s = System.Math.Max(0, (int)System.Math.Ceiling(_logoutRemaining));
        _logoutLabel.Text = s > 0
            ? $"Logging out…\n\nSaving your character with the server.\nPlease wait {s}s. Do not force-quit.\n(closing early orphans the session)"
            : "Logout complete. Closing…";
    }

    /// Everything the HUD draws hangs off this frame. It fills the window, or with ui.interface_aspect = 1
    /// it is a 16:9 box centred in it, so an ultrawide window widens the 3D view and keeps the interface
    /// where a 16:9 screen would put it.
    private readonly Control _frame = new() { Name = "Frame", MouseFilter = Control.MouseFilterEnum.Ignore };
    private int _frameVersion = -1;
    private Vector2 _frameWindow;

    private void LayoutFrame()
    {
        var win = GetViewport().GetVisibleRect().Size;
        if (_frameVersion == Vellichor.Controls.ClientSettings.Version && win == _frameWindow) return;
        _frameVersion = Vellichor.Controls.ClientSettings.Version;
        _frameWindow = win;
        bool narrow = Vellichor.Controls.ClientSettings.GetInt("ui.interface_aspect", 0) == 1 && win.X > win.Y * 16f / 9f;
        float w = narrow ? win.Y * 16f / 9f : win.X;
        _frame.Position = new Vector2((win.X - w) / 2f, 0);
        _frame.Size = new Vector2(w, win.Y);
    }

    public override void _Ready()
    {
        AddChild(_frame);
        LayoutFrame();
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
        _frame.AddChild(_help);

        // --- stats panel (bottom-left) ---
        var panel = new PanelContainer();
        panel.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        panel.Position = new Vector2(16, -176);
        panel.CustomMinimumSize = new Vector2(280, 0);
        _frame.AddChild(panel);
        RegisterMovable(panel, "stats");
        var vb = new VBoxContainer(); vb.AddThemeConstantOverride("separation", 3);
        var mc = new MarginContainer();
        foreach (var s in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) mc.AddThemeConstantOverride(s, 10);
        mc.AddChild(vb); panel.AddChild(mc);

        _name = new Label { Text = "" }; _name.AddThemeFontSizeOverride("font_size", 18); vb.AddChild(_name);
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
        _frame.AddChild(_target);
        RegisterMovable(_target, "target");

        // Cutscene/event banner (top-center). Phase 1: indicator only; full playback is a milestone.
        _event = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Center };
        _event.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _event.Position = new Vector2(-220, 52); _event.CustomMinimumSize = new Vector2(440, 0);
        _event.AddThemeColorOverride("font_color", new Color(1f, 0.9f, 0.5f));
        _event.AddThemeFontSizeOverride("font_size", 15);
        _frame.AddChild(_event);

        // NPC dialog box (bottom-center, above the hotbar): the event's current line with the speaker's name,
        // shown while the line waits for Enter. The chat log keeps every line as well.
        _dialog = new PanelContainer { Visible = false, CustomMinimumSize = new Vector2(620, 0) };
        _dialog.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _dialog.Position = new Vector2(-310, -260);
        var dialogBox = new VBoxContainer();
        _dialog.AddChild(dialogBox);
        _dialogName = new Label();
        _dialogName.AddThemeColorOverride("font_color", new Color(1f, 0.9f, 0.5f));
        _dialogName.AddThemeFontSizeOverride("font_size", 15);
        dialogBox.AddChild(_dialogName);
        _dialogText = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(600, 0) };
        _dialogText.AddThemeFontSizeOverride("font_size", 16);
        dialogBox.AddChild(_dialogText);
        var more = new Label { Text = "[Enter]", HorizontalAlignment = HorizontalAlignment.Right };
        more.AddThemeColorOverride("font_color", new Color(0.7f, 0.7f, 0.7f));
        dialogBox.AddChild(more);
        _frame.AddChild(_dialog);
        RegisterMovable(_dialog, "dialog");

        // Party-invite prompt (top-center, below the event banner).
        _invite = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Center };
        _invite.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _invite.Position = new Vector2(-260, 80); _invite.CustomMinimumSize = new Vector2(520, 0);
        _invite.AddThemeColorOverride("font_color", new Color(0.5f, 1f, 0.6f));
        _invite.AddThemeFontSizeOverride("font_size", 16);
        _frame.AddChild(_invite);

        // Zone name + coordinates, top-right (below the radar).
        _location = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Right };
        _location.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _location.OffsetLeft = -320; _location.OffsetRight = -16; _location.OffsetTop = 210;
        _location.AddThemeFontSizeOverride("font_size", 14);
        _location.AddThemeColorOverride("font_color", new Color(0.9f, 0.92f, 0.8f));
        _frame.AddChild(_location);
        RegisterMovable(_location, "location");

        // Sell-confirm prompt (center, below the invite prompt). Shown when a shop appraisal is in.
        _sellPrompt = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Center };
        _sellPrompt.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _sellPrompt.Position = new Vector2(-280, 110); _sellPrompt.CustomMinimumSize = new Vector2(560, 0);
        _sellPrompt.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.4f));
        _sellPrompt.AddThemeFontSizeOverride("font_size", 16);
        _frame.AddChild(_sellPrompt);

        // Rebind-capture hint (center screen), shown while the Config menu is waiting for a key.
        _rebindHint = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Center };
        _rebindHint.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _rebindHint.Position = new Vector2(-280, 160); _rebindHint.CustomMinimumSize = new Vector2(560, 0);
        _rebindHint.AddThemeColorOverride("font_color", new Color(0.6f, 0.9f, 1f));
        _rebindHint.AddThemeFontSizeOverride("font_size", 18);
        _frame.AddChild(_rebindHint);

        // Active status effects, top-right under the location line (wraps; names, not icons yet).
        _buffs = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Right, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _buffs.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _buffs.OffsetLeft = -320; _buffs.OffsetRight = -16; _buffs.OffsetTop = 292;
        _buffs.AddThemeFontSizeOverride("font_size", 13);
        _buffs.AddThemeColorOverride("font_color", new Color(0.7f, 0.9f, 1f));
        _frame.AddChild(_buffs);
        RegisterMovable(_buffs, "buffs");

        // Icon row sits directly above the name line: mapped effects show as icons, the rest stay as text,
        // so an unmapped effect is never invisible.
        _buffIcons = new GridContainer { Columns = 11 };
        _buffIcons.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _buffIcons.OffsetLeft = -304; _buffIcons.OffsetRight = -16; _buffIcons.OffsetTop = 232;
        _buffIcons.AddThemeConstantOverride("h_separation", 2);
        _buffIcons.AddThemeConstantOverride("v_separation", 2);
        _frame.AddChild(_buffIcons);
        RegisterMovable(_buffIcons, "bufficons");

        // Logout button, top-right corner.
        var logoutBtn = new Button { Text = "Logout" };
        logoutBtn.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        logoutBtn.OffsetLeft = -104; logoutBtn.OffsetRight = -16; logoutBtn.OffsetTop = 12;
        logoutBtn.FocusMode = Control.FocusModeEnum.None; // keyboard nav shouldn't land here
        logoutBtn.Pressed += () => OnLogout?.Invoke();
        _frame.AddChild(logoutBtn);

        // Full-screen logout countdown overlay (hidden until a graceful logout starts).
        _logoutOverlay = new ColorRect { Color = new Color(0, 0, 0, 0.75f), Visible = false };
        _logoutOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _logoutOverlay.MouseFilter = Control.MouseFilterEnum.Stop;
        _frame.AddChild(_logoutOverlay);
        _logoutLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _logoutLabel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _logoutLabel.AddThemeFontSizeOverride("font_size", 26);
        _logoutLabel.AddThemeColorOverride("font_color", new Color(1f, 0.95f, 0.7f));
        _logoutOverlay.AddChild(_logoutLabel);

        // --- chat window (bottom, above stats) ---
        var chatPanel = _chatPanel = new PanelContainer();
        chatPanel.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        chatPanel.Position = new Vector2(16, -430); chatPanel.CustomMinimumSize = new Vector2(460, 250);
        chatPanel.Modulate = new Color(1, 1, 1,
            Mathf.Clamp(Vellichor.Controls.ClientSettings.GetInt("ui.chat_opacity", 90) / 100f, 0.1f, 1f));
        _frame.AddChild(chatPanel);
        RegisterMovable(chatPanel, "chat");
        // The held line sits just above the log (retail's Hold).
        _held.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _held.Position = new Vector2(16, -500); _held.CustomMinimumSize = new Vector2(460, 0);
        _held.AddThemeFontSizeOverride("font_size", 14);
        _frame.AddChild(_held);
        RegisterMovable(_held, "held");
        _chat = new RichTextLabel { BbcodeEnabled = true, ScrollFollowing = true, FitContent = false };
        var cm = new MarginContainer();
        foreach (var s in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) cm.AddThemeConstantOverride(s, 8);
        cm.AddChild(_chat); chatPanel.AddChild(cm);
        var chat2Panel = _chat2Panel = new PanelContainer();
        chat2Panel.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        chat2Panel.Position = new Vector2(16, -700); chat2Panel.CustomMinimumSize = new Vector2(460, 180);
        chat2Panel.Modulate = chatPanel.Modulate;
        _chat2 = new RichTextLabel { BbcodeEnabled = true, ScrollFollowing = true, FitContent = false };
        var cm2 = new MarginContainer();
        foreach (var s in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) cm2.AddThemeConstantOverride(s, 8);
        cm2.AddChild(_chat2); chat2Panel.AddChild(cm2);
        chat2Panel.Visible = Log2On;
        _frame.AddChild(chat2Panel);
        RegisterMovable(chat2Panel, "chat2");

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
        _frame.AddChild(_chatTabs);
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
                OnLine?.Invoke(t);
            }
            _chatInput.Clear();
            _chatInput.ReleaseFocus();
        };
        _frame.AddChild(_chatInput);
        RegisterMovable(_chatInput, "chatinput");

        _radar = new Radar();
        _frame.AddChild(_radar);
        RegisterMovable(_radar, "radar");
        _radar.SetArt(_minimapArt, _minimapWorld);
        _radar.Visible = Vellichor.Controls.ClientSettings.GetInt("ui.show_radar", 1) != 0;

        // --- party window (top-left) --- shown only while in a party; self + members with HP%/MP%.
        _partyPanel = new PanelContainer { Visible = false };
        _partyPanel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        _partyPanel.Position = new Vector2(16, 16);
        _partyPanel.CustomMinimumSize = new Vector2(210, 0);
        _frame.AddChild(_partyPanel);
        _partyBox = new VBoxContainer(); _partyBox.AddThemeConstantOverride("separation", 4);
        var pm = new MarginContainer();
        foreach (var s in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) pm.AddThemeConstantOverride(s, 8);
        pm.AddChild(_partyBox); _partyPanel.AddChild(pm);
        RegisterMovable(_partyPanel, "party");
        _partyPanel.Visible = Vellichor.Controls.ClientSettings.GetInt("ui.show_party_list", 1) != 0;

        // HUD edit-mode banner (hidden until edit mode is toggled).
        _editBanner = new Label { Text = "HUD EDIT MODE   drag to move (snaps to grid)  ·  wheel: scale  ·  shift+wheel: opacity  ·  Insert: done", HorizontalAlignment = HorizontalAlignment.Center, Visible = false };
        _editBanner.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _editBanner.Position = new Vector2(-320, 4); _editBanner.CustomMinimumSize = new Vector2(640, 0);
        _editBanner.AddThemeColorOverride("font_color", new Color(0.6f, 0.9f, 1f));
        _editBanner.AddThemeFontSizeOverride("font_size", 16);
        _frame.AddChild(_editBanner);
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
                if (!TryBuffIcon(id, out var tex)) continue;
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

    /// The zone's painted map for the radar, or null to clear it (see Radar.SetArt).
    public void SetMinimapArt(Texture2D? art, Rect2? world)
    {
        // Kept, because the zone can load before the HUD builds its radar.
        _minimapArt = art; _minimapWorld = world;
        _radar?.SetArt(art, world);
    }
    private Texture2D? _minimapArt;
    private Rect2? _minimapWorld;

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
                dots.Add((new Vector2(g.X - playerGodot.X, g.Z - playerGodot.Z), Vellichor.Render.EntityRenderer.ColorFor(e)));
            }
        }
        catch { }
        _radar.SetDots(dots);
        _radar.SetPlayer(new Vector2(-playerGodot.X, playerGodot.Z));

        _name.Text = ws.MyName ?? "";
        _job.Text = ws.MainJob > 0
            ? $"Lv{ws.MainJobLevel} {Job(ws.MainJob)}/{Job(ws.SubJob)} · {ws.Gil:N0} gil"
            : "";
        _hpBar.MaxValue = Math.Max(1, ws.MaxHp); _hpBar.Value = ws.Hp; _hp.Text = $"{ws.Hp}/{ws.MaxHp}";
        _mpBar.MaxValue = Math.Max(1, ws.MaxMp); _mpBar.Value = ws.Mp; _mp.Text = $"{ws.Mp}/{ws.MaxMp}";
        _tpBar.MaxValue = 3000; _tpBar.Value = ws.Tp; _tp.Text = $"{ws.Tp}";
        _xpBar.MaxValue = Math.Max(1, (int)ws.ExpNext); _xpBar.Value = Math.Min((int)ws.ExpNow, (int)ws.ExpNext);
        _xp.Text = ws.ExpNext > 0 ? $"{ws.ExpNow}/{ws.ExpNext}" : "";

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
                if (!TryBuffIcon(id, out _))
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

        _dialog.Visible = DialogLine is not null;
        if (DialogLine is { } dl && _dialogText.Text != dl.Text)
        {
            _dialogName.Text = dl.Speaker;
            _dialogName.Visible = dl.Speaker.Length > 0;
            _dialogText.Text = dl.Text;
        }
        _event.Text = EventHint ?? (ws.EventActive
            ? $"In event #{ws.EventId}   press 0-9 to answer, Esc to leave   (no script for this event)"
            : "");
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
        // The same rule the zone loader uses: the flag counts only where Mog Houses exist.
        if (ws.MogHouseModel != 0 && Vellichor.UI.Menus.GameData.HasMogHouse(ws.ZoneId)) zname = $"Mog House ({zname})";
        _location.Text = zname.Length == 0 ? "" : $"{zname}\n({ws.X:0}, {ws.Y:0}, {ws.Z:0})";
        // The on-screen clock (/clock on): Vana'diel day and time under the location.
        if (ShowClock && ws.GameTimeKnown)
            _location.Text += $"\n{XiHeadless.Game.WorldState.VanaDayNames[ws.VanaDay]} {ws.VanaHour:00}:{ws.VanaMinute:00}";
        // Wide Scan tracking readout: what is tracked, how far and which way.
        // Tracked (0x0F5): State 1 is tracking; 2 lost and 3 ended show nothing.
        if (ws.Tracked is { State: 1 } tr)
        {
            double tdx = tr.X - ws.X, tdz = tr.Z - ws.Z;
            string tname = ws.WideScan.TryGetValue(tr.Index, out var wm) && wm.Name.Length > 0 ? wm.Name : $"#{tr.Index}";
            _location.Text += $"\nTracking {tname}: {System.Math.Sqrt(tdx * tdx + tdz * tdz):0}y {Vellichor.UI.Menus.WidescanMenu.Compass(tdx, tdz)}";
        }

        // chat — rebuild only when it changed
        long count = ws.ChatSeq;
        if (count == _lastChatCount) return;
        _lastChatCount = count;
        _lastChatMs = Time.GetTicksMsec();
        ChatLine[] lines;
        try { lines = System.Linq.Enumerable.ToArray(ws.ChatLog); } catch { return; }
        var shown = new System.Collections.Generic.List<ChatLine>();
        var shown2 = new System.Collections.Generic.List<ChatLine>();
        bool log2 = Log2On;
        foreach (var l in lines)
        {
            if (!ChatLinePasses(l.Kind)) continue;
            (log2 && RoutedToLog2(l.Kind) ? shown2 : shown).Add(l);
        }
        // Retail's Hold: the newest line of a held category (chat.hold.<category> = 1) is pinned above the
        // log for a few seconds, so it can be read while the log scrolls past it.
        int fresh = (int)System.Math.Min(lines.Length, count - _heldSeq);
        _heldSeq = count;
        for (int i = lines.Length - 1; i >= lines.Length - fresh; i--)
        {
            var hl = lines[i];
            if (Vellichor.Controls.ClientSettings.GetInt("chat.hold." + KindCategory(hl.Kind), 0) != 1) continue;
            _held.Text = hl.Message;   // already the line as printed, sender included
            _held.AddThemeColorOverride("font_color", KindColor(hl.Kind));
            _held.Visible = true;
            _heldUntil = Time.GetTicksMsec() + 6000;
            break;
        }
        _chat.Text = RenderLog(ws, shown);
        if (_chat2Panel is not null) _chat2Panel.Visible = log2;
        if (log2) _chat2.Text = RenderLog(ws, shown2);
    }

    /// ui.log2: retail's second log window is open.
    private static bool Log2On => Vellichor.Controls.ClientSettings.GetInt("ui.log2", 0) != 0;

    /// Whether a line's category goes to the second window (chat.log2.<category>). Unset, the battle
    /// categories go there and conversation stays in the first, the usual split.
    private static bool RoutedToLog2(byte kind)
    {
        string cat = KindCategory(kind);
        bool battle = cat is "hurt_self" or "hurt_other" or "heal" or "evade" or "buff" or "debuff" or "resist" or "battle";
        return Vellichor.Controls.ClientSettings.GetInt("chat.log2." + cat, battle ? 1 : 0) != 0;
    }

    /// One log window's text: the newest ui.log_lines of these lines, coloured and filtered as retail does.
    private string RenderLog(XiHeadless.Game.WorldState ws, System.Collections.Generic.List<ChatLine> shown)
    {
        // ui.log_lines is how many lines are kept on screen, and ui.timestamps prints the local time each line
        // arrived in front of it: 0 off, 1 HH:MM, 2 HH:MM:SS, the same three retail offers, and like retail
        // only on player communication. It used to print the time of drawing, so every line read "now".
        int keep = Math.Clamp(Vellichor.Controls.ClientSettings.GetInt("ui.log_lines", 200), 10, 2000);
        int stamp = Vellichor.Controls.ClientSettings.GetInt("ui.timestamps", 0);
        var sb = new System.Text.StringBuilder();
        int start = Math.Max(0, shown.Count - keep);
        var wallNow = System.DateTime.Now;
        for (int i = start; i < shown.Count; i++)
        {
            var l = shown[i];
            var c = KindColor(l.Kind);
            // Other players' lines go through retail's Language and Term filters.
            string msg = l.Message;
            if (l.Kind is (>= 9 and <= 15) or 214)
            {
                if (Vellichor.Controls.ChatFilter.Apply(msg) is not { } kept) continue;
                msg = kept;
            }
            string when = "";
            if (stamp > 0 && IsPlayerChat(l.Kind))
            {
                var at = wallNow - System.TimeSpan.FromMilliseconds(Math.Max(0, ws.NowMs - l.Ms));
                when = at.ToString(stamp == 1 ? "HH:mm " : "HH:mm:ss ");
            }
            // The message is already the line as the game prints it, sender included (ChatModes.Format).
            string body = InlineColors(msg, c);
            if (IsPlayerChat(l.Kind)) body = AutoTranslateBraces.Replace(body, "[color=#40e040]{[/color]$1[color=#e04040]}[/color]");
            sb.Append($"[color=#{c.ToRgba32():x8}]{when}{body}[/color]\n");
        }
        return sb.ToString();
    }

    /// An auto-translate phrase as AutoTranslate.Decode writes it ("{Hello!}"). Retail draws the opening brace
    /// green and the closing one red around the phrase.
    private static readonly System.Text.RegularExpressions.Regex AutoTranslateBraces =
        new(@"\{([^{}\[\]\n]+)\}", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// Say, shout, yell, tell, party and linkshell lines, ours and others': what retail timestamps.
    private static bool IsPlayerChat(byte k) => k is (>= 1 and <= 6) or (>= 9 and <= 14) or 213 or 214;
}
