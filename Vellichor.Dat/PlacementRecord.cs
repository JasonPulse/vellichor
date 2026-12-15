using System.Buffers.Binary;

namespace Vellichor.Dat;

/// <summary>
/// What a zone's 0x05 record says about placing a model: the model it names, where and how big. The record
/// is a header followed by opcode streams; the u32s from 112 say where they start. Each entry is
/// [op u8][length in 4-byte words, low 5 bits][2 bytes] and then its data, so entries can be skipped by length.
/// Three are read here: 0x01 names the model (four ASCII characters at +12) and gives its position (x,
/// vertical, z floats at +20), 0x09 holds three floats at +4, the rotation in radians on the same axes,
/// and 0x0F holds three floats at +4, the scale. Read off Windurst Waters' WT01 ("wt01" at (41.8, 0,
/// -206.8), scale 10), Rabao's aww6 ("abuk" at (18.4, 9.7, 56.2)), and for rotation Jugner Forest's
/// tk01 waterfall (yaw 3.142) and zone 4's o007 (yaw -0.349). The rest of the opcodes are not decoded.
/// </summary>
public readonly record struct PlacementRecord(string Model, float X, float Y, float Z, float ScaleX, float ScaleY, float ScaleZ,
                                             float RotX = 0, float RotY = 0, float RotZ = 0)
{
    public static PlacementRecord? Parse(System.ReadOnlySpan<byte> p)
    {
        if (p.Length < 128) return null;
        string? model = null;
        float x = 0, y = 0, z = 0, sx = 1, sy = 1, sz = 1, rx = 0, ry = 0, rz = 0;
        // The u32s from 112 are the starts of up to four opcode streams, counted from the chunk's own start,
        // 16 bytes before this payload. Each stream ends at op 0x00. The first is often empty (Windurst
        // Waters' WT01: 144, 160, so its model stream starts at payload 144); Qufim's ubn7 has op 0x0A in the
        // first and the model in the second (176, payload 160), which reading from 144 alone missed.
        for (int s = 0; s < 4; s++)
        {
            int o = (int)BinaryPrimitives.ReadUInt32LittleEndian(p[(112 + s * 4)..]) - 16;
            for (int guard = 0; o >= 128 && o + 4 <= p.Length && guard < 64; guard++)
            {
                // The low five bits are the length; the top three are flags (AltanaView's effect runtime
                // FUN_0040d790 steps by (byte[1] & 0x1F) * 4).
                int op = p[o], words = p[o + 1] & 0x1F;
                if (op == 0x00 || words == 0 || o + words * 4 > p.Length) break;
                if (op == 0x01 && words >= 8)
                {
                    model = System.Text.Encoding.ASCII.GetString(p.Slice(o + 12, 4)).TrimEnd('\0', ' ');
                    x = F(p, o + 20); y = F(p, o + 24); z = F(p, o + 28);
                }
                else if (op == 0x09 && words >= 4)
                {
                    rx = F(p, o + 4); ry = F(p, o + 8); rz = F(p, o + 12);
                }
                else if (op == 0x0F && words >= 4)
                {
                    sx = F(p, o + 4); sy = F(p, o + 8); sz = F(p, o + 12);
                }
                o += words * 4;
            }
        }
        return model is { Length: > 0 } ? new PlacementRecord(model, x, y, z, sx, sy, sz, rx, ry, rz) : null;
    }

    private static float F(System.ReadOnlySpan<byte> p, int o) => BinaryPrimitives.ReadSingleLittleEndian(p[o..]);
}
