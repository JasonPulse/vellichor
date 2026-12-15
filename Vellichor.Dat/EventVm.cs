namespace Vellichor.Dat;

/// <summary>
/// The event VM, for what an event says and asks: control flow, work variables, messages, menus and the
/// end of the event. Camera, motion, effect and sound opcodes are stepped over by their size, so a
/// cutscene's lines come out in order without its staging.
///
/// Semantics follow atom0s's XiEvents documentation (getworkofs/setworkofs addressing, IF's eleven
/// comparison kinds, gosub/return on an eight-deep stack, a menu's choice landing in Work_Zone[0]).
/// The interpreter is our own; nothing of the documentation's code is copied.
///
/// Usage: construct, then call Run() repeatedly. Run() executes until the event needs the player (a line
/// to read, a menu to answer) or ends, and returns which. Answer with Advance() or Choose(n) and Run() again.
/// </summary>
public sealed class EventVm
{
    public enum Stop { Ended, WaitAdvance, WaitChoice, WaitServer, WaitInput, Faulted, WaitScheduler }

    /// A line the event printed: the dialog id (in the zone's message bank) and who says it, or null for a
    /// line with no speaker.
    /// Args: the message's numbers as the script left them when it printed (Work_Zone[2..9], where the
    /// event's arguments start out and where a script puts item ids before a line or menu names them).
    public readonly record struct Line(int MessageId, uint? Speaker, int[] Args);

    /// A menu the event put up: the dialog id holding prompt and options, the starting cursor and the mask
    /// of options the script turned off.
    public readonly record struct Menu(int MessageId, int Cursor, int Mask, int[] Args);

    private readonly EventDat.Block _block;
    private readonly byte[] _code;
    private readonly EventDat.OpSizes _sizes;
    private readonly int[] _local = new int[80];
    private readonly int[] _zone;
    private readonly int[] _ret = new int[8];
    private int _retDepth;
    private int _pc;
    private bool _messageOpen;     // a line is up and the player has not advanced past it
    private bool _menuOpen;
    private bool _awaitingServer;  // an update went out and its reply has not come back

    /// Lines printed since the last Run() began, in order.
    public readonly List<Line> Lines = new();
    /// Schedulers the event ran on entities since the last Run() began (opcode 0x2C, the client's
    /// CodeSCHEDULOR): who runs it, on whom, and its FourCC name, the same thing the server's 0x038 asks for.
    public readonly List<(uint Caster, uint Target, string Name)> Schedulers = new();
    /// The same for the zone's own schedulers (opcode 0x2D, CodeMAPSCHEDULOR): the chunk is in the zone's DAT.
    public readonly List<(uint Caster, uint Target, string Name)> MapSchedulers = new();
    /// Entities the event turned to face another since the last Run() began: 0x1E (the event's own entity faces
    /// the one it talks to), 0x4A (CodeDTURA: the first sets its yaw toward the second) and 0x79's plain form.
    public readonly List<(uint Who, uint At)> LookAts = new();
    /// Cutscene camera mode (opcode 0x46, CodeDEFCAMERA): 1 takes the camera from the player and hides the menu
    /// windows, 0 gives it back. Stays as the event left it until the event ends.
    public bool CameraLocked { get; private set; }
    /// Entities the event stopped and gave a new resting motion (0x5E for its own entity, 0x6B for another:
    /// XiAtelBuff::KillLastAction, then the default idle set to a FourCC such as "sit0").
    public readonly List<(uint Who, string Motion)> IdleMotions = new();
    /// Alpha fades the event asked for (opcode 0x6C, CodeTRANSPAR): an actor to an alpha (0x80 opaque) over a number of
    /// frames. The client's own handler yields until the fade ends; here the script carries on while it plays.
    public readonly List<(uint Who, int Alpha, int Frames)> Fades = new();
    /// Map windows the event opened (opcode 0x8D, the client's OpenMap2(1, a, b, 0, 0)): an NPC showing the area map,
    /// like Luthiaque in Southern San d'Oria. The two work values are kept as read.
    public readonly List<(int A, int B)> MapOpens = new();
    /// Songs the event put in the music slots (opcode 0x5C, XiEvents: PTR_MusicSongIds[slot] = work value 2, slots 0 day,
    /// 1 night, 2 solo battle, 3 party battle, 4 mount, 5 death). The 0x8x form also raises the slot's start volume, and
    /// 0xA0/0xA1 and opcode 0x5D ease the playing volume; those are not followed.
    public readonly List<(int Slot, int Song)> MusicSongs = new();
    /// The player's server id, for the actor values that name the player (0x7FFFFFC0, 0x7FFFFFF0, 0x7FFFFFF9).
    public uint PlayerId { get; init; }
    /// The menu waiting for an answer, when Run() returned WaitChoice.
    public Menu? PendingMenu { get; private set; }
    /// Set when the script told the server how it is going (opcode 0x43 with 0): the host sends the
    /// mid-event update (0x05B) carrying Result. A later 0x43 with 1 waits for the reply, see ServerReplied.
    public bool UpdateRequested { get; private set; }
    /// Set with UpdateRequested when the update carries a position (opcode 0x47): x, vertical, z in yalms
    /// and the facing in the script's 4096-per-turn units. The host sends 0x05C instead of 0x05B.
    public (float X, float Y, float Z, int Dir)? UpdatePosition { get; private set; }
    /// When Run() returned WaitInput: whether the event wants a number (else up to 16 characters of text),
    /// and the largest number it takes. Answer with GiveInput.
    public bool InputIsNumber { get; private set; }
    public int InputMax { get; private set; }
    /// Text the player typed that the script hands to the server (0x060), set for one Run().
    public string? TextToSend { get; private set; }
    private string? _input;
    /// The value the event reports, in the update and in the event-end packet. Work_Zone[1]: the menu
    /// answer lands in Work_Zone[0] and the script turns it into its own answer here. Pattsu-Yabittsu's
    /// warp (Windurst Woods, event 411) stores 1 for "Yes." and 2 for "No.", and the server warps on 1.
    public int Result => _zone[1];
    public int Pc => _pc;
    public string? Fault { get; private set; }

    /// Values the documentation's getworkofs reads from the game itself (0x7Fxx): job, race, level, ids.
    public Func<int, int>? GameValue;

    /// Whether an entity (server id) is present, for 0x44. Unset, every entity is taken to exist.
    public Func<uint, bool>? EntityExists;
    /// Whether an entity is still playing a scheduler (by FourCC), for opcode 0x53's wait; with none set the VM never
    /// waits, as in the probe.
    public Func<uint, string, bool>? SchedulerBusy;

    /// Called with (pc, opcode) before each instruction, for the probe's trace.
    public Action<int, int>? Trace;

    /// Work_Zone survives between events in the zone, as in the client; pass the same array each time.
    public EventVm(EventDat.Block block, int entry, EventDat.OpSizes sizes, int[] workZone, IReadOnlyList<int>? args = null)
    {
        _block = block;
        _code = block.Code;
        _sizes = sizes;
        _zone = workZone;
        _pc = entry;
        TakeArgs(args);
    }

    private uint U32(int at) => (uint)(U16(at) | (U16(at + 2) << 16));

    /// An actor operand (xievents' XiEvent::GetActorIndex): 0x7FFFFFF8 the event's own entity, 0x7FFFFFC0, F0 and
    /// F9 the player, any value with a high byte set a server id as it stands; anything else (party slots) falls
    /// back to the event's entity, as the client does when it cannot resolve one.
    private uint Actor(uint v) => v switch
    {
        0x7FFFFFC0 or 0x7FFFFFF0 or 0x7FFFFFF9 => PlayerId,
        0x7FFFFFF8 => _block.EntityId,
        _ when (v & 0xFF000000) != 0 && v < 0x7F000000 => v,
        _ => _block.EntityId,
    };

    private int U16(int at) => at + 1 < _code.Length ? _code[at] | (_code[at + 1] << 8) : 0;

    private int[] MessageArgs() => _zone[2..10];

    /// getworkofs: the u16 operand at pc + k, resolved.
    private int Get(int k, int shift = 0)
    {
        int v = U16(_pc + k) + shift;
        if ((v & 0x8000) != 0) { int r = v & 0x7FFF; return r < _block.References.Length ? (int)_block.References[r] : 0; }
        if (v < 2048) return v < 80 ? _local[v] : 0;
        if (v < 4352) return v - 4096 is >= 0 and < 96 ? _zone[v - 4096] : 0;
        if (v < 4608) return v - 4352 is >= 0 and < 64 ? _zone[(v - 4352) % _zone.Length] : 0;   // memorize: not kept apart yet
        if (v < 6144) return 0;
        if (v >= 0x7F00 && v < 0x7FFF) return GameValue?.Invoke(v) ?? 0;
        return 0;
    }

    /// setworkofs: write through the u16 operand at pc + k.
    private void Set(int k, int value, int shift = 0)
    {
        int v = U16(_pc + k) + shift;
        if ((v & 0x8000) != 0) return;
        if (v < 2048) { if (v < 80) _local[v] = value; return; }
        if (v < 4352) { if (v - 4096 is >= 0 and < 96) _zone[v - 4096] = value; return; }
    }

    /// What the player typed for a WaitInput ("" when they backed out).
    public void GiveInput(string text) => _input = text;

    /// The player read the line that was up.
    public void Advance() => _messageOpen = false;

    /// The player picked option n (0-based), or cancelled with -1.
    public void Choose(int n)
    {
        _zone[0] = n < 0 ? 254 : n;
        _menuOpen = false;
        PendingMenu = null;
    }

    /// The server answered the update (0x05C). Its numbers replace the event's arguments.
    public void ServerReplied(IReadOnlyList<int>? args = null)
    {
        TakeArgs(args);
        _awaitingServer = false;
    }

    /// The event's numbers (0x034's eight at the start, 0x05C's after an update) go in Work_Zone[2..9],
    /// after the menu answer and the result. The home point script (event 8700) shows it: it opens by
    /// copying Work_Zone[3..9] into locals and reads its "newly registered" flag out of bits 16-17 of
    /// Work_Zone[9], which is the server's eighth number (65553 on the first visit, 17 after).
    private void TakeArgs(IReadOnlyList<int>? args)
    {
        if (args is null) return;
        for (int i = 0; i < args.Count && i < 8; i++) _zone[2 + i] = args[i];
    }

    public Stop Run(int budget = 1_000_000)
    {
        Lines.Clear();
        Schedulers.Clear();
        MapSchedulers.Clear();
        LookAts.Clear();
        IdleMotions.Clear();
        Fades.Clear();
        MapOpens.Clear();
        MusicSongs.Clear();
        UpdateRequested = false;
        UpdatePosition = null;
        TextToSend = null;
        for (int steps = 0; steps < budget; steps++)
        {
            if (_pc < 0 || _pc >= _code.Length) return Stop.Ended;
            int op = _code[_pc];
            int size = _sizes.SizeAt(_code, _pc);
            Trace?.Invoke(_pc, op);
            switch (op)
            {
                case 0x00: return Stop.Ended;                                   // end of this request
                case 0x01: _pc = U16(_pc + 1); continue;                        // goto
                case 0x02: If(); continue;
                case 0x03: Set(1, Get(3)); break;
                case 0x05: Set(1, 1); break;
                case 0x06: Set(1, 0); break;
                case 0x07: Set(1, Get(1) + Get(3)); break;
                case 0x08: Set(1, Get(1) - Get(3)); break;
                case 0x09: Set(1, Get(1) | (1 << (Get(3) & 31))); break;
                case 0x0A: Set(1, Get(1) & ~(1 << (Get(3) & 31))); break;
                case 0x0B: Set(1, Get(1) + 1); break;
                case 0x0C: Set(1, Get(1) - 1); break;
                case 0x0D: Set(1, Get(1) & Get(3)); break;
                case 0x0E: Set(1, Get(1) | Get(3)); break;
                case 0x0F: Set(1, Get(1) ^ Get(3)); break;
                case 0x10: Set(1, Get(1) << (Get(3) & 31)); break;
                case 0x11: Set(1, Get(1) >> (Get(3) & 31)); break;
                case 0x12: Set(1, Random.Shared.Next()); break;
                case 0x13: { int m = Get(3) + 1; Set(1, m > 0 ? Random.Shared.Next(m) : 0); break; }
                case 0x14: Set(1, Get(1) * Get(3)); break;
                case 0x15: { int d = Get(3); Set(1, d != 0 ? Get(1) / d : 0); break; }
                case 0x3F: { int d = Get(3); Set(1, d != 0 ? Get(1) % d : 0); break; }
                case 0x19: { int a = Get(1), b = Get(3); Set(1, b); Set(3, a); break; }   // swap
                case 0x3C:                                                       // set bit n of a word array
                case 0x3D:                                                       // clear it
                {
                    int bit = Get(3), word = bit >> 5;
                    if (word < Get(5))
                    {
                        int v = Get(1, word), m = 1 << (bit & 31);
                        Set(1, op == 0x3C ? v | m : v & ~m, word);
                    }
                    break;
                }
                case 0x40:                                                       // write bits lo..hi of a word
                {
                    int lo = Get(1), hi = Get(3);
                    uint m = BitMask(lo, hi);
                    uint v = ((uint)Get(5) & ~m) | (m & ((uint)Get(7) << (lo & 31)));
                    Set(5, (int)v);
                    break;
                }
                case 0x41:                                                       // read bits lo..hi of a word
                {
                    int lo = Get(1), hi = Get(3);
                    Set(7, (int)(((uint)Get(5) & BitMask(lo, hi)) >> (lo & 31)));
                    break;
                }
                case 0x9C: Set(1, 2); break;                                     // client language: English
                case 0x44:                                                       // jump unless the entity exists
                    if (EntityExists?.Invoke((uint)Get(1)) ?? true) _pc += 5;
                    else _pc = U16(_pc + 3);
                    continue;
                case 0x1A:                                                       // gosub
                    if (_retDepth == 8) return Stop.Ended;
                    _ret[_retDepth++] = _pc + 3;
                    _pc = U16(_pc + 1);
                    continue;
                case 0x9D when _code[_pc + 1] is 0 or 5:                        // read or write a table entry
                {
                    // The table sits at the u16 after the sub-op; its entries are work operands like any other.
                    int at = _pc, table = U16(_pc + 2);
                    if (_code[at + 1] == 0)
                    {
                        int idx = Get(6);
                        _pc = table; int v = Get(2 * idx); _pc = at;
                        Set(4, v);
                    }
                    else
                    {
                        int idx = Get(6), v = Get(4);
                        _pc = table; Set(2 * idx, v); _pc = at;
                    }
                    _pc = at + 8;
                    continue;
                }
                case 0x9D when _code[_pc + 1] == 7:                              // gosub through a jump table
                {
                    if (_retDepth == 8) return Stop.Ended;
                    int target = U16(U16(_pc + 2) + 2 * Get(4));
                    _ret[_retDepth++] = _pc + 6;
                    _pc = target;
                    continue;
                }
                case 0x1B:                                                       // return, or end of request
                    if (_retDepth == 0) return Stop.Ended;
                    _pc = _ret[--_retDepth];
                    continue;
                case 0x1D:                                                       // line from the event's own entity
                    Lines.Add(new Line(Get(1), _block.EntityId, MessageArgs()));
                    _messageOpen = true;
                    break;
                case 0x2B:                                                       // line from a named entity
                {
                    uint who = (uint)(U16(_pc + 1) | (U16(_pc + 3) << 16));
                    Lines.Add(new Line(Get(5), who, MessageArgs()));
                    _messageOpen = true;
                    break;
                }
                case 0x48:
                case 0x49:                                                       // line with no speaker
                    Lines.Add(new Line(Get(1), null, MessageArgs()));
                    _messageOpen = true;
                    break;
                case 0x5E:                                                       // stop and rest: the event's entity
                    IdleMotions.Add((_block.EntityId, System.Text.Encoding.ASCII.GetString(_code, _pc + 1, 4).TrimEnd('\0', ' ')));
                    break;
                case 0x6B:                                                       // stop and rest: another entity
                    IdleMotions.Add((Actor(U32(_pc + 5)), System.Text.Encoding.ASCII.GetString(_code, _pc + 1, 4).TrimEnd('\0', ' ')));
                    break;
                case 0x5C when (_code[_pc + 1] & 0x78) == 0:                     // a music slot's song (0..7, 0x80..0x87)
                    MusicSongs.Add((_code[_pc + 1] & 7, Get(2)));
                    break;
                case 0x8D:                                                       // open the map window
                    MapOpens.Add((Get(1), Get(3)));
                    break;
                case 0x6C:                                                       // fade an entity's alpha
                    Fades.Add((Actor(U32(_pc + 1)), Get(5), Get(7)));
                    break;
                case 0x53:                                                       // wait for an entity's scheduler
                    // CodeWAITSCHEDULOR: stays on this opcode while the first actor still plays the FourCC at +9, and
                    // the host runs it again next frame (Run resumes here).
                    if (SchedulerBusy?.Invoke(Actor(U32(_pc + 1)), System.Text.Encoding.ASCII.GetString(_code, _pc + 9, 4).TrimEnd('\0', ' ')) == true)
                        return Stop.WaitScheduler;
                    break;
                case 0x46:                                                       // cutscene camera on or off
                    if (_code[_pc + 1] == 1) CameraLocked = true;
                    else if (_code[_pc + 1] == 0) CameraLocked = false;
                    else if (_code[_pc + 1] == 2) Set(2, CameraLocked ? 0 : 1);   // whether the player has the camera
                    break;
                case 0x1E:                                                       // face the entity it talks to
                    LookAts.Add((_block.EntityId, Actor(U32(_pc + 1))));
                    break;
                case 0x4A:                                                       // turn one entity toward another
                    LookAts.Add((Actor(U32(_pc + 1)), Actor(U32(_pc + 5))));
                    break;
                case 0x79 when _code[_pc + 1] is 0 or 1:                         // the same, with or without a speed
                    LookAts.Add((Actor(U32(_pc + 2)), Actor(U32(_pc + 6))));
                    break;
                case 0x2C:                                                       // run a scheduler on an entity
                case 0x2D:                                                       // run one of the zone's on entities
                    (op == 0x2C ? Schedulers : MapSchedulers).Add((Actor(U32(_pc + 1)), Actor(U32(_pc + 5)),
                                    System.Text.Encoding.ASCII.GetString(_code, _pc + 9, 4).TrimEnd('\0', ' ')));
                    break;
                case 0x21: return Stop.Ended;                                   // EventExecEnd
                case 0x23:                                                       // wait for the player to read
                    if (_messageOpen) return Stop.WaitAdvance;
                    _pc += 1;
                    continue;
                case 0x24:                                                       // put up a menu
                    PendingMenu = new Menu(Get(1), Get(3), Get(5), MessageArgs());
                    _menuOpen = true;
                    _pc += 7;
                    continue;
                case 0xD4 when _code[_pc + 1] == 2:                              // a menu, 0x24's operands one byte on
                    PendingMenu = new Menu(Get(2), Get(4), Get(6), MessageArgs());
                    _menuOpen = true;
                    _pc += 8;
                    continue;
                case 0x25:                                                       // wait for the menu's answer
                    if (_menuOpen) return Stop.WaitChoice;
                    _pc += 1;
                    if (_zone[0] == 254) return Stop.Ended;                     // cancelled
                    continue;
                case 0x3E:                                                       // test a bit, jump when clear
                {
                    int bit = Get(3);
                    if ((Get(1, bit >> 5) & (1 << (bit & 31))) != 0) _pc += 7;
                    else _pc = U16(_pc + 5);
                    continue;
                }
                case 0x47:                                                       // the same, carrying a position
                    if (_code[_pc + 1] == 0)
                    {
                        UpdateRequested = true;
                        UpdatePosition = (Get(2) * 0.001f, Get(4) * 0.001f, Get(6) * 0.001f, Get(8));
                        _awaitingServer = true;
                        _pc += 10;
                    }
                    else if (_code[_pc + 1] == 1 && _awaitingServer) return Stop.WaitServer;
                    else _pc += 2;
                    continue;
                case 0x71 when _code[_pc + 1] is 0x00 or 0x10:                  // ask the player to type
                    InputIsNumber = _code[_pc + 1] == 0x10;
                    InputMax = InputIsNumber ? Get(2) + 1 : 16;
                    _input = null;
                    _pc += InputIsNumber ? 4 : 2;
                    return Stop.WaitInput;
                case 0x71 when _code[_pc + 1] == 0x12:                           // number, sized by digits
                    // The second operand reads as the number of digits the window takes (Shami's seal
                    // storage passes 2 for up to 99 seals).
                    InputIsNumber = true;
                    InputMax = (int)System.Math.Pow(10, System.Math.Clamp(Get(4), 1, 9)) - 1;
                    _input = null;
                    _pc += 6;
                    return Stop.WaitInput;
                case 0x71 when _code[_pc + 1] is 0x01:                           // send the text to the server
                    TextToSend = _input ?? "";
                    _awaitingServer = true;
                    _pc += 2;
                    continue;
                case 0x71 when _code[_pc + 1] == 0x02:                           // wait for its answer
                    if (_awaitingServer) return Stop.WaitServer;
                    _pc += 2;
                    continue;
                case 0x71 when _code[_pc + 1] is 0x11 or 0x13:                   // keep the number
                    Set(2, int.TryParse(_input, out var typed) ? typed : 0);
                    _pc += 4;
                    continue;
                case 0x43:                                                       // tell the server, or wait for it
                    if (_code[_pc + 1] == 0) { UpdateRequested = true; _awaitingServer = true; }
                    else if (_code[_pc + 1] == 1 && _awaitingServer) return Stop.WaitServer;
                    _pc += 2;
                    continue;
            }
            if (size <= 0)
            {
                Fault = $"opcode 0x{op:X2} at {_pc} has no known size";
                return Stop.Faulted;
            }
            _pc += size;
        }
        Fault = "step budget exhausted (a loop waiting on something this VM does not model)";
        return Stop.Faulted;
    }

    /// Bits lo through hi set (both ends included), as 0x40 and 0x41 build their masks.
    private static uint BitMask(int lo, int hi)
    {
        uint m = 0;
        for (int x = 0; x < 32; x++) if (lo <= x && hi >= x) m |= 1u << x;
        return m;
    }

    private void If()
    {
        int a = Get(1), b = Get(3);
        int kind = _code[_pc + 5] & 0x0F;
        bool jump = kind switch
        {
            0 => a != b,              // "if equal, fall through" is "jump when not equal"
            1 => a == b,
            2 => a <= b,
            3 => a >= b,
            4 => a < b,
            5 => a > b,
            6 or 9 => (a & b) == 0,
            7 => a == b,
            8 => (a | b) == 0,
            10 => (~a & b) == 0,
            _ => true,
        };
        _pc = jump ? U16(_pc + 6) : _pc + 8;
    }
}
