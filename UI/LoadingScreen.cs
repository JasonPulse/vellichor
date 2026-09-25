using Godot;

namespace Vellichor.UI;

/// The zone-change curtain. Zoning here takes tens of milliseconds rather than the retail client's several
/// seconds, so this is deliberately not a progress bar: it is a short fade that hides the one frame where
/// the old zone is gone and the new one has not been placed, plus the zone name so the player knows where
/// they landed. Held for a minimum time so a fast zone does not produce a single-frame flash.
public sealed partial class LoadingScreen : CanvasLayer
{
    private const double FadeInSec = 0.10, HoldSec = 0.22, FadeOutSec = 0.30;

    private readonly ColorRect _veil;
    private readonly Label _zoneLabel;
    private readonly Label _hintLabel;
    private double _t;
    private bool _active;
    private bool _released;   // the new zone has been built; run out the fade

    public LoadingScreen()
    {
        Layer = 90;   // above the world, below the HUD's own layer
        _veil = new ColorRect { Color = new Color(0, 0, 0, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        _veil.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_veil);

        _zoneLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modulate = new Color(1, 1, 1, 0),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _zoneLabel.AddThemeFontSizeOverride("font_size", 34);
        _zoneLabel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_zoneLabel);

        _hintLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Modulate = new Color(1, 1, 1, 0),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _hintLabel.AddThemeFontSizeOverride("font_size", 14);
        _hintLabel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _hintLabel.OffsetTop = -90;
        _hintLabel.OffsetLeft = -300;
        _hintLabel.OffsetRight = 300;
        AddChild(_hintLabel);
        Visible = false;
    }

    public bool Active => _active;

    /// Drop the curtain for a zone change. Call before tearing down the old zone.
    public void Begin(string zoneName)
    {
        _zoneLabel.Text = zoneName;
        _hintLabel.Text = "Loading";
        _t = 0;
        _active = true;
        _released = false;
        Visible = true;
    }

    /// The new zone is built. Records how long the swap took and starts lifting the curtain.
    public void Release(double swapMs)
    {
        _released = true;
        _hintLabel.Text = $"{swapMs:0} ms";
    }

    public override void _Process(double delta)
    {
        if (!_active) return;
        _t += delta;

        float a;
        if (_t < FadeInSec) a = (float)(_t / FadeInSec);                       // darken
        else if (!_released || _t < FadeInSec + HoldSec) a = 1f;               // hold until the zone is ready
        else
        {
            double outT = _t - FadeInSec - HoldSec;
            a = 1f - (float)Mathf.Clamp(outT / FadeOutSec, 0.0, 1.0);
            if (a <= 0f) { _active = false; Visible = false; }
        }
        _veil.Color = new Color(0, 0, 0, a);
        _zoneLabel.Modulate = new Color(1, 1, 1, a);
        _hintLabel.Modulate = new Color(0.7f, 0.75f, 0.85f, a * 0.9f);
    }
}
