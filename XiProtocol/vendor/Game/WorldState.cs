namespace XiHeadless.Game;

/// Live game state, updated by inbound packet handlers. The brain reads this.
public sealed class WorldState
{
    public uint MyId;
    public ushort MyIndex;      // our own targid (ActIndex from the 0x00A zone-in) — to target self-buff job abilities
    public string MyName = "";
    public EntityLook MyLook;   // self appearance (race/face/equipment) from the 0x0A zone-in GrapIDTbl — for rendering the local PC
    public ushort ZoneId;
    public float X, Y, Z;       // X/Z horizontal plane, Y vertical (height)
    public byte Rotation;       // 0-255 heading
    public bool Moving;         // set by the navigator; drives the 0x015 RunMode flag
    public long NowMs;          // monotonic clock (set by the runtime each update) for entity aging
    public long LastInboundMs;  // stamped on EVERY inbound datagram — the server-silence watchdog reads this
                                // (UDP has no disconnect: a server crash/restart just goes quiet)
    public long RevivedMs;      // last home-point revive (NO weakness on this server — only a healer Raise weakens)
    public long SelfGroupListMs; // last 0x0DD group_list entry about SELF — the server refreshes the roster on
                                 // leave/disband, so a self entry NOT followed by a member's re-listing means
                                 // that member left the party (disband detection, event-driven)
    public int MaxHp, MaxMp;    // from 0x01b job_info
    public uint Hp, Mp, Tp;     // current absolute values (from 0x0DF group_attr); TP 0-3000
    public uint Gil;            // gil balance (from the item-65535 entry in 0x01F/0x020)
    public byte MainJob, MainJobLevel, SubJob, SubJobLevel;
    // Level attained on EVERY job (0x1B job_lev[16]) — the main/sub seesaw reads this to decide which job
    // needs leveling (a sub must sit at ceil(main/2), and subs never earn exp directly).
    public readonly Dictionary<byte, int> JobLevels = new();
    public ushort ExpNow, ExpNext;   // exp into current level / exp needed to ding (from 0x061 CLISTATUS)
    public byte NationId = 255;      // 0=San d'Oria 1=Bastok 2=Windurst (0x061 @80; 255 = not yet received)
    public ushort BindZone;          // home-point zone (0x061 BindZoneNo @74)
    public readonly ushort[] Stats = new ushort[7]; // STR,DEX,VIT,AGI,INT,MND,CHR (base)
    public byte Hpp, Mpp;       // HP%/MP% (0x037 / 0x0DF)
    public byte ServerStatus;   // animation/status (idle, engaged, dead, ...) from 0x037
    public byte VisibleGmLevel; // flags0 bits 29-31 of 0x037 — nonzero once !togglegm applied (GM icon shown)
    // Active status-effect ids from 0x037. USHORT, not byte: the packet splits an id across two places,
    // the low byte in BufStatus[32] and two high bits per slot in BufStatusBits, so ids of 256 and above
    // (every Corsair roll, every Puppetmaster maneuver, Aftermath, the en-spell II line) only come out
    // right when both halves are recombined. 0 = none, 255 = empty slot, as the server writes EFFECT_NONE.
    public ushort[] StatusIcons = new ushort[32];

    // Expiry of each status effect, as the server sends it in 0x063 type 0x09: (seconds remaining plus the
    // Vana'diel timestamp) times 60. 0x7FFFFFFF means the effect has no timer. Zero means unknown, which is
    // what every slot reads as until that packet arrives, since 0x037 carries no durations at all.
    public uint[] StatusExpiry = new uint[32];

    /// Seconds left on the effect in slot i, or -1 when it has no timer or none is known.
    ///
    /// The server builds this as (seconds left + its Vana'diel timestamp) * 60, and that product does not
    /// fit in the 32 bits it is sent in. The server says so itself: "this value overflows, but the client
    /// expects the overflowed timestamp and corrects it". So the subtraction has to be done in wrapping
    /// unsigned arithmetic, where the overflow cancels out, rather than by widening to 64 bits first, which
    /// is what made every timer read as absent. The Vana'diel timestamp is just unix time minus a fixed
    /// epoch, so no clock from the server is needed.
    public int StatusSecondsLeft(int i)
    {
        if (i < 0 || i >= StatusExpiry.Length) return -1;
        uint raw = StatusExpiry[i];
        if (raw is 0 or 0x7FFFFFFF) return -1;
        long vanaNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - VanadielEpochUnix;
        uint nowScaled = unchecked((uint)(vanaNow * 60));
        uint delta = unchecked(raw - nowScaled);
        long left = delta / 60;
        return left is > 0 and < 60 * 60 * 24 * 7 ? (int)left : -1;
    }

    // earth_time.h: vanadiel_epoch{ 1009810800s }.
    public const long VanadielEpochUnix = 1009810800;
    public byte[] KnownSpellBits = System.Array.Empty<byte>(); // 0x0AA bitmap; bit N = spell N known

    // 0x0AC COMMAND_DATA: what the character actually KNOWS, straight from the server, rather than
    // inferred from job and level. Same bit layout as the spell bitmap (bit N of byte N>>3), which is the
    // server's own addBit. Empty until the packet arrives; callers fall back to inference until then,
    // because an empty bitmap and "knows nothing" look identical and are not the same thing.
    public byte[] KnownWeaponSkillBits = System.Array.Empty<byte>();
    public byte[] KnownAbilityBits = System.Array.Empty<byte>();
    public byte[] KnownPetAbilityBits = System.Array.Empty<byte>();
    public byte[] KnownTraitBits = System.Array.Empty<byte>();

    private static bool HasBit(byte[] bits, int id) =>
        id >= 0 && (id >> 3) < bits.Length && (bits[id >> 3] & (1 << (id & 7))) != 0;

    public bool KnowsWeaponSkill(int id) => HasBit(KnownWeaponSkillBits, id);
    public bool KnowsAbility(int id) => HasBit(KnownAbilityBits, id);
    public bool KnowsTrait(int id) => HasBit(KnownTraitBits, id);
    public uint CurrentTargetId; // last target we engaged/acted on (for disengage etc.)
    public bool InZone;         // true once 0x00A zone-in parsed
    public bool MainHandEquipped;   // 0x050 equip_list, EquipKind 0: inventory slot != 0 = a weapon is on

    // Job-ability recast tracking (client-side): NowMs when each ability was last fired. Combat.AbilityReady
    // compares against AbilityInfo.Recast (seconds); the server enforces the real recast, so this only has
    // to be approximately right. No entry = never used = ready.
    public readonly Dictionary<Ability, long> AbilityUsedMs = new();

    // Server-authoritative ability recast (0x119 ABIL_RECAST): indexed by recast id (TimerId, matches
    // AbilityInfo.RecastId). seconds = remaining at recvMs; the menu counts down from there. Fixed array
    // (not a dict) so the UI thread can index it safely while the network thread refills it. 0 = ready.
    public readonly (ushort seconds, long recvMs)[] AbilityRecast = new (ushort, long)[256];

    // Party invite (0x0DC GROUP_SOLICIT_REQ): set when another PC invites us to a party; the invitee
    // answers with 0x074. Cleared on accept.
    public volatile bool PartyInvitePending;
    public string PartyInviterName = "";

    // Other party members seen via 0x0DD group_list (key = char id). A non-empty fresh roster confirms a
    // party formed; it's also the basis for party healing/assist. Self is tracked via the HP/MP fields above.
    public readonly Dictionary<uint, PartyMember> PartyMembers = new();

    // The full alliance roster from 0x0C8 GROUP_TBL: up to twenty entries across three parties, with the
    // party number and the leader flags. PartyMembers only ever covers OUR party, so this is the only
    // source for who else is in the alliance and which of them lead.
    public readonly List<AllianceSlot> Alliance = new();
    // Last PARTY chat line received per sender name (0x017 Kind=4) — the fleet's cross-process message bus.
    // Party chat is relayed cross-zone by the server, so two bots can coordinate (e.g. the Reunion RALLY
    // handshake) even when neither can see the other's entity. Includes our own echoed lines — filter by name.
    public readonly Dictionary<string, (string msg, long ms)> PartyChat = new(StringComparer.OrdinalIgnoreCase);

    // Shouts (Kind 1) — the ZONE-WIDE channel: party recruitment (PartyFinder LFM/LFP) rides shouts, like
    // real players. Last shout per sender; includes our own echo — filter by name.
    public readonly Dictionary<string, (string msg, long ms)> Shouts = new(StringComparer.OrdinalIgnoreCase);

    // Tells (Kind 3) — the PARTYLESS coordination channel: a relogged tank with no party can't party-chat,
    // so the REFORM handshake (stale-roster recovery) rides tells. Keyed by sender, latest message wins.
    public readonly Dictionary<string, (string msg, long ms)> Tells = new(StringComparer.OrdinalIgnoreCase);

    // Zone message queue (0x036/0x02A/0x027/0x043). The server sends a message NUMBER only; the text lives
    // in the zone's own dialog DAT, which the network layer has no access to, so the packets land here and
    // the game layer drains them and resolves each one. Same producer/consumer split as EventNpcId.
    public readonly Queue<ZoneMessage> ZoneMessages = new();
    public void AddZoneMessage(ZoneMessage m)
    {
        ZoneMessages.Enqueue(m);
        while (ZoneMessages.Count > 64) ZoneMessages.Dequeue();
    }

    // Full chat log (ALL kinds) for a graphical client's chat window. Bounded ring. The receive
    // thread appends; UI readers should snapshot defensively (it can race like Entities).
    public readonly List<ChatLine> ChatLog = new();
    public void AddChat(byte kind, string sender, string msg, long ms)
    {
        ChatLog.Add(new ChatLine(kind, sender, msg, ms));
        if (ChatLog.Count > 256) ChatLog.RemoveRange(0, ChatLog.Count - 256);
    }

    // Combat feedback stream for a graphical client: floating damage/heal/miss numbers over the target.
    // Kind: 0=damage, 1=heal, 2=miss. Monotonic Seq lets a renderer spawn only NEW events. Additive —
    // bots ignore this; the receive thread appends (snapshot defensively). Bounded ring.
    // Actor and Category let the renderer animate the attacker as well as the target: Category is the
    // action packet's cmd_no (1 melee round, 3 weaponskill, 4 magic, 6 ranged, 11 mob skill).
    public readonly record struct CombatFxEvent(uint Target, int Amount, byte Kind, long Ms, long Seq,
                                                uint Actor = 0, int Category = 0, uint ActionId = 0);
    public readonly List<CombatFxEvent> CombatFx = new();
    private long _combatFxSeq;
    public void AddCombatFx(uint target, int amount, byte kind, long ms, uint actor = 0, int category = 0,
                            uint actionId = 0)
    {
        CombatFx.Add(new CombatFxEvent(target, amount, kind, ms, ++_combatFxSeq, actor, category, actionId));
        if (CombatFx.Count > 128) CombatFx.RemoveRange(0, CombatFx.Count - 128);
    }

    // Active NPC event/cutscene/menu (from 0x32/0x34). Needed to respond (0x5B EVENTEND).
    public bool EventActive;
    public uint EventNpcId;
    public ushort EventNpcIndex;
    public ushort EventId;
    public DateTime LastEventDrivenUtc;   // when a brain capability last deliberately drove an event (so the auto-completer doesn't stomp it)

    // Quest log (from 0x056 MISSION::OTHER). Keyed by the LogType "Port" (QuestOffer::* = active/accepted
    // bitmaps 0x50-0x88+, QuestComplete::* = completed bitmaps 0x90-0xC8+). Each value is a 256-bit (32-byte)
    // bitmap: quest N -> byte[N/8] bit (N%8). Sent per area on zone-in. Lets the bot READ real quest state
    // (accepted/completed) instead of guessing — e.g. confirm the subjob quest before attempting it.
    public readonly Dictionary<ushort, byte[]> QuestLog = new();

    // /check (con) result, filled by the 0x029 reply to a 0x0DD check (Consider).
    public uint ConTargetId;     // mob we're awaiting a con for
    public int ConDifficulty;    // 0=TooWeak,1=IncrediblyEasy,2=EasyPrey,3=DecentChallenge,4=EvenMatch,5=Tough,6=VeryTough,7=IncrediblyTough; -1=pending
    public byte ConMobLevel;

    // Last synthesis result (0x06F COMBINE_ANS). SynthResult: -1=none/pending since reset, else the
    // SynthesisResult code (0=Success,1=Failed,2=Interrupted,6=SkillTooLow,13=MustWaitLonger,14=InterruptedCritical).
    // The crafter resets it to -1 before each synth and waits for the server to set it.
    public volatile int SynthResult = -1;
    public ushort SynthItemNo;   // result item id (on success)
    public byte SynthCount;      // result quantity

    // Last delivery-box (0x04B GP_SERV_COMMAND_PBX_RESULT) reply, encoded as (command << 8) | slot.
    // The server only replies to a Set when it SUCCEEDS (a failed insert/bad receiver sends nothing),
    // so Delivery uses this to confirm a send and find a free outgoing slot. -1 = none since reset.
    public volatile int DboxAck = -1;

    // The last delivery-box reply as (command << 8 | slot) << 8 | Result, so a caller can see a REFUSAL
    // for the action it asked about rather than only a success. Result 0x01 is success; anything else is
    // an error message id.
    public volatile int DboxResult = -1;

    // The delivery box itself, from the long form of 0x04B. Eight slots per box; box 0 is incoming and
    // box 1 outgoing, which is why both are kept. Name is the sender for incoming and the recipient for
    // outgoing, the server writing whichever applies into the same sixteen bytes.
    // Alternative currencies from 0x113 and 0x118, by their server-side field name. Nearly two hundred of
    // them, so the field table is generated from the server's own headers rather than transcribed; see
    // data/currencies.json. Only non-zero entries are kept, which is what makes the screen readable.
    public readonly Dictionary<string, long> Currencies = new();

    // Active Records of Eminence: objective id -> progress count. 0x111 sends all 64 slots at once, so the
    // whole set is replaced each time rather than merged.
    public readonly Dictionary<int, int> RoeActive = new();

    // 0x110 UNITY: sparks is a 24-bit field, not 32, so reading it as a dword would drag the byte after it
    // into the number.
    public uint Sparks;
    public ushort Deeds, Plaudits;

    // 0x11A EMOTE_LIST: which job emotes and chair emotes are unlocked. Bit 0 of JobEmotes is WAR, so job
    // id 1 is bit 0. -1 means the server has not said, which is not the same as "none unlocked".
    public long JobEmotes = -1;
    public long ChairEmotes = -1;

    public bool JobEmoteUnlocked(int jobId) => JobEmotes < 0 || (JobEmotes & (1L << (jobId - 1))) != 0;

    // The treasure pool (the server calls it the trophy list). Ten slots; after a kill the party's drops
    // land here and every member lots or passes. Item 0 means the slot is empty.
    public readonly (ushort Item, uint Qty, uint From, int MyLot, int HighLot, string HighName)[] Pool = NewPool();

    private static (ushort, uint, uint, int, int, string)[] NewPool()
    {
        var a = new (ushort, uint, uint, int, int, string)[10];
        for (int i = 0; i < a.Length; i++) a[i] = (0, 0, 0, -1, -1, "");
        return a;
    }

    public readonly (ushort Item, uint Qty, string Name, uint Stat)[] DboxIn = NewBox();
    public readonly (ushort Item, uint Qty, string Name, uint Stat)[] DboxOut = NewBox();

    private static (ushort, uint, string, uint)[] NewBox()
    {
        var a = new (ushort, uint, string, uint)[8];
        for (int i = 0; i < a.Length; i++) a[i] = (0, 0, "", 0);
        return a;
    }

    // Per-container capacity from 0x01C ITEM_MAX. Index is the container id; 0 means the server has not
    // said yet. Inventory is container 0 and is 30 slots on a new character, growing with Gobbiebag quests.
    public readonly ushort[] BagMax = new ushort[18];

    // True once the server has finished streaming an inventory listing (0x01D ITEM_SAME "finish"). Before
    // that the bag contents are partial, which is not the same as empty.
    public volatile bool InventoryReady;

    // Player-to-player trade. The whole exchange is four inbound packets and three outbound ones, and none
    // of them were handled, so a trade request from another player was invisible.
    // 0x0F9 RES: the server offering us a way back up. 0 homepoint, 1 raise, 2 tractor; -1 when nothing is
    // offered. Without this the client never knew a raise had been cast on it, so the only way out of a
    // death was the home point.
    // Key items, from 0x055 SCENARIOITEM. The server sends them one 512-bit table at a time with the table
    // index in the packet, and there are eight tables, so a key item id is table * 512 + bit. Both lists
    // are kept: keyList is what you HOLD and seenList is what you have examined, which are different things
    // and a few quests care about the second.
    public readonly byte[][] KeyItemHeld = new byte[8][];
    public readonly byte[][] KeyItemSeen = new byte[8][];

    public bool HasKeyItem(int id)
    {
        int t = id >> 9, bit = id & 511;
        return t >= 0 && t < 8 && KeyItemHeld[t] is { } tbl && (tbl[bit >> 3] & (1 << (bit & 7))) != 0;
    }

    public bool SeenKeyItem(int id)
    {
        int t = id >> 9, bit = id & 511;
        return t >= 0 && t < 8 && KeyItemSeen[t] is { } tbl && (tbl[bit >> 3] & (1 << (bit & 7))) != 0;
    }

    // Linkshell message of the day, from 0x0CC. Index 0 and 1 are the two equippable linkshells.
    public readonly string[] LinkshellMessage = { "", "" };
    public readonly string[] LinkshellName = { "", "" };

    // 0x0E0 GROUP_COMLINK: which linkshell slot is equipped and from which inventory slot. LinkshellNum 0
    // means nothing is equipped, so the pair is the server's answer to "am I wearing a pearl".
    public byte EquippedLinkshellNum;
    public byte EquippedLinkshellSlot, EquippedLinkshellBag;

    public int ResOffer = -1;
    public uint ResOfferFrom;          // who cast it, when the server names them

    public uint TradePartnerId;          // 0x021: who asked, or who we asked
    public ushort TradePartnerIndex;
    public bool TradeRequested;          // 0x021 arrived and we have not answered
    public bool TradeOpen;               // 0x022 Kind 0 Start: the window is up
    public bool TradePartnerConfirmed;   // 0x022 Kind 2 Make: they pressed accept
    public ushort TradeCounter;          // echoed back on every outbound 0x033
    // What each side has put up, by trade slot (0-7): item id and quantity.
    public readonly (ushort Item, uint Qty)[] TradeTheirs = new (ushort, uint)[8];
    public readonly (ushort Item, uint Qty)[] TradeMine = new (ushort, uint)[8];

    public void TradeReset()
    {
        TradePartnerId = 0; TradePartnerIndex = 0;
        TradeRequested = TradeOpen = TradePartnerConfirmed = false;
        TradeCounter = 0;
        for (int i = 0; i < 8; i++) { TradeTheirs[i] = default; TradeMine[i] = default; }
    }

    // Skill levels (0x062 skill_base[64]); skill id -> level. Masks the capped (0x8000) bit.
    // Encoding differs by type: combat/magic (1-45) are raw skill points; CRAFT skills (48-57) are
    // packed as (level<<5 | rank), so we shift them down to whole craft levels. SkillLevel returns the
    // brain-meaningful value for either (e.g. raw 32 for Smithing => level 1, not 32).
    public readonly ushort[] Skills = new ushort[64]; // [1]=H2H,[3]=Sword,[5]=Axe,[36]=Elemental,[50]=Smithing,...
    public int SkillLevel(int id)
    {
        if (id < 0 || id >= 64) return 0;
        int v = Skills[id] & 0x7FFF;
        return id is >= 48 and <= 57 ? v >> 5 : v;   // craft = level<<5 | rank; others = raw points
    }
    // Cumulative skill-up amount this session, per skill id, in 0.1-level units (from 0x029 SKILL_GAIN).
    // 0x062 only resends the integer level on a level cross, so this is how we see fine-grained gains.
    public readonly int[] SkillGains = new int[64];
    // Inventory: (container,slot) -> itemId (from 0x01F item list). Lets us find an item to equip.
    public readonly Dictionary<(byte container, byte slot), ushort> Inventory = new();
    // Parallel (container,slot) -> stack quantity, so we can drop a whole stack to free a slot.
    public readonly Dictionary<(byte container, byte slot), ushort> InventoryQty = new();
    // Equipped item source per equipment slot (0=main,1=sub,2=range,3=ammo,4=head,5=body,6=hands,7=legs,
    // 8=feet,9=neck,10=waist,11=ear1,12=ear2,13=ring1,14=ring2,15=back): which inventory (container,slot)
    // holds the worn item, from the 0x050 equip_list. (0,0) = empty. Resolve the item id via Inventory.
    public readonly (byte container, byte slot)[] EquippedFrom = new (byte, byte)[16];
    /// The item id worn in an equipment slot (0-15), or 0 if empty / the item list hasn't arrived yet.
    // An empty equipment slot is recorded as (container 0, slot 0), both by the zeroed array and by the
    // 0x04F equip_clear handler, and 0x050 sends inventory slot 0 to mean "take it off" (the line above the
    // EquippedFrom write tests sub[4] != 0 for exactly that). Inventory slot 0 of the main bag is not a real
    // item though, it is the gil pseudo-entry with item id 65535, so looking the sentinel up in Inventory
    // reported all sixteen slots as holding item 65535 on a character wearing nothing.
    public ushort EquippedItemId(int equipSlot)
        => equipSlot is >= 0 and < 16 && EquippedFrom[equipSlot].slot != 0
           && Inventory.TryGetValue(EquippedFrom[equipSlot], out var id) ? id : (ushort)0;

    // Last Auction House bid result (0x04C). 0 = none/pending since reset; else the server Result byte:
    // 0x01 = bought, 0xC5 = no listing at/below bid, 0xE5 = inventory full OR rare item already owned.
    public volatile int AucResult;
    public ushort AucResultItem;

    // Shop-sell appraisal (0x03D GP_SERV_COMMAND_SHOP_SELL, the reply to a 0x084 SHOP_SELL_REQ). The
    // server ONLY replies — with the base price, and stages the item for sale — if the item is sellable
    // (not NOSALE). No reply => unsellable. -1 = none/pending since reset.
    public volatile int SellAppraisePrice = -1;
    public byte SellAppraiseSlot;
    // Client-side pending-sell context (set by the UI when it fires a 0x084), so the confirm prompt can
    // label the appraisal reply. PendingSellItemId != 0 with SellAppraisePrice >= 0 => show the confirm.
    public ushort PendingSellItemId;
    public uint PendingSellQty;
    public byte PendingSellSlot;   // inventory slot we appraised; must match 0x03D SellAppraiseSlot to confirm
    // True only when the appraisal reply corresponds to the item we asked about (guards a stale/mismatched
    // reply if the player appraises two items in quick succession before the first 0x03D lands).
    public bool SellConfirmReady => SellAppraisePrice >= 0 && PendingSellItemId != 0 && SellAppraiseSlot == PendingSellSlot;
    // Widescan / tracking results (s2c 0x0F4, one entry per packet, after our c2s 0x0F4 request).
    // Dx/Dz are OFFSETS from the player at scan time, not absolute coords. Keyed by target index.
    public readonly record struct WideScanMob(ushort Index, byte Level, byte Type, short Dx, short Dz, string Name);
    public readonly Dictionary<ushort, WideScanMob> WideScan = new();

    // 0x0F6 TRACKING_STATE: 1 ListStart, 2 ListEnd, 3 End, 0x0A error. A new list must CLEAR the old one,
    // or a widescan after moving shows the previous scan's entries alongside the new ones forever.
    public byte WideScanState;

    // 0x0F5 TRACKING_POS: the live position of the one mob being tracked, which is a different thing from
    // the list. State 1 starts tracking, 2 is "lost it", 3 stops.
    public (ushort Index, byte Level, float X, float Y, float Z, byte State) Tracked;

    // 0x0CA INSPECT_MESSAGE: the line a player shows when checked, plus their bazaar flag. Keyed by name
    // because that is all the packet carries to identify them.
    public readonly Dictionary<string, (string Message, bool Bazaar)> InspectMessages =
        new(StringComparer.OrdinalIgnoreCase);

    // 0x03E SHOP_OPEN says how many rows the shop listing will have; 0x03F SHOP_BUY confirms a purchase.
    // The crafting guild shop. Two separate lists: what the guild SELLS and what it BUYS, each thirty rows
    // of (item, stock, max stock, price). Stock matters here in a way it does not at an ordinary vendor:
    // a guild only holds so many of a thing and the price moves with it.
    public readonly List<(ushort Item, byte Count, byte Max, int Price)> GuildSells = new();
    public readonly List<(ushort Item, byte Count, byte Max, int Price)> GuildBuys = new();
    public byte GuildOpenState = 0xFF;   // 0 open, 1 closed, 2 holiday; 0xFF = not told

    // 0x00B LOGOUT state: 1 logout, 2 zone change, 3 mog house, 4 cancelled, 5 POL exit, 6 job exit.
    // The connection handles the zone-change case itself because it has to re-handshake synchronously;
    // this is the copy the UI reads, so "logging out" and "cancelled" can actually be shown.
    public byte LogoutState;

    // Who is currently browsing OUR bazaar (0x108). Empty when nobody is.
    public string BazaarShopper = "";

    public int ShopListCount;
    public (ushort Index, byte State, uint Count) LastShopBuy;

    // NPC shop inventory (0x03C shop_list): shop slot index -> (item id, unit price). Buying references
    // the slot index (the server ignores the packet's ShopNo). Cleared by IShop before each OpenShop.
    public readonly Dictionary<byte, (ushort itemId, uint price)> Shop = new();

    /// True if the bot has learned the given spell (from the 0x0AA magic-data bitmap).
    public bool KnowsSpell(ushort spellId)
    {
        int i = spellId >> 3;
        return i < KnownSpellBits.Length && (KnownSpellBits[i] & (1 << (spellId & 7))) != 0;
    }

    public readonly Dictionary<uint, Entity> Entities = new();

    /// Resolve a UniqueNo (entity id) to the server's ActIndex/targid — the field the server uses to target
    /// actions/spells (0x01a_action.cpp: PAI->Engage(ActIndex)), NOT UniqueNo. Passing targid 0 makes the
    /// action a SILENT NO-OP (the historic Cast/Engage bug). Ourself -> MyIndex; a tracked entity with a
    /// nonzero Index -> that Index; else fall back to (id & 0xFFF) (targid = id & 0xFFF for FFXI entities).
    /// Server heading byte from (ax,az) to (bx,bz), matching worldAngle() in common/utils.cpp exactly.
    /// The server's melee check (charentity.cpp: !facing(loc.p, PTarget->loc.p, 64)) answers
    /// "Unable to see <target>." and refuses the attack unless loc.p.rotation points at the target, so this
    /// has to be the server's formula and not a plain atan2, which comes out about 30 degrees off.
    public static byte HeadingTo(float ax, float az, float bx, float bz)
    {
        if (ax == bx && az == bz) return 0;
        byte angle = (byte)(int)(System.MathF.Atan((bz - az) / (bx - ax)) * -(128f / System.MathF.PI));
        return (byte)(ax > bx ? angle + 128 : angle);
    }

    /// Turn to face an entity we know about, so the next action passes the server's facing check.
    public void FaceEntity(uint entityId)
    {
        if (Entities.TryGetValue(entityId, out var e)) Rotation = HeadingTo(X, Z, e.X, e.Z);
    }

    public ushort TargidOf(uint id) =>
        id == MyId ? MyIndex :
        Entities.TryGetValue(id, out var e) && e.Index != 0 ? e.Index :
        (ushort)(id & 0xFFF);

    // Who is ATTACKING us / our party, learned from 0x028 action packets (the combat actions the bot was
    // previously blind to — it could only see HP% fall, never the attacker count). Key = the mob's actor id,
    // value = (the id it actioned: our MyId or a party member, + NowMs of that action). IPerception ages this
    // out. Lets the bot SEE "2 mobs are on it" and "a mob is on the healer" instead of guessing.
    public readonly Dictionary<uint, (uint target, long ms)> Attackers = new();
    // Last CONFIRMED heal from the 0x028 action packet (msg 7 = "<target> recovers <amount> HP") — the ground
    // truth a healer checks after casting, as opposed to its own "I cast Cure" decision log.
    public (uint actor, uint target, int amount, long ms) LastHeal;

    // A browsed player-bazaar's inventory (s2c 0x105 per item, after our c2s 0x105 list request):
    // bazaar slot index -> (item id, unit price, stack count). Cleared by the buyer before each Browse.
    public readonly Dictionary<byte, (ushort item, uint price, uint num)> BazaarList = new();

    // Your own auction-house sale slots, learned from s2c 0x04C (one packet per slot after a WorkCheck).
    // slot -> (item id, quantity, ask price, status). Status 0 = empty, 1 = on sale, 2 = sold, 3 = no longer.
    public readonly Dictionary<byte, (ushort item, byte qty, uint price, byte stat)> AuctionSales = new();
    // Result of the last auction command the server answered: (command, result, resultStatus, recvMs).
    public (byte command, byte result, byte status, long ms) LastAuctionReply;

    // Merit pool from 0x063 type 0x02 MISCDATA::Merits, and the per-merit upgrade counts from 0x08C.
    public ushort LimitPoints;
    public byte MeritPoints, MaxMeritPoints;
    public bool MeritModeEnabled;
    // merit id (MERIT_TYPE) -> (points needed for the next upgrade, upgrades bought so far).
    public readonly Dictionary<ushort, (byte next, byte count)> Merits = new();

    // Job points from 0x063 type 0x05 MISCDATA::JobPoints: job id -> (capacity, unspent JP, JP spent).
    public readonly Dictionary<byte, (ushort capacity, ushort current, ushort spent)> JobPointPools = new();
    public bool JobPointsUnlocked;
    // Job point gifts from 0x08D: JOBPOINT_TYPE -> (job, points needed for the next level, level bought).
    public readonly Dictionary<ushort, (byte job, ushort next, byte level)> JobPoints = new();

    // Vana'diel clock and weather, both from 0x00A zone-in (weather also from 0x057). GameTime is EARTH
    // seconds since the Vana'diel epoch, which is how the server sends it; one Vana'diel minute is 2.4 Earth
    // seconds, so Vana'diel seconds = GameTime * 25. Recv time is kept so the clock can run on locally
    // between packets instead of freezing between zone lines.
    public uint GameTime;
    public long GameTimeRecvMs;
    /// Whether a server clock has arrived. GameTime 0 is a legitimate value (Vana'diel midnight at the
    /// epoch), so it cannot double as the "no data yet" sentinel.
    public bool GameTimeKnown;
    public ushort Weather, Weather2;
    public uint WeatherChangeTime;
    public ushort MapNumber;
    // The zone's five BGM slots from 0x00A MusicNum: day, night, solo battle, party battle, mount.
    // Music track per slot. The zone-in carries five (day, night, solo battle, party battle, mount) and
    // 0x05F changes one mid-session, which is how battle music starts. The server's MusicSlot enum has
    // eight: the three beyond the zone-in set are Dead, MogHouse and Fishing.
    public readonly ushort[] ZoneMusic = new ushort[8];

    /// Vana'diel seconds now, advancing locally from the last server timestamp.
    public long VanaSeconds =>
        !GameTimeKnown ? 0 : (GameTime + (NowMs - GameTimeRecvMs) / 1000) * 25;

    /// Midday until the server tells us otherwise, so an unlit zone is not pitch black before the first
    /// zone-in packet lands.
    public int VanaHour => GameTimeKnown ? (int)(VanaSeconds / 3600 % 24) : 12;
    public int VanaMinute => GameTimeKnown ? (int)(VanaSeconds / 60 % 60) : 0;
    /// 0 Firesday .. 7 Darksday, the eight day Vana'diel week.
    public int VanaDay => GameTimeKnown ? (int)(VanaSeconds / 86400 % 8) : 0;

    // Which mounts the character owns, from 0x0AE MOUNT_DATA: an 8-byte bitmask over MOUNTTYPE (38 mounts).
    public readonly byte[] MountBits = new byte[8];
    public bool MountDataKnown;

    /// Whether mount id n (0 = chocobo) is unlocked on this character.
    public bool HasMount(int n) => n >= 0 && n < 64 && (MountBits[n >> 3] & (1 << (n & 7))) != 0;

    // HQ tier of the last synthesis (0 normal, 1-3 high quality) and whether one is in flight. The result
    // code, item and count already live alongside the other synth fields.
    public sbyte SynthGrade;
    public bool SynthInProgress;

    // Conquest, from 0x05E CONQUEST. Regions[27] each carry (influence with beastmen, influence without,
    // graphic, owner nation); owner 0 San d'Oria, 1 Bastok, 2 Windurst, 3 beastmen, 4 unclaimed.
    public readonly (byte influence, byte influenceNoBeastmen, byte graphic, byte owner)[] ConquestRegions
        = new (byte, byte, byte, byte)[27];
    public byte ConquestBalance, ConquestAlliance, ConquestNextTally;
    public byte ConquestSandoriaPct, ConquestBastokPct, ConquestWindurstPct;
    public uint ConquestPoints;
    public uint ImperialStanding;
    public bool ConquestKnown;

    // Fishing mini-game parameters from 0x115 FISH: the rod's stamina pool against the catch, how fast the
    // arrow moves and regenerates, and the time limit. Arrival is what tells the client a fish is on.
    public (ushort stamina, ushort arrowDelay, ushort regen, ushort moveFreq, ushort arrowDamage,
            ushort arrowRegen, ushort time, byte anglerSense, uint intuition) FishGame;
    public bool FishOnLine;

    public override string ToString() =>
        $"id=0x{MyId:X} zone={ZoneId} pos=({X:F1},{Y:F1},{Z:F1}) rot={Rotation} " +
        $"HP%={Hpp} status={ServerStatus} maxHP={MaxHp} maxMP={MaxMp} " +
        $"job={MainJob}/{MainJobLevel} sub={SubJob}/{SubJobLevel} gil={Gil} entities={Entities.Count}";
}

/// A fellow party member, learned from 0x0DD group_list. Carries vitals for healing/assist decisions.
/// One row of the alliance table. PartyNo is 0-2, so party 0 is ours.
public readonly record struct AllianceSlot(uint Id, ushort Index, byte PartyNo, bool PartyLeader,
                                           bool AllianceLeader, ushort Zone);

public sealed class PartyMember
{
    public uint Id;
    public byte Hpp, Mpp;
    // 0x0DD ZoneNo: 0 = the member is in OUR zone (vitals above are live); nonzero = the member is in THAT
    // other zone (the server then zeroes the HP fields, so Hpp==0 must NOT be read as "dead" — check Zone
    // first). This is the authoritative cross-zone partner location; entity views only cover ~50y.
    public ushort Zone;
    public long LastSeenMs;

    // Name and jobs, both of which the server has been sending all along. 0x0DD carries mjob_no@34,
    // mjob_lv@35, sjob_no@36, sjob_lv@37 and then Name[16]@40; 0x0DF carries the same four jobs at
    // 32..35 and no name. Until these were read the party list could only show a member's id.
    public string Name = "";
    public byte MainJob, MainJobLevel, SubJob, SubJobLevel;

    // Status effects on this member, from 0x076 GROUP_EFFECTS. Same split encoding as our own 0x037: the
    // low byte per slot plus two high bits each, which is why both go through the one decoder.
    public readonly ushort[] StatusIcons = new ushort[32];
}

public sealed class Entity
{
    public uint Id;
    public ushort Index;
    public string Name = "";
    public float X, Y, Z;       // X/Z horizontal, Y vertical
    public byte Rotation;
    public byte Hpp;
    public long LastSeenMs;     // for aging out stale entities

    // Type/allegiance, learned from a 0x00E carrying UPDATE_HP (persists across pos-only updates).
    public byte Allegiance;     // 0x00E @0x29: 0=MOB, 1=PLAYER, 2-4=town NPC nation, 5-6=beastmen
    public byte NamePrefix;     // @0x27: bit 0x08 set => owned by a PC (pet/trust/fellow)
    public bool TypeKnown;      // true once an UPDATE_HP packet set the type fields
    // Who this entity is fighting, from BtTargetID at 0x2C of the entity-update packet. Retail uses it for
    // the target-of-target readout. NOTE: LandSandBoat never assigns this field (entity_update.cpp declares
    // it and char_update.cpp sets it to 0 with a TODO saying claim status is not tracked for players), so it
    // reads 0 against this server. Parsed anyway so the readout works the moment a server does fill it.
    public uint BtTargetId;

    /// An attackable wild monster: allegiance MOB, not a PC-owned pet/trust.
    public bool IsMob => TypeKnown && Allegiance == 0 && (NamePrefix & 0x08) == 0;

    /// Visual "look" (model), from UPDATE_LOOK @0x30. For a graphical client to pick the 3D model.
    public EntityLook Look;
}

/// The FFXI entity "look" (look_t @ body 0x30). Type 0 (STANDARD) = a single <see cref="ModelId"/>
/// (mobs/simple NPCs). Type 1 (EQUIPPED) / 7 (CHOCOBO) = race+face + 8 equipment model ids (PCs,
/// town NPCs). Other types (2 door, 3 elevator, 4 ship) have no renderable creature model.
public struct EntityLook
{
    public ushort Type;      // MODELTYPE: 0 standard,1 equipped,2 door,3 elevator,4 ship,6 automaton,7 chocobo
    public ushort ModelId;   // STANDARD only: the mob/NPC model id
    public byte Face, Race;  // EQUIPPED
    public ushort Head, Body, Hands, Legs, Feet, Main, Sub, Ranged; // EQUIPPED slot model ids
    public bool Known;
}

/// One line of chat for a client chat window. Kind (FFXI channel): 1=Shout, 3=Tell, 4/15=Party,
/// 5=Linkshell, 6=Say(area), 26=Emote, 0=Say, others=system/misc. Sender empty for system lines.
public readonly record struct ChatLine(byte Kind, string Sender, string Message, long Ms);

/// Which message table a number indexes. The server has three and they are NOT interchangeable: the same
/// number means a different line in each.
public enum MessageTable : byte
{
    Zone = 0,    // the zone's own dialog bank, 6420 + zone id
    System = 1,  // the global table 0x009 and 0x053 number into (MsgStd)
    Battle = 2,  // the combat table 0x029 and 0x02D number into (MsgBasic)
}

/// One message-by-number from the server. Speaker is the entity id (0 for a pure system line), Params are
/// the numeric slots the wider variants carry, Table says which of the three banks the number indexes.
public readonly record struct ZoneMessage(uint Speaker, ushort ActIndex, ushort MessageId, byte Type,
                                          int[] Params, MessageTable Table = MessageTable.Zone);
