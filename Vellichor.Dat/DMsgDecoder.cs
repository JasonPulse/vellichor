using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Vellichor.Dat;

/// FFXI's d_msg string container: every message table in the game (item and ability names, system
/// messages, NPC dialog) is one of these. Format, recovered by inspecting the shipped tables rather than
/// from any spec:
///
/// The whole file is XOR 0x80. After that, a u32 header, then a u32 offset table whose first entry doubles
/// as the table's own length, so the entry count is (offsets[0] - 4) / 4. Each entry spans from its offset
/// to the next one (the last runs to end of file) and begins with a 4-byte entry header, after which the
/// payload is text with FFXI's inline control codes mixed in (0x1F colour, 0x07 and friends), plus 0x00
/// padding to the entry boundary.
///
/// Control codes are skipped rather than interpreted, with one exception: the numeric parameter slot
/// (0x0A followed by a slot index) is filled in when the caller passes the packet's numbers. The others
/// were read out of real entries and are recorded in docs/dmsg-format.md. 0x1F plus a byte is colour,
/// 0x11 inserts a name, 0x01 0x05 plus a type byte is a typed reference (0x23 item, 0x33 key item), and
/// 0x7F 0x92 plus a slot selects between the options in the "[a/b]" group that follows it. Only the
/// numeric slot is substituted: the selector's indexing rule is not pinned down, and a wrong plural is
/// worse than a visible "[day/days]".
public static class DMsgDecoder
{
    // Numeric parameter marker. The byte after it is the slot index into the packet's number array.
    private const byte PARAM = 0x0A;
    // Choice marker. The byte after it is the slot index, and the "[a/b/c]" group that follows lists the
    // options; the parameter's value is the index into them.
    private const byte CHOICE = 0x0C;
    // Colour. The byte after it is the colour index, and it is frequently a printable one (0x7B is '{',
    // 0x79 is 'y'), so skipping the marker alone leaked a stray character into the front of the line.
    private const byte COLOUR = 0x1F;
    // Plural marker, written as 0x7F 0x92 <slot>. Same "[a/b]" group, but the rule is singular when the
    // parameter is 1 and plural otherwise, which is why it cannot share the CHOICE path.
    private const byte ESCAPE = 0x7F;
    private const byte PLURAL = 0x92;
    // The combat table's codes, read off its entries (VELLICHOR_DMSGDUMP=7027:1,2,15 shows them):
    //   01 01 10 / 01 01 11   the actor's / the target's name
    //   12 <slot>             a number, as 0A <slot> is elsewhere
    //   10 <slot>             the name of the spell or ability whose id is in the slot
    //   7F 88 <slot>[The /]   the article: option 0 when that slot's entity (0 actor, 1 target) is a monster
    //   7F 87 <slot>[hits/hit] the verb: option 0, the third person, since lines name the entity
    //   7F 86 <slot>[/s]      the plural, by the slot's number (option 0 when it is 1)
    //   7F 84 <slot>          no visible text
    //   07                    a line break
    //   16 <slot>, 7F 8F <slot>  the name of the ability or weapon skill in the slot (as 10 is for spells)
    //   01 05 <type> 82 <s> x x  a typed name: the slot is s - 0x80; type 13 a status effect, 14 a status
    //                         effect as an adjective ("paralyzed"), 27 and 04 an item, 41 a Record of
    //                         Eminence
    //   1C <slot>             a string argument (0x009's "stringN" text)
    //   05 <slot>             a word from the skill table: the skill name in "skill rises", the rating
    //                         ("like easy prey") in a /check line
    private const byte NUMBER = 0x12;
    private const byte REF = 0x10;
    private const byte ARTICLE = 0x88, VERB = 0x87, PLURAL_N = 0x86, SILENT = 0x84;
    // 7F 90 [his/her]: the actor's pronoun. Unlike the others it has no slot byte, the group follows the
    // kind directly ("shakes [his/her] head", "can't help [him/her]self").
    private const byte GENDER = 0x90;
    // 7F 85 [sir/madam]: the player's gender, for a line spoken to the player (option 1 when female).
    private const byte PLAYER_GENDER = 0x85;

    /// Who a combat line is about. The combat table writes the actor and target as name codes, picks "The "
    /// by whether each is a monster, and names the spell or ability through Ref (the slot's number in,
    /// the name out). Supplying this switches on the combat table's codes; without it they are dropped.
    public sealed record Names(string Actor, string Target, bool ActorIsMob, bool TargetIsMob,
                               Func<int, string?>? Ref = null, Func<byte, int, string?>? Typed = null,
                               Func<int, string?>? Skill = null, IReadOnlyList<string?>? Strings = null,
                               bool ActorFemale = false, Func<byte, int, int, string?>? Counted = null,
                               bool PlayerFemale = false, string? Player = null, string? Speaker = null);

    public sealed record Table(int Count, byte[] Data, int[] Offsets)
    {
        /// The readable text of entry i, or "" when the entry is empty or holds no text. With args, the
        /// numeric parameter slots are filled in from them; with names, the combat codes are too.
        public string Text(int i, IReadOnlyList<int>? args = null, Names? names = null)
        {
            if (i < 0 || i >= Count) return "";
            // An entry runs from four bytes past its offset to four bytes past the next one. Reading only to
            // the next offset dropped each entry's last four bytes, which is invisible on the many entries
            // that end in the 7F 31 00 07 terminator and cut the rest off mid-word ("You buy ... from the
            // guil", "... was los").
            int a = Offsets[i], b = i + 1 < Offsets.Length ? Offsets[i + 1] + 4 : Data.Length;
            b = Math.Min(b, Data.Length);
            if (a < 0 || b - a <= 4) return "";
            return Readable(Data, a + 4, b, args, names);
        }

        /// Entry i of a table whose entries are bare NUL-terminated strings (the skill word table), or "".
        /// The string starts where Text's entry header would be, four bytes past the offset.
        public string Plain(int i)
        {
            if (i < 0 || i >= Count) return "";
            int a = Offsets[i] + 4, b = i + 1 < Offsets.Length ? Offsets[i + 1] + 4 : Data.Length;
            if (a < 4 || a > Data.Length) return "";
            b = Math.Min(b, Data.Length);
            int end = a;
            while (end < b && Data[end] != 0) end++;
            return Encoding.Latin1.GetString(Data, a, end - a);
        }
    }

    /// True if the bytes plausibly are a d_msg table. Used to tell these apart from the many other DAT
    /// shapes without trying to decode everything.
    public static bool Looks(byte[] raw)
    {
        if (raw.Length < 64) return false;
        uint first = FirstOffset(raw);
        if (first < 8 || first >= raw.Length || (first - 4) % 4 != 0) return false;
        int n = (int)((first - 4) / 4);
        if (n is < 1 or > 20000) return false;
        uint prev = first;
        for (int i = 1; i < Math.Min(n, 12); i++)
        {
            uint o = OffsetAt(raw, i);
            if (o < prev || o > raw.Length) return false;
            prev = o;
        }
        return true;
    }

    /// Decode a d_msg file. Null when it is not one.
    public static Table? Decode(byte[] raw)
    {
        if (!Looks(raw)) return null;
        var data = new byte[raw.Length];
        for (int i = 0; i < raw.Length; i++) data[i] = (byte)(raw[i] ^ 0x80);
        int count = (int)((BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)) - 4) / 4);
        var offs = new int[count];
        for (int i = 0; i < count; i++) offs[i] = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4 + i * 4));
        return new Table(count, data, offs);
    }


    /// Read a "<marker><slot>[a/b/c]" group starting at the marker and return the chosen option. Fails
    /// (leaving the caller to print the bytes as before) when the shape is not there or when no arguments
    /// were supplied, so a message rendered without its numbers still shows every option rather than a
    /// silently wrong one.
    private static bool TryChoice(byte[] d, int at, int to, IReadOnlyList<int>? args, bool plural,
                                  out string picked, out int after)
    {
        picked = ""; after = at;
        if (args is null) return false;
        return TryPick(d, at, to, slot =>
        {
            if (slot >= args.Count) return -1;
            int value = args[slot];
            return plural ? (value == 1 ? 0 : 1) : value;
        }, out picked, out after);
    }

    /// The group parser behind every "<marker><slot>[a/b/c]" code: choose maps the slot to an option index
    /// (negative to give up), and the chosen option comes back with the position after the group.
    private static bool TryPick(byte[] d, int at, int to, Func<int, int> choose, out string picked, out int after)
    {
        picked = ""; after = at;
        if (at + 2 >= to) return false;
        int slot = d[at + 1];
        if (d[at + 2] != (byte)'[') return false;
        int close = -1;
        for (int k = at + 3; k < to; k++) { if (d[k] == (byte)']') { close = k; break; } }
        if (close < 0) return false;
        var options = new List<string>();
        var cur = new StringBuilder();
        for (int k = at + 3; k < close; k++)
        {
            if (d[k] == (byte)'/') { options.Add(cur.ToString()); cur.Clear(); }
            else if (d[k] is >= 0x20 and < 0x7F) cur.Append((char)d[k]);
        }
        options.Add(cur.ToString());
        int index = choose(slot);
        if (index < 0 || index >= options.Count) return false;
        picked = options[index];
        after = close + 1;
        return true;
    }

    /// One combat-table code at d[i], appended to sb. Returns false when d[i] is not one, leaving i alone.
    private static bool CombatCode(byte[] d, ref int i, int to, IReadOnlyList<int>? args, Names n, StringBuilder sb)
    {
        byte c = d[i];
        if (c == 0x01 && i + 2 < to && d[i + 1] == 0x01 && d[i + 2] is 0x10 or 0x11)
        {
            sb.Append(d[i + 2] == 0x10 ? n.Actor : n.Target);
            i += 2;
            return true;
        }
        // 01 09 <type> 82 <a> .. .. 82 <b> .. ..: a reference that takes TWO arguments, the thing in slot a
        // and a count in slot b. Type 0x2A is an item with its count, which is how the log says "a bronze
        // ingot" or "3 bronze ingots" ("You synthesized 01 05 04 <item> 01 09 2A <item> <count>."). It
        // always follows a 01 05 04 reference to the same item, which prints nothing in English: the 04
        // form is the one the Japanese client shows.
        if (c == 0x01 && i + 10 < to && d[i + 1] == 0x09)
        {
            byte type = d[i + 2];
            int a = d[i + 4] - 0x80, b = d[i + 8] - 0x80;
            i += 10;
            string? text = args is not null && a >= 0 && a < args.Count && b >= 0 && b < args.Count
                ? n.Counted?.Invoke(type, args[a], args[b]) : null;
            if (text is not null) sb.Append(text);
            else if (sb.Length > 0 && sb[^1] == ' ') sb.Length--;   // nothing to say: drop its leading space
            return true;
        }
        if (c == 0x01 && i + 6 < to && d[i + 1] == 0x05)
        {
            // The slot is the SECOND byte after the type, less 0x80. The first is 0x82 in every entry seen.
            // Message 205 ("gains the effect of", 0x029 with the effect in Data, slot 0) reads 82 80 and
            // 230 (a cast, the effect in the action's second value) reads 82 81. Reading the first byte gave
            // slot 1 every time, which named the wrong thing on every 0x029 status line.
            byte type = d[i + 2];
            // Type 0x20 names an item by id inline instead of a slot: the three bytes after the 0x82 are 7-bit
            // groups, low first (87 C4 80 is 8711, the Copper Voucher of the Deeds of Heroism reward list).
            if (type == 0x20)
            {
                int id = (d[i + 4] & 0x7F) | (d[i + 5] & 0x7F) << 7 | (d[i + 6] & 0x7F) << 14;
                i += 6;
                if (n.Typed?.Invoke(type, id) is { } item) sb.Append(item);
                return true;
            }
            int slot = d[i + 4] - 0x80;
            i += 6;
            if (args is not null && slot >= 0 && slot < args.Count && n.Typed?.Invoke(type, args[slot]) is { } typed) sb.Append(typed);
            return true;
        }
        // 1C <slot>: a string argument (0x009 sends them as "stringN text"), the player's name in "Dice
        // roll! <name> rolls <n>!".
        if (c == 0x1C && i + 1 < to)
        {
            int slot = d[++i];
            if (n.Strings is not null && slot < n.Strings.Count && n.Strings[slot] is { } str) sb.Append(str);
            return true;
        }
        if (c == 0x05 && i + 1 < to)
        {
            int slot = d[++i];
            if (args is not null && slot < args.Count && n.Skill?.Invoke(args[slot]) is { } word) sb.Append(word);
            return true;
        }
        if (c == ESCAPE && i + 2 < to && d[i + 1] == 0x8F)
        {
            int slot = d[i + 2];
            i += 2;
            if (args is not null && slot < args.Count && n.Ref?.Invoke(args[slot]) is { } wsName) sb.Append(wsName);
            return true;
        }
        if ((c == REF || c == 0x16) && i + 1 < to)
        {
            int slot = d[++i];
            if (args is not null && slot < args.Count && n.Ref?.Invoke(args[slot]) is { } name) sb.Append(name);
            return true;
        }
        if (c != ESCAPE || i + 2 >= to) return false;
        byte kind = d[i + 1];
        if (kind == SILENT) { i += 2; return true; }
        if (kind is GENDER or PLAYER_GENDER)
        {
            // Reuse the group parser by pointing it one byte earlier, so the byte it takes as the slot is
            // the kind and the group starts where it expects.
            bool female = kind == GENDER ? n.ActorFemale : n.PlayerFemale;
            if (!TryPick(d, i, to, _ => female ? 1 : 0, out string pronoun, out int past)) return false;
            sb.Append(pronoun);
            i = past - 1;
            return true;
        }
        Func<int, int>? choose = kind switch
        {
            ARTICLE => slot => (slot == 0 ? n.ActorIsMob : n.TargetIsMob) ? 0 : 1,
            VERB => _ => 0,
            PLURAL_N => slot => args is not null && slot < args.Count ? (args[slot] == 1 ? 0 : 1) : -1,
            _ => null,
        };
        if (choose is null || !TryPick(d, i + 1, to, choose, out string picked, out int after)) return false;
        sb.Append(picked);
        i = after - 1;
        return true;
    }

    // The offset table is read out of the XORed view, so read a u32 and undo the XOR on the fly rather than
    // copying the whole file just to sniff it.
    private static uint FirstOffset(byte[] raw) => OffsetAt(raw, 0);

    private static uint OffsetAt(byte[] raw, int i)
    {
        int o = 4 + i * 4;
        if (o + 4 > raw.Length) return uint.MaxValue;
        return (uint)((raw[o] ^ 0x80) | ((raw[o + 1] ^ 0x80) << 8) | ((raw[o + 2] ^ 0x80) << 16) | ((raw[o + 3] ^ 0x80) << 24));
    }

    /// Pull the readable text out of an entry payload: keep printable ASCII and newlines, drop the inline
    /// control bytes and the trailing padding, and collapse the runs into one line.
    private static string Readable(byte[] d, int from, int to, IReadOnlyList<int>? args = null, Names? names = null)
    {
        var sb = new StringBuilder(to - from);
        for (int i = from; i < to; i++)
        {
            byte c = d[i];
            // 7F 31 ends a game-generated line. The chat log adds its own where it wants one, so it is dropped
            // here rather than leaking a "1".
            if (c == ESCAPE && i + 1 < to && d[i + 1] == 0x31) { i++; continue; }
            if (names is not null && CombatCode(d, ref i, to, args, names, sb)) continue;
            // A 01 len kind ... tag nothing above named: skip it whole. len counts the bytes after itself
            // (GordianXI message-codes.md, "01 05 25 82 81 80 80"); printed, its kind and value bytes leaked as
            // stray characters (kind 0x29 is ")").
            if (c == 0x01 && i + 1 < to) { i = System.Math.Min(to - 1, i + 1 + d[i + 1]); continue; }
            // 0x0A followed by a slot number is a numeric parameter: "Obtained <0A><00> gil." is the
            // GIL_OBTAINED line with the amount in slot 0, and the second slot shows up as <0A><01>.
            // Established by lining entries up against the server's own IDs.lua comments for the same
            // indexes, so each placeholder is matched to the text the server says belongs there.
            if (c == COLOUR && i + 1 < to) { i++; continue; }
            // 0x12 <slot> is a number too, in the system table as well as the combat one ("Executing logout in
            // <12><00> seconds."), and 0x07 breaks the line in every table.
            if (c == 0x07) { sb.Append('\n'); continue; }
            // 08 is the player's name (12,292 zone lines) and 09 the speaking NPC's (467): GordianXI
            // docs/events/message-codes.md, after xi-tools. Dropped before, so "Welcome, <08>!" lost the name.
            if (c == 0x08) { sb.Append(names?.Player); continue; }
            if (c == 0x09) { sb.Append(names?.Speaker); continue; }
            // Every other code below 0x20 carries an argument (GordianXI message-codes.md): 02 / 03 a u16 screen
            // position, the rest one byte (05 skill, 0E sound, 11 spell, 18 / 19 entity names, 1C event string,
            // 1E a heading colour...). Their argument bytes are not text: printed, 1E 29 put a stray ")" after
            // "Objective:", and an argument of 08 or 09 would have printed a name.
            if (c is 0x02 or 0x03 && i + 2 < to) { i += 2; continue; }
            if (c is 0x04 or 0x05 or 0x06 or 0x0E or 0x0F or 0x11 or 0x15 or 0x18 or 0x19 or 0x1B or 0x1C or 0x1E && i + 1 < to) { i++; continue; }
            if ((c == PARAM || c == NUMBER) && i + 1 < to)
            {
                int slot = d[i + 1];
                i++;
                if (args is not null && slot < args.Count) sb.Append(args[slot].ToString("N0", CultureInfo.InvariantCulture));
                continue;
            }
            // 0x0C <slot>[a/b/c] picks the option the parameter's value indexes, which is how the Dynamis
            // area list and the craft-guild list are stored. 0x7F 0x92 <slot>[a/b] is the plural form:
            // option 0 when the value is 1, option 1 otherwise, as in "[day/days]" and "point[/s]".
            bool plural = c == ESCAPE && i + 2 < to && d[i + 1] == PLURAL;
            if ((c == CHOICE || plural) && TryChoice(d, i + (plural ? 1 : 0), to, args, plural, out string picked, out int after))
            {
                sb.Append(picked);
                i = after - 1;
                continue;
            }
            // A selector that could not pick (no parameter given): its slot byte is not text either.
            if (c == CHOICE && i + 1 < to) { i++; continue; }
            // EF n is an inline icon (the weather list's elements); not text.
            if (c == 0xEF && i + 1 < to) { i++; continue; }
            // Any other 7F code: skip it whole, by GordianXI's length table (message-codes.md, matching xi-tools),
            // so its argument byte does not print ("7F 34 03", the auto-close on 11,400 lines, printed "4").
            // 7F 94 / 7F 99 are numbers padded to two / four digits ("0A 00:7F 94 01" clock times).
            if (c == ESCAPE && i + 1 < to)
            {
                byte k = d[i + 1];
                if (k is 0x94 or 0x99 && i + 2 < to)
                {
                    int slot = d[i + 2];
                    if (args is not null && slot < args.Count) sb.Append(args[slot].ToString(k == 0x94 ? "D2" : "D4", CultureInfo.InvariantCulture));
                    i += 2;
                    continue;
                }
                int len = k == 0x38 ? 4
                        : k is >= 0x34 and <= 0x36 or 0x80 or 0x81 or 0x84 or >= 0x86 and <= 0x88 or 0x8C or 0x8F or 0x92
                            or >= 0x94 and <= 0x97 or 0x99 or >= 0xA0 and <= 0xAC or 0xB0 or 0xB1 or 0xB4 or 0xB5 ? 3 : 2;
                i += System.Math.Min(len, to - i) - 1;
                continue;
            }
            if (c is >= 0x20 and < 0x7F) sb.Append((char)c);
            else if (c == 0x0D) sb.Append(' ');
            // 0x00 is padding and is dropped.
        }
        // Collapse whitespace so a line broken by control codes reads as one sentence.
        var outSb = new StringBuilder(sb.Length);
        bool sp = false;
        foreach (char ch in sb.ToString())
        {
            if (ch == ' ') { if (!sp && outSb.Length > 0) outSb.Append(' '); sp = true; }
            else { outSb.Append(ch); sp = false; }
        }
        return outSb.ToString().TrimEnd();
    }
}
