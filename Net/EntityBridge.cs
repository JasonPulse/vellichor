using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using XiHeadless.Net;
using XiHeadless.Game;

namespace Vellichor.Net;

/// <summary>
/// Live server bridge over the shared XiProtocol stack, split into UI-drivable steps:
///   1. <see cref="LoginAndListAsync"/> — TLS login + lobby, then list the account's characters.
///   2. <see cref="EnterWorldAsync"/> — select ONE existing character and zone in; the packet loop
///      then keeps <see cref="State"/> (WorldState) tracking live entities for the renderer.
/// <see cref="ConnectAsync"/> chains both for the headless/env-var path (auto-picks the char).
///
/// SAFETY (XiHeadless/ACCOUNTS.md + CLAUDE.md): only ever selects EXISTING characters (GetCharacters
/// returns named slots; there is NO create path here). <see cref="Shutdown"/> sends 0x0E7 and holds
/// ~40s for a clean logout — always call it before exit, then wait before reconnecting. A FAILED
/// zone-in leaves a non-clean session (needs ~5 min to clear), so EnterWorld defaults to ONE attempt.
/// </summary>
public sealed class EntityBridge
{
    private XiClient? _client;
    private MapConnection? _conn;
    private string _resDir = "";

    public WorldState? State => _conn?.State;
    public string Status { get; private set; } = "idle";
    public bool InWorld => _conn is not null;
    public IReadOnlyList<XiClient.CharSlot> Characters { get; private set; } = Array.Empty<XiClient.CharSlot>();

    /// Step 1 — TLS login + lobby handshake, then read the account's character list into
    /// <see cref="Characters"/>. Returns false (with a reason in <see cref="Status"/>) on any
    /// failure or an account with no characters.
    public async Task<bool> LoginAndListAsync(string host, string clientVer, string account, string password, string resDir)
    {
        try
        {
            _resDir = resDir;
            Status = "logging in (TLS)…";
            _client = new XiClient(host, clientVer);
            await _client.LoginAsync(account, password);
            Status = "lobby handshake…";
            _client.LobbyDataConnect();
            _client.LobbyView_0x26();
            _client.LobbyView_0x1F();
            Status = "fetching characters…";
            Characters = _client.GetCharacters();
            if (Characters.Count == 0)
            {
                Status = $"account '{account}' has no characters (this client never creates one)";
                return false;
            }
            Status = $"{Characters.Count} character(s) on '{account}'";
            // Log every slot. Finding which character on an account is the geared one is otherwise a matter
            // of logging in as each in turn, and each failed guess costs a session-clear wait.
            foreach (var c in Characters)
                Godot.GD.Print($"[chars] 0x{c.Id:X8} '{c.Name}' job {c.MainJob}/{c.SubJob} lv{c.MainLevel} zone {c.Zone}");
            return true;
        }
        catch (Exception ex)
        {
            Status = $"login failed: {ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }

    /// Step 2 — select an EXISTING character and zone in. On success the receive loop runs and
    /// <see cref="State"/> tracks live entities. attempts &gt; 1 re-tries the whole handoff after a
    /// wait (only safe for a transient map restart — a stuck session needs ~5 min, so default 1).
    public async Task<bool> EnterWorldAsync(XiClient.CharSlot ch, int attempts = 1, int retryDelayMs = 75_000)
    {
        if (_client is null) { Status = "not logged in"; return false; }
        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                _client.SelectCharacter(ch.Id, ch.Name);
                _client.RequestZoneServer(); // 0xA2 — throws on a stale/duplicate session
                // Log the map endpoint the lobby handed back. A server that advertises an address only
                // reachable on its own LAN fails here with "Network is unreachable", and without this line
                // that is indistinguishable from a client bug.
                Godot.GD.Print($"[live] lobby says map server is {_client.MapServer}");
                _conn = new MapConnection(_client.MapServer, _client.CharId, new byte[20], _resDir);
                _conn.State.MyName = _client.CharName;
                Status = $"zoning in as '{ch.Name}'…";
                if (_conn.ZoneInSync()) // map-server 0x0A handshake
                {
                    _conn.Start(); // receive loop -> populates WorldState
                    Status = $"IN ZONE {_conn.State.ZoneId} as '{ch.Name}'";
                    return true;
                }
                Status = $"map zone-in not received for '{ch.Name}' — server didn't answer";
            }
            catch (Exception ex)
            {
                Status = $"enter world failed: {ex.GetType().Name}: {ex.Message}";
            }
            if (attempt < attempts)
            {
                Status += $" (attempt {attempt}/{attempts}, waiting {retryDelayMs / 1000}s)";
                try { _conn?.Stop(); } catch { }
                _conn = null;
                await Task.Delay(retryDelayMs);
            }
        }
        return false;
    }

    /// Headless/env-var path: login, auto-pick the highest-id existing character, enter world.
    public async Task ConnectAsync(string host, string clientVer, string account, string password, string resDir, int attempts = 1)
    {
        if (!await LoginAndListAsync(host, clientVer, account, password, resDir)) return;
        var best = Characters[0];
        foreach (var c in Characters) if (c.Id >= best.Id) best = c; // mirror TrySelectBest
        RememberSession(host, clientVer, account, password, best);
        await EnterWorldAsync(best, attempts);
    }

    /// Send a chat message on a channel (0=say, 1=shout, 4=party). 0x0B5 GP_CLI_COMMAND_MESSAGE:
    /// hdr(4) + type@4 + text@6 (null-terminated, word-padded). Uses the shared SubPacket + the map
    /// connection's Enqueue. {Phrase} spans are encoded as real auto-translate tokens on the way out.
    public void SendChat(byte mode, string msg)
    {
        if (_conn is null || string.IsNullOrWhiteSpace(msg)) return;
        // {Phrase} spans become real auto-translate tokens so a client in another language renders them in
        // its own; anything not in the table stays literal text.
        var text = AutoTranslate.Encode(msg);
        var p = new byte[(6 + text.Length + 1 + 3) & ~3];
        SubPacket.WriteHeader(p, 0x0B5);
        p[4] = mode;
        text.CopyTo(p, 6);
        _conn.Enqueue(p);
        // The server does not send our own line back; retail prints it locally in the "own" mode.
        _conn.State.AddChat(ChatModes.FromChannel(mode, own: true), _conn.State.MyName ?? "", msg, _conn.State.NowMs);
    }

    /// Send a tell to a named player (0x0B6 GP_CLI_COMMAND_CHAT_NAME): hdr(4) unknown00@4 (must be 3, the
    /// tell kind), unknown01@5 (must be 0), sName[15]@6, Mes[128]@21 (null-terminated). Plain ASCII (no
    /// auto-translate tokens). With byte 4 left 0 the server dropped the tell ("unknown00 not 3").
    public void SendTell(string name, string msg)
    {
        if (_conn is null || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(msg)) return;
        var nm = System.Text.Encoding.ASCII.GetBytes(name);
        var text = System.Text.Encoding.ASCII.GetBytes(msg);
        var p = new byte[(21 + text.Length + 1 + 3) & ~3];
        SubPacket.WriteHeader(p, 0x0B6);
        p[4] = 3;
        System.Array.Copy(nm, 0, p, 6, System.Math.Min(nm.Length, 15));
        text.CopyTo(p, 21);
        _conn.Enqueue(p);
        // Retail shows a sent tell as ">>Name : message" (ChatModes.Format).
        _conn.State.AddChat(ChatModes.OwnTell, name, msg, _conn.State.NowMs);
    }

    // Action categories for the 0x01A action packet (server resolves the target by its ActIndex).
    public const ushort ActTalk = 0x00, ActEngage = 0x02, ActCastMagic = 0x03, ActDisengage = 0x04, ActWeaponskill = 0x07, ActJobAbility = 0x09, ActShoot = 0x10;
    /// Chocobo digging (needs a chocobo mount and Gysahl Greens) and "ready": the server re-sends the spawns
    /// of every NPC and monster around us (0x01a_action.cpp SendResRdy, requestedInfoSync).
    public const ushort ActChocoboDig = 0x11, ActResRdy = 0x14;

    /// Dig with the chocobo we are riding.
    public void ChocoboDig() { if (_conn?.State is { } s) SendAction(ActChocoboDig, s.MyId, s.MyIndex); }

    /// Ask for every NPC and monster spawn around us again (after a zone load, or when entities went missing).
    public void ReadyForEntities() { if (_conn?.State is { } s) SendAction(ActResRdy, s.MyId, s.MyIndex); }

    /// Interact with / talk to an NPC (0x01A category Talk). The server replies with an event (0x032) which
    /// sets WorldState.EventActive; call EndEvent to release it.
    public void TalkTo(uint npcId, ushort npcIndex) => SendAction(ActTalk, npcId, npcIndex);


    /// End / release the current NPC event or cutscene (0x05B GP_CLI_COMMAND_EVENTEND):
    /// hdr(4) UniqueNo@4 EndPara@8 ActIndex@12 Mode@14 EventNum@16 EventPara@18.
    ///
    /// Which field carries the event id matters, and it is NOT the one named EventNum. The server validates
    /// with isInEvent(PChar, EventPara) and then reads the event id straight out of EventPara; EventNum is
    /// the ZONE id, which is how the server itself fills the pair in when it sends 0x032 and 0x034. This
    /// used to write the id into EventNum and leave EventPara zero, so every escape failed validation with
    /// an event id mismatch and left the character stuck in the event with no movement and no menus. The
    /// placement here matches XiHeadless/Capabilities/Events.cs, which is live-proven: the map server's
    /// rejection message ("Event ID mismatch 30000 != 368") is quoted in Game/NewCharCutscene.cs. EventNum
    /// is left zero for the same reason, since that is the shape the server has actually accepted.
    ///
    /// Mode 0 ends the event. Mode 1 is the mid-event update that answers an option-select menu, and
    /// endPara is the chosen option; the server passes it to OnEventUpdate.
    public void EndEvent(uint npcId, ushort npcIndex, ushort eventId, ushort mode = 0, uint endPara = 0)
    {
        if (_conn is null) return;
        _conn.Enqueue(BuildEventEnd(npcId, npcIndex, eventId, mode, endPara));
    }

    /// An event's mid-event update carrying a position (0x05C GP_CLI_COMMAND_EVENTENDXZY): the server runs
    /// onEventUpdate and, when the script says so, puts the player there. Layout from the server's struct:
    /// x@4, y@8, z@12 (floats, y vertical), UniqueNo@16, EndPara@20, EventNum@24, EventPara@26 (the event
    /// id, as in 0x05B), ActIndex@28, Mode@30, dir@31.
    public void EventUpdateAt(uint npcId, ushort npcIndex, ushort eventId, uint endPara, float x, float y, float z, sbyte dir)
    {
        if (_conn is null) return;
        var p = new byte[32];
        SubPacket.WriteHeader(p, 0x05C);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(4), x);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(8), y);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(12), z);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(16), npcId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(20), endPara);
        // EventNum is the zone, as in 0x05B; EventPara the event id. Mode must be 1 (the server's validator
        // drops anything else with "Mode not 1", which left the event hanging until logout).
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(24), _conn.State.ZoneId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(26), eventId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(28), npcIndex);
        p[30] = 1;
        p[31] = unchecked((byte)dir);
        _conn.Enqueue(p);
    }

    /// Text the player typed for an event (0x060 GP_CLI_COMMAND_PASSWARDS): UniqueNo@4, ActIndex@8, then 16
    /// bytes of text @12. The server hands it to the script's onEventUpdate as a string.
    public void EventText(uint npcId, ushort npcIndex, string text)
    {
        if (_conn is null) return;
        var p = new byte[28];
        SubPacket.WriteHeader(p, 0x060);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), npcId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), npcIndex);
        var bytes = System.Text.Encoding.ASCII.GetBytes(text);
        System.Array.Copy(bytes, 0, p, 12, System.Math.Min(bytes.Length, 15));
        _conn.Enqueue(p);
    }

    /// Set or remove one Blue Magic spell (0x102 GP_CLI_COMMAND_EXTENDED_JOB, blu_data_t): SpellId@4 is the
    /// spell to add (id minus 512) or 0 to remove, JobIndex@8 = 16, SupportJobFlg@9, then Spells[20]@12 with
    /// only the slot in question non-zero, holding the spell being added or removed (0x102_extended_job.cpp).
    public void SetBluSpell(int slot, byte spell, bool add, bool asSupportJob)
    {
        if (_conn is null || slot is < 0 or > 19 || spell == 0) return;
        var p = new byte[164];
        SubPacket.WriteHeader(p, 0x102);
        p[4] = add ? spell : (byte)0;
        p[8] = 16;
        p[9] = asSupportJob ? (byte)1 : (byte)0;
        p[12 + slot] = spell;
        _conn.Enqueue(p);
    }

    /// Change the automaton (0x102 EXTENDED_JOB, pup_data_t): ItemId@4 non-zero to set (0 removes), JobIndex@8
    /// = 18, SupportJobFlg@9, Slots[14]@12 with only the slot in question non-zero: 0 the head, 1 the frame,
    /// 2..13 the attachments (0x102_extended_job.cpp). The part id goes in both ItemId and the slot.
    public void SetAutomatonPart(int slot, byte part, bool add, bool asSupportJob)
    {
        if (_conn is null || slot is < 0 or > 13 || part == 0) return;
        var p = new byte[164];
        SubPacket.WriteHeader(p, 0x102);
        p[4] = add ? part : (byte)0;
        p[8] = 18;
        p[9] = asSupportJob ? (byte)1 : (byte)0;
        p[12 + slot] = part;
        _conn.Enqueue(p);
    }

    /// Ask for the Unity standings (0x116 GP_CLI_COMMAND_UNITY_MENU, Kind u32@4: 0 or 1). The server answers
    /// with 0x110 and the 0x063 type 7 totals.
    public void RequestUnityMenu(uint kind = 0)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x116);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), kind);
        _conn.Enqueue(p);
    }

    /// Join or leave Unity chat (0x118 GP_CLI_COMMAND_UNITY_TOGGLE, Mode@4: 1 active, 0 inactive).
    public void UnityChat(bool active)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x118);
        p[4] = active ? (byte)1 : (byte)0;
        _conn.Enqueue(p);
    }

    /// Change a party, alliance or linkshell role (0x077 GP_CLI_COMMAND_GROUP_CHANGE2): sName[16]@4, Kind@20
    /// (0 party, 1 linkshell 1, 2 linkshell 2, 5 alliance), ChangeKind@21 (0 party leader, 1 alliance leader,
    /// 2 pearl to sack, 3 sack to pearl, 4 quartermaster, 5 lottery, 6 level sync on, 7 level sync off).
    /// The server checks we lead the party or alliance, or hold the linkshell rank (0x077_group_change2.cpp).
    public void GroupChange(string name, byte kind, byte changeKind)
    {
        if (_conn is null) return;
        var p = new byte[24];
        SubPacket.WriteHeader(p, 0x077);
        var nm = System.Text.Encoding.ASCII.GetBytes(name ?? "");
        System.Array.Copy(nm, 0, p, 4, System.Math.Min(nm.Length, 15));
        p[20] = kind;
        p[21] = changeKind;
        _conn.Enqueue(p);
    }

    /// /vol (0x01E GP_CLI_COMMAND_GM): the text, up to 115 bytes, padded to whole words; the server hands it
    /// to the onPlayerVolunteer hook (0x01e_gm.cpp), which takes its length from the packet size.
    public void Volunteer(string text)
    {
        if (_conn is null) return;
        var bytes = System.Text.Encoding.ASCII.GetBytes(text ?? "");
        int n = System.Math.Min(bytes.Length, 114);
        var p = new byte[(4 + n + 1 + 3) & ~3];
        SubPacket.WriteHeader(p, 0x01E);
        System.Array.Copy(bytes, 0, p, 4, n);
        _conn.Enqueue(p);
    }

    /// Ask the server to resend an entity we hold no proper data for (0x016 GP_CLI_COMMAND_CHARREQ, ActIndex
    /// u16@4): it answers with a full spawn update for that player, NPC or monster.
    public void RequestEntity(ushort actIndex)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x016);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), actIndex);
        _conn.Enqueue(p);
    }

    /// The 0x05B bytes, split out so the field placement can be checked offline against the server's layout
    /// without a live session.
    public static byte[] BuildEventEnd(uint npcId, ushort npcIndex, ushort eventId,
                                       ushort mode = 0, uint endPara = 0)
    {
        var p = new byte[20];
        SubPacket.WriteHeader(p, 0x05B);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), npcId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), endPara);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(12), npcIndex);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(14), mode);
        // EventNum@16 stays zero: the server does not read it and that is the shape it has accepted live.
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(18), eventId);
        return p;
    }

    /// The 0x01A bytes, exposed so a self test can read the category back without a live connection.
    public static byte[] BuildActionForTest(ushort category, uint targetId, ushort targetIndex, uint param)
    {
        var p = new byte[28];
        SubPacket.WriteHeader(p, 0x01A);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), targetId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), targetIndex);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(10), category);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(12), param);
        return p;
    }

    /// Send a 0x01A action: hdr(4) UniqueNo(target)@4 ActIndex@8 category@10 param@12 (SpellId/WS/ability id).
    /// This is the client ACTING (engage/attack, WS, cast, ability) — a normal player action, not a position write.
    public void SendAction(ushort category, uint targetId, ushort targetIndex, uint param = 0)
    {
        if (_conn is null || targetId == 0) return;
        var p = new byte[28];
        SubPacket.WriteHeader(p, 0x01A);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), targetId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), targetIndex);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(10), category);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(12), param);
        _conn.Enqueue(p);
    }

    /// Start a synthesis (0x096 COMBINE_ASK). HashNo@4 is the recipe hash the client computes (0 lets the
    /// server resolve it from the materials), Crystal@6 is the crystal item id, CrystalIdx@8 its inventory
    /// slot, Items@9 the material count, then ItemNo[8]@10 (item ids) and TableNo[8]@26 (inventory slots).
    /// The server answers 0x06F with the outcome.
    public void Synthesize(ushort crystalItemId, byte crystalSlot, (ushort itemId, byte slot)[] materials)
    {
        if (_conn is null || materials.Length is 0 or > 8) return;
        var p = new byte[36];
        SubPacket.WriteHeader(p, 0x096);
        p[4] = 0;                                   // HashNo: let the server match the recipe
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(6), crystalItemId);
        p[8] = crystalSlot;
        p[9] = (byte)materials.Length;
        for (int i = 0; i < materials.Length; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(10 + i * 2), materials[i].itemId);
            p[26 + i] = materials[i].slot;
        }
        _conn.Enqueue(p);
    }

    /// Cast a fishing rod (0x01A category 0x0E, self-targeted). The server answers with 0x115 carrying the
    /// mini-game parameters, then the mini-game runs over 0x110.
    public void FishCast(uint selfId, ushort selfIndex) => SendAction(0x0E, selfId, selfIndex, 0);

    /// One step of the fishing mini-game (0x110 FISHING_2): UniqueNo@4, para@8, ActIndex@12, mode@14.
    /// Modes: 2 check hook, 3 end mini-game, 4 release, 5 potential timeout. 0x066 is the same layout for
    /// the legacy system and the server aliases the two.
    public void FishingAction(uint selfId, ushort selfIndex, sbyte mode, int para = 0, int para2 = 0)
    {
        if (_conn is null) return;
        var p = new byte[20];
        SubPacket.WriteHeader(p, 0x110);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), selfId);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(8), para);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(12), selfIndex);
        p[14] = (byte)mode;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(16), para2);
        _conn.Enqueue(p);
    }

    /// Chocobo digging (0x063 DIG): UniqueNo@4, para@8, ActIndex@12, mode@14. Mode 0 is a dig attempt.
    public void Dig(uint selfId, ushort selfIndex)
    {
        if (_conn is null) return;
        var p = new byte[16];
        SubPacket.WriteHeader(p, 0x063);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), selfId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(12), selfIndex);
        p[14] = 0;
        _conn.Enqueue(p);
    }

    // Mount / dismount on 0x01A: Mount 0x1A carries the MOUNTTYPE id in the param field (0 = chocobo),
    // Dismount 0x12 takes none. Both self-targeted; the server checks the matching key item.
    private const ushort ActMount = 0x1A, ActDismount = 0x12;

    public void Mount(uint selfId, ushort selfIndex, byte mountId) => SendAction(ActMount, selfId, selfIndex, mountId);
    public void Dismount(uint selfId, ushort selfIndex) => SendAction(ActDismount, selfId, selfIndex, 0);

    // Death menu categories on 0x01A: HomepointMenu 0x0B, RaiseMenu 0x0D, TractorMenu 0x13. The choice
    // rides the param field (0 accept, 1 reject). The server refuses all three unless we are actually dead.
    //
    // Tractor was 0x0C here, which is Assist. The server's own ACTIONID enum puts TractorMenu at 0x13, and
    // 0x0C routes to battleutils::assistTarget, so answering a Tractor would have asked the server to
    // assist whatever entity id we passed instead. Assist is a real command in its own right and is sent
    // by AssistTarget below.
    private const ushort ActHomepoint = 0x0B, ActAssist = 0x0C, ActRaise = 0x0D, ActTractor = 0x13;

    /// /assist: adopt the target of another player. The server answers with 0x058, which carries the
    /// entity they are on.
    public void AssistTarget(uint targetId, ushort targetIndex) => SendAction(ActAssist, targetId, targetIndex);

    /// Give up and return to the home point. Self-targeted; only valid while dead.
    public void Homepoint(uint selfId, ushort selfIndex) => SendAction(ActHomepoint, selfId, selfIndex, 0);

    /// Answer a Raise cast on our corpse. Accepting revives in place with weakness; rejecting clears it.
    public void RespondRaise(uint selfId, ushort selfIndex, bool accept)
        => SendAction(ActRaise, selfId, selfIndex, accept ? 0u : 1u);

    /// Answer a Tractor cast on our corpse (drags the corpse to the caster).
    public void RespondTractor(uint selfId, ushort selfIndex, bool accept)
        => SendAction(ActTractor, selfId, selfIndex, accept ? 0u : 1u);

    /// Engage (start auto-attacking) the target. AttackOff (0x04) disengages.
    public void EngageTarget(uint targetId, ushort targetIndex, bool engage = true)
        => SendAction(engage ? ActEngage : ActDisengage, targetId, targetIndex);

    /// /heal — toggle the resting stance (HP+MP regen): 0x0E8 hdr(4) mode@4 (0=toggle, 1=on, 2=off). The
    /// server refuses it while engaged. A normal player action.
    public void SendRest(uint mode = 0)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0E8);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), mode);
        _conn.Enqueue(p);
    }

    /// /check (con) the target: 0x0DD hdr(4) mobId@4 mobIndex@8 kind@12=0. The server replies with a 0x029
    /// carrying the mob's level + difficulty, which PacketParsers records into WorldState.ConMobLevel/ConDifficulty
    /// (it only captures a reply while ConTargetId is set + ConDifficulty<0, so the caller arms those first).
    /// Ask to cross a zone line: 0x05E GP_CLI_COMMAND_MAPRECT, hdr(4) RectID@4 x@8 y@12 z@16 ActIndex@20
    /// MyRoomExitBit@22 MyRoomExitMode@23, 24 bytes. The same layout XiHeadless's Capabilities/Zoning.cs
    /// sends and its Diagnostics encode check proves. The server ignores the position; it moves us to the
    /// line's destination and follows with 0x00B, which MapConnection.DoZoneChange already handles.
    /// Leaving a Mog House is the same packet with the server's fixed rect "zmrq" and the two exit bytes
    /// filled: exitMode 0 returns to the area you came in from, 1-4 pick another area of the nation (gated
    /// on the Mog House quests), 125/126 change floor, 127 the Mog Garden; exitBit names the nation.
    public void RequestZoneLine(uint rectId, float x, float y, float z, byte exitBit = 0, byte exitMode = 0)
    {
        if (_conn is null || rectId == 0) return;
        var p = new byte[24];
        SubPacket.WriteHeader(p, 0x05E);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), rectId);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(8), x);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(12), y);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(16), z);
        p[22] = exitBit; p[23] = exitMode;
        _conn.Enqueue(p);
    }

    /// The server's rect id for a Mog House exit (0x05e_maprect.cpp mogHouseZoneLine), "zmrq".
    public const uint MogHouseExitRect = 1903324538;

    public void SendCheck(uint targetId, uint targetIndex)
    {
        if (_conn is null || targetId == 0) return;
        var p = new byte[16];
        SubPacket.WriteHeader(p, 0x0DD);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), targetId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), targetIndex);
        p[12] = 0x00; // Kind = Check
        _conn.Enqueue(p);
    }

    /// Use a consumable item (0x037 GP_CLI_COMMAND_ITEM_USE): hdr(4) UniqueNo@4 (target) ItemNum@8 (item id)
    /// ActIndex@12 (target index) PropertyItemIndex@14 (inventory slot) Category@16 (container). Targets self
    /// (the common case: potions/food/ethers); finds the item's inventory location by id.
    public void UseItem(ushort itemId)
    {
        var st = State;
        if (_conn is null || st is null || itemId == 0) return;
        if (st.FindItem(itemId) is not var (container, slot)) return;
        var p = new byte[20];
        SubPacket.WriteHeader(p, 0x037);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), st.MyId);      // UniqueNo (self)
        // ItemNum@8 stays 0: the server finds the item by container and slot, and its validator drops any 0x037
        // whose ItemNum is not 0 ("ItemNum not 0", c2s/0x037_item_use.cpp). Sending the item id there made every
        // item use vanish without a word.
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(12), st.MyIndex);  // ActIndex (self)
        p[14] = slot;                                                                              // inventory slot
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(16), container);   // container
        _conn.Enqueue(p);
    }

    /// Equip an inventory item into an equipment slot. 0x050 GP_CLI_COMMAND_EQUIP:
    /// hdr(4) itemIndex@4 (inventory slot) equipSlot@5 (0=main..15=back) containerId@6. invSlot 0 = unequip.
    public void EquipItem(byte equipSlot, byte invSlot, byte container = 0)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x050);
        p[4] = invSlot; p[5] = equipSlot; p[6] = container;
        _conn.Enqueue(p);
    }

    /// Buy an item from an open NPC shop (0x083 GP_CLI_COMMAND_SHOP_BUY): hdr(4) ItemNum@4 (quantity)
    /// ShopNo@8 (ignored by the server) ShopItemIndex@10 (shop slot) PropertyItemIndex@12. The shop slot is
    /// the WorldState.Shop key from the 0x03C shop list.
    public void BuyItem(byte shopSlot, uint quantity = 1)
    {
        if (_conn is null || quantity == 0) return;
        var p = new byte[16];
        SubPacket.WriteHeader(p, 0x083);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), quantity);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), 0);       // ShopNo (server ignores)
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(10), shopSlot);
        _conn.Enqueue(p);
    }

    /// Invite the targeted player to your party (0x06E GP_CLI_COMMAND_GROUP_SOLICIT_REQ):
    /// hdr(4) UniqueNo@4 (target) ActIndex@8 (target index) Kind@10 (0=party, 5=alliance).
    public void InviteToParty(uint targetId, ushort targetIndex)
    {
        if (_conn is null || targetId == 0) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x06E);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), targetId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), targetIndex);
        p[10] = 0; // PartyKind.Party
        _conn.Enqueue(p);
    }

    /// Respond to a pending party invite (0x074 GP_CLI_COMMAND_GROUP_SOLICIT_RES): Res@4 (1=Accept, 0=Decline).
    public void RespondPartyInvite(bool accept)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x074);
        p[4] = (byte)(accept ? 1 : 0);
        _conn.Enqueue(p);
    }

    /// Leave your current party (0x06F GP_CLI_COMMAND_GROUP_LEAVE): Kind@4 (0=party, 5=alliance).
    public void LeaveParty()
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x06F);
        p[4] = 0; // PartyKind.Party
        _conn.Enqueue(p);
    }

    /// Dissolve the party (kind 0) or alliance (kind 5) you lead (0x070 GP_CLI_COMMAND_GROUP_BREAKUP): Kind@4.
    /// Disbanding a party also releases its trusts.
    public void DisbandParty(byte kind = 0)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x070);
        p[4] = kind;
        _conn.Enqueue(p);
    }

    /// Remove a member by name (0x071 GP_CLI_COMMAND_GROUP_STRIKE): UniqueNo@4 and ActIndex@8 must be zero,
    /// Kind@10 (0 party, 1 and 2 linkshells, 5 alliance), sName@12 (15 bytes). The server looks the victim
    /// up by name and only finds players, so a trust cannot be kicked this way.
    public void KickMember(string name, byte kind = 0)
    {
        if (_conn is null || string.IsNullOrWhiteSpace(name)) return;
        var p = new byte[28];
        SubPacket.WriteHeader(p, 0x071);
        p[10] = kind;
        var nm = System.Text.Encoding.ASCII.GetBytes(name.Trim());
        System.Array.Copy(nm, 0, p, 12, System.Math.Min(nm.Length, 15));
        _conn.Enqueue(p);
    }

    /// Turn one settings flag on or off (0x0DC GP_CLI_COMMAND_CONFIG): the flag's bit set in the bitfield at
    /// 4 (PlayerConfig), SetFlg@16 1 on / 2 off. The server answers with 0x0B4 holding every flag.
    public void SetConfigFlag(uint flag, bool on)
    {
        if (_conn is null) return;
        var p = new byte[20];
        SubPacket.WriteHeader(p, 0x0DC);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), flag);
        p[16] = on ? (byte)1 : (byte)2;
        _conn.Enqueue(p);
    }

    /// The languages shown on your party search entry (0x0DB CONFIG_LANGUAGE, Kind@6 = 1, Param@36 the
    /// mask: bit 0 Japanese, 1 English, 2 German, 3 French, 4 other). The server answers with 0x0B4.
    public void SetPartyLanguages(byte mask)
    {
        if (_conn is null) return;
        var p = new byte[40];
        SubPacket.WriteHeader(p, 0x0DB);
        p[6] = 1;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(36), mask);
        _conn.Enqueue(p);
    }

    /// /random (0x0A2 DICE, the typed number@4); the server rolls and tells everyone in range.
    public void RollDice(uint param) => SendU32(0x0A2, param);

    /// /sitchair (0x113 SITCHAIR): Mode@4 0 toggle / 1 on / 2 off, ChairId@8 (0 the plain chair; the others
    /// need their key item).
    public void SitChair(uint mode, uint chair)
    {
        if (_conn is null) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x113);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), mode);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), chair);
        _conn.Enqueue(p);
    }

    /// /jump (0x11D JUMP): UniqueNo@4 and ActIndex@8 must be our own; the server echoes 0x11E to all.
    public void Jump(uint myId, ushort myIndex)
    {
        if (_conn is null) return;
        var p = new byte[16];
        SubPacket.WriteHeader(p, 0x11D);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), myId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), myIndex);
        _conn.Enqueue(p);
    }

    /// /jobmasterdisp (0x11B MASTERY_DISPLAY, Mode@4 0 off / 1 on): show the job master mark.
    public void MasteryDisplay(bool on) => SendU32(0x11B, on ? 1u : 0u);

    /// Ask for the server message (0x04B FRAGMENTS): Command@4 is the chunk (1 first, 2 a continuation),
    /// Value1@6 the kind (1 server message, 2 fishing ranking), Value2@7 the language (2 English),
    /// Timestamp@8, SizeTotal@12, Offset@16, DataSize@20. The server answers 0x04D with up to 236 bytes
    /// of text per packet, so a long message is fetched by asking again at the next offset.
    public void RequestServerMessage(int offset = 0, byte language = 2)
    {
        if (_conn is null) return;
        var p = new byte[24];
        SubPacket.WriteHeader(p, 0x04B);
        p[4] = (byte)(offset == 0 ? 1 : 2);
        p[6] = 1; p[7] = language;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(16), offset);
        _conn.Enqueue(p);
    }

    /// Ask the auto-translate dictionary for a word (0x02B TRANSLATE): FromIndex@4, ToIndex@5, Name@8.
    /// The language indexes are 0 Japanese, 1 English. The server logs the request and answers nothing yet.
    public void Translate(byte fromLanguage, byte toLanguage, string word)
    {
        if (_conn is null || string.IsNullOrWhiteSpace(word)) return;
        var p = new byte[72];
        SubPacket.WriteHeader(p, 0x02B);
        p[4] = fromLanguage; p[5] = toLanguage;
        var nm = System.Text.Encoding.ASCII.GetBytes(word.Trim());
        System.Array.Copy(nm, 0, p, 8, System.Math.Min(nm.Length, 63));
        _conn.Enqueue(p);
    }

    /// /itemsearch (0x02C ITEMSEARCH): Language@4, Name@8. Like the translate request, the server only
    /// logs it for now.
    public void ItemSearch(byte language, string name)
    {
        if (_conn is null || string.IsNullOrWhiteSpace(name)) return;
        var p = new byte[72];
        SubPacket.WriteHeader(p, 0x02C);
        p[4] = language;
        var nm = System.Text.Encoding.ASCII.GetBytes(name.Trim());
        System.Array.Copy(nm, 0, p, 8, System.Math.Min(nm.Length, 63));
        _conn.Enqueue(p);
    }

    /// /nominate and /propose (0x0A0 SWITCH_PROPOSAL): Kind@4 is the channel the proposal is announced
    /// on (1 party, 2 linkshell, 3 linkshell 2, 5 say, 6 shout), then the text. Conquest voting.
    public void SwitchProposal(byte kind, string text)
    {
        if (_conn is null) return;
        var p = new byte[136];
        SubPacket.WriteHeader(p, 0x0A0);
        p[4] = kind;
        var nm = System.Text.Encoding.ASCII.GetBytes(text ?? "");
        System.Array.Copy(nm, 0, p, 5, System.Math.Min(nm.Length, 127));
        _conn.Enqueue(p);
    }

    /// /vote (0x0A1 SWITCH_VOTE): Index@4 then the candidate's name.
    public void SwitchVote(byte index, string name)
    {
        if (_conn is null) return;
        var p = new byte[20];
        SubPacket.WriteHeader(p, 0x0A1);
        p[4] = index;
        var nm = System.Text.Encoding.ASCII.GetBytes(name ?? "");
        System.Array.Copy(nm, 0, p, 5, System.Math.Min(nm.Length, 15));
        _conn.Enqueue(p);
    }

    /// /partyrequestcmd (0x11C PARTY_REQUEST): ask a player to let us join their party. UniqueNo@4,
    /// ActIndex@8, Kind@10.
    public void PartyRequest(uint targetId, ushort targetIndex, byte kind)
    {
        if (_conn is null) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x11C);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), targetId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), targetIndex);
        p[10] = kind;
        _conn.Enqueue(p);
    }

    /// Ask for our party's group id (0x078 GROUP_CHECKID, a bare header). The server answers 0x0E1.
    public void RequestGroupId()
    {
        if (_conn is null) return;
        var p = new byte[4];
        SubPacket.WriteHeader(p, 0x078);
        _conn.Enqueue(p);
    }

    /// Assist channel, the mentor features (0x0B7 ASSIST_CHANNEL): Kind@4 0x24 thumbs up, 0x25 warn,
    /// 0x26 mute, 0x27 unmute; sName@6; Mes@21 is always one space. The server looks the name up by
    /// character, so it works on an offline player too.
    public void AssistChannel(byte kind, string name)
    {
        if (_conn is null || string.IsNullOrWhiteSpace(name)) return;
        var p = new byte[24];
        SubPacket.WriteHeader(p, 0x0B7);
        p[4] = kind;
        var nm = System.Text.Encoding.ASCII.GetBytes(name.Trim());
        System.Array.Copy(nm, 0, p, 6, System.Math.Min(nm.Length, 15));
        p[21] = (byte)' ';
        _conn.Enqueue(p);
    }

    /// World pass (0x01B FRIENDPASS): Para@4 1 begin, 2 confirm, 3 begin with gil, 4 confirm with gil.
    /// The server answers 0x059 with the pass number on an odd Para.
    public void WorldPass(ushort para)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x01B);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), para);
        _conn.Enqueue(p);
    }

    /// Dress a mannequin (0x03B SUBCONTAINER). Kind@4 1 equip, 2 unequip, 5 strip; Category1@8 and
    /// ItemIndex1@12 locate the mannequin itself, ContainerIndex@13 is the piece being changed (0 main,
    /// 1 sub, 2 range, 3 head, 4 body, 5 hands, 6 legs, 7 feet), and Category2@16 / ItemIndex2@20 the gear.
    /// The server only takes gear out of Storage (container 2) and locks whatever it puts on.
    public void Subcontainer(uint kind, byte mannequinContainer, byte mannequinSlot, byte piece,
                             byte gearContainer, byte gearSlot)
    {
        if (_conn is null) return;
        var p = new byte[32];
        SubPacket.WriteHeader(p, 0x03B);
        void W32(int o, uint v) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(o), v);
        W32(4, kind); W32(8, mannequinContainer);
        p[12] = mannequinSlot; p[13] = piece;
        W32(16, gearContainer);
        p[20] = gearSlot;
        _conn.Enqueue(p);
    }

    /// Mog House command (0x0CB MYROOM_IS): Kind@4 1 open / 2 close / 5 remodel, Param1@5, Param2@6.
    /// The remodel styles are 615 San d'Oria, 616 Bastok, 617 Windurst, 618 Mog Patio; the server only
    /// accepts the packet while you are standing in your own Mog House.
    public void MyroomCommand(byte kind, ushort param2)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0CB);
        p[4] = kind;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(6), param2);
        _conn.Enqueue(p);
    }

    /// Place a furnishing (0x0FA MYROOM_LAYOUT): ItemNo@4, ItemIndex@6, Category@7, FloorFlg@8,
    /// x@9, y@10, z@11, v@12. Category must be a Mog Safe (1 or 9). An all-zero ItemNo is retail's
    /// "finished rearranging" marker, which makes the server recompute moghancements.
    public void MyroomLayout(ushort itemNo, byte slot, byte container, bool secondFloor,
                             byte x, byte y, byte z, byte rotation)
    {
        if (_conn is null) return;
        var p = new byte[16];
        SubPacket.WriteHeader(p, 0x0FA);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), itemNo);
        p[6] = slot; p[7] = container; p[8] = (byte)(secondFloor ? 1 : 0);
        p[9] = x; p[10] = y; p[11] = z; p[12] = rotation;
        _conn.Enqueue(p);
    }

    /// Put a placed furnishing back in the bag (0x0FB MYROOM_BANKIN): ItemNo@4, ItemIndex@6, Category@7.
    /// The server refuses it when taking the piece out would overflow Storage, whose size it grants.
    public void MyroomStoreFurniture(ushort itemNo, byte slot, byte container)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0FB);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), itemNo);
        p[6] = slot; p[7] = container;
        _conn.Enqueue(p);
    }

    /// Gardening: put a seed or a crystal in a flowerpot (0x0FC MYROOM_PLANT_ADD). PlantItemNo@4,
    /// AddItemNo@6, PlantItemIndex@8, AddItemIndex@9, PlantCategory@10, AddCategory@11.
    public void MyroomPlantAdd(ushort potItem, byte potSlot, byte potContainer,
                               ushort addItem, byte addSlot, byte addContainer)
    {
        if (_conn is null) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x0FC);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), potItem);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(6), addItem);
        p[8] = potSlot; p[9] = addSlot; p[10] = potContainer; p[11] = addContainer;
        _conn.Enqueue(p);
    }

    /// Gardening: examine a pot (0x0FD MYROOM_PLANT_CHECK). The server answers with battle messages
    /// naming the seed and each crystal fed so far, then a 0x0FA with the pot's current state.
    public void MyroomPlantCheck(ushort potItem, byte potSlot, byte potContainer)
        => SendPlant(0x0FD, potItem, potSlot, potContainer);

    /// Gardening: harvest or discard (0x0FE MYROOM_PLANT_CROP). Cancel@8 0 harvests a mature plant,
    /// 1 throws the crop away; either way the pot is emptied.
    public void MyroomPlantCrop(ushort potItem, byte potSlot, byte potContainer, bool discard)
    {
        if (_conn is null) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x0FE);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), potItem);
        p[6] = potSlot; p[7] = potContainer; p[8] = (byte)(discard ? 1 : 0);
        _conn.Enqueue(p);
    }

    /// Gardening: dry the plant so it stops growing (0x0FF MYROOM_PLANT_STOP).
    public void MyroomPlantStop(ushort potItem, byte potSlot, byte potContainer)
        => SendPlant(0x0FF, potItem, potSlot, potContainer);

    // 0x0FD and 0x0FF carry the same three fields in the same places.
    private void SendPlant(ushort id, ushort potItem, byte potSlot, byte potContainer)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, id);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), potItem);
        p[6] = potSlot; p[7] = potContainer;
        _conn.Enqueue(p);
    }

    private void SendU32(ushort id, uint value)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, id);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), value);
        _conn.Enqueue(p);
    }

    /// Ask the server to resend the party list (0x076 GP_CLI_COMMAND_GROUP_LIST_REQ, Kind@4 = 0), which retail
    /// sends when its party member data looks wrong.
    public void RequestPartyList()
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x076);
        _conn.Enqueue(p);
    }

    /// Cancel an active status effect (0x0F1 GP_CLI_COMMAND_BUFF_DELETE): BuffNo@4.
    public void CancelBuff(ushort buffNo)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0F1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), buffNo);
        _conn.Enqueue(p);
    }

    /// Step 1 of selling to an NPC shop (0x084 GP_CLI_COMMAND_SHOP_SELL_REQ): ItemNum@4 (quantity, u32)
    /// ItemNo@8 (item id) ItemIndex@10 (inventory slot) padding@11. The server appraises and replies
    /// with 0x03D (per-unit base price); ConfirmSell (0x085) then commits the sale.
    public void SellItemRequest(uint quantity, ushort itemId, byte invSlot)
    {
        if (_conn is null || quantity == 0) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x084);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), quantity);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), itemId);
        p[10] = invSlot;
        _conn.Enqueue(p);
    }

    /// Step 2: confirm the appraised sale (0x085 GP_CLI_COMMAND_SHOP_SELL_SET): SellFlag@4 = 1.
    public void ConfirmSell()
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x085);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), 1); // SellFlag = 1
        _conn.Enqueue(p);
    }

    /// Sit / stand (0x0EA GP_CLI_COMMAND_SIT): Mode@4 (u32) 0=Toggle, 1=On, 2=Off.
    public void SendSit(uint mode = 0)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0EA);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), mode);
        _conn.Enqueue(p);
    }

    /// Play an emote (0x05D GP_CLI_COMMAND_MOTION): UniqueNo@4 (emote target, 0=none) ActIndex@8
    /// Number@10 (Emote id) Mode@11 (0=All text+motion, 1=Text, 2=Motion) Param@12. Default All.
    ///
    /// Param was never written, which meant the one emote that needs it could not be sent at all: the job
    /// emote is Number 74 with Param = 0x1E plus the job index, and the server checks that against the
    /// character's unlocked jobs. JobEmote below is the named way to send it.
    public void SendEmote(byte emoteId, uint targetId = 0, ushort targetIndex = 0, byte mode = 0, ushort param = 0)
    {
        if (_conn is null) return;
        _conn.Enqueue(BuildEmote(emoteId, targetId, targetIndex, mode, param));
    }

    /// The 0x05D bytes, split out so a self test can read the Param field back without a connection.
    public static byte[] BuildEmote(byte emoteId, uint targetId, ushort targetIndex, byte mode, ushort param)
    {
        var p = new byte[16];
        SubPacket.WriteHeader(p, 0x05D);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), targetId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), targetIndex);
        p[10] = emoteId;
        p[11] = mode;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(12), param);
        return p;
    }

    /// The job emote for a job id (1 = WAR .. 22 = RUN). Emote 74 with Param = 0x1E + (job - 1), which is
    /// the offset the server subtracts before testing the unlocked-jobs bitmask.
    public const byte EmoteJob = 74;
    public void JobEmote(byte jobId, uint targetId = 0, ushort targetIndex = 0)
        => SendEmote(EmoteJob, targetId, targetIndex, 0, (ushort)(0x1E + jobId - 1));

    /// Drop / discard an item (0x028 GP_CLI_COMMAND_ITEM_DUMP): ItemNum@4 (qty, u32) Category@8 (container)
    /// ItemIndex@9 (slot). The server removes that quantity from the slot.
    public void DropItem(byte container, byte slot, uint quantity)
    {
        if (_conn is null || quantity == 0) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x028);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), quantity);
        p[8] = container;
        p[9] = slot;
        _conn.Enqueue(p);
    }

    /// Move an item between containers (0x029 GP_CLI_COMMAND_ITEM_MOVE): ItemNum@4 (qty) Category1@8 (from
    /// container) Category2@9 (to container) ItemIndex1@10 (from slot) ItemIndex2@11 (to slot; 82 = any free
    /// slot). Used to put items into satchel/sack/wardrobes.
    public void MoveItem(byte fromContainer, byte fromSlot, byte toContainer, uint quantity, byte toSlot = 82)
    {
        if (_conn is null || quantity == 0) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x029);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), quantity);
        p[8] = fromContainer;
        p[9] = toContainer;
        p[10] = fromSlot;
        p[11] = toSlot;
        _conn.Enqueue(p);
    }

    private readonly Dictionary<byte, long> _lastSortMs = new();

    /// Set the search comment (0x0E0 GP_CLI_COMMAND_SET_USERMSG): sMessage[128]@4, installTime@132,
    /// platform@136, two expansion masks@140/144, msgType@148. The server stores the message and type (an
    /// empty message clears it) and ignores the rest. Types are the server's MSGTYPE (0x11 seek party...).
    public void SetSearchComment(string text, uint type)
    {
        if (_conn is null) return;
        var p = new byte[152];
        SubPacket.WriteHeader(p, 0x0E0);
        var msg = System.Text.Encoding.Latin1.GetBytes(text);
        System.Array.Copy(msg, 0, p, 4, System.Math.Min(msg.Length, 127));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(148), text.Length == 0 ? 0u : type);
        _conn.Enqueue(p);
    }

    /// Track a Wide Scan entry (0x0F5 GP_CLI_COMMAND_TRACKING_START, ActIndex u32@4). The server answers
    /// with 0x0F5 position updates until 0x0F6 (GP_CLI_COMMAND_TRACKING_END) stops it.
    public void TrackStart(ushort actIndex)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0F5);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), actIndex);
        _conn.Enqueue(p);
    }

    public void TrackEnd()
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0F6);
        _conn.Enqueue(p);
    }

    /// Ask for both currency blocks: 0x10F (answered by 0x113) and 0x115 (answered by 0x118). Both are bare
    /// headers. Retail sends them when the Currencies window opens; nothing else fills that screen.
    public void RequestCurrencies()
    {
        if (_conn is null) return;
        foreach (ushort op in new ushort[] { 0x10F, 0x115 })
        {
            var p = new byte[4];
            SubPacket.WriteHeader(p, op);
            _conn.Enqueue(p);
        }
    }

    /// Ask for the conquest standings (0x05A GP_CLI_COMMAND_REQCONQUEST, a bare header). The server answers
    /// with 0x05E, which the Conquest page reads.
    public void RequestConquest()
    {
        if (_conn is null) return;
        var p = new byte[4];
        SubPacket.WriteHeader(p, 0x05A);
        _conn.Enqueue(p);
    }

    /// Equip a whole set in one packet (0x051 EQUIPSET_SET): Count@4, then up to 16 four-byte entries from
    /// 8 (inventory slot, equipment slot, container). Retail sends this for a gear set; one 0x050 per piece
    /// is the slow way, and the pieces can land out of order when the server is busy.
    public void EquipSet((byte invSlot, byte equipSlot, byte container)[] pieces)
    {
        if (_conn is null || pieces.Length == 0) return;
        int n = System.Math.Min(pieces.Length, 16);
        var p = new byte[72];
        SubPacket.WriteHeader(p, 0x051);
        p[4] = (byte)n;
        for (int i = 0; i < n; i++)
        {
            int o = 8 + i * 4;
            p[o] = pieces[i].invSlot;
            p[o + 1] = pieces[i].equipSlot;
            p[o + 2] = pieces[i].container;
        }
        _conn.Enqueue(p);
    }

    /// Tell the server which floor of a multi-level zone we moved to (0x0F2 SUBMAPCHANGE): State@4,
    /// SubMapNumber@6. The server stores it as the character's boundary, which is what puts you back on
    /// the right floor at the next login.
    public void ChangeSubMap(ushort subMap)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0F2);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(6), subMap);
        _conn.Enqueue(p);
    }

    /// Ask where the party is in this zone (0x0D2 MAP_GROUP, ZoneNo@4, which must be our zone); the server
    /// answers one 0x0A0 per member here, ourselves included.
    public void RequestPartyPositions(ushort zone)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0D2);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), zone);
        _conn.Enqueue(p);
    }

    /// Ask which home points the character has (0x114 GP_CLI_COMMAND_MAP_MARKERS, a bare header). The
    /// server answers with 0x063 type 6.
    public void RequestMapMarkers()
    {
        if (_conn is null) return;
        var p = new byte[4];
        SubPacket.WriteHeader(p, 0x114);
        _conn.Enqueue(p);
    }

    /// Sort + consolidate stacks in a container (0x03A GP_CLI_COMMAND_ITEM_STACK): Category@4 (u32) is the
    /// container id (LOC_*). The server merges partial stacks and compacts the bag.
    public void SortContainer(byte container)
    {
        if (_conn is null) return;
        // The server force-logs-out a client that sorts one container twice within a second (its
        // "lightluggage" check, 0x03a_item_stack.cpp), so a repeat inside two seconds is dropped here, the
        // one place every sort goes through.
        long now = System.Environment.TickCount64;
        if (_lastSortMs.TryGetValue(container, out var last) && now - last < 2000) return;
        _lastSortMs[container] = now;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x03A);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), container);
        _conn.Enqueue(p);
    }

    /// Set or clear the cosmetic lockstyle (0x053 GP_CLI_COMMAND_LOCKSTYLE): Count@4 Mode@5 Flags@6 pad@7,
    /// then Items[16] (8 bytes each: ItemIndex@0, EquipKind@1 = slot 0-8, Category@2, pad, ItemNo@4 u16, pad).
    /// Mode 0 = Disable (show real gear), 3 = Set (lock to the given items). Only visible slots (main..feet).
    public void SetLockstyle(byte mode, (byte slot, byte container, byte invSlot, ushort itemId)[] items)
    {
        if (_conn is null) return;
        int count = System.Math.Min(items.Length, 16);
        var p = new byte[8 + 16 * 8]; // fixed 16-item body (136 total)
        SubPacket.WriteHeader(p, 0x053);
        p[4] = (byte)count;   // Count
        p[5] = mode;          // Mode
        p[6] = 0;             // Flags
        for (int i = 0; i < count; i++)
        {
            int o = 8 + i * 8;
            p[o] = items[i].invSlot;      // ItemIndex
            p[o + 1] = items[i].slot;     // EquipKind (equip slot)
            p[o + 2] = items[i].container; // Category
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(o + 4), items[i].itemId);
        }
        _conn.Enqueue(p);
    }

    /// Send a raw pre-built sub-packet (used by addon packet injection). The bytes are the full sub-packet
    /// including the 4-byte header; the send loop stamps the sequence counter as usual.
    /// Send an addon's packet (windower.packets.inject_outgoing, Ashita's packet manager). The header is
    /// rewritten from the id and the real length, padded to whole words: GearSwap builds its 0x01A by hand
    /// with a size byte that does not match its 28 bytes, and the server drops any packet whose size is
    /// not the struct's ("Bad packet size 01A").
    public void InjectRaw(int id, byte[] subPacket)
    {
        if (_conn is null || subPacket.Length < 4) return;
        var p = new byte[(subPacket.Length + 3) & ~3];
        subPacket.CopyTo(p, 0);
        SubPacket.WriteHeader(p, id);
        _conn.Enqueue(p);
    }

    /// Ask the server for a widescan/tracking sweep (0x0F4 GP_CLI_COMMAND_TRACKING_LIST): SendFlg@4 must
    /// be 1. The server replies with one 0x0F4 per mob in range (range depends on the job's widescan tier).
    public void RequestWidescan()
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0F4);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), 1); // SendFlg = 1
        _conn.Enqueue(p);
    }

    // --- Trade (player OR NPC turn-in; same three packets) -------------------------------------------
    /// Ask a target to trade (0x032 TRADE_REQ): UniqueNo@4, ActIndex@8.
    public void TradeRequest(uint targetId, ushort targetIndex)
    {
        if (_conn is null || targetId == 0) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x032);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), targetId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), targetIndex);
        _conn.Enqueue(p);
    }

    /// Hand items to an NPC (0x036 GP_CLI_COMMAND_ITEM_TRANSFER), which is how a quest turn-in reaches the NPC's
    /// onTrade. Not the player trade window: the server's 0x032/0x034/0x033 trade is between two players
    /// and never calls an NPC script. Layout, from the server's own packet struct: UniqueNo@4, quantity
    /// u32[10]@8, inventory slot u8[10]@48, ActIndex u16@58, item count u8@60, 64 bytes. The server takes
    /// 1 to 9 entries and drops the packet past 6 yalms. Gil is inventory slot 0.
    public void TradeNpc(uint npcId, ushort npcIndex, IReadOnlyList<(byte Slot, uint Qty)> items)
        => _conn?.Enqueue(BuildTradeNpc(npcId, npcIndex, items));

    public static byte[] BuildTradeNpc(uint npcId, ushort npcIndex, IReadOnlyList<(byte Slot, uint Qty)> items)
    {
        var p = new byte[64];
        SubPacket.WriteHeader(p, 0x036);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), npcId);
        int n = System.Math.Min(items.Count, 9);
        for (int i = 0; i < n; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8 + 4 * i), items[i].Qty);
            p[48 + i] = items[i].Slot;
        }
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(58), npcIndex);
        p[60] = (byte)n;
        return p;
    }

    // --- Crafting guild shop -------------------------------------------------------------------------
    /// Ask the guild for its sell list (0x0AB) or its buy list (0x0AD). Both are bare requests.
    public void GuildRequestSellList() => SendBare(0x0AB);
    public void GuildRequestBuyList() => SendBare(0x0AD);

    private void SendBare(int opcode)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, opcode);
        _conn.Enqueue(p);
    }

    /// Buy from the guild (0x0AA): ItemNo@4, PropertyItemIndex@6 (where to put it), ItemNum@7.
    public void GuildBuy(ushort itemId, byte intoSlot, byte quantity)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0AA);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), itemId);
        p[6] = intoSlot;
        p[7] = quantity;
        _conn.Enqueue(p);
    }

    /// Sell to the guild (0x0AC): ItemNo@4, PropertyItemIndex@6 (the inventory slot), ItemNum@7.
    public void GuildSell(ushort itemId, byte fromSlot, byte quantity)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0AC);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), itemId);
        p[6] = fromSlot;
        p[7] = quantity;
        _conn.Enqueue(p);
    }

    // --- Treasure pool --------------------------------------------------------------------------------
    /// Lot on a treasure-pool slot (0x041 GP_CLI_COMMAND_TROPHY_ENTRY): TrophyItemIndex@4,
    /// PropertyItemIndex@5. The server rolls for you; there is no roll value to send.
    public void LotPoolItem(byte poolSlot)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x041);
        p[4] = poolSlot;
        _conn.Enqueue(p);
    }

    /// Pass on a treasure-pool slot (0x042 GP_CLI_COMMAND_TROPHY_ABSENCE): TrophyItemIndex@4.
    public void PassPoolItem(byte poolSlot)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x042);
        p[4] = poolSlot;
        _conn.Enqueue(p);
    }

    /// Kind values for TradeRespond, named so call sites do not carry bare numbers.
    public const uint TradeAccept = 0, TradeCancel = 1, TradeConfirm = 2, TradeUnconfirm = 3;

    /// Respond to / drive a trade (0x033 TRADE_RES): Kind@4 (0 Start/accept, 1 Cancel, 2 Make/confirm,
    /// 3 MakeCancel), TradeCounter@8.
    public void TradeRespond(uint kind, ushort counter = 0)
    {
        if (_conn is null) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x033);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), kind);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), counter);
        _conn.Enqueue(p);
    }

    /// Put an item into the trade window (0x034 TRADE_LIST): ItemNum@4 (qty), ItemNo@8, ItemIndex@10
    /// (inventory slot), TradeIndex@11 (trade window slot 0-8).
    public void TradeOffer(uint quantity, ushort itemId, byte invSlot, byte tradeSlot)
    {
        if (_conn is null) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x034);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), quantity);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), itemId);
        p[10] = invSlot;
        p[11] = tradeSlot;
        _conn.Enqueue(p);
    }

    // --- Delivery box (0x04D PBX) --------------------------------------------------------------------
    /// One delivery-box command. Layout: Command@4 BoxNo@5 PostWorkNo@6 (the box slot) ItemWorkNo@7 (the
    /// inventory slot, for sending) ItemStacks@8 (i32) Result@12 ResParam1-3@13-15 TargetName[16]@16. The
    /// server validates every field per command (0x04d_pbx.cpp) and unused ones must be -1, so the
    /// defaults are -1 and each caller sets only what its command uses. BoxNo is 1 incoming, 2 outgoing,
    /// -1 for the open and close commands. Note the names: 0x0E PostOpen opens the INCOMING box and 0x0D
    /// DeliOpen the outgoing one.
    public void DeliveryCommand(byte command, sbyte boxNo = -1, sbyte postSlot = -1, sbyte itemSlot = -1,
                                int stacks = -1, string? targetName = null)
    {
        if (_conn is null) return;
        var p = new byte[32];
        SubPacket.WriteHeader(p, 0x04D);
        p[4] = command;
        p[5] = unchecked((byte)boxNo);
        p[6] = unchecked((byte)postSlot);
        p[7] = unchecked((byte)itemSlot);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(8), stacks);
        if (!string.IsNullOrEmpty(targetName))
        {
            var nm = System.Text.Encoding.ASCII.GetBytes(targetName);
            System.Array.Copy(nm, 0, p, 16, System.Math.Min(nm.Length, 15));
        }
        _conn.Enqueue(p);
    }

    /// Open the incoming box the way retail does: enter it (0x0E), list what is already there (Work), and
    /// ask how many new parcels wait (Check). The Check reply sets WorldState.DboxNewCount, and
    /// PullNewDeliveries brings them in.
    public void OpenDeliveryBox()
    {
        DeliveryCommand(0x0E);
        DeliveryCommand(0x01, 1);
        DeliveryCommand(0x05, 1);
    }

    /// Pull each new parcel into a free slot of the open incoming box (Recv, ItemWorkNo must be 1).
    public void PullNewDeliveries(int count)
    {
        if (_conn is null) return;
        var box = _conn.State.DboxIn;
        for (sbyte s = 0; s < 8 && count > 0; s++)
            if (box[s].Item == 0) { DeliveryCommand(0x06, 1, s, 1); count--; }
    }

    /// Open the outgoing box (0x0D) and list it (Work on box 2).
    public void OpenSendBox()
    {
        DeliveryCommand(0x0D);
        DeliveryCommand(0x01, 2);
    }

    /// Mail a whole inventory stack: Set puts it in an outgoing slot (ItemWorkNo is the inventory slot,
    /// ItemStacks the count, the name the recipient) and Send dispatches that slot. The server runs them
    /// in order, so they go out together.
    public void SendParcel(sbyte postSlot, byte invSlot, int qty, string recipient)
    {
        DeliveryCommand(0x02, 2, postSlot, unchecked((sbyte)invSlot), qty, recipient);
        DeliveryCommand(0x03, 2, postSlot);
    }

    /// Take back a parcel that has not been sent yet (Get on the outgoing box).
    public void TakeBackParcel(sbyte slot) => DeliveryCommand(0x0A, 2, slot);

    public void TakeDelivery(sbyte slot) => DeliveryCommand(0x0A, 1, slot);
    public void ReturnDelivery(sbyte slot) => DeliveryCommand(0x09, 1, slot);
    public void CloseDeliveryBox() => DeliveryCommand(0x0F);

    /// Equip or unequip a linkshell pearl (0x0C4 GROUP_COMLINK_ACTIVE): colour bitfield@4 (unused by us),
    /// ItemIndex@6 (inventory slot), Category@7 (container), ActiveFlg@8 (0 Unequip, 1 Equip),
    /// sComLinkName[15]@12, LinkshellId@27 (1 = linkshell 1, 2 = linkshell 2).
    public void EquipLinkshell(byte invSlot, byte container, bool equip, byte linkshellId = 1)
    {
        if (_conn is null) return;
        var p = new byte[28];
        SubPacket.WriteHeader(p, 0x0C4);
        p[5] = 0xF0;   // colour alpha 15: the server rejects anything else
        p[6] = invSlot;
        p[7] = container;
        p[8] = (byte)(equip ? 1 : 0);
        p[27] = linkshellId;
        _conn.Enqueue(p);
    }

    /// Turn a New Linkshell into a linkshell (0x0C4 with ActiveFlg 1 on item 512): the colour as four 4-bit
    /// fields at 4 (r, g, b, then alpha 15), the item's slot, and the name 6-bit encoded at 12.
    public void CreateLinkshell(byte invSlot, string name, byte r, byte g, byte b)
    {
        if (_conn is null || string.IsNullOrWhiteSpace(name)) return;
        var p = new byte[28];
        SubPacket.WriteHeader(p, 0x0C4);
        p[4] = (byte)((r & 0xF) | (g & 0xF) << 4);
        p[5] = (byte)((b & 0xF) | 0xF0);
        p[6] = invSlot;
        p[7] = 0;
        p[8] = 1;
        XiHeadless.Game.LinkshellNames.Encode(name).CopyTo(p, 12);
        p[27] = 1;
        _conn.Enqueue(p);
    }

    /// Make a linkpearl from the equipped linkshell or pearlsack (0x0C3 GROUP_COMLINK_MAKE): State@4 = 0,
    /// LinkshellId@5 1 or 2. The pearl goes into the inventory.
    public void MakeLinkpearl(byte linkshellId)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0C3);
        p[5] = linkshellId;
        _conn.Enqueue(p);
    }

    /// Ask for (0x0E1) or set (0x0E2) a linkshell's message. Bitfields at 4 and 5 (the linkshell slot, 0 or
    /// 1, in the top two bits of 5), Category@6, ItemIndex@7, seqId@10, uniqNo@12, sMessage[128]@16. Only
    /// linkshell 1's message can be set.
    public void LinkshellMessage(bool set, int lsSlot, string text = "")
    {
        if (_conn is null) return;
        var p = new byte[144];
        SubPacket.WriteHeader(p, set ? 0x0E2 : 0x0E1);
        p[5] = (byte)((lsSlot & 0x3) << 6);
        if (set)
        {
            p[4] = 0x40;   // the "changing the message" flag (bit 6); bit 5 would change who may post instead
            var t = System.Text.Encoding.Latin1.GetBytes(text);
            System.Array.Copy(t, 0, p, 16, System.Math.Min(t.Length, 127));
        }
        _conn.Enqueue(p);
    }

    // --- Bazaar --------------------------------------------------------------------------------------
    /// Browse a player's bazaar (0x105 BAZAAR_LIST): UniqueNo@4, ActIndex@8. Replies stream back as
    /// s2c 0x105 entries into WorldState.BazaarList.
    public void BazaarBrowse(uint targetId, ushort targetIndex)
    {
        if (_conn is null || targetId == 0) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x105);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), targetId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(8), targetIndex);
        _conn.Enqueue(p);
    }

    /// Buy from the browsed bazaar (0x106 BAZAAR_BUY): BazaarItemIndex@4, BuyNum@8.
    public void BazaarBuy(byte bazaarSlot, uint quantity = 1)
    {
        if (_conn is null || quantity == 0) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x106);
        p[4] = bazaarSlot;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), quantity);
        _conn.Enqueue(p);
    }

    /// Take, drop or claim a Record of Eminence (0x10C ROE_START, 0x10D ROE_REMOVE, 0x10E ROE_CLAIM):
    /// ObjectiveId u16@4. The server answers with the updated record list.
    public void RoeCommand(ushort packetId, ushort objective)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, packetId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), objective);
        _conn.Enqueue(p);
    }

    /// Ask for the blacklist (0x03C BLACK_LIST, 24 unused bytes); the server answers 0x041.
    public void RequestBlacklist()
    {
        if (_conn is null) return;
        var p = new byte[28];
        SubPacket.WriteHeader(p, 0x03C);
        _conn.Enqueue(p);
    }

    /// Add a player to the blacklist or take them off (0x03D BLACK_EDIT): SAVE_BLACK@4 (ID, Name[16]@8),
    /// Mode@24 0 add / 1 remove. The server finds the player by name and answers 0x042.
    public void EditBlacklist(string name, bool add)
    {
        if (_conn is null || string.IsNullOrWhiteSpace(name)) return;
        var p = new byte[28];
        SubPacket.WriteHeader(p, 0x03D);
        var nm = System.Text.Encoding.ASCII.GetBytes(name.Trim());
        System.Array.Copy(nm, 0, p, 8, System.Math.Min(nm.Length, 15));
        p[24] = add ? (byte)0 : (byte)1;
        _conn.Enqueue(p);
    }

    /// Ask which job and chair emotes are unlocked (0x119 EMOTE_LIST, a bare header); the server answers 0x11A.
    public void RequestEmoteList()
    {
        if (_conn is null) return;
        var p = new byte[4];
        SubPacket.WriteHeader(p, 0x119);
        _conn.Enqueue(p);
    }

    /// Ask the guild's recipe book (0x058 RECIPE): skill@4 (1 Woodworking to 8 Cooking), level@6 (your craft
    /// level), Param0@8, Mode@10 (1 a sample recipe, 2 the list for a rank, 3 one recipe's materials),
    /// Param1@12 (the page, a multiple of 16), Param2@14, Param3@16 (which recipe on the page),
    /// Param4@18 (the rank). The server answers 0x031.
    public void RequestRecipe(ushort craftSkill, ushort craftLevel, ushort mode, ushort page = 0,
                              ushort index = 0, ushort rank = 0)
    {
        if (_conn is null) return;
        var p = new byte[20];   // the header plus eight u16 fields; the server refuses any other size
        SubPacket.WriteHeader(p, 0x058);
        void W(int o, ushort v) => System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(o), v);
        W(4, craftSkill); W(6, craftLevel); W(10, mode); W(12, page); W(16, index); W(18, rank);
        _conn.Enqueue(p);
    }

    /// Mark one key item examined (0x064 SCENARIOITEM): UniqueNo@4, LookItemFlag[16]@8 (the 512 bits of one
    /// table), ActIndex@72, TableIndex@74. The server adds the set bits to its seen list; it sends nothing
    /// back, so the caller updates its own copy.
    public void MarkKeyItemSeen(uint myId, ushort myIndex, int keyItem)
    {
        if (_conn is null || keyItem < 0) return;
        var p = new byte[76];
        SubPacket.WriteHeader(p, 0x064);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), myId);
        int bit = keyItem % 512;
        p[8 + bit / 8] = (byte)(1 << (bit % 8));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(72), myIndex);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(74), (ushort)(keyItem / 512));
        _conn.Enqueue(p);
    }

    /// Leave price-setting and open your bazaar (0x109, header only). The server refuses it unless
    /// BazaarSetPrices came first.
    public void BazaarOpen() { if (_conn is null) return; var p = new byte[4]; SubPacket.WriteHeader(p, 0x109); _conn.Enqueue(p); }

    /// Leave the bazaar you are browsing (0x104 BAZAAR_EXIT, header only), which tells its owner.
    public void BazaarExit() { if (_conn is null) return; var p = new byte[4]; SubPacket.WriteHeader(p, 0x104); _conn.Enqueue(p); }

    /// Start setting prices (0x10B BAZAAR_CLOSE, AllListClearFlg@4 = 0): customers are sent away and the
    /// bazaar stays shut until BazaarOpen.
    public void BazaarSetPrices() { if (_conn is null) return; var p = new byte[8]; SubPacket.WriteHeader(p, 0x10B); _conn.Enqueue(p); }

    /// Price one inventory slot for the bazaar (0x10A BAZAAR_ITEMSET): ItemIndex@4, Price@8; 0 takes it off.
    public void BazaarPrice(byte invSlot, uint price)
    {
        if (_conn is null) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x10A);
        p[4] = invSlot;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), price);
        _conn.Enqueue(p);
    }

    /// The bazaar message others see when they check you (0x0DE INSPECT_MESSAGE, sInspectMessage[123]@4;
    /// the server keeps 120 bytes).
    public void SetBazaarMessage(string text)
    {
        if (_conn is null) return;
        var p = new byte[128];
        SubPacket.WriteHeader(p, 0x0DE);
        var b = System.Text.Encoding.Latin1.GetBytes(text);
        System.Array.Copy(b, 0, p, 4, System.Math.Min(b.Length, 120));
        _conn.Enqueue(p);
    }

    // --- reconnect / resume ---
    // The map link is UDP with no connection state, so a dropped link looks like silence rather than an
    // error. LastInboundMs is the only evidence, and the recovery is to re-run the whole login flow: the
    // server has torn our session down, so there is nothing to resume into.
    private string? _host, _clientVer, _account, _password;
    private XiClient.CharSlot? _lastChar;

    /// Seconds of server silence before the link is considered dropped. The server sends position and
    /// keepalive traffic continuously, so ten seconds of nothing means the link is gone, not idle.
    public int DropTimeoutSec = 10;

    /// Number of reconnect attempts made since the last successful zone-in. Reset on success.
    public int ReconnectAttempts { get; private set; }

    /// The drop predicate, pure so it can be tested without a socket. A timeout of 0 disables the watchdog.
    /// LastInboundMs of 0 means nothing has ever arrived, which is a failed zone-in rather than a drop, so
    /// it does not count.
    public static bool IsDropped(long lastInboundMs, long nowMs, int timeoutSec) =>
        timeoutSec > 0 && lastInboundMs > 0 && nowMs - lastInboundMs > timeoutSec * 1000L;

    /// Whether the link currently looks dropped. False when not in world at all.
    public bool LinkDropped =>
        _conn is not null && IsDropped(_conn.State.LastInboundMs, System.Environment.TickCount64, DropTimeoutSec);

    /// Remember what it took to get here so a reconnect can repeat it without the UI re-asking.
    public void RememberSession(string host, string clientVer, string account, string password, XiClient.CharSlot ch)
    { _host = host; _clientVer = clientVer; _account = account; _password = password; _lastChar = ch; }

    public bool CanReconnect => _host is not null && _account is not null && _lastChar is not null;

    /// Tear the dead link down and log in again as the same character. The server rejects a new session
    /// while the old one is still registered, so this waits out the session-clear window before the first
    /// attempt and backs off between tries. Returns true once we are in a zone again.
    public async Task<bool> ReconnectAsync(int attempts = 4, int firstDelayMs = 12_000, int backoffMs = 20_000)
    {
        if (!CanReconnect) { Status = "cannot reconnect: no remembered session"; return false; }
        try { _conn?.Stop(); } catch { }
        _conn = null;
        _client = null;

        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            ReconnectAttempts = attempt;
            int wait = attempt == 1 ? firstDelayMs : backoffMs;
            Status = $"link lost — reconnecting in {wait / 1000}s (attempt {attempt}/{attempts})";
            await Task.Delay(wait);
            Status = $"reconnecting (attempt {attempt}/{attempts})…";
            if (!await LoginAndListAsync(_host!, _clientVer!, _account!, _password!, _resDir)) continue;
            // Re-find the character by name: the slot index can move if the account changed.
            XiClient.CharSlot? ch = null;
            foreach (var c in Characters) if (c.Name == _lastChar!.Value.Name) { ch = c; break; }
            ch ??= Characters.Count > 0 ? Characters[0] : null;
            if (ch is null) { Status = "reconnect: character list came back empty"; continue; }
            if (await EnterWorldAsync(ch.Value))
            {
                ReconnectAttempts = 0;
                return true;
            }
        }
        Status = $"reconnect failed after {attempts} attempt(s)";
        return false;
    }

    /// Auction house (0x04E AUC). Layout: Command@4, AucWorkIndex@5, Result@6, ResultStatus@7, then the
    /// 12-byte GP_AUC_PARAM union @8, then a 40-byte GP_AUC_BOX Parcel the client echoes back (we send it
    /// zeroed; the server fills its own copy). Commands: Open=0x02, AskCommit=0x04, Info=0x05,
    /// WorkCheck=0x0A, LotIn=0x0B, LotCancel=0x0C, LotCheck=0x0D, Bid=0x0E.
    private delegate void AucParam(System.Span<byte> param);
    private void AuctionRaw(byte command, byte workIndex, AucParam? param = null)
    {
        if (_conn is null) return;
        var p = new byte[60];
        SubPacket.WriteHeader(p, 0x04E);
        p[4] = command;
        p[5] = workIndex;
        param?.Invoke(p.AsSpan(8, 12));
        _conn.Enqueue(p);
    }

    /// Open the auction menu (Open=0x02) and pull your own sale slots (WorkCheck=0x0A).
    public void AuctionOpen() => AuctionRaw(0x02, 0);
    public void AuctionSalesStatus() => AuctionRaw(0x0A, 0);
    /// Cancel one of your listings and take the item back (LotCancel=0x0C, slot 0..6).
    public void AuctionCancel(byte saleSlot) => AuctionRaw(0x0C, saleSlot);
    /// Poll one sale slot for a sold/expired result (LotCheck=0x0D).
    public void AuctionCheck(byte saleSlot) => AuctionRaw(0x0D, saleSlot);

    /// Bid on / buy out an item (Bid=0x0E). GP_AUC_PARAM_BID: BidPrice u32@0, ItemNo u16@4, ItemStacks u32@8.
    /// stacks = 1 buys a full stack, 0 buys a single.
    public void AuctionBid(ushort itemId, uint price, bool stack = false)
    {
        AuctionRaw(0x0E, 0, sp =>
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(sp, price);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(sp[4..], itemId);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(sp[8..], stack ? 1u : 0u);
        });
    }

    /// Put an item up for sale (LotIn=0x0B). GP_AUC_PARAM_LOT: LimitPrice u32@0, ItemWorkIndex u16@4,
    /// ItemStacks u32@8. ItemWorkIndex is the inventory slot holding the item.
    public void AuctionSell(byte inventorySlot, uint price, bool stack = false)
    {
        AuctionRaw(0x0B, 0, sp =>
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(sp, price);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(sp[4..], inventorySlot);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(sp[8..], stack ? 1u : 0u);
        });
    }

    /// Confirm the pending sale after the server quotes a fee (AskCommit=0x04). GP_AUC_PARAM_ASKCOMMIT:
    /// Commission u32@0, ItemWorkIndex u16@4, ItemNo u16@6, ItemStacks u32@8.
    public void AuctionConfirmSell(byte inventorySlot, ushort itemId, uint price, bool stack = false)
    {
        AuctionRaw(0x04, 0, sp =>
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(sp, price);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(sp[4..], inventorySlot);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(sp[6..], itemId);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(sp[8..], stack ? 1u : 0u);
        });
    }

    /// Change main / support job (0x100 MYROOM_JOB): MainJobIndex@4, SupportJobIndex@5. Only valid where
    /// the server allows it (Mog House / nomad moogle); it rejects otherwise.
    public void ChangeJob(byte mainJob, byte subJob)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x100);
        p[4] = mainJob;
        p[5] = subJob;
        _conn.Enqueue(p);
    }

    /// Ask the server for job-point data (0x0C0, header-only).
    public void RequestJobPoints() { if (_conn is null) return; var p = new byte[4]; SubPacket.WriteHeader(p, 0x0C0); _conn.Enqueue(p); }

    /// Spend or refund one merit (0x0BE MERITS, Kind 3 = EditMode). Param2 is the MERIT_TYPE halved, which
    /// is how the client addresses merits on the wire; the server shifts it back.
    public void SpendMerit(ushort meritId, bool raise)
    {
        if (_conn is null) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x0BE);
        p[4] = 3;                       // EditMode
        p[5] = (byte)(raise ? 1 : 0);   // Raise / Lower
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(6), (ushort)(meritId >> 1));
        _conn.Enqueue(p);
    }

    /// Switch between earning experience and earning limit points (0x0BE MERITS, Kind 2 = ChangeMode).
    public void SetMeritMode(bool limitPoints)
    {
        if (_conn is null) return;
        var p = new byte[12];
        SubPacket.WriteHeader(p, 0x0BE);
        p[4] = 2;
        p[5] = (byte)(limitPoints ? 1 : 0);
        _conn.Enqueue(p);
    }

    /// Buy one level of a job point gift (0x0BF JOB_POINTS_SPEND): Index u16@4 is the JOBPOINT_TYPE.
    public void SpendJobPoint(ushort jobPointType)
    {
        if (_conn is null) return;
        var p = new byte[8];
        SubPacket.WriteHeader(p, 0x0BF);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), jobPointType);
        _conn.Enqueue(p);
    }

    /// Graceful logout (0x0E7, ~40s server-side). MUST run before process exit.
    public void Shutdown()
    {
        if (_conn is null) return;
        Status = "graceful logout (0x0E7, ~40s)…";
        try { _conn.Stop(); } catch { }
        _conn = null;
        Status = "logged out";
    }
}
