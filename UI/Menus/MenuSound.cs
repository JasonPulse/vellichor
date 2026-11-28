using Godot;

namespace Vellichor.UI.Menus;

/// The menus' own sounds, the effects retail's menus play (ROM/0/0.DAT's "0001".."0004", as
/// xi-on-anything's sign-in screen found): se000001 the cursor moving, se000002 an item picked,
/// se000003 back or a window closed, se000004 what cannot be done.
public partial class MenuSound : Node
{
    public const int Move = 1, Pick = 2, Cancel = 3, Error = 4;

    private static MenuSound? _instance;
    private readonly AudioStreamPlayer?[] _players = new AudioStreamPlayer?[5];

    /// Load the four effects; until this runs the menus are silent.
    public static void Attach(Node parent)
    {
        if (_instance is not null) return;
        _instance = new MenuSound { Name = "MenuSound" };
        parent.AddChild(_instance);
        for (int id = Move; id <= Error; id++)
        {
            if (Vellichor.Render.SoundEffects.Get(id) is not { } stream) continue;
            var p = new AudioStreamPlayer { Name = $"Se{id}", Stream = stream, Bus = "Master" };
            _instance.AddChild(p);
            _instance._players[id] = p;
        }
    }

    public static void Play(int which)
    {
        float gain = Vellichor.Render.SoundEffects.Gain;
        if (_instance?._players[which] is not { } p || gain <= 0) return;
        p.VolumeDb = Mathf.LinearToDb(gain);
        p.Play();
        GD.Print($"[sound] menu se{which:D6}");
    }
}
