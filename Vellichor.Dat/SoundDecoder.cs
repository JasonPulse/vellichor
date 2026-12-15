using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Vellichor.Dat;

/// One decoded sound: interleaved 16-bit samples, and the frame the loop returns to (-1: plays once).
public sealed record SoundData(short[] Pcm, int Channels, int Rate, int Frames, int LoopStart);

/// The install's own sound files: music ("BGMStream", sound*/win/music/data/musicNNN.bgw) and effects
/// ("SeWave", sound/win/se/seNNN/seNNNNNN.spw). Both are one header and then PS2-style 4-bit ADPCM frames, a
/// channel's frame in turn, or plain PCM16 for some effects. The SeWave layout and the filters are
/// xi-on-anything's host/sewave.c (MIT); a BGMStream is the same header 4 bytes later, with no codec field
/// and the samples a frame at 0x2F (64 in every music file, which the file sizes confirm). Both carry the format at 0x0C
/// (0 ADPCM, 1 PCM, 3 ATRAC3; GordianXI FfxiSoundHeader): ATRAC3 is about a third of the music and goes to Atrac3Decoder.
/// An .spw whose byte 7 is not zero is an encrypted variant nobody decodes.
public static class SoundDecoder
{
    private static readonly int[] C0 = { 0, 60, 115, 98, 122 }, C1 = { 0, 0, -52, -55, -60 };

    public static SoundData? Decode(byte[] d)
    {
        if (d.Length < 0x30) return null;
        bool music = StartsWith(d, "BGMStream");
        if (!music && !StartsWith(d, "SeWave")) return null;
        uint U(int o) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
        int codec = (int)U(0x0C);
        if (!music && d[7] != 0) return null;
        int b = music ? 4 : 0; // a BGMStream's fields sit 4 bytes later
        int length = (int)U(0x14 + b);
        uint loop = U(0x18 + b);
        int rate = (int)((U(0x1C + b) + U(0x20 + b)) & 0x7fffffffu);
        int off = (int)U(0x24 + b);
        int ch = d[0x2A + b];
        int spf = music ? d[0x2F] : d[0x2C];
        if (spf == 0) spf = 16;
        if (codec == 3 && ch is 1 or 2 && rate > 0)
        {
            // ATRAC3 reads the fields differently: the loop field is a sample index, for effects 1024 past the loop
            // (provisional in GordianXI, measured on three periodic effects).
            var at = Atrac3.Atrac3Decoder.Decode(d, ch, out int atFrames);
            if (at is null) return null;
            long atLoop = (int)loop < 0 ? -1 : music ? loop : Math.Max(0, (long)loop - 1024);
            return new SoundData(at, ch, rate, atFrames, atLoop >= 0 && atLoop < atFrames ? (int)atLoop : -1);
        }
        if ((codec != 0 && codec != 1) || ch is < 1 or > 2 || rate == 0 || length <= 0 || off > d.Length) return null;

        int frames = codec == 1 ? length : length * spf;
        long need = codec == 1 ? (long)frames * ch * 2 : (long)length * ch * (1 + spf / 2);
        if (need > d.Length - off) return null;
        var pcm = new short[frames * ch];
        int p = off;
        if (codec == 1)
        {
            for (int i = 0; i < pcm.Length; i++, p += 2) pcm[i] = BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(p));
        }
        else
        {
            // The history keeps full precision; the output is its low 16 bits, as the game's decoder does.
            var h1 = new int[ch];
            var h2 = new int[ch];
            for (int f = 0; f < length; f++)
                for (int c = 0; c < ch; c++, p += 1 + spf / 2)
                {
                    int filt = d[p] >> 4, shift = d[p] & 15;
                    // A filter of 5 or more is a silent block that leaves the history alone (GordianXI FfxiAdpcm).
                    if (filt >= 5) continue;
                    int c0 = C0[filt], c1 = C1[filt];
                    for (int i = 0; i < spf; i++)
                    {
                        int nib = (i & 1) != 0 ? d[p + 1 + i / 2] >> 4 : d[p + 1 + i / 2] & 15;
                        int s = ((short)(nib << 12) >> shift) + ((c0 * h1[c] + c1 * h2[c]) >> 6);
                        h2[c] = h1[c]; h1[c] = s;
                        pcm[(f * spf + i) * ch + c] = (short)s;
                    }
                }
        }
        int loopStart = loop == 0xFFFFFFFFu ? -1 : codec == 1 ? (int)loop : (int)loop * spf;
        if (loopStart >= frames) loopStart = -1;
        return new SoundData(pcm, ch, rate, frames, loopStart);
    }

    /// Music track `id`'s file: the base game keeps it in sound/, each expansion in its own soundN/.
    public static string? MusicPath(string installDir, int id)
    {
        foreach (var dir in SoundDirs(installDir))
        {
            string f = Path.Combine(dir, "win", "music", "data", $"music{id:D3}.bgw");
            if (File.Exists(f)) return f;
        }
        return null;
    }

    /// Sound effect `id`'s file, sound*/win/se/se<id/1000>/se<id>.spw (FFXiMain's own format string).
    public static string? EffectPath(string installDir, int id)
    {
        foreach (var dir in SoundDirs(installDir))
        {
            string f = Path.Combine(dir, "win", "se", $"se{id / 1000:D3}", $"se{id:D6}.spw");
            if (File.Exists(f)) return f;
        }
        return null;
    }

    private static IEnumerable<string> SoundDirs(string installDir)
    {
        yield return Path.Combine(installDir, "sound");
        for (int n = 2; n <= 9; n++) yield return Path.Combine(installDir, $"sound{n}");
    }

    private static bool StartsWith(byte[] d, string magic)
    {
        for (int i = 0; i < magic.Length; i++) if (d[i] != magic[i]) return false;
        return true;
    }
}
