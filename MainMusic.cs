using Godot;

namespace Vellichor;

/// Zone music from the install's own BGMStream files. The server names a track per situation in eight
/// slots (0x00A carries the first five, 0x05F changes one): 0 day, 1 night, 2 solo battle, 3 party battle,
/// 4 mounted. Retail plays the slot that fits the moment; so do we. Tracks are decoded off the main thread
/// and swap in whole, without retail's crossfade.
public partial class Main
{
    private AudioStreamPlayer? _music;
    private int _musicWant = -1, _musicPlaying = -1;
    private volatile AudioStreamWav? _musicReady;
    private int _musicReadyId = -1;

    private void MusicTick(XiHeadless.Game.WorldState ws, bool riding)
    {
        int slot = ws.ServerStatus == 1 ? (ws.PartyMembers.Count > 0 ? 3 : 2)
            : riding ? 4
            : ws.VanaHour is >= 6 and < 18 ? 0 : 1;
        int id = ws.ZoneMusic[slot];
        // A battle or mount slot the zone leaves empty falls back to the time of day's track.
        if (id == 0 && slot >= 2) id = ws.ZoneMusic[ws.VanaHour is >= 6 and < 18 ? 0 : 1];

        if (_music is null) { _music = new AudioStreamPlayer { Name = "Music", Bus = "Master" }; AddChild(_music); StartAudioRecord(); }
        SaveAudioRecord();
        float vol = Vellichor.Controls.ClientSettings.GetInt("sound.master", 100) / 100f
                    * Vellichor.Controls.ClientSettings.GetInt("sound.bgm", 100) / 100f;
        _music.VolumeDb = vol <= 0 ? -80f : Mathf.LinearToDb(vol);

        if (id != _musicWant)
        {
            _musicWant = id;
            if (id == 0) { _music.Stop(); _musicPlaying = 0; GD.Print("[music] silence"); return; }
            string? path = Vellichor.Dat.SoundDecoder.MusicPath(_corpusDir, id);
            if (path is null) { GD.Print($"[music] track {id}: no file in the install"); return; }
            System.Threading.Tasks.Task.Run(() =>
            {
                var s = Vellichor.Dat.SoundDecoder.Decode(System.IO.File.ReadAllBytes(path));
                if (s is null) { GD.Print($"[music] track {id}: {path} did not decode"); return; }
                _musicReadyId = id;
                _musicReady = ToStream(s);
            });
        }
        if (_musicReady is { } ready && _musicReadyId == _musicWant)
        {
            _musicReady = null;
            _music.Stream = ready;
            _music.Play();
            _musicPlaying = _musicReadyId;
            GD.Print($"[music] slot {slot} track {_musicPlaying} playing ({ready.GetLength():0} s, loop from {ready.LoopBegin})");
        }
    }

    // VELLICHOR_AUDIOREC=<file.wav>: a dev hook that records the master bus and rewrites the file every 10 s,
    // so a live run leaves proof of what the mixer actually played.
    private AudioEffectRecord? _audioRec;
    private ulong _audioRecSaved;

    private void StartAudioRecord()
    {
        if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("VELLICHOR_AUDIOREC"))) return;
        _audioRec = new AudioEffectRecord();
        AudioServer.AddBusEffect(0, _audioRec);
        _audioRec.SetRecordingActive(true);
        _audioRecSaved = Time.GetTicksMsec();
    }

    private void SaveAudioRecord()
    {
        if (_audioRec is null || Time.GetTicksMsec() - _audioRecSaved < 10_000) return;
        _audioRecSaved = Time.GetTicksMsec();
        string path = System.Environment.GetEnvironmentVariable("VELLICHOR_AUDIOREC")!;
        _audioRec.SetRecordingActive(false);
        _audioRec.GetRecording()?.SaveToWav(path);
        _audioRec.SetRecordingActive(true); // restarts the take: each save holds the last 10 s
        GD.Print($"[music] recorded master bus -> {path}");
    }

    /// A decoded sound as a Godot stream, looping from the file's loop point to its end when it has one.
    internal static AudioStreamWav ToStream(Vellichor.Dat.SoundData s)
    {
        var bytes = new byte[s.Pcm.Length * 2];
        System.Buffer.BlockCopy(s.Pcm, 0, bytes, 0, bytes.Length);
        var w = new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            Stereo = s.Channels == 2,
            MixRate = s.Rate,
            Data = bytes,
        };
        if (s.LoopStart >= 0)
        {
            w.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
            w.LoopBegin = s.LoopStart;
            w.LoopEnd = s.Frames;
        }
        return w;
    }
}
