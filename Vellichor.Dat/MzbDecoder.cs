namespace Vellichor.Dat;

/// <summary>One placed instance from an MZB (type 0x1c) object list (SMZBBlock100, 100 bytes).</summary>
public sealed record MzbInstance(
    string Id,                 // 16-byte MMB model id (matches MmbModel.MmbId)
    float PosX, float PosY, float PosZ,
    float RotX, float RotY, float RotZ,   // radians, applied X then Y then Z
    float ScaleX, float ScaleY, float ScaleZ,
    string Element = "",       // 4 characters @0x34 on moving parts (doors, lifts): the zone element, and the
                               // name of the entity that drives it ("_6ui"); empty on fixed scenery
    float DrawDistance = 0f,   // f32 @0x40: the object's own draw distance. Exactly 1.0 marks a collision-only proxy
                               // that retail never draws (GordianXI ZoneDefDecoder; 384 in Southern San d'Oria).
    string[]? Lights = null,   // the point-light generators that shine on it: up to four 1-based references at 0x54
                               // into the ZoneDef light table, resolved to the generators' four-character names
    byte LightFlags = 0)       // byte @0x46: bit 0 no point lights, bit 1 point lights only inside a building interior's
{                              // DAT (GordianXI lighting.md #428, inferred there from retail captures)
    public bool CollisionProxy => System.MathF.Abs(DrawDistance - 1f) < 0.001f;
}

/// <summary>
/// Decodes the MZB object-placement list. Layout (docs/dat-format.md §... / galkareeve
/// OBJINFO ≡ xi ModelBlockInstance): count = u32@payload+4 &amp; 0xFFFFFF, entries are 100
/// bytes each from payload+32; per entry id@0x00(16), pos@0x10, rot@0x1C, scale@0x28.
/// </summary>
public static class MzbDecoder
{
    public static List<MzbInstance> Decode(byte[] payload)
    {
        var list = new List<MzbInstance>();
        if (payload.Length < 32) return list;
        DatCrypt.DecodeMzb(payload, payload.Length); // deobfuscate in place before parsing
        int count = (int)(Bin.U32(payload, 4) & 0xFFFFFF);
        var table = LightTable(payload);
        int off = 32;
        for (int i = 0; i < count && off + 100 <= payload.Length; i++, off += 100)
        {
            list.Add(new MzbInstance(
                Bin.Name(payload, off, 16),
                Bin.F32(payload, off + 0x10), Bin.F32(payload, off + 0x14), Bin.F32(payload, off + 0x18),
                Bin.F32(payload, off + 0x1C), Bin.F32(payload, off + 0x20), Bin.F32(payload, off + 0x24),
                Bin.F32(payload, off + 0x28), Bin.F32(payload, off + 0x2C), Bin.F32(payload, off + 0x30),
                ElementName(payload, off + 0x34), Bin.F32(payload, off + 0x40),
                LightRefs(payload, off + 0x54, table), payload[off + 0x46]));
        }
        return list;
    }

    /// The ZoneDef point-light table: at the payload offset in header +0x18, up to the collision block (header +0x08),
    /// 256 entries of 0x4C bytes, each only the four-character name of a point-light generator (GordianXI
    /// ZoneDefDecoder.ParsePointLightTable, after xi-tools; the rest of each entry is the client's runtime state).
    public static string[] LightTable(byte[] p)
    {
        int at = (int)Bin.U32(p, 0x18), coll = (int)Bin.U32(p, 0x08);
        if (at <= 0 || at >= p.Length) return System.Array.Empty<string>();
        int end = coll > at ? System.Math.Min(coll, p.Length) : p.Length;
        int n = System.Math.Min(256, (end - at) / 0x4C);
        var names = new string[n];
        for (int i = 0; i < n; i++) names[i] = Bin.Name(p, at + i * 0x4C, 4);
        return names;
    }

    private static string[]? LightRefs(byte[] p, int at, string[] table)
    {
        List<string>? names = null;
        for (int k = 0; k < 4; k++)
        {
            uint r = Bin.U32(p, at + k * 4);
            if (r == 0 || r > table.Length || table[r - 1].Length == 0) continue;
            (names ??= new()).Add(table[r - 1]);
        }
        return names?.ToArray();
    }

    /// The element name at 0x34, or "" where those bytes are the float 0 (or anything not printable): a
    /// door's "_6ui" is four ASCII characters, scenery holds zeros there.
    private static string ElementName(byte[] p, int at)
    {
        for (int k = 0; k < 4; k++) if (p[at + k] is < 0x21 or > 0x7E) return "";
        return System.Text.Encoding.ASCII.GetString(p, at, 4);
    }
}
