using System.Collections.Generic;
using Godot;

namespace Vellichor.Render;

/// The install's sound effects (sound*/win/se/*.spw) as Godot streams, decoded once per id and kept. The menus'
/// sounds and the sounds effect timelines play both come from here, at sound.master x sound.se.
public static partial class SoundEffects
{
    /// The FFXI install the files are read from; set once the install is located.
    public static string InstallDir = "";

    private static readonly Dictionary<(int, bool), AudioStreamWav?> Cache = new();

    /// Effect `id` as a stream, or null when the install has no such file. It plays once, unless `keepLoop` and
    /// the file has a loop point (an ambient waterfall or wind), which then loops.
    public static AudioStreamWav? Get(int id, bool keepLoop = false)
    {
        if (Cache.TryGetValue((id, keepLoop), out var have)) return have;
        AudioStreamWav? stream = null;
        if (Vellichor.Dat.SoundDecoder.EffectPath(InstallDir, id) is { } path
            && Vellichor.Dat.SoundDecoder.Decode(System.IO.File.ReadAllBytes(path)) is { } s)
        {
            stream = Main.ToStream(s);
            if (!keepLoop) stream.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
        }
        else GD.Print($"[sound] se{id:D6}: not in the install");
        Cache[(id, keepLoop)] = stream;
        return stream;
    }

    /// The linear gain the settings give sound effects; 0 is silence.
    public static float Gain =>
        Vellichor.Controls.ClientSettings.GetInt("sound.master", 100) / 100f
        * Vellichor.Controls.ClientSettings.GetInt("sound.se", 100) / 100f;

    /// Play effect `id` once at `where` in the world, as a sound the effect timeline names.
    public static void PlayAt(Node3D where, int id)
    {
        if (Gain <= 0 || Get(id) is not { } stream) return;
        // On the scene root, not the effect, so a sound still playing when its effect frees itself plays out.
        var p = new AudioStreamPlayer3D { Stream = stream, VolumeDb = Mathf.LinearToDb(Gain), UnitSize = 10f, MaxDistance = 60f };
        (where.GetTree().CurrentScene ?? where).AddChild(p);
        p.GlobalPosition = where.GlobalPosition;
        p.Finished += p.QueueFree;
        p.Play();
        GD.Print($"[sound] se{id:D6} at {where.GlobalPosition:0.0}");
    }

    /// A zone's sound emitter: a 0x3D generator placed in the world plays its sequence's file there, looping when
    /// the file loops, else again every `interval` seconds (the generator's burst interval).
    public sealed partial class Emitter : Node3D
    {
        private readonly int _id;
        private readonly float _interval;
        private AudioStreamPlayer3D? _player;
        private float _wait;
        private int _settings = -1, _logged;
        private static int _ambientLogs;

        public Emitter(int id, float interval) { _id = id; _interval = interval; }

        public override void _Process(double delta)
        {
            if (_player is null)
            {
                if (SoundEffects.Get(_id, keepLoop: true) is not { } stream) { SetProcess(false); return; }
                _player = new AudioStreamPlayer3D { Stream = stream, UnitSize = 10f, MaxDistance = 50f };
                AddChild(_player);
                // Emitters of one sound would all start on the same frame; a random offset staggers them.
                _wait = (float)GD.RandRange(0.0, System.Math.Max(_interval, 1f));
            }
            if (_settings != Vellichor.Controls.ClientSettings.Version)
            {
                _settings = Vellichor.Controls.ClientSettings.Version;
                _player.VolumeDb = Gain <= 0 ? -80f : Mathf.LinearToDb(Gain);
            }
            if (_player.Playing) return;
            _wait -= (float)delta;
            if (_wait > 0f) return;
            bool loops = ((AudioStreamWav)_player.Stream).LoopMode != AudioStreamWav.LoopModeEnum.Disabled;
            if (!loops) _wait = _interval;
            _player.Play();
            if (_logged++ < 1 && _ambientLogs++ < 8) GD.Print($"[sound] ambient se{_id:D6} {(loops ? "looping" : $"every {_interval:0.##}s")} at {GlobalPosition:0}");
        }
    }
}
