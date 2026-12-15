using System.Collections.Generic;

namespace Vellichor.Dat;

/// Per-zone NPC dialog banks. The server never sends dialog text: 0x036 and its relatives carry a message
/// number only, and the client looks it up in the zone's own d_msg table. Finding which table was the last
/// missing piece, and it turned out to be arithmetic after all, just not on the id anyone would try first:
///
///     dialog file id = 6420 + zoneId      (zones 0-255)
///     dialog file id = 85335 + zoneId     (zones 256-299, Adoulin and later)
///
/// That was established rather than guessed. The server's own scripts/zones/&lt;Zone&gt;/IDs.lua files list, per
/// zone, the exact index of lines it sends along with their text, so each zone has a fingerprint of
/// (index, expected text) pairs that only its own table can satisfy. Scoring every fingerprinted zone
/// against the one file this rule predicts, 246 of 251 zones matched at least one line and 125 matched
/// every line (VELLICHOR_DMSGMAP with VELLICHOR_DMSGMAP_BASE=6420).
///
/// The second rule comes from atom0s's XiEvents ("Event DAT Files", the NA zone strings column): its paths
/// for zones 256-299 (ROM9/5/101.DAT for Western Adoulin, ROM/303/33.DAT for the Celennia Memorial Library)
/// all map through the VTABLEs to 85335 + zone. Western Adoulin's bank holds the server's own shop lines
/// at the indexes its IDs.lua uses (9851 Eukalline's geomantic plates, 9876 Defliaa's bread). An earlier
/// candidate, base 68255, matched only the shared system lines every bank carries and was rejected.
public sealed class ZoneDialog
{
    public const int FileBase = 6420;

    /// The global system message table, which is where 0x009 MESSAGE and 0x053 SYSTEMMES number into
    /// rather than any zone's bank. Found by content: it is the only d_msg file in the install whose
    /// entries match the server's MsgStd enum, scoring 5 of 5 on "You must wait longer to perform that
    /// action" at 38, "examines you" at 89, "Event skipped" at 117, "not the party leader" at 21 and
    /// "There are no party members" at 36. 325 entries.
    public const int SystemFileId = 7031;

    /// The combat message table, which 0x029 and 0x02D number into. A THIRD bank, not the system one: those
    /// packets carry MsgBasic ids, not MsgStd, even though the 0x029 header names the field's type MsgStd.
    /// Found the same way, by content: it is the only d_msg whose entries match MsgBasic, with "skill
    /// rises" at 38, "no effect on" at 75 and "gains the effect of" at 186. 1,023 entries.
    public const int BattleFileId = 7027;
    /// The emote sentences, two per emote: 2n aimed at someone, 2n+1 alone. Found by searching the banks for
    /// "waves" (probe dmsgfind): entry 16 is "waves to [the /].", 17 "waves.", and Wave is emote 8.
    public const int EmoteFileId = 7025;

    /// One emote sentence, without its actor (the game puts the name in front: "Zenku waves.").
    public string? EmoteText(int messageId, DMsgDecoder.Names? names = null) => FixedText(EmoteFileId, messageId, null, names);

    /// The dialog file id for a zone, or -1 when the zone is outside the range this rule covers.
    public static int FileIdFor(int zoneId) => zoneId switch
    {
        >= 0 and <= 255 => FileBase + zoneId,
        >= 256 and <= 299 => HighFileBase + zoneId,
        _ => -1,
    };

    /// Base of the zone banks for zones 256-299.
    public const int HighFileBase = 85335;

    private readonly DatArchive _dat;
    private readonly Dictionary<int, DMsgDecoder.Table?> _banks = new();

    public ZoneDialog(DatArchive dat) => _dat = dat;

    /// The dialog table for a zone, or null when there is no usable bank. Cached, including the misses, so
    /// a zone without one is not re-read on every message.
    public DMsgDecoder.Table? Bank(int zoneId)
    {
        if (_banks.TryGetValue(zoneId, out var cached)) return cached;
        DMsgDecoder.Table? t = null;
        int fileId = FileIdFor(zoneId);
        if (fileId > 0)
        {
            try
            {
                byte[]? raw = _dat.ReadFileId(fileId);
                if (raw is { Length: > 32 }) t = DMsgDecoder.Decode(raw);
            }
            catch { t = null; }
        }
        _banks[zoneId] = t;
        return t;
    }

    /// The text of one message from a fixed (non per-zone) bank, or null when it is out of range. The
    /// cache is keyed by the negated file id so it shares the per-zone dictionary without colliding.
    public string? FixedText(int fileId, int messageId, IReadOnlyList<int>? args = null, DMsgDecoder.Names? names = null)
    {
        var t = FixedBank(fileId);
        if (t is null || messageId < 0 || messageId >= t.Count) return null;
        string s = t.Text(messageId, args, names);
        return s.Length == 0 ? null : s;
    }

    /// Whether a combat message prints its number (the 0x12 0x01 code, "for 12 points of damage", "recovers
    /// 30 HP"). When it does not, the action's param is something else (Berserk's is its status id).
    public bool BattleShowsAmount(int messageId)
    {
        var t = FixedBank(BattleFileId);
        if (t is null || messageId < 0 || messageId >= t.Count) return true;
        int b = t.Offsets[messageId], e = messageId + 1 < t.Count ? t.Offsets[messageId + 1] : t.Data.Length;
        for (int i = b; i + 1 < e; i++) if (t.Data[i] == 0x12 && t.Data[i + 1] == 0x01) return true;
        return false;
    }

    private DMsgDecoder.Table? FixedBank(int fileId)
    {
        int key = -fileId;
        if (!_banks.TryGetValue(key, out var t))
        {
            t = null;
            try
            {
                byte[]? raw = _dat.ReadFileId(fileId);
                if (raw is { Length: > 32 }) t = DMsgDecoder.Decode(raw);
            }
            catch { t = null; }
            _banks[key] = t;
        }
        return t;
    }

    /// The game's skill word table: 1 to 63 the skill names as lines use them ("great axe"), 64 to 71 the
    /// /check ratings ("like a decent challenge"). Same container as the message banks, but its entries
    /// carry no 4-byte header. Found by searching the DATs for the rating text (ROM/27/66).
    public const int SkillWordFileId = 7021;

    public string? SkillWord(int id)
    {
        var t = FixedBank(SkillWordFileId);
        string s = t?.Plain(id) ?? "";
        return s.Length == 0 ? null : s;
    }

    /// The text of one GLOBAL system message, or null when it is out of range.
    public string? SystemText(int messageId, IReadOnlyList<int>? args = null, DMsgDecoder.Names? names = null)
        => FixedText(SystemFileId, messageId, args, names);

    /// The text of one COMBAT message, or null when it is out of range. Names fill in the actor, target
    /// and the spell or ability the line is about.
    public string? BattleText(int messageId, IReadOnlyList<int>? args = null, DMsgDecoder.Names? names = null)
        => FixedText(BattleFileId, messageId, args, names is null ? null : names with { Skill = SkillWord });

    /// The text of one message, or null when the zone has no bank or the index is out of range. Pass the
    /// packet's numbers and the numeric parameter slots are filled in.
    public string? Text(int zoneId, int messageId, IReadOnlyList<int>? args = null, DMsgDecoder.Names? names = null)
    {
        var t = Bank(zoneId);
        if (t is null || messageId < 0 || messageId >= t.Count) return null;
        string s = t.Text(messageId, args, names);
        return s.Length == 0 ? null : s;
    }
}
