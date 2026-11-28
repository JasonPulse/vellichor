using Godot;

namespace Vellichor;

/// <summary>
/// Fishing, as the server runs it: cast (0x01A action 0x0E), ask after the hook delay whether anything bit
/// (0x110 mode 2), and when the server answers with 0x115 fight the catch here and report the result
/// (0x110 mode 3: para 0 caught, with the fish's special in para2; 300 failed; 200 gave up). The fight is
/// our own rendition of retail's mini-game over the server's numbers: an arrow (left or right) shows every
/// arrow_delay tenths of a second; the matching key takes arrow_damage from the fish's stamina, a wrong key or a
/// missed arrow gives it back arrow_regen, it recovers regen each second, and it ends at the time limit.
/// </summary>
public partial class Main
{
    private enum FishState { Idle, Casting, Fighting }
    private FishState _fish;
    private ulong _fishCheckAtMs, _fishArrowAtMs, _fishArrowEndMs, _fishEndAtMs, _fishRegenAtMs;
    private int _fishStamina, _fishStaminaMax, _fishArrow;   // _fishArrow: 0 none, -1 left, 1 right
    private Label? _fishUi;

    /// /fish and Gathering > Cast.
    private void StartFishing()
    {
        if (ActiveState is not { } ws || _fish != FishState.Idle) return;
        ws.FishOnLine = false;
        _bridge?.FishCast(ws.MyId, ws.MyIndex);
        _fish = FishState.Casting;
        _fishCheckAtMs = Time.GetTicksMsec() + 4500;   // past the server's hook delay (7 to 13 Vana'diel seconds)
        GD.Print("[fish] cast");
    }

    private void FishTick(XiHeadless.Game.WorldState ws)
    {
        ulong now = Time.GetTicksMsec();
        if (_fish == FishState.Casting && _fishCheckAtMs != 0 && now >= _fishCheckAtMs)
        {
            _fishCheckAtMs = 0;
            _bridge?.FishingAction(ws.MyId, ws.MyIndex, 2);
            GD.Print("[fish] checking the hook");
            _fishEndAtMs = now + 8000;   // nothing bit if no 0x115 by then
        }
        if (_fish == FishState.Casting && ws.FishOnLine) BeginFight(ws, now);
        else if (_fish == FishState.Casting && _fishCheckAtMs == 0 && now >= _fishEndAtMs) { _fish = FishState.Idle; GD.Print("[fish] nothing bit"); }
        if (_fish != FishState.Fighting) return;

        var g = ws.FishGame;
        if (now >= _fishRegenAtMs) { _fishRegenAtMs = now + 1000; _fishStamina = System.Math.Min(_fishStaminaMax, _fishStamina + g.regen); }
        if (_fishArrow != 0 && now >= _fishArrowEndMs) { _fishArrow = 0; _fishStamina = System.Math.Min(_fishStaminaMax, _fishStamina + g.arrowRegen); }
        if (_fishArrow == 0 && now >= _fishArrowAtMs)
        {
            _fishArrow = (int)(now / 7 % 2) == 0 ? -1 : 1;
            // arrow_delay is in tenths of a second (12 from the server is an arrow every 1.2 s; read as whole
            // seconds it gave two arrows in a 30 s fight, which nobody could win).
            ulong every = (ulong)System.Math.Max(500, g.arrowDelay * 100);
            _fishArrowEndMs = now + System.Math.Max(800, every - 200);
            _fishArrowAtMs = now + every;
        }
        // Test hook: VELLICHOR_FISHAUTO=1 answers each arrow with the right key half a second in.
        if (_fishArrow != 0 && System.Environment.GetEnvironmentVariable("VELLICHOR_FISHAUTO") == "1" && now >= _fishArrowEndMs - 700)
            FishKey(_fishArrow < 0 ? Key.Left : Key.Right);
        if (_fishStamina <= 0) EndFight(ws, 0, "caught");
        else if (now >= _fishEndAtMs) EndFight(ws, 300, "the fish got away (time)");
        else UpdateFishUi();
    }

    private void BeginFight(XiHeadless.Game.WorldState ws, ulong now)
    {
        var g = ws.FishGame;
        _fish = FishState.Fighting;
        _fishStaminaMax = _fishStamina = System.Math.Max(1, (int)g.stamina);
        _fishArrow = 0;
        _fishArrowAtMs = now + 1000;
        _fishRegenAtMs = now + 1000;
        _fishEndAtMs = now + (ulong)(System.Math.Max(10, (int)g.time) * 1000);
        if (_fishUi is null)
        {
            _fishUi = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _fishUi.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
            _fishUi.Position = new Vector2(-220, 140); _fishUi.CustomMinimumSize = new Vector2(440, 0);
            _fishUi.AddThemeFontSizeOverride("font_size", 20);
            var layer = new CanvasLayer { Layer = 40 };
            AddChild(layer);
            layer.AddChild(_fishUi);
        }
        _fishUi.Visible = true;
        GD.Print($"[fish] fighting: stamina {g.stamina}, damage {g.arrowDamage}, regen {g.regen}/{g.arrowRegen}, arrow every {g.arrowDelay / 10.0:0.0}s, {g.time}s");
    }

    private void UpdateFishUi()
    {
        if (_fishUi is null) return;
        int filled = (int)System.Math.Round(20.0 * _fishStamina / _fishStaminaMax);
        string arrow = _fishArrow < 0 ? "<<  LEFT" : _fishArrow > 0 ? "RIGHT  >>" : "...";
        int secs = (int)((_fishEndAtMs - System.Math.Min(_fishEndAtMs, Time.GetTicksMsec())) / 1000);
        _fishUi.Text = $"Fish  [{new string('#', filled)}{new string('-', 20 - filled)}]  {secs}s\n{arrow}\n(arrow keys; Esc gives up)";
    }

    /// Arrow keys while a fish is on (and Esc to give up). True when the key was the fight's.
    private bool FishKey(Key key)
    {
        if (_fish != FishState.Fighting || ActiveState is not { } ws) return false;
        if (key == Key.Escape) { EndFight(ws, 200, "gave up"); return true; }
        if (key is not (Key.Left or Key.Right)) return false;
        int pressed = key == Key.Left ? -1 : 1;
        var g = ws.FishGame;
        if (_fishArrow != 0 && pressed == _fishArrow) _fishStamina -= g.arrowDamage;
        else _fishStamina = System.Math.Min(_fishStaminaMax, _fishStamina + g.arrowRegen);
        _fishArrow = 0;
        return true;
    }

    private void EndFight(XiHeadless.Game.WorldState ws, int para, string why)
    {
        uint special = para == 0 ? ws.FishGame.intuition : 0;
        _bridge?.FishingAction(ws.MyId, ws.MyIndex, 3, para, unchecked((int)special));
        GD.Print($"[fish] end: {why} (para {para})");
        _fish = FishState.Idle;
        ws.FishOnLine = false;
        if (_fishUi is not null) _fishUi.Visible = false;
    }
}
