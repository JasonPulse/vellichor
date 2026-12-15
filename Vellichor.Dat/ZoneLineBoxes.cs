using System.Buffers.Binary;

namespace Vellichor.Dat;

/// <summary>
/// The zone's own trigger boxes, out of its zone DAT: where a zone line actually is.
///
/// Chunk type 0x36 holds 64-byte records after a 64-byte header record of zeros:
///   +0x00 centre x, y, z (y vertical, the server's convention)   +0x0C rotation x, y, z (radians)
///   +0x18 size x, y, z                                           +0x24 code (u32, four ASCII chars)
///   +0x28 linked code                                             +0x2C zone id
///   +0x34 / +0x36 s16 floor 0 / floor 1 of a lift ('@' code): each stop is s16 / 256 + the centre's y, the
///   height the car's origin rests at (xi-tools docs/zone/elevators.md, via GordianXI; Metalworks @6l0 reads
///   +1.9625 / -9.983, an exact match for a Windower capture of riders).
/// A zone line is a pair: a thin box whose code is the server's zoneline id ("z380", the rect id 0x05E
/// sends) and a small box a couple of yalms inside it marking where you land coming the other way.
/// Found by searching East Sarutabaruta's DAT for its seven zoneline ids from the server's zonelines
/// table: each sits at +0x24 of one of these records, 2 x 10 x 10 and turned to face across the path.
/// </summary>
public static class ZoneLineBoxes
{
    public readonly record struct Box(uint Code, uint Link, float X, float Y, float Z, float RotY,
                                      float SizeX, float SizeY, float SizeZ, short Floor0 = 0, short Floor1 = 0)
    {
        /// A lift's two stops, in FFXI heights (down is positive); null when the record carries none (equal stops).
        public (float Floor0, float Floor1)? LiftStops
        {
            get
            {
                float a = Floor0 / 256f + Y, b = Floor1 / 256f + Y;
                return float.IsFinite(a) && float.IsFinite(b) && MathF.Abs(a - b) >= 0.1f ? (a, b) : null;
            }
        }

        /// The code as its four characters ("z380").
        public string Name => new(new[] { (char)(Code & 0xFF), (char)((Code >> 8) & 0xFF), (char)((Code >> 16) & 0xFF), (char)(Code >> 24) });

        /// Whether a point (server x, vertical, z) is inside the box: brought into the box's own frame by
        /// undoing its turn about the vertical, then held against half of each size.
        public bool Contains(float px, float py, float pz)
        {
            float dx = px - X, dz = pz - Z;
            float c = MathF.Cos(-RotY), s = MathF.Sin(-RotY);
            float lx = dx * c - dz * s, lz = dx * s + dz * c;
            return MathF.Abs(lx) <= SizeX * 0.5f && MathF.Abs(lz) <= SizeZ * 0.5f && MathF.Abs(py - Y) <= SizeY * 0.5f;
        }
    }

    private const int ChunkType = 0x36, Record = 64;

    /// Every record in every 0x36 chunk of a zone DAT. Empty for a DAT that has none.
    public static List<Box> Decode(byte[] zoneDat)
    {
        var boxes = new List<Box>();
        foreach (var c in ChunkReader.Walk(zoneDat))
        {
            if (c.Type != ChunkType) continue;
            int start = c.PayloadOffset + Record;   // the first record is a header of zeros
            int end = c.PayloadOffset + c.PayloadLength;
            for (int o = start; o + Record <= end; o += Record)
            {
                int at0 = o;
                float F(int at) => BinaryPrimitives.ReadSingleLittleEndian(zoneDat.AsSpan(at0 + at));
                uint code = BinaryPrimitives.ReadUInt32LittleEndian(zoneDat.AsSpan(o + 0x24));
                if (code == 0) continue;
                boxes.Add(new Box(code, BinaryPrimitives.ReadUInt32LittleEndian(zoneDat.AsSpan(o + 0x28)),
                                  F(0x00), F(0x04), F(0x08), F(0x10), F(0x18), F(0x1C), F(0x20),
                                  BinaryPrimitives.ReadInt16LittleEndian(zoneDat.AsSpan(o + 0x34)),
                                  BinaryPrimitives.ReadInt16LittleEndian(zoneDat.AsSpan(o + 0x36))));
            }
        }
        return boxes;
    }
}
