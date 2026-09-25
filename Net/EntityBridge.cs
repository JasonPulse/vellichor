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
    }

    /// Send a tell to a named player (0x0B6 GP_CLI_COMMAND_MESSAGE_NAME): hdr(4) unused@4-5, sName[15]@6,
    /// Mes[128]@21 (null-terminated). Plain ASCII (no auto-translate tokens).
    public void SendTell(string name, string msg)
    {
        if (_conn is null || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(msg)) return;
        var nm = System.Text.Encoding.ASCII.GetBytes(name);
        var text = System.Text.Encoding.ASCII.GetBytes(msg);
        var p = new byte[(21 + text.Length + 1 + 3) & ~3];
        SubPacket.WriteHeader(p, 0x0B6);
        System.Array.Copy(nm, 0, p, 6, System.Math.Min(nm.Length, 15));
        text.CopyTo(p, 21);
        _conn.Enqueue(p);
    }

    // Action categories for the 0x01A action packet (server resolves the target by its ActIndex).
    public const ushort ActTalk = 0x00, ActEngage = 0x02, ActCastMagic = 0x03, ActDisengage = 0x04, ActWeaponskill = 0x07, ActJobAbility = 0x09, ActShoot = 0x10;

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
        byte container = 0, slot = 0; bool found = false;
        try { foreach (var kv in st.Inventory) if (kv.Value == itemId) { container = kv.Key.container; slot = kv.Key.slot; found = true; break; } }
        catch { return; }
        if (!found) return;
        var p = new byte[20];
        SubPacket.WriteHeader(p, 0x037);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), st.MyId);      // UniqueNo (self)
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), itemId);       // ItemNum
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

    /// Sort + consolidate stacks in a container (0x03A GP_CLI_COMMAND_ITEM_STACK): Category@4 (u32) is the
    /// container id (LOC_*). The server merges partial stacks and compacts the bag.
    public void SortContainer(byte container)
    {
        if (_conn is null) return;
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
    public void InjectRaw(byte[] subPacket) => _conn?.Enqueue(subPacket);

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
    /// Drive the delivery box. Command: 0x0D DeliOpen, 0x0E PostOpen, 0x0F PostClose, 0x0A Get,
    /// 0x08 Accept, 0x09 Reject, 0x03 Send, 0x07 Confirm, 0x0C Query.
    /// Layout: Command@4 BoxNo@5 PostWorkNo@6 ItemWorkNo@7 ItemStacks@8(i32) Result@12 ResParam1-3@13-15
    /// TargetName[16]@16.
    public void DeliveryCommand(byte command, sbyte boxNo = 0, sbyte slot = 0, int stacks = 0, string? targetName = null)
    {
        if (_conn is null) return;
        var p = new byte[32];
        SubPacket.WriteHeader(p, 0x04D);
        p[4] = command;
        p[5] = unchecked((byte)boxNo);
        p[6] = 0;                       // PostWorkNo
        p[7] = unchecked((byte)slot);   // ItemWorkNo (box slot)
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(8), stacks);
        if (!string.IsNullOrEmpty(targetName))
        {
            var nm = System.Text.Encoding.ASCII.GetBytes(targetName);
            System.Array.Copy(nm, 0, p, 16, System.Math.Min(nm.Length, 15));
        }
        _conn.Enqueue(p);
    }

    /// Equip or unequip a linkshell pearl (0x0C4 GROUP_COMLINK_ACTIVE): colour bitfield@4 (unused by us),
    /// ItemIndex@6 (inventory slot), Category@7 (container), ActiveFlg@8 (0 Unequip, 1 Equip),
    /// sComLinkName[15]@12, LinkshellId@27 (1 = linkshell 1, 2 = linkshell 2).
    public void EquipLinkshell(byte invSlot, byte container, bool equip, byte linkshellId = 1)
    {
        if (_conn is null) return;
        var p = new byte[28];
        SubPacket.WriteHeader(p, 0x0C4);
        p[6] = invSlot;
        p[7] = container;
        p[8] = (byte)(equip ? 1 : 0);
        p[27] = linkshellId;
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

    /// Open your own bazaar (0x109) / close it (0x104). Both are header-only.
    public void BazaarOpen() { if (_conn is null) return; var p = new byte[4]; SubPacket.WriteHeader(p, 0x109); _conn.Enqueue(p); }
    public void BazaarClose() { if (_conn is null) return; var p = new byte[4]; SubPacket.WriteHeader(p, 0x104); _conn.Enqueue(p); }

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
