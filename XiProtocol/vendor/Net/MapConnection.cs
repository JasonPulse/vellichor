using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace XiHeadless.Net;

/// Persistent map-server session: keeps the UDP connection alive, decrypts/decompresses/
/// splits inbound into WorldState, and frames/compresses/encrypts outbound. Runs a recv
/// loop + a send loop (keepalive 0x015). Brains drive it through the capability layer,
/// which talks to it via ISession (State + Enqueue) — there is no separate verb surface.
public sealed class MapConnection : ISession
{
    const int PH = 28; // FFXI_HEADER_SIZE
    static readonly bool Dbg = Environment.GetEnvironmentVariable("XI_DEBUG") == "1";

    readonly Socket _udp;
    readonly uint _charId;
    readonly byte[] _sessionKey;     // 20-byte key; md5 -> blowfish hash. key[4] (LE @16) +=2 each zone.
    FfxiBlowfish _bf;                // rebuilt on every zone change (server increments its copy too)
    readonly FfxiDecompress _dec;
    readonly FfxiCompress _comp;

    /// Fired after a zone change completes, with the new zone id (for navmesh reload).
    public event Action<ushort>? ZoneChanged;

    public WorldState State { get; } = new();

    ushort _clientId;       // our outgoing packet counter
    ushort _serverId;       // highest server packet id we've acked
    readonly object _sendLock = new();
    // Set when a datagram arrives full, so the send loop answers at once instead of waiting out its cadence.
    readonly AutoResetEvent _sendSoon = new(false);
    long _lastCadenceMs = -400;
    readonly List<byte[]> _outQueue = new(); // pending sub-packets (each: full sub-packet incl header)
    volatile bool _running;

    public MapConnection(IPEndPoint mapServer, uint charId, byte[] sessionKey, string resDir)
    {
        _charId = charId;
        _sessionKey = (byte[])sessionKey.Clone();
        _bf = BuildBlowfish();
        _dec = new FfxiDecompress(Path.Combine(resDir, "decompress.dat"));
        _comp = new FfxiCompress(Path.Combine(resDir, "compress.dat"));
        _mapServer = mapServer;
        _udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        // 1 MB SO_RCVBUF: the zone-in char-stream burst overflows the default kernel buffer and the OS
        // silently discards datagrams — the small event (0x032/0x034) frames that fire right after a
        // zone-in (home-point / new-char / gate-proximity cutscenes) were prime casualties, so their
        // event id never reached the parser (w.EventId stayed 0 -> generic auto-finish inert).
        _udp.ReceiveBufferSize = 1 << 20;
        _udp.Connect(mapServer); // matches the proven M1 path (Connect + Send/Receive)
        ArmDrop();
    }

    // Test hook: VELLICHOR_DROP_AT / VELLICHOR_DROP_FOR (seconds) make the link go dead once per process,
    // counted from the first connection: nothing is sent and every datagram is discarded for that window,
    // the way a cable pull or a Wi-Fi drop looks from here. Unset, it never triggers.
    static long _dropFrom = -1, _dropUntil = -1;
    static bool DropActive()
    {
        if (_dropFrom < 0) return false;
        long now = Environment.TickCount64;
        return now >= _dropFrom && now < _dropUntil;
    }
    static void ArmDrop()
    {
        if (_dropFrom != -1) return;
        _dropFrom = -2;   // armed once: a reconnect's new connection is left alone
        if (int.TryParse(Environment.GetEnvironmentVariable("VELLICHOR_DROP_AT"), out var at)
            && int.TryParse(Environment.GetEnvironmentVariable("VELLICHOR_DROP_FOR"), out var dur))
        {
            _dropFrom = Environment.TickCount64 + at * 1000L;
            _dropUntil = _dropFrom + dur * 1000L;
            Log.Always($"[drop] the link will go dead {at}s from now for {dur}s");
        }
    }

    readonly IPEndPoint _mapServer;

    // Mirrors the server's initBlowfish(): md5 of the 20-byte session key, then zero-truncate
    // the hash at its first zero byte, then key-schedule. (map_session.cpp initBlowfish)
    FfxiBlowfish BuildBlowfish()
    {
        var h = MD5.HashData(_sessionKey.AsSpan(0, 20));
        for (int i = 0; i < 16; i++) if (h[i] == 0) { for (int k = i; k < 16; k++) h[k] = 0; break; }
        return new FfxiBlowfish(h);
    }

    // Mirrors incrementBlowfish(): key[4] (the 5th uint32 = bytes 16-19 LE) += 2, then rebuild.
    void IncrementBlowfish()
    {
        uint k4 = BinaryPrimitives.ReadUInt32LittleEndian(_sessionKey.AsSpan(16));
        BinaryPrimitives.WriteUInt32LittleEndian(_sessionKey.AsSpan(16), k4 + 2);
        _bf = BuildBlowfish();
    }

    // ---- zone-in: SYNCHRONOUS send+receive on one thread (matches the proven M1/spike path),
    // BEFORE any background loops, to avoid a two-thread race on the socket. ----
    public bool ZoneInSync(int timeoutMs = 12000) => Handshake0x0A(timeoutMs);

    // The 0x00A double-send handshake, used for both the initial zone-in and every later
    // zone change. Sends 0x00A repeatedly (1st creates the session, a later one flushes char
    // data) until 0x00A comes back (InZone), then queues the 0x00C gameok. Runs on whichever
    // thread owns the socket reads at the time (initial: main; re-zone: the recv loop).
    bool Handshake0x0A(int timeoutMs)
    {
        _udp.ReceiveTimeout = 350;
        // 64 KB to match RecvLoop: this is the ONLY receive path during login AND every zone-in re-key —
        // the "login window" where the event (0x032) burst arrives. At 8192 a large zone-in/cutscene
        // datagram threw MessageSize, was swallowed as a timeout below, and vanished (no md5/decompress/
        // socket-error trace) — the root of the 0x032 reception gap. (Was left behind when RecvLoop hardened.)
        var buf = new byte[65536];
        ushort seq = 0;
        int sockErrs = 0;
        State.InZone = false;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs && !State.InZone)
        {
            seq++;
            var login = BuildLogin0x0A(seq);
            try
            {
                // The send belongs inside the retry, not ahead of it. One transient send failure used to
                // abort the whole enter-world even though this loop exists to retry: on a route that flaps
                // (a Tailscale-advertised subnet, in the case that found this) macOS returns
                // NetworkUnreachable on a single datagram and is fine on the next one a moment later.
                _udp.Send(login);                                        // first creates session; later one flushes
                if (Dbg && seq <= 6) Log.Info($"    [zonein] sent 0x00A seq {seq} to {_mapServer}");
                int n = _udp.Receive(buf);                               // inline receive between sends
                // NEVER swallow a handshake-window dispatch failure (was Dbg-gated): this window is the zone-in
                // burst — exactly where event starts (0x032) ride — and a silent drop reads as "the server never
                // sent it" (the recv-gap ghost that strands chars in status=4 with no parsed id).
                if (n > PH + 16) { try { HandleInbound(buf[..n]); } catch (Exception ex) { Log.Always($"[zonein-dispatch-err] {n}B datagram DROPPED mid-dispatch: {ex.Message} (possible lost event burst)"); } }
            }
            catch (SocketException sx)
            {
                if (sx.SocketErrorCode != SocketError.TimedOut)
                {
                    sockErrs++;
                    Log.Always($"[zonein-sockerr] {sx.SocketErrorCode} — handshake datagram DROPPED (a lost event burst reads as a reception gap)");
                }
            }
        }
        if (!State.InZone && sockErrs > 0)
            Log.Always($"[zonein] gave up after {seq} attempts with {sockErrs} socket error(s). The route to {_mapServer} is failing, not the handshake");
        _clientId = (ushort)(seq + 1);
        if (State.InZone) { _everZoned = true; Enqueue(BuildGameOk()); Enqueue(BuildZoneTransition()); }
        return State.InZone;
    }

    bool _everZoned;   // a session existed server-side at some point -> Stop() must run the full logout

    volatile bool _pendingZoneChange;   // set when a 0x0B ZONECHANGE is seen in the recv loop
    volatile bool _zoning;              // true while re-handshaking (pauses the send loop)
    int _gameOkCycles;                  // gameok resend counter; reset each zone-in
    bool _statusRequested;              // sent the 0x061 status request yet (this zone)?

    // c2s 0x061 GP_CLI_COMMAND_CLISTATUS: hdr(4) unknown00@4 padding@5. 8 bytes = 2 words. The server
    // replies via SendLocalPlayerPackets -> CLISTATUS2 0x062 (SKILLS), recasts, merits. Without this
    // request the bot never receives its skill levels.
    static byte[] BuildStatusRequest()
    {
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x061);
        return p; // unknown00 = 0
    }

    // Server sent 0x0B ZONECHANGE: it has already incremented its blowfish key (after encrypting
    // that packet), so we do the same, drop stale entities, and re-run the 0x00A handshake on the
    // new key. Same UDP socket/endpoint (single-process map server). Runs on the recv thread.
    void DoZoneChange()
    {
        _pendingZoneChange = false;
        _zoning = true;
        Log.Always("[zone] server requested zone change -> re-key + re-zone");
        ushort prevZone = State.ZoneId;
        State.InZone = false;
        State.Entities.Clear();
        _gameOkCycles = 0;                 // re-arm gameok resends for the new zone
        _statusRequested = false;          // re-request skills/status after the new zone-in
        IncrementBlowfish();   // ONCE — matches the server's single key-increment on the zone change (do NOT re-increment per retry)
        // CRITICAL PATH, now with RETRY: a single missed 0x00A used to leave the bot silently broken (thinks it
        // zoned but didn't). Retry the handshake on the same key before giving up.
        bool ok = false;
        for (int attempt = 1; attempt <= 3 && !ok; attempt++)
        {
            ok = Handshake0x0A(12000);
            if (!ok) Log.Always($"[zone] re-zone attempt {attempt}/3 — no 0x00A reply, retrying");
        }
        _udp.ReceiveTimeout = 1000;
        _zoning = false;
        if (ok) { Log.Always($"[zone] {prevZone} -> {State.ZoneId}"); ZoneChanged?.Invoke(State.ZoneId); }
        else Log.Always("[zone] re-zone FAILED after 3 attempts — connection likely dead; log will go stale for the babysitter to relaunch");
    }

    // 0x00C gameok: 12 bytes = hdr(4) + ClientState@4(u32,=0) + DebugClientFlg@8(u32,=0).
    // validate() requires ClientState==0 && DebugClientFlg==0, so the body fields are required.
    // Triggers the server to send the full char stream (JOB_INFO 0x01b, CLISTATUS 0x061, sync 0x067...).
    // 0x011 GP_CLI_COMMAND_ZONE_TRANSITION: the client saying it has arrived, sent once per zone-in as retail
    // does. Two unknown bytes: the server's validator wants 2 then 0 (it logged "unknown00 not 2" when both
    // were zero). LandSandBoat takes no action on it (retail answers with Kupowers
    // messages), but an addon watching outgoing packets sees the same sequence the retail client sends.
    // 0x00D netend, the matching "leaving" packet, is not sent: after a 0x00B the next datagram the server
    // reads is the new zone's 0x00A on the incremented key, and the server ignores 0x00D anyway.
    static byte[] BuildZoneTransition()
    {
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x011);
        p[4] = 2;
        return p;
    }

    static byte[] BuildGameOk()
    {
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x00C);
        return p; // ClientState + DebugClientFlg already zero
    }

    byte[] BuildLogin0x0A(ushort seq)
    {
        var d = new byte[136];
        BinaryPrimitives.WriteUInt16LittleEndian(d, seq);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(PH), 0x000A);
        d[PH + 1] = 0x2E;
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(PH + 2), seq);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(PH + 0x0C), _charId);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(PH + 0x58), 2);
        int sum = 0; for (int i = PH + 8; i < PH + 92; i++) sum += d[i];
        d[PH + 4] = (byte)(sum & 0xFF);
        MD5.HashData(d.AsSpan(PH, d.Length - PH - 16)).CopyTo(d, d.Length - 16);
        return d;
    }

    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    public void Start()
    {
        _running = true;
        new Thread(RecvLoop) { IsBackground = true, Name = "xi-recv" }.Start();
        new Thread(SendLoop) { IsBackground = true, Name = "xi-send" }.Start();
    }

    int _stopping;

    public void Stop()
    {
        if (System.Threading.Interlocked.Exchange(ref _stopping, 1) == 1) return;
        // Clean logout: send 0x0E7 reqlogout (Mode=LogoutOn, Kind=Logout). The server applies a
        // LEAVEGAME effect then runs the full logout (shuttingDown=1, char save) and only then is
        // accounts_sessions DELETEd. The whole procedure takes ~30s; if we disconnect early the row
        // falls to the slow MAX_TIME_LASTUPDATE d/c timeout instead -> ORPHANED session -> the next
        // login fails 0xA2 on the unique-accid constraint. So hold the connection (SendLoop keeps the
        // 0x015 keepalive flowing, so we're not flagged link-dead) for the full logout. It's ~30s of
        // in-game logout time which works out to ~40s real before the session is safely cleared
        // (user-confirmed from watching it in-game), so hold 40s.
        // InZone can be MOMENTARILY false mid-rezone (mog house 241->241, zone line) while the session is
        // very much alive server-side — skipping the logout then exits in milliseconds and ORPHANS the row
        // (the exact "instant stop, no 30s logout + 10s db clear" failure). If we were EVER zoned, the
        // session exists: wait briefly for the re-zone handshake to restore InZone, then do the full logout.
        if (!State.InZone && _everZoned)
            for (int t = 0; t < 15000 && !State.InZone; t += 500) Thread.Sleep(500);
        if (State.InZone)
        {
            Enqueue(BuildReqLogout());
            Log.Always("[logout] sent 0x0E7 — holding session 40s for the server's logout timer + db clear");
            Thread.Sleep(40000);
        }
        else if (_everZoned)
            Log.Always("[logout] WARNING: session was live but InZone never returned (dead re-zone?) — exiting without 0x0E7; the server row will orphan to the d/c timeout");
        _running = false;
    }

    static byte[] BuildReqLogout()
    {
        // 0x0E7: hdr(4) Mode@4 Kind@6 -> 8B = 2 words. Mode=LogoutOn(1), Kind=Logout(1).
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0E7);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), 0x01);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(6), 0x01);
        return p;
    }

    // ---- inbound: decrypt -> decompress -> split -> dispatch ----
    void RecvLoop()
    {
        _udp.ReceiveTimeout = 1000;
        // 64 KB read buffer: an inbound datagram larger than this makes Socket.Receive throw MessageSize and
        // (below) the whole frame was silently dropped — an event (0x032) riding a large zone-in/cutscene
        // datagram vanished with NO md5-fail and NO decompress-trunc, exactly the observed signature.
        var buf = new byte[65536];
        while (_running)
        {
            State.NowMs = _clock.ElapsedMilliseconds; // runtime clock for entity aging / repath timing
            int n;
            try { n = _udp.Receive(buf); }
            catch (SocketException sx) { if (sx.SocketErrorCode != SocketError.TimedOut) Log.Always($"[recv-sockerr] {sx.SocketErrorCode} — datagram DROPPED (a lost event frame reads as a reception gap)"); continue; }
            if (Dbg) Log.Info($"    [recv] {n}B head={Convert.ToHexString(buf.AsSpan(0, Math.Min(8, n)))}");
            if (n <= PH + 16) continue;
            if (DropActive()) continue;
            var pkt = buf[..n];
            try { HandleInbound(pkt); } catch (Exception ex) { if (Dbg) Log.Info($"    [recv-err] {ex.Message}"); }
            if (_pendingZoneChange) DoZoneChange();   // re-key + re-zone on this same thread
        }
    }

    void HandleInbound(byte[] pkt)
    {
        State.LastInboundMs = Environment.TickCount64;   // server liveness (watchdog: silence = crash/restart)
        // server packet id from header[0:2] — echoed back as our ack (offset 2 outbound). ACK-AFTER-VALIDATE:
        // we must NOT advance the ack until the datagram passes md5, or a corrupt datagram gets acked and its
        // content is lost (the server, single-in-flight lockstep, thinks it was delivered and moves on). On an
        // md5-fail we return WITHOUT advancing, so the server resends it. No contiguity check (that would stall
        // on the legit zone-in sequence reset, e.g. 176->1) — we simply follow the last VALIDATED sid.
        ushort sid = BinaryPrimitives.ReadUInt16LittleEndian(pkt);

        _bf.DecipherBuffer(pkt, PH);
        var bodyMd5 = MD5.HashData(pkt.AsSpan(PH, pkt.Length - PH - 16));
        if (!bodyMd5.AsSpan().SequenceEqual(pkt.AsSpan(pkt.Length - 16))) { Log.Always($"    [md5-fail] sid={sid} len={pkt.Length} — datagram DROPPED, ack held so the server RESENDS it"); return; }
        if (sid != 0) _serverId = sid;   // validated -> safe to ack
        if (Dbg) Log.Info($"    [decrypted-ok] sid={sid} len={pkt.Length}");
        uint bits = BinaryPrimitives.ReadUInt32LittleEndian(pkt.AsSpan(pkt.Length - 20));
        var dec = _dec.Decompress(pkt.AsSpan(PH), bits);
        // The server sends one datagram per datagram it receives, filled to about 2,500 bytes before
        // compression (kMaxBufferSize in its map_constants.h). A full one means more is queued behind it, so
        // the drain rate is our send rate: at the 400 ms cadence the zone-in burst took 23 s to come through,
        // and an NPC's event started 5 s after talking to it because it was queued behind that burst.
        if (dec.Length >= 2000) _sendSoon.Set();

        int off = 0;
        var ids = new List<string>();   // sub-packet boundary trace for the Dbg-gated [in sid=] line below
        while (off + 4 <= dec.Length)
        {
            ushort hdr = BinaryPrimitives.ReadUInt16LittleEndian(dec.AsSpan(off));
            var (id, words) = SubPacket.Parse(hdr);
            if (words == 0)
            {
                if (Dbg && dec.Length - off > 8) Log.Info($"      [split-stop words=0 @{off}/{dec.Length} tailrem={dec.Length - off}]");
                break;
            }
            int len = words * 4;
            if (off + len > dec.Length)
            {
                // id==0 here is the BENIGN 4-byte end-of-frame trailer (00 80 00 00 = hdr 0x8000) — expected
                // padding. A NON-zero id overrunning is a genuine framing desync (Dbg-gated one-liner).
                if (Dbg && id != 0) Log.Info($"      [split-stop overrun @{off} id=0x{id:x3} len={len} rem={dec.Length - off}]");
                break;
            }
            // 0x0B GP_SERV_COMMAND_LOGOUT: LogoutState@body0 == 2 (ZONECHANGE) -> re-zone after this packet.
            if (id == 0x00B && off + 5 <= dec.Length && dec[off + 4] == 2) _pendingZoneChange = true;
            ids.Add($"@{off}:0x{id:x3}.{words}w");
            // Addon incoming-packet hooks: observe / rewrite / block before the client parses it.
            if (PacketHooks.HasIncoming)
            {
                var bytes = dec.AsSpan(off, len).ToArray();
                var outp = PacketHooks.RunIncoming(id, bytes);
                if (outp is null) { off += len; continue; }        // blocked: skip parsing
                PacketParsers.Dispatch(id, outp.AsSpan(0, System.Math.Min(outp.Length, len)), State);
            }
            else PacketParsers.Dispatch(id, dec.AsSpan(off, len), State);
            off += len;
        }
        if (Dbg && ids.Count > 0) Log.Info($"      [in sid={sid} {dec.Length}B] {string.Join(",", ids)}");
    }

    // ---- outbound: drain queue -> frame -> compress -> size -> md5 -> encrypt ----
    void SendLoop()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (_running)
        {
            // ~client cadence, or sooner (never closer than 100 ms) while the server has a backlog for us.
            Thread.Sleep(100);
            _sendSoon.WaitOne(300);
            if (!State.InZone || _zoning) continue; // don't send while unzoned or mid re-zone handshake
            // Resend 0x00C gameok for the first few in-zone cycles to beat startup ack-instability
            // (the server only flushes the queued char data once our ack is in sync). Reset on each zone.
            // Counted in 400 ms cadence steps, not loop passes, so an early backlog send does not use them up.
            long nowMs = sw.ElapsedMilliseconds;
            if (nowMs - _lastCadenceMs >= 400)
            {
                _lastCadenceMs = nowMs;
                if (++_gameOkCycles <= 4) Enqueue(BuildGameOk());
                // Once the char stream has flushed, request local-player status to get SKILLS (0x062) etc.
                if (_gameOkCycles == 3 && !_statusRequested) { _statusRequested = true; Enqueue(BuildStatusRequest()); }
            }
            SendQueued((uint)sw.ElapsedMilliseconds);
        }
    }

    public void Enqueue(byte[] subPacket)
    {
        // Addon outgoing-packet hooks: observe / rewrite / block before the packet is queued for sending.
        if (PacketHooks.HasOutgoing && subPacket.Length >= 2)
        {
            var (id, _) = SubPacket.Parse(BinaryPrimitives.ReadUInt16LittleEndian(subPacket.AsSpan(0)));
            var outp = PacketHooks.RunOutgoing(id, subPacket);
            if (outp is null) return; // blocked: never queued
            subPacket = outp;
        }
        lock (_sendLock) _outQueue.Add(subPacket);
    }

    // Add several sub-packets under one lock so SendQueued can't drain the queue between them — they
    // land in the same frame, consecutively (after the leading 0x015). Lets ordered pairs like the
    // 0x084->0x085 vendor-sell satisfy the server's PacketGuard "arriving in correct order" check.
    public void EnqueueAtomic(params byte[][] subPackets)
    {
        lock (_sendLock) foreach (var sp in subPackets) _outQueue.Add(sp);
    }

    void SendQueued(uint timeNow)
    {
        List<byte[]> batch;
        lock (_sendLock)
        {
            batch = new List<byte[]>(_outQueue);
            _outQueue.Clear();
        }
        // always include a position/keepalive 0x015 so the session never times out
        batch.Insert(0, BuildPos());

        // assemble sub-packets into a body, stamping each with our sequence at [2:4]
        var body = new List<byte>();
        foreach (var sp in batch)
        {
            _clientId++;
            BinaryPrimitives.WriteUInt16LittleEndian(sp.AsSpan(2), _clientId);
            body.AddRange(sp);
        }
        var bodyArr = body.ToArray();
        if (Dbg)
        {
            var ids = new List<string>();
            int o = 0; while (o + 4 <= bodyArr.Length) { ushort h = BinaryPrimitives.ReadUInt16LittleEndian(bodyArr.AsSpan(o)); var (sid2, wd) = SubPacket.Parse(h); if (wd == 0) break; ids.Add($"0x{sid2:x3}"); o += wd * 4; }
            Log.Info($"    [send] subs=[{string.Join(",", ids)}] clientId={_clientId} ack={_serverId}");
        }

        // out buffer: [28 header][compressed + 4B size][16B md5]
        var comp = new byte[bodyArr.Length * 2 + 32];
        int bits = _comp.Compress(bodyArr, comp);
        // Server's byte length = zlib_compressed_size(bits) = (bits+7)/8 — the out[0]=1
        // header byte is already INCLUDED in this count (do NOT add +1, or the size field,
        // md5, and cipher boundaries shift by one and the server silently drops the packet).
        int compBytes = (bits + 7) / 8;
        int sizeFieldPos = compBytes;
        var outPkt = new byte[PH + compBytes + 4 + 16];
        Array.Copy(comp, 0, outPkt, PH, compBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(outPkt.AsSpan(PH + sizeFieldPos), (uint)bits);
        // header
        BinaryPrimitives.WriteUInt16LittleEndian(outPkt.AsSpan(0), _clientId);
        BinaryPrimitives.WriteUInt16LittleEndian(outPkt.AsSpan(2), _serverId);
        BinaryPrimitives.WriteUInt32LittleEndian(outPkt.AsSpan(8), timeNow);
        // md5 over [compressed + size], then encipher payload region
        int payloadLen = compBytes + 4;
        MD5.HashData(outPkt.AsSpan(PH, payloadLen)).CopyTo(outPkt, PH + payloadLen);
        int cypher = ((payloadLen + 16) / 4) & ~1;
        _bf.EncipherBuffer(outPkt, PH, cypher * 4);
        if (DropActive()) return;
        try { _udp.Send(outPkt); } catch { }
    }

    byte[] BuildPos()
    {
        // 0x015 GP_CLI_COMMAND_POS. Server expects PacketSize[0x015]=0x10 → SmallPD_Size=16 →
        // 8 words = 32 bytes (NOT 28; the server validates the exact size or rejects "Bad packet size").
        // CRITICAL field order (0x015_pos.cpp process: newY=z@8, newZ=y@12, "Not a typo"):
        // the server reads the VERTICAL (loc.p.y) from @8 and horizontal-z (loc.p.z) from @12.
        // So @8 must carry our vertical (State.Y) and @12 our horizontal (State.Z). Swapping these
        // put the bot's height = its Z coord -> hundreds of yalms in the air (clipping walls).
        var p = new byte[32];
        SubPacket.WriteHeader(p, 0x015);
        BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(4), State.X);   // -> loc.p.x
        BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(8), State.Y);   // -> loc.p.y (VERTICAL)
        BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(12), State.Z);  // -> loc.p.z (horizontal)
        p[20] = (byte)State.Rotation;                       // dir
        // facetarget@22 is our target's index (the server's m_TargID, its idea of what we have targeted), with
        // TargetMode (bit 0 of the flags) set while there is one. Left at 0, the server never knew our target:
        // GM commands that act on it answered "You must either provide a mobID or target a mob."
        ushort targetIndex = 0;
        try { if (State.CurrentTargetId != 0 && State.Entities.TryGetValue(State.CurrentTargetId, out var te)) targetIndex = te.Index; }
        catch (InvalidOperationException) { }   // the entity table is written from the receive path; skip this beat
        p[21] = (byte)((State.Moving ? 0x06 : 0x04) | (targetIndex != 0 ? 0x01 : 0x00)); // GroundMode + RunMode when moving + TargetMode
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(22), targetIndex);
        return p;
    }

}
