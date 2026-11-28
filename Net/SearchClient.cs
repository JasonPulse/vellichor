using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Security.Cryptography;
using XiHeadless.Net;

namespace Vellichor.Net;

/// One row of an auction-house category listing. The server reports how many singles and how many stacks
/// are currently up, not their prices: the price comes from the map server's AUC Info command once you pick
/// an item. StackCount == uint.MaxValue means the item does not stack.
public readonly record struct AuctionListing(ushort ItemId, uint SingleCount, uint StackCount)
{
    public bool Stackable => StackCount != uint.MaxValue;
}

/// One past auction-house sale: what it went for, when, and who was involved.
public readonly record struct AuctionSale(uint Price, uint Timestamp, string Seller, string Buyer);

/// One player found by /sea or /who.
public readonly record struct SearchResult(
    string Name, ushort Zone, byte Nation, byte MainJob, byte SubJob, byte MainLvl, byte SubLvl,
    byte Race, byte Rank, ushort Flags1, uint Id, uint Flags2, ushort Languages);

/// The FFXI search server (default port 54002). It is a separate short-lived TCP connection from the map
/// server, with its own framing: an 8-byte plaintext header, a blowfish-enciphered body, then a 16-byte MD5
/// of the plaintext body and a 4-byte key nonce. The blowfish key is MD5 over a fixed 16-byte secret plus
/// that nonce, so the whole scheme is reproducible client side. Request and reply bodies are bit-packed
/// little-endian streams of (5-bit entry type, payload) records.
public sealed class SearchClient
{
    // The shared secret both sides start from (LSB search_handler::key[0..16]).
    private static readonly byte[] Secret =
    {
        0x30, 0x73, 0x3D, 0x6D, 0x3C, 0x31, 0x49, 0x5A,
        0x32, 0x7A, 0x42, 0x43, 0x63, 0x38, 0x7B, 0x7E,
    };

    // TCPREQUESTTYPE
    private const byte TcpSearchAll = 0x00;
    private const byte TcpSearch = 0x03;
    private const byte TcpSearchComment = 0x08;
    private const byte TcpAhRequest = 0x15;
    private const byte TcpAhHistorySingle = 0x05;
    private const byte TcpAhHistoryStack = 0x06;

    // SEARCHTYPE entry ids, shared by request and reply.
    private const int SName = 0x00, SArea = 0x01, SNation = 0x02, SJob = 0x03, SLevel = 0x04;
    private const int SRace = 0x05, SFlags1 = 0x06, SId = 0x08, SRank = 0x10, SComment = 0x11;
    private const int SUnk0E = 0x0E, SFlags2 = 0x16, SLanguage = 0x17, SLinkshell = 0x0B;

    private readonly string _host;
    private readonly int _port;
    public SearchClient(string host, int port = 54002) { _host = host; _port = port; }

    /// A /sea query. Every filter is optional; passing none is /sea all.
    public sealed class Query
    {
        public string? Name;
        public byte? Job;          // 1..22
        public byte? MinLevel, MaxLevel;
        public byte? Race;         // 0..7
        public byte? Nation;       // 0..2
        public ushort[] Areas = Array.Empty<ushort>(); // zone ids, max 15
        public uint? Flags;        // SEARCH_FLAGS2 bitmask (party/linkshell/away/etc.)
        public byte? MinRank, MaxRank;
        public uint? CommentType;  // a comment category, 0x10..0x70; the server matches seacom_type & 0xF0
        public uint? LinkshellId;  // members of this linkshell (the id from the worn item's extra data)
    }

    /// Run a query and return every player the server lists. Synchronous: the search connection is opened,
    /// used, and closed for one query, which is exactly how the retail client uses it.
    public List<SearchResult> Search(Query q, int timeoutMs = 8000)
    {
        var results = new List<SearchResult>();
        byte[] body = BuildQueryBody(q);
        byte type = (q.Name is null && q.Job is null && q.Areas.Length == 0) ? TcpSearchAll : TcpSearch;

        using var sock = new TcpClient { ReceiveTimeout = timeoutMs, SendTimeout = timeoutMs };
        sock.Connect(_host, _port);
        using var stream = sock.GetStream();

        uint nonce = (uint)Random.Shared.Next(int.MinValue, int.MaxValue);
        var (packet, replyTail) = BuildRequest(type, body, nonce);
        stream.Write(packet, 0, packet.Length);

        // The server answers with one packet per batch of up to 20 players, and sets the "final" flag on the
        // last one. It waits for a read between packets, so echo the request back to pull the next batch.
        for (int batch = 0; batch < 64; batch++)
        {
            byte[]? reply = ReadPacket(stream);
            if (reply is null) { Trace($"batch {batch}: no reply (server closed the connection)"); break; }
            if (!DecryptReply(reply, nonce, replyTail))
            {
                Trace($"batch {batch}: {reply.Length}-byte reply failed its MD5 check");
                break;
            }
            bool final = reply[0x0A] == 0x80;
            int before = results.Count;
            ParseResults(reply, results);
            Trace($"batch {batch}: {reply.Length} bytes, total={BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(0x0E))}, " +
                  $"payload={BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(0x08))}, parsed +{results.Count - before}, final={final}, " +
                  $"data {Convert.ToHexString(reply, 24, Math.Max(0, Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(0x08)), reply.Length) - 24))}");
            if (final) break;
            stream.Write(packet, 0, packet.Length);
        }
        return results;
    }

    /// Set VELLICHOR_SEARCHTRACE=1 to log what the search server actually sent back.
    private static void Trace(string msg)
    {
        if (Environment.GetEnvironmentVariable("VELLICHOR_SEARCHTRACE") == "1") Godot.GD.Print($"[search] {msg}");
    }

    /// Build a request with a fixed nonce and return it as hex, so the exact wire bytes can be fed to a
    /// harness built from the server's own blowfish and MD5. Used by the search self-test.
    public static string DumpRequestHex(Query q, uint nonce)
    {
        byte[] body = BuildQueryBody(q);
        byte type = (q.Name is null && q.Job is null && q.Areas.Length == 0) ? TcpSearchAll : TcpSearch;
        var (packet, _) = BuildRequest(type, body, nonce);
        return Convert.ToHexString(packet);
    }

    /// Fetch one player's search comment (the text shown in their /sea entry). The request carries the
    /// player id at 0x10 rather than a bit-packed body. An empty string means the server had nothing: it
    /// stays silent instead of answering when the comment is blank.
    public string SearchComment(uint playerId, int timeoutMs = 8000)
    {
        using var sock = new TcpClient { ReceiveTimeout = timeoutMs, SendTimeout = timeoutMs };
        sock.Connect(_host, _port);
        using var stream = sock.GetStream();

        uint nonce = (uint)Random.Shared.Next(int.MinValue, int.MaxValue);
        var body = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(body, playerId);
        // The id sits at 0x10, where a search request keeps its workload size, so write it as the body base.
        var (packet, replyTail) = BuildRequest(TcpSearchComment, body, nonce, bodyAt: 0x10);
        stream.Write(packet, 0, packet.Length);

        byte[]? reply = ReadPacket(stream);
        if (reply is null) { Trace($"comment {playerId}: no reply (blank comment or rejected)"); return ""; }
        if (!DecryptReply(reply, nonce, replyTail)) { Trace($"comment {playerId}: MD5 mismatch"); return ""; }
        if (reply.Length < 0x9B) return "";
        int len = BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(0x1C));
        if (len <= 0 || 0x1E + len > reply.Length) len = Math.Min(124, reply.Length - 0x1E);
        return System.Text.Encoding.ASCII.GetString(reply, 0x1E, len).TrimEnd(' ', '\0');
    }

    /// Browse one auction-house category (the item_basic.aH column). The search server answers in batches
    /// of 20 rows and flags the last one, the same way a player search does. Category ids are FFXI's own
    /// auction tree numbering.
    public List<AuctionListing> AuctionBrowse(byte category, int timeoutMs = 8000)
    {
        var rows = new List<AuctionListing>();
        using var sock = new TcpClient { ReceiveTimeout = timeoutMs, SendTimeout = timeoutMs };
        sock.Connect(_host, _port);
        using var stream = sock.GetStream();

        uint nonce = (uint)Random.Shared.Next(int.MinValue, int.MaxValue);
        // The request carries no bit-packed body: sort-param count at 0x12, category at 0x16. Zero sort
        // params means the server orders by item id, which is the ordering the category tree expects.
        var body = new byte[12]; // reaches 0x19: sort-param count at 0x12 stays 0, category sits at 0x16
        body[0x16 - 0x0E] = category;
        var (packet, replyTail) = BuildRequest(TcpAhRequest, body, nonce, bodyAt: 0x0E);
        stream.Write(packet, 0, packet.Length);

        for (int batch = 0; batch < 64; batch++)
        {
            byte[]? reply = ReadPacket(stream);
            if (reply is null) { Trace($"ah cat {category} batch {batch}: no reply"); break; }
            if (!DecryptReply(reply, nonce, replyTail)) { Trace($"ah cat {category} batch {batch}: MD5 mismatch"); break; }
            int payload = BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(0x08));
            int total = BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(0x0E));
            bool final = reply[0x0A] == 0x80;
            for (int o = 0x18; o + 10 <= payload && o + 10 <= reply.Length; o += 10)
            {
                ushort id = BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(o));
                if (id == 0) continue;
                rows.Add(new AuctionListing(id,
                    BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(o + 2)),
                    BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(o + 6))));
            }
            Trace($"ah cat {category} batch {batch}: payload={payload} total={total} rows={rows.Count} final={final}");
            if (final || rows.Count >= total) break;
            stream.Write(packet, 0, packet.Length);
        }
        return rows;
    }

    /// The last ten sales of one item, singles or stacks. This is where an auction price actually comes
    /// from: the server never quotes an asking price, so a buyer bids against the recent history.
    public List<AuctionSale> AuctionHistory(ushort itemId, bool stack, int timeoutMs = 8000)
    {
        var sales = new List<AuctionSale>();
        using var sock = new TcpClient { ReceiveTimeout = timeoutMs, SendTimeout = timeoutMs };
        sock.Connect(_host, _port);
        using var stream = sock.GetStream();

        uint nonce = (uint)Random.Shared.Next(int.MinValue, int.MaxValue);
        var body = new byte[8]; // item id at 0x12, stack flag at 0x15
        BinaryPrimitives.WriteUInt16LittleEndian(body, itemId);
        body[0x15 - 0x12] = (byte)(stack ? 1 : 0);
        var (packet, replyTail) = BuildRequest(stack ? TcpAhHistoryStack : TcpAhHistorySingle, body, nonce, bodyAt: 0x12);
        stream.Write(packet, 0, packet.Length);

        byte[]? reply = ReadPacket(stream);
        if (reply is null) { Trace($"ah history {itemId}: no reply"); return sales; }
        if (!DecryptReply(reply, nonce, replyTail)) { Trace($"ah history {itemId}: MD5 mismatch"); return sales; }
        int payload = BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(0x08));
        for (int o = 0x20; o + 40 <= payload && o + 40 <= reply.Length; o += 40)
            sales.Add(new AuctionSale(
                BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(o)),
                BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(o + 4)),
                Ascii(reply, o + 8, 15), Ascii(reply, o + 0x18, 15)));
        Trace($"ah history {itemId} stack={stack}: payload={payload} sales={sales.Count}");
        return sales;
    }

    private static string Ascii(byte[] b, int off, int len)
    {
        int n = 0;
        while (n < len && off + n < b.Length && b[off + n] >= 0x20 && b[off + n] < 0x7F) n++;
        return System.Text.Encoding.ASCII.GetString(b, off, n);
    }

    // --- framing ---

    /// Build the enciphered request. Returns the wire bytes and the plaintext u32 at length-24, which the
    /// server folds into the key it answers with.
    private static (byte[] packet, uint replyTail) BuildRequest(byte type, byte[] body, uint nonce, int bodyAt = 0x11)
    {
        int dataEnd = bodyAt + body.Length;
        int length = dataEnd + 20;
        if (length % 8 != 0) length += 8 - length % 8;
        if (length < 32) length = 32;

        var p = new byte[length];
        BinaryPrimitives.WriteUInt16LittleEndian(p, (ushort)length);
        p[4] = (byte)'I'; p[5] = (byte)'X'; p[6] = (byte)'F'; p[7] = (byte)'F';
        p[0x0B] = type;
        if (bodyAt == 0x11) p[0x10] = (byte)body.Length; // a bit-packed workload declares its byte count
        Array.Copy(body, 0, p, bodyAt, body.Length);

        uint replyTail = BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(length - 24));

        // MD5 over the plaintext body, stored just before the nonce.
        var hash = MD5.HashData(p.AsSpan(8, length - 28).ToArray());
        Array.Copy(hash, 0, p, length - 20, 16);

        BlowfishFor(nonce, 0, false).EncipherBuffer(p, 8, length - 12);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(length - 4), nonce);
        return (p, replyTail);
    }

    /// The cipher for one direction. Requests key on the 16-byte secret plus the nonce; replies key on those
    /// 20 bytes plus the plaintext u32 the server read out of our request.
    private static FfxiBlowfish BlowfishFor(uint nonce, uint tail, bool reply)
    {
        var key = new byte[reply ? 24 : 20];
        Array.Copy(Secret, key, 16);
        BinaryPrimitives.WriteUInt32LittleEndian(key.AsSpan(16), nonce);
        if (reply) BinaryPrimitives.WriteUInt32LittleEndian(key.AsSpan(20), tail);
        return new FfxiBlowfish(MD5.HashData(key));
    }

    /// Read one length-prefixed packet. Null on a closed or truncated stream.
    private static byte[]? ReadPacket(NetworkStream s)
    {
        var head = new byte[2];
        if (!ReadExact(s, head, 2)) return null;
        int length = BinaryPrimitives.ReadUInt16LittleEndian(head);
        if (length < 28 || length > 8192) return null;
        var p = new byte[length];
        head.CopyTo(p, 0);
        return ReadExact(s, p.AsSpan(2, length - 2), length - 2) ? p : null;
    }

    private static bool ReadExact(NetworkStream s, Span<byte> dst, int count)
    {
        int got = 0;
        while (got < count)
        {
            int n = s.Read(dst[got..count]);
            if (n <= 0) return false;
            got += n;
        }
        return true;
    }

    private static bool ReadExact(NetworkStream s, byte[] dst, int count) => ReadExact(s, dst.AsSpan(), count);

    /// Decipher in place and check the MD5. False means the packet is not ours to read.
    private static bool DecryptReply(byte[] p, uint nonce, uint tail)
    {
        int length = p.Length;
        // The server enciphers (length - 12) / 4 words from byte 8, rounded down to whole blocks
        // (search_handler::encrypt). Deciphering to the end of the buffer instead ran one block too far on
        // a reply whose length is not a multiple of 8 and scrambled the stored hash, so roughly half of all
        // searches failed their MD5 check depending on how many names came back.
        BlowfishFor(nonce, tail, true).DecipherBuffer(p, 8, length - 12);
        var want = MD5.HashData(p.AsSpan(8, length - 28).ToArray());
        for (int i = 0; i < 16; i++) if (want[i] != p[length - 20 + i]) return false;
        return true;
    }

    // --- bit-packed request body ---

    private static byte[] BuildQueryBody(Query q)
    {
        var w = new BitWriter();
        if (!string.IsNullOrEmpty(q.Name))
        {
            string n = q.Name.Length > 15 ? q.Name[..15] : q.Name;
            w.Put(SName, 5); w.Put(0, 1); w.Put(1, 1);   // type, ascending, present
            w.Put((uint)n.Length, 5);
            foreach (char c in n) w.Put((uint)(c & 0x7F), 7);
        }
        foreach (ushort area in q.Areas)
        {
            w.Put(SArea, 5); w.Put(0, 1); w.Put(1, 1);
            w.Put(area, 10);
        }
        if (q.Areas.Length > 0) { w.Put(SArea, 5); w.Put(0, 1); w.Put(0, 1); } // end of the area list
        if (q.Nation is byte nat) { w.Put(SNation, 5); w.Put(0, 1); w.Put(1, 1); w.Put(nat, 2); }
        if (q.Job is byte job) { w.Put(SJob, 5); w.Put(0, 1); w.Put(1, 1); w.Put(job, 5); }
        if (q.MinLevel is byte lo || q.MaxLevel is not null)
        {
            w.Put(SLevel, 5); w.Put(0, 1); w.Put(1, 1);
            w.Put(q.MinLevel ?? 1, 8);
            w.Put(q.MaxLevel ?? 99, 8);
        }
        if (q.Race is byte race) { w.Put(SRace, 5); w.Put(0, 1); w.Put(1, 1); w.Put(race, 4); }
        if (q.MinRank is not null || q.MaxRank is not null)
        {
            w.Put(SRank, 5); w.Put(0, 1); w.Put(1, 1);
            w.Put(q.MinRank ?? 1, 8);
            w.Put(q.MaxRank ?? 10, 8);
        }
        // The comment entry carries no sort or present bits, just the 32-bit category.
        if (q.CommentType is uint ct) { w.Put(SComment, 5); w.Put(ct, 32); }
        // Like the comment, the linkshell entry has no sort or present bits.
        if (q.LinkshellId is uint lsid) { w.Put(SLinkshell, 5); w.Put(lsid, 32); }
        if (q.Flags is uint fl) { w.Put(SFlags2, 5); w.Put(fl, 32); }
        return w.ToArray();
    }

    /// Offline proof that the bit stream matches the server. The expected bytes come from compiling the
    /// server's own packBitsLE against this exact field sequence (name "Zenku", job 20, levels 70-75).
    /// If this ever fails, every search request we send is garbage the server will silently drop.
    public static string BitStreamSelfTest()
    {
        var w = new BitWriter();
        w.Put(SName, 5); w.Put(0, 1); w.Put(1, 1);
        const string nm = "Zenku";
        w.Put((uint)nm.Length, 5);
        foreach (char c in nm) w.Put((uint)c, 7);
        w.Put(SJob, 5); w.Put(0, 1); w.Put(1, 1); w.Put(20, 5);
        w.Put(SLevel, 5); w.Put(0, 1); w.Put(1, 1); w.Put(70, 8); w.Put(75, 8);
        string got = Convert.ToHexString(w.ToArray());
        const string want = "025B59776BEA36845192C0";
        if (got != want) return $"FAIL bitstream got {got} want {want}";

        // And the reader must recover what the writer wrote.
        var rd = new BitReader(w.ToArray(), 0);
        if (rd.Get(5) != SName || rd.Get(1) != 0 || rd.Get(1) != 1) return "FAIL bitreader name header";
        int len = (int)rd.Get(5);
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < len; i++) sb.Append((char)rd.Get(7));
        if (sb.ToString() != nm) return $"FAIL bitreader name got '{sb}'";
        if (rd.Get(5) != SJob || rd.Get(1) != 0 || rd.Get(1) != 1 || rd.Get(5) != 20) return "FAIL bitreader job";
        if (rd.Get(5) != SLevel || rd.Get(1) != 0 || rd.Get(1) != 1 || rd.Get(8) != 70 || rd.Get(8) != 75)
            return "FAIL bitreader level";

        // A live Find Member reply (Zzthenenfen, 2026-10-09): the entry's last byte is padding that once read
        // as a second name, taking its letters from the trailer after it.
        var reply = new byte[84];
        System.Array.Fill(reply, (byte)0x55, 64, 20);
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(0x08), 64);
        Convert.FromHexString("2705DAF5D3465DD97766CBB823A0A1844420012B4004D000080001E7000000005800020002E00000").CopyTo(reply, 24);
        var parsed = new List<SearchResult>();
        ParseResults(reply, parsed);
        if (parsed.Count != 1 || parsed[0].Name != "Zzthenenfen" || parsed[0].Zone != 116 || parsed[0].Flags2 != 0x8000)
            return $"FAIL reply entry: {string.Join(",", System.Linq.Enumerable.Select(parsed, x => $"{x.Name}@{x.Zone}"))}";
        return "PASS bitstream + reader round-trip + reply padding";
    }

    // --- bit-packed reply ---

    /// Walk the entry stream. Each player starts with a byte-aligned length prefix, so entries are read
    /// until the stream runs out rather than by a count field.
    private static void ParseResults(byte[] p, List<SearchResult> into)
    {
        int dataBytes = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(0x08));
        if (dataBytes <= 24 || dataBytes > p.Length - 20) return;
        int bit = 192; // the server starts packing at byte 24
        while (bit / 8 < dataBytes)
        {
            int sizeByte = bit / 8;
            byte entryLen = p[sizeByte];
            if (entryLen == 0) break;
            bit += 8;
            int endBit = (sizeByte + 1 + entryLen) * 8;
            if (endBit / 8 > dataBytes) break;

            var r = new SearchResult();
            var rd = new BitReader(p, bit);
            while (rd.Bit + 5 <= endBit)
            {
                // The entry is padded to a whole byte with zero bits, and five or more of them read as a
                // name entry (type 0) whose length and letters run on into the next entry or the trailer.
                // A field that ends past the entry is that padding, so it is dropped.
                var before = r;
                int t = (int)rd.Get(5);
                switch (t)
                {
                    case SName:
                    {
                        int len = (int)rd.Get(4);
                        var sb = new System.Text.StringBuilder(len);
                        for (int i = 0; i < len; i++)
                        {
                            char c = (char)rd.Get(7);
                            if (c >= ' ' && c < 0x7F) sb.Append(c); // hidden entries pad the name with NULs
                        }
                        r = r with { Name = sb.ToString() };
                        break;
                    }
                    case SArea: r = r with { Zone = (ushort)rd.Get(10) }; break;
                    case SNation: r = r with { Nation = (byte)rd.Get(2) }; break;
                    case SJob: r = r with { MainJob = (byte)rd.Get(5), SubJob = (byte)rd.Get(5) }; break;
                    case SLevel: r = r with { MainLvl = (byte)rd.Get(8), SubLvl = (byte)rd.Get(8) }; break;
                    case SRace: r = r with { Race = (byte)rd.Get(4) }; break;
                    case SRank: r = r with { Rank = (byte)rd.Get(8) }; break;
                    case SFlags1: r = r with { Flags1 = (ushort)rd.Get(16) }; break;
                    case SId: r = r with { Id = rd.Get(20) }; break;
                    case SUnk0E: rd.Get(32); break;
                    case SComment: rd.Get(32); break;
                    case SFlags2: r = r with { Flags2 = rd.Get(32) }; break;
                    case SLanguage: r = r with { Languages = (ushort)rd.Get(16) }; break;
                    default: rd.Bit = endBit; break; // unknown field: the rest of this entry is unreadable
                }
                if (rd.Bit > endBit) { r = before; break; }
            }
            if (!string.IsNullOrEmpty(r.Name)) into.Add(r);
            bit = endBit;
        }
    }

    /// The bit stream both sides use. Despite the server calling it packBitsLE, its byte-reversal trick
    /// works out to a plain MSB-first stream: logical bit n is bit (7 - n%8) of byte n/8, and each field's
    /// most significant bit goes first. Verified byte for byte against the server's own packBitsLE.
    private sealed class BitWriter
    {
        private readonly List<byte> _b = new();
        private int _bit;
        public void Put(uint value, int bits)
        {
            for (int i = bits - 1; i >= 0; i--)
            {
                int byteIdx = _bit >> 3;
                while (_b.Count <= byteIdx) _b.Add(0);
                if (((value >> i) & 1) != 0) _b[byteIdx] |= (byte)(1 << (7 - (_bit & 7)));
                _bit++;
            }
        }
        public byte[] ToArray() => _b.ToArray();
    }

    /// The reading half of the same MSB-first stream.
    private struct BitReader
    {
        private readonly byte[] _b;
        public int Bit;
        public BitReader(byte[] b, int bit) { _b = b; Bit = bit; }
        public uint Get(int bits)
        {
            uint v = 0;
            for (int i = 0; i < bits; i++)
            {
                int idx = Bit >> 3;
                if (idx >= _b.Length) { Bit += bits - i; return v; }
                v = (v << 1) | (uint)((_b[idx] >> (7 - (Bit & 7))) & 1);
                Bit++;
            }
            return v;
        }
    }
}
