using Godot;

namespace Vellichor;

/// <summary>
/// Riding. With the Mounted effect (252) on, the player sits on a chocobo: the chocobo model (standard model
/// 86, file 1386, the one the town chocobos use) is added under the player body and runs or idles with the
/// player's movement, the rider is lifted into the saddle, and the rider plays the race skeleton's own
/// riding motion (cm0 standing, cm1 moving; each a lower/upper pair like every other motion). Every mount
/// draws as a chocobo for now: the mount id rides in the effect's power, which the status icon packet does
/// not carry.
/// </summary>
public partial class Main
{
    private int _digSeen;
    private ulong _digUntilMs;
    private const ushort MountedEffect = 252;
    private const ushort ChocoboModel = 86;
    /// How far the rider's feet sit above the ground on a chocobo's back, in yalms (tuned by eye offline).
    private const float SaddleHeight = 1.15f;

    private Node3D? _mountRoot;
    private Skeleton3D? _mountSkel;
    private Render.CharacterModel? _mountModel;
    private Render.AnimationDriver? _mountDriver;
    private string? _mountClip;

    private int _speedSeen = -1;

    private static bool IsMounted(XiHeadless.Game.WorldState ws)
        => System.Array.IndexOf(ws.StatusIcons, MountedEffect) >= 0
           || System.Environment.GetEnvironmentVariable("VELLICHOR_FORCE_MOUNT") == "1";

    /// Add, animate or remove the mount under the player body. Returns whether the player is riding.
    private bool MountTick(XiHeadless.Game.WorldState ws)
    {
        if (ws.MySpeed != _speedSeen) { _speedSeen = ws.MySpeed; GD.Print($"[move] server speed {ws.MySpeed} ({ws.MySpeed / 8f:0.##} yalms/s)"); }
        bool mounted = IsMounted(ws);
        if (mounted && _mountRoot is null && _entityModels is not null && _playerBody is not null)
        {
            var look = new XiHeadless.Game.EntityLook { Known = true, Type = 0, ModelId = ChocoboModel };
            _mountModel = _entityModels.Get(look, "Chocobo");
            if (_mountModel is not null)
            {
                var (root, skel, _) = _mountModel.BuildInstance();
                _playerBody.AddChild(root);
                _mountRoot = root; _mountSkel = skel;
                // The driver hangs off the mount's own root, so a frame capture reads the mount as itself ("Mount")
                // instead of interleaving it with the rider's driver under the player.
                root.Name = "Mount";
                _mountDriver = new Render.AnimationDriver();
                root.AddChild(_mountDriver);
                _mountClip = null;
                if (_playerModel is not null) _playerModel.Position = new Vector3(0, SaddleHeight, 0);
                GD.Print($"[mount] riding mount {ws.MountId}: chocobo model added");
            }
        }
        else if (!mounted && _mountRoot is not null)
        {
            _mountRoot.QueueFree(); _mountDriver?.QueueFree();
            _mountRoot = null; _mountDriver = null; _mountModel = null; _mountSkel = null;
            if (_playerModel is not null) _playerModel.Position = Vector3.Zero;
            _playerClip = null;   // the rider pose gives way to the normal locomotion choice
            GD.Print("[mount] dismounted");
        }
        if (_mountRoot is not null && _mountModel is not null && _mountDriver is not null && _mountSkel is not null)
        {
            // A dig (0x02F naming us) plays the chocobo's dig motion for two seconds when the model has one.
            if (ws.DigSerial != _digSeen)
            {
                _digSeen = ws.DigSerial;
                if (ws.DigEntity == ws.MyId)
                {
                    _digUntilMs = Time.GetTicksMsec() + 2000;
                    PlayerAction("dig");   // the rider's dig motion, from the race emote files (dig0 + dig1)
                    GD.Print($"[mount] dig; chocobo clips: {string.Join(" ", _mountModel.ClipNames)}");
                }
            }
            // The chocobo's dig is its sy set (sy00 crouches, sy10 holds head-down, sy20 rises; picked by render, the
            // body drops low in sy10); the hold plays for the dig's two seconds.
            string? dig = Time.GetTicksMsec() < _digUntilMs ? _mountModel.FindClip("dig", "dg", "sy1") : null;
            string? want = dig ?? (ws.Moving ? _mountModel.FindClip("run", "mov", "wlk") : _mountModel.FindClip("idl", "dw0", ""));
            if (want is not null && want != _mountClip && _mountModel.Clip(want) is { } c)
            {
                _mountDriver.Setup(_mountSkel, c.tracks, c.frames, c.fps);
                _mountDriver.Label = want;
                _mountDriver.Loop = true;
                _mountClip = want;
            }
        }
        return _mountRoot is not null;
    }
}
