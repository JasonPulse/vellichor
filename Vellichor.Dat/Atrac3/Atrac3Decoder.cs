namespace Vellichor.Dat.Atrac3;

/// Decodes a whole FFXI ATRAC3 sound (format 3 in a .bgw or .spw header) to interleaved 16-bit PCM. About a third of
/// the music and a thousand effects use it. FFXI's wrapping, from GordianXI's Atrac3Stream (MIT, after vgmstream's
/// bgw.c): samples start at 0x30, each block is one 192-byte sound unit per channel for 1024 samples, and each unit is
/// XORed with the first block, whose channels have A0 02 4E 9F mixed into their first four bytes. A unit that only
/// reads valid raw (unit id 0x28 in its top six bits) is decoded raw: the unobfuscated last blocks of music069,
/// music071 and music900. No joint stereo; such a unit decodes as silence.
public static class Atrac3Decoder
{
    public const int DataOffset = 0x30, FrameBytes = 192, FrameSamples = Atrac3Tables.FrameSamples;

    private static ReadOnlySpan<byte> KeyMask => [0xA0, 0x02, 0x4E, 0x9F];

    /// Every block that fits in the file, decoded. Null when the file is too short for one block.
    public static short[]? Decode(byte[] file, int channels, out int frames)
    {
        frames = 0;
        if (channels is not (1 or 2)) return null;
        int block = FrameBytes * channels;
        int blocks = (file.Length - DataOffset) / block;
        if (blocks <= 0) return null;

        var key = new byte[block];
        file.AsSpan(DataOffset, block).CopyTo(key);
        for (int c = 0; c < channels; c++)
            for (int i = 0; i < 4; i++) key[c * FrameBytes + i] ^= KeyMask[i];

        var decoders = new Atrac3Channel[channels];
        for (int c = 0; c < channels; c++) decoders[c] = new Atrac3Channel();
        var unit = new byte[FrameBytes];
        var output = new float[FrameSamples];
        frames = blocks * FrameSamples;
        var pcm = new short[frames * channels];

        for (int b = 0; b < blocks; b++)
        {
            int offset = DataOffset + b * block;
            for (int c = 0; c < channels; c++)
            {
                var raw = file.AsSpan(offset + c * FrameBytes, FrameBytes);
                for (int i = 0; i < FrameBytes; i++) unit[i] = (byte)(raw[i] ^ key[c * FrameBytes + i]);
                ReadOnlySpan<byte> source = unit[0] >> 2 != 0x28 && raw[0] >> 2 == 0x28 ? raw : unit;
                if (!decoders[c].Decode(source, output)) Array.Clear(output);
                for (int i = 0; i < FrameSamples; i++) pcm[(b * FrameSamples + i) * channels + c] = ToInt16(output[i]);
            }
        }
        return pcm;
    }

    /// Rounds half to even and clamps to 16 bits (atrac3.md section 11).
    private static short ToInt16(float value)
    {
        float r = MathF.Round(value);
        return r >= short.MaxValue ? short.MaxValue : r <= short.MinValue ? short.MinValue : (short)r;
    }
}
