using System.Buffers.Binary;
using System.Text.Json;

namespace Vellichor.Dat;

/// <summary>
/// A zone's event programs: what an NPC says and asks during a conversation, and how a cutscene runs.
///
/// One unencrypted DAT per zone: file 5820 + zone for zones 0-255 and 84735 + zone for 256-299. Both rules
/// were checked against every path in atom0s/XiEvents "Event DAT Files" (ROM3 and ROM9 paths included)
/// through the VTABLEs: 256 of 256 and 43 of 43. Layout: u32 block count, that many u32 block sizes, then per
/// block: u32 entity id (0x7FFFFFF0 the zone-wide actor), u32 event count, u16 entry offsets[count],
/// u16 event ids[count], u32 reference count, u32 references[count], u32 code length, the code (padded to
/// four). An event id is the csid the server's startEvent names; its offset is where that event starts in
/// the block's code, which every event of the entity shares. Operands with 0x8000 set index the
/// references (message ids and the like).
/// Verified against Jason's POLUtils dump: 4,495 of 4,818 Windurst Woods programs byte for byte.
/// </summary>
public static class EventDat
{
    public sealed record Block(uint EntityId, ushort[] Ids, ushort[] Offsets, uint[] References, byte[] Code)
    {
        /// Where an event starts in Code, or -1. 0xFFFE is the entity's catch-all entry, used when the
        /// asked-for id is not listed (the client does the same).
        public int EntryFor(int csid)
        {
            int any = -1;
            for (int i = 0; i < Ids.Length; i++)
            {
                if (Ids[i] == csid) return Offsets[i];
                if (Ids[i] == 0xFFFE && any < 0) any = Offsets[i];
            }
            return any;
        }
    }

    public const uint ZoneActor = 0x7FFFFFF0;

    /// The event file for a zone, or -1 past the zones the rules cover.
    public static int FileIdFor(int zone) => zone switch
    {
        >= 0 and <= 255 => 5820 + zone,
        >= 256 and <= 299 => 84735 + zone,
        _ => -1,
    };

    public static List<Block> Decode(byte[] d)
    {
        var blocks = new List<Block>();
        if (d.Length < 4) return blocks;
        int n = (int)BinaryPrimitives.ReadUInt32LittleEndian(d);
        if (n <= 0 || 4 + 4 * n > d.Length) return blocks;
        int off = 4 + 4 * n;
        for (int i = 0; i < n; i++)
        {
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(4 + 4 * i));
            if (size < 8 || off + size > d.Length) break;
            var b = d.AsSpan(off, size);
            off += size;
            uint entity = BinaryPrimitives.ReadUInt32LittleEndian(b);
            int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[4..]);
            int p = 8;
            if (count < 0 || p + 4 * count > b.Length) continue;
            var offsets = new ushort[count];
            var ids = new ushort[count];
            for (int k = 0; k < count; k++) offsets[k] = BinaryPrimitives.ReadUInt16LittleEndian(b[(p + 2 * k)..]);
            p += 2 * count;
            for (int k = 0; k < count; k++) ids[k] = BinaryPrimitives.ReadUInt16LittleEndian(b[(p + 2 * k)..]);
            p += 2 * count;
            int refCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[p..]);
            p += 4;
            if (refCount < 0 || p + 4 * refCount + 4 > b.Length) continue;
            var refs = new uint[refCount];
            for (int k = 0; k < refCount; k++) refs[k] = BinaryPrimitives.ReadUInt32LittleEndian(b[(p + 4 * k)..]);
            p += 4 * refCount;
            int codeLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[p..]);
            p += 4;
            codeLen = Math.Clamp(codeLen, 0, b.Length - p);
            blocks.Add(new Block(entity, ids, offsets, refs, b.Slice(p, codeLen).ToArray()));
        }
        return blocks;
    }

    /// The opcode size table (data/event-opcodes.json, built by tools/event-opcodes.py from the XiEvents
    /// documentation): a fixed size, or the size picked by the byte `at` places after the opcode.
    public sealed class OpSizes
    {
        private readonly int[] _fixed = new int[256];
        private readonly int[] _at = new int[256];
        private readonly Dictionary<int, int>?[] _cases = new Dictionary<int, int>?[256];
        private readonly int[] _default = new int[256];

        public static OpSizes Load(string path)
        {
            var t = new OpSizes();
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var op in doc.RootElement.EnumerateObject())
            {
                if (!int.TryParse(op.Name, out var o) || o is < 0 or > 255) continue;
                var r = op.Value;
                if (r.TryGetProperty("size", out var s)) { t._fixed[o] = s.GetInt32(); continue; }
                t._at[o] = r.GetProperty("at").GetInt32();
                var cases = new Dictionary<int, int>();
                foreach (var c in r.GetProperty("cases").EnumerateObject())
                    if (int.TryParse(c.Name, out var cv)) cases[cv] = c.Value.GetInt32();
                t._cases[o] = cases;
                t._default[o] = r.TryGetProperty("default", out var dv) ? dv.GetInt32() : 0;
            }
            return t;
        }

        /// The length of the instruction at pos, or 0 when the table does not know it.
        public int SizeAt(byte[] code, int pos)
        {
            if (pos < 0 || pos >= code.Length) return 0;
            int op = code[pos];
            if (_fixed[op] > 0) return _fixed[op];
            if (_cases[op] is not { } cases) return 0;
            int at = pos + _at[op];
            if (at >= code.Length) return 0;
            return cases.TryGetValue(code[at], out var n) ? n : _default[op];
        }
    }
}
