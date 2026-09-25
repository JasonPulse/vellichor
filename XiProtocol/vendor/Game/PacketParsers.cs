using System.Buffers.Binary;

namespace XiHeadless.Game;

/// Parses the inbound sub-packets we care about into WorldState.
/// Offsets are body-relative (after the 4-byte sub-packet header) per the LSB s2c structs.
public static class PacketParsers
{
    static float F32(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadSingleLittleEndian(b[o..]);
    static ushort U16(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt16LittleEndian(b[o..]);
    static uint U32(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);

    // Bit read matching the server's unpackBitsBE (common/utils.cpp). NOTE: despite the "BE" name it is actually
    // LITTLE-ENDIAN bit order — it views the byte stream as a native LE integer and pulls `len` bits starting at
    // the LSB of the byte at (bitOffset>>3). So field bit 0 is at the LOWEST bit of the lowest byte and fields fill
    // upward across bytes. (My first version read MSB-first, which bit-reversed every field — actor/target IDs were
    // garbage so nothing ever matched our id and the attacker count stayed 0.) Advances bitOff by n.
    static ulong BitsBE(ReadOnlySpan<byte> b, ref int bitOff, int n)
    {
        ulong v = 0;
        for (int i = 0; i < n; i++)
        {
            int bo = bitOff + i, byteIdx = bo >> 3, localBit = bo & 7;
            if (byteIdx < b.Length) v |= (ulong)((b[byteIdx] >> localBit) & 1) << i;   // LSB-first: bit i -> result position i
        }
        bitOff += n;
        return v;
    }

    // 0x028 GP_SERV_COMMAND_BATTLE2 (action packet). Bit-packed BE; data bits start at byte 5 (bit 40), per
    // 0x028_battle2.cpp::unpack. We only need WHO actioned WHOM: record any mob actor whose action targeted us
    // or a party member into w.Attackers, so the bot can SEE its attacker count (it was blind to combat actions
    // before — only HP% told it anything). We still walk every result field to advance the bit cursor across
    // multi-target packets so later target ids stay aligned.
    static void Battle2(ReadOnlySpan<byte> b, WorldState w)
    {
        int bit = 8 * 5;                                   // skip 4-byte header + worksize byte
        uint actor = (uint)BitsBE(b, ref bit, 32);          // m_uID (caster/actor)
        int trgSum = (int)BitsBE(b, ref bit, 6);            // target count
        BitsBE(b, ref bit, 4);                              // res_sum (always 0)
        int cmdNo = (int)BitsBE(b, ref bit, 4);             // cmd_no (action type: 1 melee, 3 WS, 4 magic, ...)
        // cmd_arg is the thing being used: the spell id for a cast, the ability/weaponskill id otherwise.
        // The renderer needs it to pick an element for the effect, so it is no longer discarded.
        uint cmdArg = (uint)BitsBE(b, ref bit, 32);
        BitsBE(b, ref bit, 32);                             // info (recast)

        // An actor is hostile-to-us if it's a known MOB (not us, not a PC/party member). Friendly actions
        // (our own swings, the WHM's cures targeting us) are thereby excluded from the attacker set.
        bool actorHostile = actor != w.MyId
            && !w.PartyMembers.ContainsKey(actor)
            && (!w.Entities.TryGetValue(actor, out var ae) || ae.IsMob || !ae.TypeKnown);

        for (int t = 0; t < trgSum && t < 15; t++)
        {
            uint tgt = (uint)BitsBE(b, ref bit, 32);
            int resultSum = (int)BitsBE(b, ref bit, 4);
            // Record: a hostile actor that just acted on us or a party member is ATTACKING that target.
            if (actorHostile && (tgt == w.MyId || w.PartyMembers.ContainsKey(tgt)))
                w.Attackers[actor] = (tgt, w.NowMs);
            for (int r = 0; r < resultSum && r < 8; r++)
            {
                // Core result = 85 bits: miss(3) kind(2) sub_kind(12) info(5) scale(5) value(17) message(10) bit(31).
                BitsBE(b, ref bit, 3 + 2 + 12 + 5 + 5);
                int value = (int)BitsBE(b, ref bit, 17);
                int message = (int)BitsBE(b, ref bit, 10);
                BitsBE(b, ref bit, 31);
                // CONFIRMED EFFECTS, not decisions (user rule: a "Cure" log is a decision; the landed heal is
                // this packet). msg 7 = MAGIC_RECOVERS_HP (<target> recovers <value> HP). Recorded so healers
                // can verify their cast actually landed; logged only for us/party (mob self-heals are noise).
                if (message == 7)
                {
                    w.LastHeal = (actor, tgt, value, w.NowMs);
                    if (actor == w.MyId || w.PartyMembers.ContainsKey(actor) || tgt == w.MyId || w.PartyMembers.ContainsKey(tgt))
                        Log.Info($"[land] heal 0x{actor:X} -> 0x{tgt:X} +{value}HP");
                    w.AddCombatFx(tgt, value, 1, w.NowMs, actor, cmdNo, cmdArg);   // floating heal (green) — client feedback
                }
                else if (value > 0)
                {
                    w.AddCombatFx(tgt, value, 0, w.NowMs, actor, cmdNo, cmdArg);   // floating damage (white/red) — client feedback
                }
                if (BitsBE(b, ref bit, 1) != 0) BitsBE(b, ref bit, 6 + 4 + 17 + 10);   // proc block
                if (BitsBE(b, ref bit, 1) != 0) BitsBE(b, ref bit, 6 + 4 + 14 + 10);   // reaction block
            }
        }
    }

    /// sub = full sub-packet incl 4-byte header. id already decoded.
    /// Only packets whose layouts are verified against the LSB s2c structs are parsed,
    /// so WorldState never holds garbage. Others are ignored until their offsets are confirmed.
    public static void Dispatch(int id, ReadOnlySpan<byte> sub, WorldState w)
    {
        // Harden the parse thread: an unhandled exception in a handler (e.g. a bad offset / short packet)
        // aborts the whole process (SIGABRT/exit 134). Catch + log which packet threw instead of crashing.
        try { DispatchInner(id, sub, w); }
        catch (System.Exception ex) { Log.Always($"[parse] 0x{id:X} threw {ex.GetType().Name}: {ex.Message}"); }
    }

    static void DispatchInner(int id, ReadOnlySpan<byte> sub, WorldState w)
    {
        switch (id)
        {
            case 0x00A: ZoneIn(sub, w); break;     // GP_SERV_COMMAND_LOGIN (zone-in)
            case 0x00D: EntityUpdate(sub, w, isPc: true); break;  // GP_SERV_CHAR_PC (name @0x5A, after GrapIDTbl)
            case 0x00E: EntityUpdate(sub, w, isPc: false); break; // CEntityUpdatePacket (NPC/mob; name @0x34)
            case 0x01B: JobInfo(sub, w); break;    // GP_SERV_COMMAND_JOB_INFO (job/level/maxHP/MP/stats)
            case 0x037: CharStatus(sub, w); break; // CCharStatusPacket (HP%, status, effect icons)
            // 0x050 equip_list: PropertyItemIndex@4 (inventory slot; 0 = unequipped), EquipKind@5 (equip slot
            // id 0-15, 0 = main hand), Category@6 (container id). Records the full worn-gear map (equip slot ->
            // inventory location) so the Equipment menu shows real items and gear-swap knows the source slot.
            case 0x050:
                if (sub[5] < 16)
                {
                    w.EquippedFrom[sub[5]] = (sub[6], sub[4]);
                    if (sub[5] == 0) w.MainHandEquipped = sub[4] != 0; // keep the armed/naked flag
                }
                break;
            case 0x04F: // equip_clear: everything off (zone/job change)
                w.MainHandEquipped = false;
                for (int i = 0; i < 16; i++) w.EquippedFrom[i] = (0, 0);
                break;
            case 0x0AA: MagicData(sub, w); break;  // GP_SERV_COMMAND_MAGIC_DATA (known-spell bitmap)
            case 0x0DD: GroupMember(sub, w, isAttr: false); break; // group_list: Hpp@body25 (b[29])
            case 0x0DF: GroupMember(sub, w, isAttr: true);  break; // group_attr: NO GAttr field -> Hpp@body18 (b[22])
            case 0x061: CliStatus(sub, w); break;  // GP_SERV_COMMAND_CLISTATUS (max HP/MP, job)
            case 0x028: Battle2(sub, w); break;    // GP_SERV_COMMAND_BATTLE2 (action packet: actor->targets, melee/WS/JA/spell)
            case 0x029: BattleMessage(sub, w); break; // error/result reason codes (engage rejections etc.)
            // Message-by-number. Four opcodes, one job: the server names a line in the zone's dialog DAT
            // and the client renders it. 0x036, 0x027 and 0x043 share the leading layout (UniqueNo@4,
            // ActIndex@8, MesNum@10, Type@12); 0x02A puts four numeric params in front of them instead.
            case 0x036: case 0x027: case 0x043: TalkNum(sub, w, paramsFirst: false); break;
            case 0x02A: TalkNum(sub, w, paramsFirst: true); break;
            // The other two message-by-number packets, and between them the most common thing the server
            // says to a player: 0x009 MESSAGE has 58 call sites in the server and 0x053 SYSTEMMES has 27.
            // Both number into the GLOBAL system table rather than the zone's dialog bank.
            case 0x009: SystemMessage(sub, w, numbered: false); break;
            case 0x053: SystemMessage(sub, w, numbered: true); break;
            case 0x02D: BattleMessage2(sub, w); break;    // GP_SERV_COMMAND_BATTLE_MESSAGE2
            case 0x01C: ItemMax(sub, w); break;           // GP_SERV_COMMAND_ITEM_MAX (per-bag capacity)
            case 0x0AC: CommandData(sub, w); break;       // GP_SERV_COMMAND_COMMAND_DATA (what we KNOW)
            case 0x051: GrapList(sub, w); break;          // GP_SERV_COMMAND_GRAP_LIST (our look changed)
            // Player-to-player trade, all four inbound packets.
            case 0x0F9: ResOffer(sub, w); break;          // GP_SERV_COMMAND_RES (raise/tractor/homepoint offered)
            case 0x055: ScenarioItem(sub, w); break;      // GP_SERV_COMMAND_SCENARIOITEM (key items)
            case 0x076: GroupEffects(sub, w); break;      // GP_SERV_COMMAND_GROUP_EFFECTS (party buffs)
            case 0x113: case 0x118: Currencies(sub, w, id); break;  // the two currency blocks
            case 0x111: RoeActiveLog(sub, w); break;      // GP_SERV_COMMAND_ROE_ACTIVELOG (active objectives)
            case 0x0CA: InspectMessage(sub, w); break;    // GP_SERV_COMMAND_INSPECT_MESSAGE (/check line)
            case 0x0C8: GroupTable(sub, w); break;        // GP_SERV_COMMAND_GROUP_TBL (the alliance roster)
            case 0x00B:                                   // GP_SERV_COMMAND_LOGOUT
                if (sub.Length >= 5) w.LogoutState = sub[4];
                break;
            case 0x106: case 0x107: case 0x108: case 0x109: case 0x10A:
                BazaarEvent(sub, w, id); break;           // the player-bazaar replies
            case 0x083: GuildList(sub, w, w.GuildSells); break;   // what the guild SELLS
            case 0x085: GuildList(sub, w, w.GuildBuys); break;    // what the guild BUYS
            case 0x086:                                   // GP_SERV_COMMAND_GUILD_OPEN: shop hours
                if (sub.Length >= 5) w.GuildOpenState = sub[4];
                break;
            case 0x0E0:                                   // GP_SERV_COMMAND_GROUP_COMLINK (linkshell equipped)
                if (sub.Length >= 8)
                {
                    w.EquippedLinkshellNum = sub[4];
                    w.EquippedLinkshellSlot = sub[5];
                    w.EquippedLinkshellBag = sub[6];
                }
                break;
            case 0x110:                                   // GP_SERV_COMMAND_UNITY
                if (sub.Length >= 12)
                {
                    w.Sparks = U32(sub, 4) & 0xFFFFFF;    // 24 bits, not 32
                    w.Deeds = U16(sub, 8);
                    w.Plaudits = U16(sub, 10);
                }
                break;
            case 0x03E:                                   // GP_SERV_COMMAND_SHOP_OPEN: how many rows follow
                if (sub.Length >= 6) { w.ShopListCount = U16(sub, 4); w.Shop.Clear(); }
                break;
            case 0x03F:                                   // GP_SERV_COMMAND_SHOP_BUY: purchase confirmed
                if (sub.Length >= 12) w.LastShopBuy = (U16(sub, 4), sub[6], U32(sub, 8));
                break;
            case 0x0F5: TrackingPos(sub, w); break;       // GP_SERV_COMMAND_TRACKING_POS
            case 0x0F6:                                   // GP_SERV_COMMAND_TRACKING_STATE
                if (sub.Length >= 5)
                {
                    w.WideScanState = sub[4];
                    // A new list replaces the old one. Without this a second widescan shows the first
                    // scan's entries alongside the new ones, and they never age out.
                    if (sub[4] == 0x01) w.WideScan.Clear();
                }
                break;
            case 0x11A:                                   // GP_SERV_COMMAND_EMOTE_LIST
                if (sub.Length >= 10) { w.JobEmotes = U32(sub, 4); w.ChairEmotes = U16(sub, 8); }
                break;
            case 0x0D2: TrophyList(sub, w); break;        // GP_SERV_COMMAND_TROPHY_LIST (a treasure pool slot)
            case 0x0D3: TrophySolution(sub, w); break;    // GP_SERV_COMMAND_TROPHY_SOLUTION (lot results)
            case 0x0CC: LinkshellMessage(sub, w); break;  // GP_SERV_COMMAND_LINKSHELL_MESSAGE
            case 0x052: EventUcOff(sub, w); break;        // GP_SERV_COMMAND_EVENTUCOFF (event control released)
            case 0x065: WarpPos(sub, w); break;           // GP_SERV_COMMAND_WPOS2 (the server MOVED an entity)
            case 0x05F: MusicChange(sub, w); break;       // GP_SERV_COMMAND_MUSIC (one music slot changed)
            case 0x058: Assist(sub, w); break;            // GP_SERV_COMMAND_ASSIST (/assist reply)
            case 0x021: TradeReq(sub, w); break;          // someone wants to trade with us
            case 0x022: TradeRes(sub, w); break;          // the trade changed state
            case 0x023: TradeTheirItem(sub, w); break;    // what THEY put up
            case 0x025: TradeMyItem(sub, w); break;       // what WE put up, confirmed by the server
            case 0x01D: w.InventoryReady = true; break;   // GP_SERV_COMMAND_ITEM_SAME (listing finished)
            case 0x032: EventStart(sub, w, false); break; // GP_SERV_COMMAND_EVENT (npc menu/cutscene)
            // 0x033 EVENTSTR: an event START with string params — SAME leading layout as 0x032
            // (UniqueNo@4, ActIndex@8, EventNum@10, EventPara@12). Unhandled, it was another way to strand
            // a char in-event with "no parsed id" (the packet-coverage thorn: every event start must land).
            case 0x033: EventStart(sub, w, false); break; // GP_SERV_COMMAND_EVENTSTR (event with string params)
            case 0x034: EventStart(sub, w, true); break;  // GP_SERV_COMMAND_EVENTNUM (event with numeric params)
            case 0x062: Skills2(sub, w); break;           // GP_SERV_COMMAND_CLISTATUS2 (skill levels)
            case 0x01E: ItemNum(sub, w); break;           // GP_SERV_COMMAND_ITEM_NUM (quantity-only update; how gil grants arrive)
            case 0x01F: ItemList(sub, w); break;          // GP_SERV_COMMAND_ITEM_LIST (one inventory item)
            case 0x020: ItemAttr(sub, w); break;          // GP_SERV_COMMAND_ITEM_ATTR (item w/ extdata; different layout)
            case 0x06F: CombineAns(sub, w); break;        // GP_SERV_COMMAND_COMBINE_ANS (synthesis result)
            case 0x04B: PostBoxResult(sub, w); break;     // GP_SERV_COMMAND_PBX_RESULT (delivery box reply/ack)
            case 0x04C: AucResp(sub, w); break;           // GP_SERV_COMMAND_AUC (bid result: Result@6, ItemNo@12)
            case 0x03C: ShopList(sub, w); break;          // GP_SERV_COMMAND_SHOP_LIST (a vendor's items)
            case 0x03D: ShopSell(sub, w); break;          // GP_SERV_COMMAND_SHOP_SELL (sell appraise: Price@4, slot@8)
            case 0x0DC: PartyInvite(sub, w); break;       // GP_SERV_COMMAND_GROUP_SOLICIT_REQ (party invite received; inviter name@0x0C)
            case 0x017: ChatStd(sub, w); break;           // GP_SERV_COMMAND_CHAT_STD (incoming chat; party chat = fleet message bus)
            case 0x105: BazaarItem(sub, w); break;        // GP_SERV_COMMAND_BAZAAR_LIST (one item of a browsed player bazaar)
            case 0x056: QuestMissionLog(sub, w); break;   // GP_SERV_COMMAND_MISSION::OTHER (per-area quest accept/complete bitmaps)
            case 0x0F4: TrackingList(sub, w); break;      // GP_SERV_COMMAND_TRACKING_LIST (one widescan entry)
            case 0x119: AbilRecast(sub, w); break;
            case 0x057: WeatherChange(sub, w); break;    // GP_SERV_COMMAND_WEATHER
            case 0x0AE: MountData(sub, w); break;         // GP_SERV_COMMAND_MOUNT_DATA (owned-mount bitmask)
            case 0x070: CombineAns(sub, w); break;        // GP_SERV_COMMAND_COMBINE_INF (same layout, party view)
            case 0x05E: Conquest(sub, w); break;          // GP_SERV_COMMAND_CONQUEST (region control + points)
            case 0x115: FishGame(sub, w); break;          // GP_SERV_COMMAND_FISH (mini-game parameters)
            case 0x063: MiscData(sub, w); break;          // GP_SERV_COMMAND_MISCDATA (merit + job point pools)
            case 0x08C: MeritList(sub, w); break;         // GP_SERV_COMMAND_MERIT (per-merit upgrade counts)
            case 0x08D: JobPointList(sub, w); break;      // GP_SERV_COMMAND_JOB_POINTS (job point gift levels)
        // GP_SERV_COMMAND_ABIL_RECAST (ability recast snapshot)
            default:
                // EVERY opcode the server can send is KNOWN (ServerOpcodes, generated from the server's own
                // enum) — nothing arrives as a mystery hex id. An opcode landing here has no field-parser yet:
                // logged ONCE per id BY NAME (user rule: have them all; decide what to parse deliberately,
                // never by guesswork). UNKNOWN_0xXXX = not even in the server enum -> a real protocol surprise.
                if (_unhandledSeen.Add(id)) Log.Info($"[parse] {ServerOpcodes.NameOf(id)} (0x{id:X3}, {sub.Length}B) received — known opcode, no field-parser yet (first sighting)");
                break;
        }
    }

    static readonly HashSet<int> _unhandledSeen = new();

    // 0x0DD/0x0DF group packets: UniqueNo@4, Hp@8, Mp@12, Tp@16, Hpp@22, Mpp@23 (i32/u8).
    // For our own id this is the authoritative source of current absolute HP/MP/TP.
    static void GroupMember(ReadOnlySpan<byte> b, WorldState w, bool isAttr)
    {
        if (b.Length < 24) return;
        uint who = U32(b, 4);
        if (who != w.MyId)
        {
            // A party member's vitals. Record presence + HP/MP — confirms the party formed and feeds healing.
            if (!w.PartyMembers.TryGetValue(who, out var pm)) { pm = new PartyMember { Id = who }; w.PartyMembers[who] = pm; Log.Info($"[party] +member 0x{who:X} (roster now {w.PartyMembers.Count})"); }
            // Hpp/Mpp offset DIFFERS by packet: 0x0DD (group_list) has a 4-byte GAttr field so Hpp@body25 (b[29]);
            // 0x0DF (group_attr) has NO GAttr so Hpp@body18 (b[22]). Parsing 0x0DF at b[29] read garbage (the
            // 0/100 flicker that blocked the WHM from ever curing the WAR). Use the right offset per packet.
            // 0x0DD additionally carries ZoneNo@body28 (b[32]) — the server fills it ONLY when the member is in a
            // DIFFERENT zone, and then it zeroes the HP fields. So on a nonzero ZoneNo we record the member's zone
            // and DON'T write the zeroed vitals (Hpp==0 would read as "dead" when the member merely zoned — the
            // phantom-death regroup bug). 0x0DF is only sent for same-zone members and has no filled zone field.
            if (!isAttr && b.Length >= 34 && U16(b, 32) is ushort zn && zn != 0)
            {
                if (pm.Zone != zn) Log.Info($"[party] member 0x{who:X} is in zone {zn} (not ours)");
                pm.Zone = zn;
                pm.LastSeenMs = w.NowMs;
                return;
            }
            pm.Zone = 0;   // vitals present -> the member is in OUR zone
            int hOff = isAttr ? 22 : 29;
            if (b.Length >= hOff + 2) { pm.Hpp = b[hOff]; pm.Mpp = b[hOff + 1]; }
            // Jobs sit at a different offset in each packet, the same way the HP byte does: 0x0DD has the
            // four-byte GAttr and a 16-byte Name after them, 0x0DF has neither. Both are filled by the
            // server for real players and for trusts.
            int jOff = isAttr ? 32 : 34;
            if (b.Length >= jOff + 4)
            {
                pm.MainJob = b[jOff]; pm.MainJobLevel = b[jOff + 1];
                pm.SubJob = b[jOff + 2]; pm.SubJobLevel = b[jOff + 3];
            }
            // Only 0x0DD carries the name, at 40. Keep the last non-empty one: 0x0DF updates arrive far
            // more often and would otherwise blank it.
            if (!isAttr && b.Length >= 40 + 1)
            {
                string nm = Str(b, 40, 16);
                if (nm.Length > 0) pm.Name = nm;
            }
            pm.LastSeenMs = w.NowMs;
            return;
        }
        // SELF group-list entry (0x0DD only): stamp it — party disband/leave refreshes the roster with a self
        // entry, and consumers detect "refresh that never re-listed the partner" as the partner leaving.
        if (!isAttr) w.SelfGroupListMs = w.NowMs;
        // SELF vitals. Use the AUTHORITATIVE absolute Hp/Mp (b[8]/b[12]) and derive HP%/MP% from them —
        // do NOT trust the packet's Hpp byte (b[22]): these group packets frequently carry Hpp=0 for self
        // even while alive, which was intermittently zeroing w.Hpp -> combat.Dead=true -> the farm kill loop
        // exited instantly (no kills) and the bot thought it was dead (idle/death-loop). Ignore all-zero
        // self-vitals entirely; let 0x037 (CharStatus) own genuine death.
        uint gHp = U32(b, 8);
        if (gHp > 0)
        {
            w.Hp = gHp; w.Mp = U32(b, 12); w.Tp = U32(b, 16);
            if (w.MaxHp > 0) w.Hpp = (byte)System.Math.Min(100, (int)(w.Hp * 100 / w.MaxHp));
            if (w.MaxMp > 0) w.Mpp = (byte)System.Math.Min(100, (int)(w.Mp * 100 / w.MaxMp));
        }
    }

    // 0x017 chat_std (server layout: Kind@body0, Attr@1, Data@2-3, sName@4 (15 bytes), Mes@19 (null-terminated)).
    // We only record PARTY chat (Kind 4/15) — it's relayed cross-zone to all members, so the fleet uses it as a
    // tiny coordination bus (Reunion RALLY handshake). Say/shout/system lines are noise for a headless bot.
    /// Set by a graphical client to log EVERY incoming 0x017 raw (hex + parsed fields) — diagnoses chat
    /// reception + byte-offset layout without touching the bots (they leave it false).
    public static bool DebugChat;

    static void ChatStd(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 24) return;
        byte kind = b[4];
        string name = Str(b, 8, 15);
        string msg = ChatText(b, 23, System.Math.Min(150, b.Length - 23));
        if (DebugChat)
        {
            int hn = System.Math.Min(b.Length, 48);
            var hex = new System.Text.StringBuilder();
            for (int i = 0; i < hn; i++) hex.Append(b[i].ToString("X2")).Append(' ');
            Log.Info($"[chatdbg] len={b.Length} kind={kind} name='{name}' msg='{msg}' raw={hex}");
        }
        if (msg.Length == 0) return;
        // A graphical client wants EVERY channel — append all kinds to the chat log.
        w.AddChat(kind, name, msg, w.NowMs);
        // The bot coordination bus still keys the specific channels it uses.
        if (name.Length == 0) return;
        if (kind == 3) w.Tells[name] = (msg, w.NowMs);
        else if (kind == 1) w.Shouts[name] = (msg, w.NowMs);
        else if (kind is 4 or 15) w.PartyChat[name] = (msg, w.NowMs);
        if (kind is 4 or 15 or 3 or 1)
            Log.Info($"[chat] {(kind == 3 ? "(tell) " : kind == 1 ? "(shout) " : "")}<{name}> {msg}");
    }

    // Null-terminated ASCII string at [off, off+max).
    /// Chat bodies can carry auto-translate tokens (0xFD, four key bytes, 0xFD), which ASCII decoding turns
    /// into question marks. The client sets this to its token decoder; without one, chat still reads as
    /// plain text so the protocol layer keeps working standalone.
    public static System.Func<byte[], string>? ChatTextDecoder;

    static string ChatText(ReadOnlySpan<byte> b, int off, int max)
    {
        if (ChatTextDecoder is null) return Str(b, off, max);
        if (off >= b.Length) return "";
        int end = off;
        while (end < b.Length && end < off + max && b[end] != 0) end++;
        try { return ChatTextDecoder(b[off..end].ToArray()); }
        catch { return Str(b, off, max); }
    }

    static string Str(ReadOnlySpan<byte> b, int off, int max)
    {
        if (off >= b.Length) return "";
        int end = off;
        while (end < b.Length && end < off + max && b[end] != 0) end++;
        return System.Text.Encoding.ASCII.GetString(b[off..end]);
    }

    // s2c 0x105 BAZAAR_LIST — one item of the player bazaar we're browsing (server layout: Price@body0 u32,
    // ItemNum@4 u32, TaxRate@8 u16, ItemNo@10 u16, ItemIndex@12 u8). Feeds the bot-to-bot item handoff.
    static void BazaarItem(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 17) return;
        uint price = U32(b, 4);
        uint num = U32(b, 8);
        ushort itemNo = U16(b, 14);
        byte idx = b[16];
        w.BazaarList[idx] = (itemNo, price, num);
        Log.Info($"[bazaar] browse: slot {idx} = item {itemNo} x{num} @ {price}g");
    }

    // The rest of 0x04C: AucWorkIndex@5 names one of your seven sale slots, and GP_AUC_BOX Parcel@20 holds
    // that listing. Parcel: Stat@20, ItemIndex@22, Name[16]@24, ItemNo@40, ItemQuantity@42, ItemCategory@43,
    // Price@44, MarketNo@48, LotNo@52, TimeStamp@56. A WorkCheck (0x0A) answers once per slot, so index by
    // AucWorkIndex rather than appending. Short packets (a plain command ack) carry no Parcel.
    static void AuctionSaleSlot(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 8) return;
        byte cmd = b[4], slot = b[5];
        w.LastAuctionReply = (cmd, b[6], b[7], System.Environment.TickCount64);
        if (b.Length < 60) return;
        byte stat = b[20];
        ushort itemNo = U16(b, 40);
        if (stat == 0 && itemNo == 0) w.AuctionSales.Remove(slot);
        else w.AuctionSales[slot] = (itemNo, b[42], U32(b, 44), stat);
        Log.Info($"[auction] cmd 0x{cmd:X2} slot {slot}: item {itemNo} x{b[42]} @ {U32(b, 44)}g stat={stat}");
    }

    // 0x063 GP_SERV_COMMAND_MISCDATA: a tagged union. type u16@4 selects the payload; only the two the
    // client shows are read here. Merits (0x02): limitPoints u16@8, then a bitfield u16@10 holding
    // meritPoints:7, bluBonus:6, canUseMeritMode:1, xpCapped:1, meritMode:1, then maxMeritPoints u8@12.
    // JobPoints (0x05): access u8@8, then 24 x (capacity u16, current u16, spent u16) from @12, job 1 first.
    // StatusIcons (0x09): icons u16[32]@8 (full-width ids, 0x00FF = empty) and expiry u32[32]@72.
    static void MiscData(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 8) return;
        ushort type = U16(b, 4);
        if (type == 0x02)
        {
            if (b.Length < 13) return;
            w.LimitPoints = U16(b, 8);
            ushort bits = U16(b, 10);
            w.MeritPoints = (byte)(bits & 0x7F);
            w.MeritModeEnabled = (bits & 0x8000) != 0;   // bit 15; bit 14 is xpCappedOrMeritMode
            w.MaxMeritPoints = b[12];
            Log.Info($"[merits] {w.MeritPoints}/{w.MaxMeritPoints} merits, {w.LimitPoints} limit points, mode={w.MeritModeEnabled}");
        }
        else if (type == 0x05)
        {
            if (b.Length < 12 + 24 * 6) return;
            w.JobPointsUnlocked = b[8] != 0;
            for (int i = 0; i < 24; i++)
            {
                int o = 12 + i * 6;
                w.JobPointPools[(byte)(i + 1)] = (U16(b, o), U16(b, o + 2), U16(b, o + 4));
            }
            Log.Info($"[jobpoints] access={w.JobPointsUnlocked}");
        }
        else if (type == 0x09)
        {
            // StatusIcons: the modern, better source for the buff bar. Icon ids are FULL WIDTH here
            // (uint16 icons[32]@8), so nothing has to be recombined the way 0x037 does, and each one comes
            // with an expiry (uint32 timestamps[32]@72) which is the only place a buff duration is sent at
            // all. 0x00FF marks an empty slot, matching the 255 the rest of the client already treats as
            // empty. 0x037 keeps its own decode as the fallback: both write the same array and both are
            // correct, so whichever arrives last is fine.
            if (b.Length < 72 + 32 * 4) return;
            for (int i = 0; i < 32; i++)
            {
                w.StatusIcons[i] = U16(b, 8 + i * 2);
                w.StatusExpiry[i] = U32(b, 72 + i * 4);
            }
        }
    }

    // 0x08C GP_SERV_COMMAND_MERIT: merit_count u16@4, then merit_count x merit_t (index u16, next u8,
    // count u8) from @8. Sent in batches when the merit screen opens and again after each spend.
    static void MeritList(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 8) return;
        int n = U16(b, 4);
        for (int i = 0; i < n; i++)
        {
            int o = 8 + i * 4;
            if (o + 4 > b.Length) break;
            w.Merits[U16(b, o)] = (b[o + 2], b[o + 3]);
        }
        Log.Info($"[merits] {n} merit row(s), {w.Merits.Count} known");
    }

    // 0x08D GP_SERV_COMMAND_JOB_POINTS: 64 fixed jobpoint_t from @4, each a packed u32 of
    // index:5, job_no:11, next:10, level:6. A zero job_no is an unused slot. The wire index is the
    // JOBPOINT_TYPE offset within the job's category, so the full type is category base + index.
    static void JobPointList(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 4 + 64 * 4) return;
        for (int i = 0; i < 64; i++)
        {
            uint v = U32(b, 4 + i * 4);
            ushort job = (ushort)((v >> 5) & 0x7FF);
            if (job == 0 || job > 22) continue;
            ushort index = (ushort)(v & 0x1F);
            ushort next = (ushort)((v >> 16) & 0x3FF);
            byte level = (byte)((v >> 26) & 0x3F);
            w.JobPoints[(ushort)(job * 0x20 + index)] = ((byte)job, next, level);
        }
        Log.Info($"[jobpoints] {w.JobPoints.Count} gift row(s)");
    }

    // 0x057 GP_SERV_COMMAND_WEATHER: StartTime u32@4, WeatherNumber u16@8, WeatherOffsetTime u16@10.
    static void WeatherChange(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 12) return;
        w.WeatherChangeTime = U32(b, 4);
        w.Weather = U16(b, 8);
        Log.Info($"[weather] now {w.Weather} (changes at {w.WeatherChangeTime})");
    }

    // 0x0AE GP_SERV_COMMAND_MOUNT_DATA: MountDataTbl[8], a bitmask over MOUNTTYPE where bit 0 is chocobo.
    static void MountData(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 12) return;
        for (int i = 0; i < 8; i++) w.MountBits[i] = b[4 + i];
        w.MountDataKnown = true;
        int n = 0;
        for (int i = 0; i < 38; i++) if (w.HasMount(i)) n++;
        Log.Info($"[mounts] {n} mount(s) unlocked");
    }

    // 0x05E GP_SERV_COMMAND_CONQUEST. The struct's own padding names give the absolute offsets away:
    // Balance@4, Alliance@5, padding06@6, Regions[27]@0x1A (4 bytes each: influence with beastmen, influence
    // without, graphic, owner), then CurrentRegion{Sandoria,Bastok,Windurst}@0x86..0x88, their percentages
    // @0x89..0x8B, NextTally@0x8C, padding8D@0x8D, ConquestPoints@0x90, CurrentRegionBeastmen@0x94.
    // Besieged follows: overview@0xA0 then three strongholds, then ImperialStanding@0xB0.
    static void Conquest(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 0x95) return;
        w.ConquestBalance = b[4];
        w.ConquestAlliance = b[5];
        for (int i = 0; i < 27; i++)
        {
            int o = 0x1A + i * 4;
            if (o + 4 > b.Length) break;
            w.ConquestRegions[i] = (b[o], b[o + 1], b[o + 2], b[o + 3]);
        }
        w.ConquestSandoriaPct = b[0x89];
        w.ConquestBastokPct = b[0x8A];
        w.ConquestWindurstPct = b[0x8B];
        w.ConquestNextTally = b[0x8C];
        w.ConquestPoints = U32(b, 0x90);
        if (b.Length >= 0xB4) w.ImperialStanding = U32(b, 0xB0);
        w.ConquestKnown = true;
        Log.Info($"[conquest] points={w.ConquestPoints} tally in {w.ConquestNextTally} " +
                 $"pct S{w.ConquestSandoriaPct}/B{w.ConquestBastokPct}/W{w.ConquestWindurstPct}");
    }

    // 0x115 GP_SERV_COMMAND_FISH: stamina@4, arrow_delay@6, regen@8, move_frequency@10, arrow_damage@12,
    // arrow_regen@14, time@16, angler_sense@18, intuition@20. Sent when something takes the hook.
    static void FishGame(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 24) return;
        w.FishGame = (U16(b, 4), U16(b, 6), U16(b, 8), U16(b, 10), U16(b, 12), U16(b, 14), U16(b, 16), b[18], U32(b, 20));
        w.FishOnLine = true;
        Log.Info($"[fish] hooked: stamina={w.FishGame.stamina} time={w.FishGame.time}s sense={w.FishGame.anglerSense}");
    }

    // 0x0AA magic_data: MagicDataTbl (m_SpellList bitmap) right after the 4-byte header.
    static void MagicData(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length <= 4) return;
        w.KnownSpellBits = b[4..].ToArray();
    }

    // 0x00D/0x00E entity update (entity_update.cpp, GP_SERV_CHAR_NPC): UniqueNo@4, ActIndex@8,
    // updatemask@0x0A (POS=0x01, STATUS=0x02, HP=0x04, NAME=0x08, LOOK=0x10). POS: rot@0x0B, x@0x0C,
    // y@0x10 (vertical), z@0x14. STATUS: claim target@0x2C. HP block: HPP@0x1E, mobHpFlag@0x25,
    // namePrefix@0x27, allegiance@0x29. Fields are only present when their mask bit is set, so gate each
    // block on the mask and let type/allegiance persist across pos-only updates.
    //
    // Two fields sit at DIFFERENT offsets in the two packets, because GP_SERV_CHAR_PC carries PC-only
    // fields the NPC packet does not: the model is at 0x30 for an NPC and 0x48 for a PC, and the name is at
    // 0x34 for an NPC and 0x5A for a PC. Both are handled below.
    static void EntityUpdate(ReadOnlySpan<byte> b, WorldState w, bool isPc)
    {
        if (b.Length < 0x0B) return;
        uint id = U32(b, 4);
        if (!w.Entities.TryGetValue(id, out var e)) { e = new Entity { Id = id }; w.Entities[id] = e; }
        byte mask = b[0x0A];
        if (b.Length >= 10) e.Index = U16(b, 8);

        if ((mask & 0x01) != 0 && b.Length >= 0x18)        // UPDATE_POS
        {
            e.Rotation = b[0x0B];
            e.X = F32(b, 0x0C); e.Y = F32(b, 0x10); e.Z = F32(b, 0x14);
        }
        if ((mask & 0x04) != 0 && b.Length > 0x29)         // UPDATE_HP -> hp% (+ NPC type/allegiance)
        {
            e.Hpp = b[0x1E];
            if (!isPc)                                     // 0x27/0x29 are NPC-layout fields; for a PC those
            {                                              // bytes are Flags1/2 bits — garbage as type data
                e.NamePrefix = b[0x27];
                e.Allegiance = b[0x29];
                e.TypeKnown = true;
            }
        }
        // 0x2C is the claim/battle target. Read under UPDATE_STATUS, which is the mask bit the server
        // actually writes it under (entity_update.cpp guards ref<uint32>(0x2C) = PMob->m_OwnerID.id with
        // UPDATE_STATUS, not UPDATE_HP). Reading it on the HP bit worked only because the server keeps one
        // packet buffer per entity and the old value survives, which is luck, not a guarantee.
        if ((mask & 0x02) != 0 && b.Length >= 0x30) e.BtTargetId = U32(b, 0x2C);
        // UPDATE_LOOK. The appearance block sits at a DIFFERENT offset in the two packets, the same way the
        // name does, and for the same reason: GP_SERV_CHAR_PC carries a pile of PC-only fields between the
        // claim target and the model. NPC (0x00E): look_t at 0x30. PC (0x00D): CostumeId@0x30,
        // BallistaInfo@0x32, Flags4@0x33, CustomProperties[2]@0x34, PetActIndex@0x3C, MonstrosityFlags@0x3E,
        // MonstrosityNameId1/2@0x40, Flags5@0x42, ModelHitboxSize@0x43, Flags6@0x44, and only then
        // GrapIDTbl[9]@0x48. The anchor that pins this is the PC name at 0x5A, which is live-verified, and
        // 0x5A minus the 18-byte table is exactly 0x48. Reading a PC's look at 0x30 was reading its costume
        // id and custom properties as race, face and gear.
        if ((mask & 0x10) != 0)
        {
            int lookOff = isPc ? 0x48 : 0x30;
            if (isPc && b.Length >= lookOff + 18)
            {
                // A PC has no look_t size field here: the server puts it in Flags1.GraphSize (bits 9-10 of
                // Flags1@0x20), and GrapIDTbl starts at the face/race pair.
                var lk = new EntityLook { Type = (ushort)((U32(b, 0x20) >> 9) & 0x3), Known = true };
                lk.Face = b[lookOff]; lk.Race = b[lookOff + 1];
                lk.Head = U16(b, lookOff + 2); lk.Body = U16(b, lookOff + 4);
                lk.Hands = U16(b, lookOff + 6); lk.Legs = U16(b, lookOff + 8);
                lk.Feet = U16(b, lookOff + 10); lk.Main = U16(b, lookOff + 12);
                lk.Sub = U16(b, lookOff + 14); lk.Ranged = U16(b, lookOff + 16);
                e.Look = lk;
            }
            else if (!isPc && b.Length >= 0x34)
            {
                var lk = new EntityLook { Type = U16(b, 0x30), Known = true };
                if (lk.Type == 0) { lk.ModelId = U16(b, 0x32); }
                else if (b.Length >= 0x44)                 // EQUIPPED / CHOCOBO: race+face + 8 gear ids
                {
                    lk.Face = b[0x32]; lk.Race = b[0x33];
                    lk.Head = U16(b, 0x34); lk.Body = U16(b, 0x36); lk.Hands = U16(b, 0x38); lk.Legs = U16(b, 0x3A);
                    lk.Feet = U16(b, 0x3C); lk.Main = U16(b, 0x3E); lk.Sub = U16(b, 0x40); lk.Ranged = U16(b, 0x42);
                }
                e.Look = lk;
            }
        }
        // UPDATE_NAME: the ascii name offset DIFFERS by packet. NPC (0x00E): @0x34. PC (GP_SERV_CHAR_PC
        // 0x00D): @0x5A — after CostumeId/Flags4-6/GrapIDTbl[9] (server char_update.cpp struct). Reading PCs
        // at 0x34 yielded garbage -> PC names NEVER populated -> InviteIfPresent found nobody (live trio bug).
        int nameOff = isPc ? 0x5A : 0x34;
        if ((mask & 0x08) != 0 && b.Length > nameOff)
        {
            int end = nameOff;
            while (end < b.Length && end < nameOff + 16 && b[end] != 0) end++;
            if (end > nameOff) e.Name = System.Text.Encoding.ASCII.GetString(b[nameOff..end]);
        }
        e.LastSeenMs = w.NowMs;
    }

    // 0x01b JOB_INFO (s2c/0x01b_job_info.h, GP_MYROOM_DANCER): mjob@8, sjob@11,
    // job_lev[16]@16 (level per job), bp_base[7]@32 (STR..CHR), hpmax@60(i32), mpmax@64(i32).
    static void JobInfo(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 68) return;
        w.MainJob = b[8];
        w.SubJob = b[11];
        if (w.MainJob < 16) w.MainJobLevel = b[16 + w.MainJob];
        if (w.SubJob < 16) w.SubJobLevel = b[16 + w.SubJob];
        for (byte j = 1; j < 16; j++) w.JobLevels[j] = b[16 + j];   // full per-job table (seesaw leveling reads it)
        for (int i = 0; i < 7; i++) w.Stats[i] = U16(b, 32 + i * 2);
        w.MaxHp = (int)U32(b, 60);
        w.MaxMp = (int)U32(b, 64);
    }

    // 0x037 CCharStatusPacket (GP_SERV_SERVERSTATUS, char_status.cpp): BufStatus[32]@4,
    // UniqueNo@36, Flags0@40 (uint32 bitfield; hpp = bits 16-23), server_status@48.
    static void CharStatus(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 52) return;
        uint who = U32(b, 36);
        if (who != w.MyId) return;            // only track our own char for now
        uint flags0 = U32(b, 40);
        w.Hpp = (byte)((flags0 >> 16) & 0xFF);
        w.VisibleGmLevel = (byte)((flags0 >> 29) & 0x7);   // flags0_t.GmLevel:3 (top bits) — !togglegm visibility
        w.ServerStatus = b[48];
        // Status effect ids: BufStatus[32]@0x04 holds the LOW BYTE of each id, and BufStatusBits@0x4C holds
        // two bits per slot that carry the rest (bit 2i means add 256, bit 2i+1 means add 512, per the
        // server's own packing in status_effect_container.cpp). Without the high bits every effect from 256
        // up reads as a different effect entirely, so the buff bar showed the wrong icon for all of them.
        // The 0x4C offset is pinned by the server's ref<uint8>(0x5C) = 0x7B wardrobe write, which lands in
        // Flags6 exactly where this layout puts it.
        ulong hi = b.Length >= 0x54 ? BinaryPrimitives.ReadUInt64LittleEndian(b[0x4C..]) : 0;
        DecodeStatusIcons(b.Slice(4, 32), hi, w.StatusIcons);
    }

    // 0x0DC GP_SERV_COMMAND_GROUP_SOLICIT_REQ: another PC invited us to a party. Inviter name is sName@0x0C
    // (16 bytes, not always null-terminated). Flag the pending invite; the brain answers with 0x074.
    static void PartyInvite(ReadOnlySpan<byte> b, WorldState w)
    {
        w.PartyInvitePending = true;
        if (b.Length >= 0x1C) w.PartyInviterName = System.Text.Encoding.ASCII.GetString(b.Slice(0x0C, 16)).Split('\0')[0].Trim();
    }

    // 0x00A GP_SERV_COMMAND_LOGIN — zone-in. Body offsets (after 4-byte GP_SERV_HEADER), from
    // s2c/0x00a_login.h GP_SERV_POS_HEAD{ UniqueNo@4, ActIndex@8, pad@10, dir@11, x@12, z@16, y@20 }.
    // y is the VERTICAL axis in LSB; z is horizontal. (The "small value = vertical" heuristic is
    // unreliable and mislabeled this before — proven via NavMesh.NearestDetour: only x@12,z@16,y@20
    // lands on the mesh.) WorldState is (X, Y=vertical, Z) to match the navmesh + entity_update.
    static void ZoneIn(ReadOnlySpan<byte> b, WorldState w)
    {
        // Per-zone state does not carry across a zone line: drop any open shop and the current target.
        // Party, buffs and inventory DO persist across zones, so they are left alone; the next 0x037
        // refreshes status icons.
        //
        // Entities are deliberately NOT cleared here. 0x00A is not a "you are about to zone" signal, it is
        // part of the zone-in burst, and the server packs it into the SAME datagram as the entity data it
        // is answering with: a live capture had 0x00D (self) at offset 0 and 0x00A at offset 240 of one
        // 525-byte frame. Clearing on 0x00A therefore wiped the entity table microseconds after it was
        // filled, and since the server sends no further 0x00E once you are standing still, it stayed empty
        // for the whole session. Dropping stale entities belongs to the zone CHANGE path, which already
        // does it: MapConnection.DoZoneChange clears them on 0x00B before re-running this handshake.
        w.Shop.Clear();
        w.CurrentTargetId = 0;
        w.ConTargetId = 0;
        w.MyId = U32(b, 4);
        // Drop the old zone's entities but NOT ourselves. 0x00A is not purely a "you crossed a line"
        // signal: the server packs it into the same datagram as the zone-in char data it is answering
        // with, and a live capture had 0x00D (self) at offset 0 with 0x00A at offset 240 of one frame.
        // Clearing the whole table here therefore deleted the player microseconds after it was created,
        // and since nothing re-sends it while you stand still, the table stayed empty for the session.
        // Everything that is genuinely per-zone still goes, so a stale mob never survives the line.
        foreach (var staleId in System.Linq.Enumerable.ToArray(w.Entities.Keys))
            if (staleId != w.MyId) w.Entities.Remove(staleId);
        if (b.Length >= 10) w.MyIndex = U16(b, 8);   // ActIndex = our targid, for self-targeted job abilities
        if (b.Length >= 24)
        {
            if (Environment.GetEnvironmentVariable("XI_DEBUG") == "1")
                Log.Info($"    [0x00A floats] x@12={F32(b,12):F3} z@16={F32(b,16):F3} y@20={F32(b,20):F3}");
            // Vertical into w.Y, horizontal z into w.Z, the SAME arrangement entity updates use. The server
        // writes ".z = PChar->loc.p.y, // Not a typo" here (0x00a_login.cpp), so @16 is the vertical and
        // @20 is the horizontal z, exactly like entity_update.cpp's ref<float>(0x10) = loc.p.y.
        // This used to land the vertical in w.Z for the self only, which left one WorldState carrying two
        // different meanings for the same two fields depending on whose position it was. BuildPos reads
        // w.Y as the vertical, so any session that did not overwrite these before the next 0x015 went out
        // told the server its height was its z, and the two came back transposed on the following login.
        w.X = F32(b, 12); w.Y = F32(b, 16); w.Z = F32(b, 20);
        }
        // The Vana'diel clock, the zone's weather and its five BGM slots all ride the zone-in packet.
        // Offsets follow GP_SERV_COMMAND_LOGIN after the 44-byte PosHead: ZoneNo@48, GameTime@60,
        // MapNumber@66, MusicNum[5]@86, WeatherNumber@104, WeatherNumber2@106, WeatherTime@108.
        if (b.Length >= 64) { w.GameTime = U32(b, 60); w.GameTimeRecvMs = w.NowMs; w.GameTimeKnown = true; }
        if (b.Length >= 68) w.MapNumber = U16(b, 66);
        if (b.Length >= 96) for (int i = 0; i < 5; i++) w.ZoneMusic[i] = U16(b, 86 + i * 2);
        if (b.Length >= 112)
        {
            w.Weather = U16(b, 104);
            w.Weather2 = U16(b, 106);
            w.WeatherChangeTime = U32(b, 108);
        }
        if (b.Length >= 112)
            Log.Info($"[zone-in] vana {w.VanaHour:00}:{w.VanaMinute:00} day={w.VanaDay} " +
                     $"weather={w.Weather}/{w.Weather2} music=[{string.Join(",", w.ZoneMusic)}]");

        // Zone id at offset 48. Reflect it as-is (including 0) — masking a 0 hid that a homepoint with no
        // home point set warps the char into zone-0 limbo. ZoneNo=0 here = unset home point / limbo.
        if (b.Length >= 52) w.ZoneId = (ushort)U32(b, 48);
        // THE ZONE-IN EVENT ID RIDES THIS PACKET (server s2c 0x00A: EventPara@100 = currentEvent->eventId,
        // set whenever onZoneIn returns a cutscene — the same branch that logs the char in at status=4/
        // ANIMATION_EVENT). This is what the retail client reads; we blind-swept KnownBlockers for months
        // while every stuck "no parsed id" login (Windurst 367, Bastok 22, ...) carried its own answer at
        // offset 100. 0 = no pending event (the builder zero-fills when eventId == -1).
        if (b.Length >= 104)
        {
            ushort evt = U16(b, 100);
            if (evt is > 0 and < 0xFFFF)
            {
                w.EventId = evt;
                w.EventActive = true;
                Log.Info($"[zone-in] PENDING EVENT {evt} (0x00A EventPara@100) — finishable BY ID, no sweep");
            }
        }
        // Self appearance rides the zone-in as GrapIDTbl[9] at 68, right after MapNumber and right before
        // MusicNum[5] at 86, which both bracket it. Located by the tag signature rather than the offset so
        // a layout shift cannot silently decode the wrong bytes as a face.
        for (int o = 24; o + 18 <= b.Length; o += 2)
        {
            if (!ReadGrapIdTbl(b, o, w)) continue;
            Log.Info($"[zone-in] self look: race={w.MyLook.Race} face={w.MyLook.Face} body={w.MyLook.Body}");
            break;
        }
        Log.Info($"[zone-in] len={b.Length} zone@48={w.ZoneId}");
        w.InZone = true;
    }

    // Event start. 0x32 EVENT: UniqueNo@4, ActIndex@8, EventNum@10, EventPara(id)@12.
    // 0x34 EVENTNUM: UniqueNo@4, num[8]@8 (32B), ActIndex@40, EventNum@42, EventPara(id)@44.
    // 0x036/0x027/0x043 GP_SERV_COMMAND_TALKNUM and friends, and 0x02A TALKNUMWORK. Nothing here carries
    // text: the server sends a message number and the client looks it up in the zone's dialog table. Both
    // shapes are the same fields in a different order, so one parser reads both.
    // 0x009 GP_SERV_COMMAND_MESSAGE: UniqueNo@4, ActIndex@8, MesNo@10, Attr@12, then a 128-byte Data blob
    // the server fills with pre-formatted text for a few messages. 0x053 GP_SERV_COMMAND_SYSTEMMES:
    // para@4, para2@8, Number@12. Both index the global system table, not the zone bank.
    static void SystemMessage(ReadOnlySpan<byte> b, WorldState w, bool numbered)
    {
        if (b.Length < 16) return;
        if (numbered)
            w.AddZoneMessage(new ZoneMessage(0, 0, U16(b, 12), 0, new[] { (int)U32(b, 4), (int)U32(b, 8), 0, 0 }, Table: MessageTable.System));
        else
            w.AddZoneMessage(new ZoneMessage(U32(b, 4), U16(b, 8), U16(b, 10), b[12], new int[4], Table: MessageTable.System));
    }

    // 0x02D GP_SERV_COMMAND_BATTLE_MESSAGE2. Same fields as 0x029 in a DIFFERENT order: here the ActIndex
    // pair sits BEFORE Data/Data2 rather than after, so UniqueNoCas@4, UniqueNoTar@8, ActIndexCas@12,
    // ActIndexTar@14, Data@16, Data2@20, MessageNum@24, Type@26. MessageNum is a MsgBasic id, which is the
    // combat table, not the system one the 0x029 header's type name suggests.
    static void BattleMessage2(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 28) return;
        w.AddZoneMessage(new ZoneMessage(U32(b, 4), U16(b, 12), U16(b, 24), b[26],
                                         new[] { (int)U32(b, 16), (int)U32(b, 20), 0, 0 },
                                         Table: MessageTable.Battle));
    }

    /// Rebuild 32 status effect ids from the split encoding the server uses in BOTH 0x037 (our own) and
    /// 0x076 (a party member's): the low byte of each id in a 32-byte table, and two bits per slot in a
    /// 64-bit word, where the first adds 256 and the second adds 512. One decoder, because getting it
    /// wrong in one place and right in the other would be worse than getting it wrong in both.
    static void DecodeStatusIcons(ReadOnlySpan<byte> low, ulong hi, ushort[] into)
    {
        for (int i = 0; i < 32 && i < into.Length; i++)
        {
            ushort id = i < low.Length ? low[i] : (ushort)255;
            if (id != 0 && id != 255)
            {
                if ((hi & (1UL << (i * 2))) != 0) id += 256;
                if ((hi & (1UL << (i * 2 + 1))) != 0) id += 512;
            }
            into[i] = id;
        }
    }

    // The player-bazaar replies, which all end in a line the player needs to read and none of which were
    // handled. 0x106 BAZAAR_BUY is the result of buying (State@4: 0 OK, 1 error, 2 the bazaar ended),
    // 0x107 BAZAAR_CLOSE is the bazaar you were browsing shutting (sName@4), 0x108 BAZAAR_SHOPPING is
    // somebody browsing YOURS (UniqueNo@4, State@8, ActIndex@14, sName@16), 0x109 BAZAAR_SELL is a sale
    // from your bazaar (ItemNum@8, sName@16, ItemIndex@32) and 0x10A BAZAAR_SALE names the item that sold
    // (ItemNum@4 as a u32, so ItemNo is at 8 and the name at 10, NOT at 6 and 8: the quantity is four
    // bytes wide and reading the item id inside it produced quantities in the hundreds of millions).
    static void BazaarEvent(ReadOnlySpan<byte> b, WorldState w, int opcode)
    {
        switch (opcode)
        {
            case 0x106 when b.Length >= 24:
                w.AddChat(0, "", U32(b, 4) switch
                {
                    0 => $"You buy the item from {Str(b, 8, 16)}'s bazaar.",
                    1 => $"You could not buy from {Str(b, 8, 16)}'s bazaar.",
                    _ => $"{Str(b, 8, 16)}'s bazaar has closed.",
                }, w.NowMs);
                break;
            case 0x107 when b.Length >= 20:
                w.AddChat(0, "", $"{Str(b, 4, 16)}'s bazaar has closed.", w.NowMs);
                break;
            case 0x108 when b.Length >= 32:
                // State 0 Enter, 1 Exit, 2 End. Knowing someone is looking is the point of a bazaar.
                w.BazaarShopper = U32(b, 8) == 0 ? Str(b, 16, 16) : "";
                if (w.BazaarShopper.Length > 0)
                    w.AddChat(0, "", $"{w.BazaarShopper} is looking at your bazaar.", w.NowMs);
                break;
            case 0x109 when b.Length >= 36:
                w.AddChat(0, "", $"{Str(b, 16, 16)} bought {U32(b, 8)} of your item.", w.NowMs);
                break;
            case 0x10A when b.Length >= 26:
                w.AddChat(0, "", $"You sold {U32(b, 4)} of item {U16(b, 8)} to {Str(b, 10, 16)}.", w.NowMs);
                break;
        }
    }

    // 0x083 GUILD_BUYLIST and 0x085 GUILD_SELLLIST: thirty GP_GUILD_ITEM rows at 4, each 8 bytes
    // (ItemNo@0, Count@2, Max@3, Price@4 signed), then Count@244 and Stat@245. The two packets share this
    // layout exactly and differ only in which list they fill, so they share the parser.
    static void GuildList(ReadOnlySpan<byte> b, WorldState w, List<(ushort, byte, byte, int)> into)
    {
        if (b.Length < 246) return;
        into.Clear();
        int rows = System.Math.Min((int)b[244], 30);
        for (int i = 0; i < rows; i++)
        {
            int o = 4 + i * 8;
            ushort item = U16(b, o);
            if (item == 0) continue;
            into.Add((item, b[o + 2], b[o + 3], BinaryPrimitives.ReadInt32LittleEndian(b[(o + 4)..])));
        }
    }

    // 0x0C8 GP_SERV_COMMAND_GROUP_TBL: Kind@4, then GroupTbl[20]@8 at 12 bytes each, UniqueNo@+0,
    // ActIndex@+4, a flags byte@+6 (PartyNo:2, PartyLeaderFlg:1, AllianceLeaderFlg:1, then the read flags)
    // and ZoneNo@+8. The whole alliance in one packet, which is the only place the party NUMBER and the
    // leader flags appear: the 0x0DD roster covers our own party and says nothing about either.
    static void GroupTable(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 8 + 12) return;
        w.Alliance.Clear();
        for (int i = 0; i < 20; i++)
        {
            int o = 8 + i * 12;
            if (o + 12 > b.Length) break;
            uint who = U32(b, o);
            if (who == 0) continue;
            byte f = b[o + 6];
            w.Alliance.Add(new AllianceSlot(who, U16(b, o + 4), (byte)(f & 0x3),
                                            (f & 0x4) != 0, (f & 0x8) != 0, U16(b, o + 8)));
        }
        Log.Info($"[alliance] {w.Alliance.Count} member(s)");
    }

    // 0x0CA GP_SERV_COMMAND_INSPECT_MESSAGE: sInspectMessage[123]@4, then a packed byte at 127 carrying
    // BazaarFlag:1, MyFlag:1 and Race:6, then sName[16]@128 and DesignationNo@144. This is the line a
    // player sets for others to see when they check them, and it had nowhere to go.
    static void InspectMessage(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 144) return;
        string name = Str(b, 128, 16);
        if (name.Length == 0) return;
        w.InspectMessages[name] = (Str(b, 4, 123), (b[127] & 0x01) != 0);
    }

    // 0x0F5 GP_SERV_COMMAND_TRACKING_POS: x@4, y@8, z@12, Level@16, ActIndex@18, State@20. The live
    // position of the one mob being tracked, which is separate from the widescan LIST. The axis fields are
    // straight here, so the vertical is the middle one, same as WPOS2.
    static void TrackingPos(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 21) return;
        w.Tracked = (U16(b, 18), b[16], F32(b, 4), F32(b, 8), F32(b, 12), b[20]);
    }

    // 0x111 GP_SERV_COMMAND_ROE_ACTIVELOG: records[64]@4, each a packed u32 of Id:12 and Count:20. The
    // whole set arrives at once, so it REPLACES what was there: an objective that dropped off the list is
    // gone, and merging would leave it on screen forever.
    static void RoeActiveLog(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 4 + 64 * 4) return;
        w.RoeActive.Clear();
        for (int i = 0; i < 64; i++)
        {
            uint v = U32(b, 4 + i * 4);
            int recordId = (int)(v & 0xFFF);
            if (recordId == 0) continue;
            w.RoeActive[recordId] = (int)(v >> 12);
        }
        Log.Info($"[roe] {w.RoeActive.Count} active objective(s)");
    }

    // 0x0D2 GP_SERV_COMMAND_TROPHY_LIST: one treasure-pool slot. TrophyItemNum@4 (quantity),
    // TargetUniqueNo@8 (what dropped it), Gold@12, TrophyItemNo@16, TargetActIndex@18,
    // TrophyItemIndex@20 (which of the ten pool slots). The server calls the pool the "trophy" list.
    static void TrophyList(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 22) return;
        int slot = b[20];
        if (slot is < 0 or > 9) return;
        ushort item = U16(b, 16);
        if (item == 0) { w.Pool[slot] = (0, 0, 0, -1, -1, ""); return; }
        // Keep any lot already recorded for this slot: the server re-sends the listing as lots come in.
        var prev = w.Pool[slot];
        w.Pool[slot] = (item, U32(b, 4), U32(b, 8), prev.Item == item ? prev.MyLot : -1,
                        prev.Item == item ? prev.HighLot : -1, prev.Item == item ? prev.HighName : "");
        Log.Info($"[pool] slot {slot}: item {item} x{U32(b, 4)}");
    }

    // 0x0D3 GP_SERV_COMMAND_TROPHY_SOLUTION: who lotted what. LootUniqueNo@4 (the current high roller),
    // EntryUniqueNo@8 (whoever just acted), LootActIndex@12, LootPoint@14 (the winning roll),
    // EntryActIndex:15 + EntryFlg:1 @16, EntryPoint@18 (that player's roll), TrophyItemIndex@20,
    // JudgeFlg@21, sLootName[16]@22 (the high roller's name). A roll of -1 is a pass.
    static void TrophySolution(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 22) return;
        int slot = b[20];
        if (slot is < 0 or > 9) return;
        var p = w.Pool[slot];
        if (U32(b, 8) == w.MyId) p.MyLot = unchecked((short)U16(b, 18));
        p.HighLot = unchecked((short)U16(b, 14));
        if (b.Length >= 38) p.HighName = Str(b, 22, 16);
        w.Pool[slot] = p;
    }

    /// Field table for the two currency packets, generated from the server's own headers into
    /// data/currencies.json. Transcribing nearly two hundred offsets by hand would have been a hundred
    /// chances to be quietly wrong; generating them means the table is right by construction and can be
    /// regenerated when the server adds a currency.
    public static Dictionary<string, (string Name, int Off, int Width, bool Signed)[]> CurrencyFields = new();

    static void Currencies(ReadOnlySpan<byte> b, WorldState w, int opcode)
    {
        if (!CurrencyFields.TryGetValue($"0x{opcode:X3}", out var fields)) return;
        foreach (var (name, off, width, signed) in fields)
        {
            if (off + width > b.Length) continue;
            long v = width switch
            {
                1 => signed ? (sbyte)b[off] : b[off],
                2 => signed ? BinaryPrimitives.ReadInt16LittleEndian(b[off..]) : U16(b, off),
                _ => signed ? BinaryPrimitives.ReadInt32LittleEndian(b[off..]) : U32(b, off),
            };
            // Only non-zero currencies are kept: a screen listing two hundred zeroes is not a screen.
            if (v != 0) w.Currencies[name] = v;
            else w.Currencies.Remove(name);
        }
    }

    // 0x0CC GP_SERV_COMMAND_LINKSHELL_MESSAGE: two packed bitfield bytes at 4 and 5 (the second carries
    // linkshell_index in its top two bits), seqId@6, sMessage[128]@8, updateTime@136, modifier[16]@140,
    // opType@156, encodedLsName[16]@160. The message of the day, which had nowhere to appear before.
    static void LinkshellMessage(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 144) return;
        int index = (b[5] >> 6) & 0x3;
        if (index > 1) return;
        w.LinkshellMessage[index] = Str(b, 8, 128);
        if (b.Length >= 176) w.LinkshellName[index] = Str(b, 160, 16);
    }

    // 0x076 GP_SERV_COMMAND_GROUP_EFFECTS: Members[5]@4, each 48 bytes, UniqueNo@0, ActIndex@4, Bits@8
    // (u64), Buffs[32]@16. This is how the client knows a party member is silenced or slept, which is the
    // whole basis of playing a support job. 4 + 5 * 48 is 244, the size the server's own comment names.
    static void GroupEffects(ReadOnlySpan<byte> b, WorldState w)
    {
        for (int i = 0; i < 5; i++)
        {
            int o = 4 + i * 48;
            if (o + 48 > b.Length) break;
            uint who = U32(b, o);
            if (who == 0) continue;
            if (!w.PartyMembers.TryGetValue(who, out var pm))
            { pm = new PartyMember { Id = who }; w.PartyMembers[who] = pm; }
            DecodeStatusIcons(b.Slice(o + 16, 32), BinaryPrimitives.ReadUInt64LittleEndian(b[(o + 8)..]), pm.StatusIcons);
            pm.LastSeenMs = w.NowMs;
        }
    }

    // 0x055 GP_SERV_COMMAND_SCENARIOITEM: GetItemFlag[16]@4 (512 bits of what you HOLD), LookItemFlag[16]
    // @68 (512 bits of what you have EXAMINED), TableIndex@132. The server sends one table at a time and
    // there are eight, so a key item id is table * 512 + bit. Both lists matter: a few quests check whether
    // you have looked at a key item, not just whether you have it.
    static void ScenarioItem(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 134) return;
        int table = U16(b, 132);
        if (table is < 0 or > 7) return;
        w.KeyItemHeld[table] = b.Slice(4, 64).ToArray();
        w.KeyItemSeen[table] = b.Slice(68, 64).ToArray();
        int held = 0;
        for (int i = 0; i < 512; i++) if (w.HasKeyItem(table * 512 + i)) held++;
        Log.Info($"[keyitems] table {table}: {held} held");
    }

    // 0x052 GP_SERV_COMMAND_EVENTUCOFF: Mode@4 (u32). 0 Standard restores normal control, 1 is the event
    // receive-pending flag, 2 CancelEvent releases the client from the event, 3 cancels a text or number
    // prompt inside one, 4 releases a fishing lock. This is the AUTHORITATIVE end of an event: until it
    // was parsed the client only knew it had SENT an escape, not that the server had accepted it, and a
    // refused escape left it believing it was free while the server still held it in the event.
    static void EventUcOff(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 8) return;
        uint mode = U32(b, 4);
        if (mode is 0 or 2)
        {
            if (w.EventActive) Log.Info($"[event] server released event {w.EventId} (mode {mode})");
            w.EventActive = false;
            w.EventId = 0;
            w.EventNpcId = 0;
            w.EventNpcIndex = 0;
        }
    }

    // 0x065 GP_SERV_COMMAND_WPOS2: x@4, y@8, z@12, UniqueNo@16, ActIndex@20, Mode@22, dir@23. The server
    // MOVING something, which is how a cutscene warp or a forced reposition arrives. Unparsed, the client
    // kept rendering the old position and only caught up on the next ordinary update.
    //
    // The axis fields are straight here (loc.p.x, loc.p.y, loc.p.z in order), so the VERTICAL is at 8. That
    // is the entity convention; the self fields are stored the other way round, which is why the two
    // branches below differ. VELLICHOR_AXISTEST pins that.
    static void WarpPos(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 24) return;
        float x = F32(b, 4), vertical = F32(b, 8), horizZ = F32(b, 12);
        uint who = U32(b, 16);
        if (who == w.MyId)
        {
            w.X = x; w.Y = vertical; w.Z = horizZ;   // same fields as the entity branch below
            w.Rotation = b[23];
            Log.Info($"[warp] server moved us to ({x:0},{vertical:0},{horizZ:0})");
        }
        else if (w.Entities.TryGetValue(who, out var e))
        {
            e.X = x; e.Y = vertical; e.Z = horizZ;
            e.Rotation = b[23];
            e.LastSeenMs = w.NowMs;
        }
    }

    // 0x05F GP_SERV_COMMAND_MUSIC: Slot@4 (u16), MusicNum@6. One slot of the eight changing mid-session,
    // which is how battle music starts and stops. The zone-in only carries the first five.
    static void MusicChange(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 8) return;
        int slot = U16(b, 4);
        if (slot < w.ZoneMusic.Length) w.ZoneMusic[slot] = U16(b, 6);
    }

    // 0x0F9 GP_SERV_COMMAND_RES: UniqueNo@4, ActIndex@8, type@10 (0 homepoint, 1 raise, 2 tractor). The
    // server sends it when a raise or tractor lands on our corpse, and it is the only notice we get; the
    // reply goes back on 0x01A with the matching menu category.
    static void ResOffer(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 12) return;
        w.ResOfferFrom = U32(b, 4);
        w.ResOffer = U16(b, 10);
        Log.Info($"[res] offer type={w.ResOffer} from 0x{w.ResOfferFrom:X}");
    }

    // 0x058 GP_SERV_COMMAND_ASSIST: UniqueNo@4 (who we assisted), AssistNo@8 (what THEY are targeting),
    // ActIndex@12. Adopting their target is the whole point of /assist.
    static void Assist(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 14) return;
        uint theirTarget = U32(b, 8);
        if (theirTarget != 0) w.CurrentTargetId = theirTarget;
        Log.Info($"[assist] now targeting 0x{theirTarget:X}");
    }

    // 0x021 GP_SERV_COMMAND_ITEM_TRADE_REQ: UniqueNo@4, ActIndex@8. Another player has asked to trade.
    static void TradeReq(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 10) return;
        w.TradePartnerId = U32(b, 4);
        w.TradePartnerIndex = U16(b, 8);
        w.TradeRequested = true;
        Log.Info($"[trade] request from 0x{w.TradePartnerId:X}");
    }

    // 0x022 GP_SERV_COMMAND_ITEM_TRADE_RES: UniqueNo@4, Kind@8 (u32), ActIndex@12. Kind 0 Start opens the
    // window, 1 Cancell closes it, 2 Make is the partner confirming, 3 MakeCancell is them unconfirming,
    // and 4 and up are errors, all of which end the trade.
    static void TradeRes(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 14) return;
        uint kind = U32(b, 8);
        w.TradePartnerId = U32(b, 4);
        w.TradePartnerIndex = U16(b, 12);
        switch (kind)
        {
            case 0: w.TradeOpen = true; w.TradeRequested = false; w.TradePartnerConfirmed = false; break;
            case 2: w.TradePartnerConfirmed = true; break;
            case 3: w.TradePartnerConfirmed = false; break;
            default: w.TradeReset(); break;                // cancelled or refused
        }
        Log.Info($"[trade] state kind={kind} open={w.TradeOpen} theirsConfirmed={w.TradePartnerConfirmed}");
    }

    // 0x023 GP_SERV_COMMAND_ITEM_TRADE_LIST: ItemNum@4, TradeCounter@8, ItemNo@10, ItemFreeSpaceNum@12,
    // TradeIndex@13. One slot of what the OTHER side is offering.
    static void TradeTheirItem(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 14) return;
        w.TradeCounter = U16(b, 8);
        int slot = b[13];
        if (slot < w.TradeTheirs.Length) w.TradeTheirs[slot] = (U16(b, 10), U32(b, 4));
    }

    // 0x025 GP_SERV_COMMAND_ITEM_TRADE_MYLIST: ItemNum@4, ItemNo@8, TradeIndex@10, ItemIndex@11. The server
    // confirming what WE put up, which is the only authority on it: our own send can be refused.
    static void TradeMyItem(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 12) return;
        int slot = b[10];
        if (slot < w.TradeMine.Length) w.TradeMine[slot] = (U16(b, 8), U32(b, 4));
    }

    // GrapIDTbl[9]: [0] = (race << 8) | face, [1..8] = equipment tagged head+0x1000 .. ranged+0x8000.
    // ONE decoder, because the same table arrives in two packets: on the zone-in (0x00A) and again in
    // 0x051 GRAP_LIST every time the character's appearance changes. Returns false when the tags are not
    // there, which is what makes it safe to scan with.
    static bool ReadGrapIdTbl(ReadOnlySpan<byte> b, int o, WorldState w)
    {
        if (o < 0 || o + 18 > b.Length) return false;
        if ((U16(b, o + 2) >> 12) != 1 || (U16(b, o + 4) >> 12) != 2 || (U16(b, o + 6) >> 12) != 3
            || (U16(b, o + 8) >> 12) != 4 || (U16(b, o + 10) >> 12) != 5) return false;
        ushort g0 = U16(b, o);
        byte race = (byte)(g0 >> 8);
        if (race is < 1 or > 8) return false;
        w.MyLook = new EntityLook
        {
            Known = true, Type = 1, Race = race, Face = (byte)(g0 & 0xFF),
            Head = (ushort)(U16(b, o + 2) & 0x0FFF), Body = (ushort)(U16(b, o + 4) & 0x0FFF),
            Hands = (ushort)(U16(b, o + 6) & 0x0FFF), Legs = (ushort)(U16(b, o + 8) & 0x0FFF),
            Feet = (ushort)(U16(b, o + 10) & 0x0FFF), Main = (ushort)(U16(b, o + 12) & 0x0FFF),
            Sub = (ushort)(U16(b, o + 14) & 0x0FFF), Ranged = (ushort)(U16(b, o + 16) & 0x0FFF),
        };
        return true;
    }

    // 0x051 GP_SERV_COMMAND_GRAP_LIST: GrapIDTbl[9]@4. The server sends this every time the character's
    // appearance changes, which is the ONLY way the local player's model learns about a gear swap after
    // zone-in. Without it the character kept whatever it wore when it zoned in, no matter what it equipped,
    // which matters for a client whose point is running a gear-swapping addon.
    static void GrapList(ReadOnlySpan<byte> b, WorldState w)
    {
        if (ReadGrapIdTbl(b, 4, w))
            Log.Info($"[look] self appearance changed: main={w.MyLook.Main} body={w.MyLook.Body}");
    }

    // 0x0AC GP_SERV_COMMAND_COMMAND_DATA: four bitmaps of what this character knows, and the authority on
    // it. WeaponSkills[64]@4, JobAbilities[64]@68, PetAbilities[64]@132, Traits[32]@196. Bit layout is the
    // server's addBit, bit N of byte N>>3, the same as the spell bitmap. Inferring the ability list from
    // job and level is a guess that misses everything granted by merits, job points and quests; this is
    // what the server actually gave the character.
    static void CommandData(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 196 + 32) return;
        w.KnownWeaponSkillBits = b.Slice(4, 64).ToArray();
        w.KnownAbilityBits = b.Slice(68, 64).ToArray();
        w.KnownPetAbilityBits = b.Slice(132, 64).ToArray();
        w.KnownTraitBits = b.Slice(196, 32).ToArray();
        int ws = 0, ab = 0;
        for (int i = 0; i < 512; i++) { if (w.KnowsWeaponSkill(i)) ws++; if (w.KnowsAbility(i)) ab++; }
        Log.Info($"[commands] {ws} weapon skill(s), {ab} ability/abilities known");
    }

    // 0x01C GP_SERV_COMMAND_ITEM_MAX: ItemNum[18]@4 as bytes, then the same eighteen as u16 at 36. The
    // 16-bit table is the one to read; the byte table is the PS2-era original and saturates at 255.
    static void ItemMax(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 36 + 18 * 2) return;
        for (int i = 0; i < 18; i++)
        {
            ushort wide = U16(b, 36 + i * 2);
            w.BagMax[i] = wide != 0 ? wide : b[4 + i];
        }
        Log.Info($"[bags] inventory {w.BagMax[0]}, safe {w.BagMax[1]}, storage {w.BagMax[2]}, satchel {w.BagMax[5]}");
    }

    static void TalkNum(ReadOnlySpan<byte> b, WorldState w, bool paramsFirst)
    {
        int idxOff = paramsFirst ? 24 : 8;
        if (b.Length < idxOff + 6) return;
        var ps = new int[4];
        if (paramsFirst)
            for (int i = 0; i < 4; i++) ps[i] = (int)U32(b, 8 + i * 4);
        w.AddZoneMessage(new ZoneMessage(U32(b, 4), U16(b, idxOff), U16(b, idxOff + 2), b[idxOff + 4], ps));
    }

    static void EventStart(ReadOnlySpan<byte> b, WorldState w, bool num)
    {
        int idxOff = num ? 40 : 8, idOff = num ? 44 : 12;
        if (b.Length < idOff + 2) return;
        w.EventNpcId = U32(b, 4);
        w.EventNpcIndex = U16(b, idxOff);
        w.EventId = U16(b, idOff);
        w.EventActive = true;
        Log.Info($"[event] start id={w.EventId} npc=0x{w.EventNpcId:X}#{w.EventNpcIndex} (0x{(num ? 0x34 : 0x32):x2})");
    }

    // 0x062 GP_SERV_COMMAND_CLISTATUS2: CommandRecast[31]@4 (124B), then skill_base[64] (u16) @128.
    // skill_base[id]: bits 0-14 = level, bit 15 = capped. id: 1=H2H,3=Sword,5=Axe,32=Divine..39=Ninjutsu.
    static void Skills2(ReadOnlySpan<byte> b, WorldState w)
    {
        const int off = 128;
        if (b.Length < off + 64 * 2) return;
        for (int i = 0; i < 64; i++) w.Skills[i] = U16(b, off + i * 2);
    }

    // 0x0F4 GP_SERV_COMMAND_TRACKING_LIST: ONE widescan entry per packet. Bitfield u32@4
    // (ActIndex:16, Level:8, Type:3, unused:5), then x i16@8, z i16@10 (offsets FROM the player),
    // sName[16]@12. Entries accumulate until the next request clears them.
    static void TrackingList(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 28) return;
        uint bits = U32(b, 4);
        ushort idx = (ushort)(bits & 0xFFFF);
        byte lvl = (byte)((bits >> 16) & 0xFF);
        byte type = (byte)((bits >> 24) & 0x7);
        short dx = unchecked((short)U16(b, 8));
        short dz = unchecked((short)U16(b, 10));
        w.WideScan[idx] = new WorldState.WideScanMob(idx, lvl, type, dx, dz, Str(b, 12, 16));
    }

    // 0x119 GP_SERV_COMMAND_ABIL_RECAST: a full snapshot of ability recasts. Timers[31] @4, each 8 bytes:
    // Timer u16@0 (seconds remaining), Calc1 u8@2, TimerId u8@3 (recast id = AbilityInfo.RecastId), Calc2
    // u16@4, pad@6. Slot 0 is reserved for the 2hr (TimerId 0). We store seconds + arrival time so the menu
    // counts down; unused/ready slots have Timer 0 and are cleared.
    static void AbilRecast(ReadOnlySpan<byte> b, WorldState w)
    {
        long now = System.Environment.TickCount64;
        System.Array.Clear(w.AbilityRecast, 0, w.AbilityRecast.Length);
        for (int i = 0; i < 31; i++)
        {
            int o = 4 + i * 8;
            if (b.Length < o + 8) break;
            ushort timer = U16(b, o);
            if (timer == 0) continue;
            byte id = b[o + 3];
            w.AbilityRecast[id] = (timer, now);
        }
    }

    // 0x06F GP_SERV_COMMAND_COMBINE_ANS: Result@4(u8), Count@6(u8), ItemNo@8(u16). The authoritative
    // synth-complete signal (success/fail/break); arrives at the end of the synth animation.
    static readonly string[] _synthResult = { "Success", "Failed", "Interrupted", "CancelBadRecipe", "Cancel", "?5", "SkillTooLow", "CancelRareItem" };
    static void CombineAns(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 10) return;
        byte res = b[4];
        w.SynthItemNo = U16(b, 8);
        w.SynthCount = b[6];
        w.SynthResult = res;
        w.SynthGrade = (sbyte)b[5];      // HQ tier: 0 normal, 1-3 high quality
        w.SynthInProgress = false;       // whatever the outcome, the attempt is over
        string name = res < _synthResult.Length ? _synthResult[res] : res == 12 ? "SuccessDesynth" : res == 13 ? "MustWaitLonger" : res == 14 ? "InterruptedCritical" : $"code{res}";
        Log.Info($"[synth] result={name} grade={w.SynthGrade} item={w.SynthItemNo} x{w.SynthCount}");
    }

    // 0x01E GP_SERV_COMMAND_ITEM_NUM: ItemNum(qty)@4, Category(container)@8, ItemIndex(slot)@9. Quantity-only
    // update (no item id) — gil grants and stack-count changes arrive here. (container 0, slot 0) is gil.
    static void ItemNum(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 10) return;
        uint qty = U32(b, 4); byte container = b[8], slot = b[9];
        if (container == 0 && slot == 0) { w.Gil = qty; return; }   // LOC_INVENTORY slot 0 = gil
        // Stack-merge/consume deltas arrive here (the 0x03A sort sends one per affected slot). Ignoring
        // them left GHOST slots: the bag read 22/30 after a sort that had actually emptied 7 slots.
        var key = (container, slot);
        if (qty == 0) { w.Inventory.Remove(key); w.InventoryQty.Remove(key); }
        else if (w.Inventory.ContainsKey(key)) w.InventoryQty[key] = (ushort)qty;
    }

    // Shared inventory upsert for the (itemid-bearing) 0x01F/0x020 packets: resolve the (container,slot) key,
    // remove on a zeroed qty/itemid, else set both the id and the quantity. 0x01E (ItemNum) does NOT use this —
    // it's quantity-only (no itemid) and only touches slots that already exist, so it keeps its own body.
    static void UpsertInventory(WorldState w, byte container, byte slot, ushort itemId, uint qty)
    {
        var key = (container, slot);
        if (qty == 0 || itemId == 0) { w.Inventory.Remove(key); w.InventoryQty.Remove(key); }
        else { w.Inventory[key] = itemId; w.InventoryQty[key] = (ushort)qty; }
    }

    // 0x01F GP_SERV_COMMAND_ITEM_LIST: ItemNum(qty)@4, ItemNo(itemid)@8, Category(container)@10, ItemIndex(slot)@11.
    static void ItemList(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 12) return;
        uint qty = U32(b, 4); ushort itemId = U16(b, 8); byte container = b[10], slot = b[11];
        if (itemId == 65535) w.Gil = qty;   // gil is the item at inv slot 0; qty = the gil balance
        UpsertInventory(w, container, slot, itemId, qty);
    }

    // 0x020 GP_SERV_COMMAND_ITEM_ATTR: ItemNum(qty)@4, Price@8, ItemNo(itemid)@12, Category@14, ItemIndex(slot)@15.
    // (Different layout than 0x01F — it has an extra Price field. Inventory is sent across BOTH packets.)
    static void ItemAttr(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 16) return;
        uint qty = U32(b, 4); ushort itemId = U16(b, 12); byte container = b[14], slot = b[15];
        if (itemId == 65535) w.Gil = qty;   // gil balance
        UpsertInventory(w, container, slot, itemId, qty);
    }

    // 0x04C GP_SERV_COMMAND_AUC: the server's reply to our 0x04E Bid. Command@4, Result@6, ItemNo@12.
    // Result: 0x01 bought, 0xC5 no listing at/below bid, 0xE5 inventory full OR rare item already owned.
    static void AucResp(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 14) return;
        w.AucResultItem = U16(b, 12);
        w.AucResult = b[6];
        string meaning = b[6] == 0x01 ? "bought" : b[6] == 0xC5 ? "no-listing" : b[6] == 0xE5 ? "inventory-full/rare" : $"0x{b[6]:X2}";
        Log.Info($"[auc] result={meaning} item={w.AucResultItem}");
        AuctionSaleSlot(b, w);
    }

    // 0x03D GP_SERV_COMMAND_SHOP_SELL: reply to our 0x084 SHOP_SELL_REQ. Price@4(u32), PropertyItemIndex@8(u8).
    // Sent ONLY when the item is sellable (server stages it); the price confirms we can then send 0x085.
    static void ShopSell(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 9) return;
        w.SellAppraiseSlot = b[8];
        w.SellAppraisePrice = (int)U32(b, 4);
        Log.Info($"[sell-appraise] slot {b[8]} price {U32(b, 4)}");
    }

    // 0x029 GP_SERV_COMMAND_BATTLE_MESSAGE (s2c/0x029): UniqueNoCas@4, UniqueNoTar@8, Data@12,
    // Data2@16, ActIndexCas@20, ActIndexTar@22, MessageNum@24 (the reason/result code). Logging it
    // surfaces WHY an action (e.g. engage) was rejected instead of guessing.
    // 0x04B GP_SERV_COMMAND_PBX_RESULT — delivery box reply: Command@4, BoxNo@5, PostWorkNo(slot)@6,
    // ItemWorkNo@7, ItemStacks@8, Result@12.
    //
    // The old comment here claimed the server replies on a SUCCESSFUL action only, and it does not: the
    // server sets Result to 0x01 for success and to an error message id otherwise
    // (0x04b_pbx_result.cpp: "success: 0x01, else error message"). Recording an ack either way turned
    // every failed Set into a confirmed one. The ack is now raised only on success, and the raw result is
    // kept so a caller can tell a refusal from silence instead of waiting out its timeout.
    static void PostBoxResult(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 7) return;
        int tag = (b[4] << 8) | b[6];
        byte result = b.Length > 12 ? b[12] : (byte)1;   // short packet: assume the old behaviour
        w.DboxResult = (tag << 8) | result;
        if (result == 0x01) w.DboxAck = tag;

        // The LONG form (0x58 bytes) carries the slot itself, which is the only way to list the box.
        // Inside the union at 16: Stat@16, then the sixteen-byte name at 20, then ItemNo@48 and Stack@56.
        // The struct's own "padding22" field name pins ItemNo two bytes ahead of it, and 60 + 28 = 88 is
        // exactly the size the server sets, so the layout closes.
        if (b.Length < 0x58) return;
        int slot = b[6];
        if (slot is < 0 or > 7) return;
        var box = (sbyte)b[5] == 0 ? w.DboxIn : w.DboxOut;
        ushort item = U16(b, 48);
        if (item == 0) { box[slot] = (0, 0, "", 0); return; }   // an emptied slot
        box[slot] = (item, U32(b, 56), Str(b, 20, 16), U32(b, 16));
    }

    // 0x03C GP_SERV_COMMAND_SHOP_LIST — hdr(4) ShopItemOffsetIndex@4 Flags@6 pad@7, then GP_SHOP[N]@8,
    // each 12 bytes: ItemPrice@0(u32) ItemNo@4(u16) ShopIndex@6(u8). N = (len-8)/12. May arrive in
    // chunks; we just upsert each entry by its shop slot index (IShop clears Shop before opening).
    static void ShopList(ReadOnlySpan<byte> b, WorldState w)
    {
        for (int o = 8; o + 12 <= b.Length; o += 12)
        {
            uint price = U32(b, o);
            ushort itemId = U16(b, o + 4);
            byte idx = b[o + 6];
            if (itemId != 0) w.Shop[idx] = (itemId, price);
        }
    }

    // Skill id -> display name (server SKILLTYPE enum), for skill-up logging.
    static readonly Dictionary<int, string> _skillNames = new()
    {
        // melee/ranged (1-31)
        [1] = "H2H", [2] = "Dagger", [3] = "Sword", [4] = "GreatSword", [5] = "Axe", [6] = "GreatAxe",
        [7] = "Scythe", [8] = "Polearm", [9] = "Katana", [10] = "GreatKatana", [11] = "Club", [12] = "Staff",
        [25] = "Archery", [26] = "Marksmanship", [27] = "Throwing", [28] = "Guard", [29] = "Evasion",
        [30] = "Shield", [31] = "Parry",
        // magic (32-45)
        [32] = "Divine", [33] = "Healing", [34] = "Enhancing", [35] = "Enfeebling", [36] = "Elemental",
        [37] = "Dark", [38] = "Summoning", [39] = "Ninjutsu", [40] = "Singing", [41] = "StringInstr",
        [42] = "WindInstr", [43] = "BlueMagic", [44] = "Geomancy", [45] = "Handbell",
        // crafts (48-56)
        [48] = "Fishing", [49] = "Woodworking", [50] = "Smithing", [51] = "Goldsmithing",
        [52] = "Clothcraft", [53] = "Leathercraft", [54] = "Bonecraft", [55] = "Alchemy", [56] = "Cooking",
    };
    static string SkillName(int id) => _skillNames.TryGetValue(id, out var n) ? n : $"skill{id}";

    static void BattleMessage(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 26) return;
        ushort msg = U16(b, 24);
        uint tar = U32(b, 8), data = U32(b, 12), data2 = U32(b, 16);
        // Queue the line for display as well as acting on it. These are the server's combat replies, and a
        // player who never sees them has no idea why an action did nothing.
        if (msg != 0)
            w.AddZoneMessage(new ZoneMessage(U32(b, 4), U16(b, 20), msg, b[26],
                                             new[] { (int)data, (int)data2, 0, 0 },
                                             Table: MessageTable.Battle));
        // SKILL_GAIN (38): "<target>'s <skill> skill rises X points." param=skillID, value=amount (0.1-level
        // units). Fires on every weapon/magic/craft skill-up; accumulate so brains can report gains.
        if (msg == 38 && data < 64)
        {
            w.SkillGains[(int)data] += (int)data2;
            Log.Info($"[skill-up] {SkillName((int)data)} +{data2 / 10.0:0.0} (session +{w.SkillGains[(int)data] / 10.0:0.0})");
            return;
        }
        // /check reply (0x0DD): param(Data)=mob level, value(Data2)=64+difficulty. Capture it when
        // we're awaiting a con for this target (Data2 in the check range).
        if (w.ConTargetId != 0 && w.ConDifficulty < 0 && tar == w.ConTargetId && data2 is >= 64 and <= 71)
        {
            w.ConMobLevel = (byte)data;
            w.ConDifficulty = (int)(data2 - 64);
            Log.Info($"[con] mob 0x{tar:X} level={w.ConMobLevel} difficulty={w.ConDifficulty}");
            return;
        }
        Log.Info($"[battle-msg] num={msg} cas=0x{U32(b, 4):X} tar=0x{tar:X} data={data} data2={data2}");
    }

    // 0x056 GP_SERV_COMMAND_MISSION::OTHER (s2c/0x056_mission_other.h): PacketData{ uint32 Data[8]@4 (256-bit
    // bitmap), uint16 Port@36 (the LogType) }. For quests the server memcpy's the raw m_questLog[area].current
    // (QuestOffer ports 0x50-0x88…) or .complete (QuestComplete ports 0x90-0xC8…) bitmap into Data. Quest N is
    // set when Data[N/8] bit (N%8) is 1. We store the bitmap per port so the bot can READ accept/complete state.
    static readonly Dictionary<ushort, string> _questLogName = new()
    {
        [0x50] = "SandOria(active)", [0x58] = "Bastok(active)", [0x60] = "Windurst(active)", [0x68] = "Jeuno(active)",
        [0x70] = "OtherAreas(active)", [0x78] = "Outlands(active)", [0x80] = "AhtUrghan(active)", [0x88] = "CrystalWar(active)",
        [0xE0] = "Abyssea(active)", [0xF0] = "Adoulin(active)", [0x100] = "Coalition(active)",
        [0x90] = "SandOria(done)", [0x98] = "Bastok(done)", [0xA0] = "Windurst(done)", [0xA8] = "Jeuno(done)",
        [0xB0] = "OtherAreas(done)", [0xB8] = "Outlands(done)", [0xC0] = "AhtUrghan(done)", [0xC8] = "CrystalWar(done)",
        [0xE8] = "Abyssea(done)", [0xF8] = "Adoulin(done)", [0x108] = "Coalition(done)",
    };
    static void QuestMissionLog(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 38) return;
        ushort port = U16(b, 36);
        if (!_questLogName.TryGetValue(port, out var name)) return; // a mission-log variant (not a quest port)
        var bits = b.Slice(4, 32).ToArray();
        w.QuestLog[port] = bits;
        var set = new List<int>();
        for (int n = 0; n < 256; n++) if ((bits[n >> 3] & (1 << (n & 7))) != 0) set.Add(n);
        Log.Info($"[quest-log] {name} 0x{port:X}: {(set.Count == 0 ? "none" : string.Join(",", set))}");
    }

    // 0x061 GP_SERV_COMMAND_CLISTATUS — CLISTATUS{ hpmax@4(i32), mpmax@8(i32), mjob_no@12(u8), mjob_lv@13(u8),
    // sjob_no@14, sjob_lv@15, exp_now@16(i16), exp_next@18(i16) }. exp_now/exp_next give level progress.
    static void CliStatus(ReadOnlySpan<byte> b, WorldState w)
    {
        if (b.Length < 14) return;
        w.MaxHp = (int)U32(b, 4);
        w.MaxMp = (int)U32(b, 8);
        w.MainJob = b[12];
        w.MainJobLevel = b[13];
        if (b.Length >= 20)
        {
            w.ExpNow = U16(b, 16);
            w.ExpNext = U16(b, 18);
            Log.Always($"[exp] lvl {w.MainJobLevel}: {w.ExpNow}/{w.ExpNext}");
        }
        // nation@80 (0=SanD 1=Bastok 2=Windurst) + BindZoneNo@74 (home-point zone) — offsets summed from the
        // server GP_SERV_COMMAND_CLISTATUS struct, anchored on our proven hpmax@4..exp@16/18 fields. Nation
        // drives the ENGINE's nursery/home-city selection (fleet chars are born in RANDOM nations).
        if (b.Length > 80) { w.BindZone = U16(b, 74); w.NationId = b[80]; }
    }
}
