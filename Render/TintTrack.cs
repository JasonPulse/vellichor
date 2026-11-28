using System.Collections.Generic;
using Godot;

namespace Vellichor.Render;

/// <summary>
/// One character's colour from effect timelines (EffectData.Tints: op 0x29 on the user, 0x2A on the target). Steps run
/// in order, each easing from the colour it began at to its target over its duration. The model takes the colour as a
/// multiply overlay (FFXI's 0x80 is 1.0; the HDR buffer lets a channel go past 1, so Fire's red doubles) and the alpha
/// as each mesh's instance transparency, so alpha 0 is gone. Shared by every entity (EntityRenderer) and our own model
/// (Main).
/// </summary>
public sealed class TintTrack
{
    private readonly List<(double Start, double Duration, Color To)> _steps = new();
    private Color _from = Colors.White;
    private bool _stepping;
    private StandardMaterial3D? _overlay;

    public Color Now { get; private set; } = Colors.White;

    /// The effect's steps for a target (onTarget) or for its user, starting from <paramref name="clock"/> seconds.
    public void Queue(Vellichor.Dat.EffectData fx, bool onTarget, double clock)
    {
        foreach (var t in fx.Tints)
            if (t.OnTarget == onTarget)
                _steps.Add((clock + t.Start, t.Duration, new Color(t.R, t.G, t.B, t.A)));
        _steps.Sort((a, b) => a.Start.CompareTo(b.Start));
    }

    /// One step: to <paramref name="to"/> from <paramref name="start"/> seconds over <paramref name="duration"/> (an event's
    /// fade, opcode 0x6C).
    public void Queue(Color to, double start, double duration)
    {
        _steps.Add((start, duration, to));
        _steps.Sort((a, b) => a.Start.CompareTo(b.Start));
    }

    /// Advance to <paramref name="clock"/> and colour <paramref name="model"/>; true on the frame a step finishes.
    public bool Tick(double clock, Node model)
    {
        if (_steps.Count == 0) return false;
        var (start, dur, to) = _steps[0];
        if (clock < start) return false;
        if (!_stepping) { _from = Now; _stepping = true; }
        float k = dur <= 0 ? 1f : Mathf.Clamp((float)((clock - start) / dur), 0f, 1f);
        Now = _from.Lerp(to, k);
        Apply(model);
        if (k < 1f) return false;
        _steps.RemoveAt(0);
        _stepping = false;
        return true;
    }

    private void Apply(Node model)
    {
        bool plain = Mathf.IsEqualApprox(Now.R, 1f) && Mathf.IsEqualApprox(Now.G, 1f) && Mathf.IsEqualApprox(Now.B, 1f);
        if (!plain)
        {
            _overlay ??= new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BlendMode = BaseMaterial3D.BlendModeEnum.Mul,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            };
            _overlay.AlbedoColor = new Color(Now.R, Now.G, Now.B);
        }
        float transparency = 1f - Mathf.Clamp(Now.A, 0f, 1f);
        foreach (var mi in model.FindChildren("*", nameof(MeshInstance3D), true, false))
            if (mi is MeshInstance3D m) { m.MaterialOverlay = plain ? null : _overlay; m.Transparency = transparency; }
    }
}
