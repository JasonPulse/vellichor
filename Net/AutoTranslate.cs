using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Vellichor.Net;

/// FFXI auto-translate tokens. In a chat string a token is a six byte run: 0xFD, four key bytes, 0xFD.
/// The four bytes little-endian are the table key (type, language, category, index in that order), where
/// type 0x02 is a phrase, 0x07 an item and 0x13 a key item. Players see and type them as {Greetings}.
/// Table generated from the server's own autotranslate.cpp into data/autotranslate.json (28,347 phrases).
///
/// Both halves matter. Decode so incoming chat reads as text instead of mojibake, and encode so a player
/// (or an addon calling windower.chat) can send a real token that a Japanese client renders in Japanese.
public static class AutoTranslate
{
    public const byte Delimiter = 0xFD;

    private static readonly Dictionary<uint, string> ByKey = new();
    // Phrase (case-folded) -> key. First key wins, so the lowest-numbered entry is canonical for a phrase
    // that appears in several categories.
    private static readonly Dictionary<string, uint> ByPhrase = new(StringComparer.OrdinalIgnoreCase);
    private static bool _loaded;

    public static int Count => ByKey.Count;

    public static void Load(string dataDir)
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "autotranslate.json")));
            foreach (var kv in doc.RootElement.EnumerateObject())
            {
                if (!uint.TryParse(kv.Name, out var key) || kv.Value.GetString() is not { } phrase) continue;
                ByKey[key] = phrase;
                if (phrase.Length > 0) ByPhrase.TryAdd(phrase, key);
            }
        }
        catch { /* table missing: tokens pass through as {?} and encoding is a no-op */ }
    }

    /// The phrase for a token key, or null if the table does not have it.
    public static string? Phrase(uint key) => ByKey.TryGetValue(key, out var p) ? p : null;

    /// The token key for a phrase, or null. Case-insensitive, matching how players type them.
    public static uint? Key(string phrase) => ByPhrase.TryGetValue(phrase, out var k) ? k : null;

    /// The picker's category list. A token key packs (type, language, category, index) little-endian, and
    /// index 0 of each type-2 group is the group's own display name, which is how the retail auto-translate
    /// menu is organised. Returns (category byte, name) ordered by name.
    public static List<(byte Cat, string Name)> Categories()
    {
        var byCat = new Dictionary<byte, string>();
        foreach (var (key, phrase) in ByKey)
        {
            if ((key & 0xFF) != 0x02) continue;              // phrases only, not items or key items
            byte cat = (byte)((key >> 16) & 0xFF), idx = (byte)((key >> 24) & 0xFF);
            if (idx == 0) byCat[cat] = phrase;
        }
        var list = new List<(byte, string)>();
        foreach (var (c, n) in byCat) list.Add((c, n));
        list.Sort((a, b) => string.Compare(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    /// Every phrase in one category, in wire index order. Index 0 (the category's own name) is skipped.
    public static List<(uint Key, string Phrase)> InCategory(byte cat)
    {
        var rows = new List<(uint, string, byte)>();
        foreach (var (key, phrase) in ByKey)
        {
            if ((key & 0xFF) != 0x02 || (byte)((key >> 16) & 0xFF) != cat) continue;
            byte idx = (byte)((key >> 24) & 0xFF);
            if (idx == 0) continue;
            rows.Add((key, phrase, idx));
        }
        rows.Sort((a, b) => a.Item3.CompareTo(b.Item3));
        var outList = new List<(uint, string)>(rows.Count);
        foreach (var r in rows) outList.Add((r.Item1, r.Item2));
        return outList;
    }

    /// Replace every 0xFD..0xFD token in a raw chat payload with {Phrase}, and decode the rest as the
    /// Latin-1 the wire uses. An unterminated or unknown token becomes {?} rather than being dropped, so a
    /// malformed line is still readable and still visibly a token.
    public static string Decode(ReadOnlySpan<byte> raw)
    {
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] != Delimiter) { sb.Append((char)raw[i]); continue; }
            // 0xFD then four key bytes then a closing 0xFD.
            if (i + 5 < raw.Length && raw[i + 5] == Delimiter)
            {
                uint key = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(i + 1, 4));
                sb.Append('{').Append(Phrase(key) ?? "?").Append('}');
                i += 5;
            }
            else sb.Append("{?}");
        }
        return sb.ToString();
    }

    /// Turn {Phrase} spans in typed text back into wire tokens. Unknown braces are left exactly as typed,
    /// because players brace things that are not tokens and silently eating that text is worse than
    /// sending it.
    public static byte[] Encode(string text)
    {
        var outBytes = new List<byte>(text.Length + 8);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '{') { outBytes.Add((byte)text[i]); continue; }
            int close = text.IndexOf('}', i + 1);
            if (close < 0) { outBytes.Add((byte)text[i]); continue; }
            string inner = text[(i + 1)..close];
            if (Key(inner) is not { } key) { outBytes.Add((byte)text[i]); continue; }
            outBytes.Add(Delimiter);
            var k = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(k, key);
            outBytes.AddRange(k);
            outBytes.Add(Delimiter);
            i = close;
        }
        return outBytes.ToArray();
    }

    /// Offline check that decode and encode are inverses over the whole table, including the awkward cases
    /// (a token at the very start or end of a line, an unterminated token, an unknown key, braced text that
    /// is not a token). Run with VELLICHOR_ATTEST=1.
    public static string SelfTest()
    {
        if (Count == 0) return "FAIL table not loaded";
        var problems = new List<string>();

        // Every entry must survive a round trip through the wire form.
        int checked_ = 0;
        foreach (var (key, phrase) in ByKey)
        {
            if (Key(phrase) != key) continue;   // phrase shared with a lower key; not a round-trip failure
            var wire = Encode("{" + phrase + "}");
            if (wire.Length != 6 || wire[0] != Delimiter || wire[5] != Delimiter)
            { problems.Add($"encode shape for '{phrase}'"); break; }
            string back = Decode(wire);
            if (back != "{" + phrase + "}") { problems.Add($"round trip '{phrase}' -> '{back}'"); break; }
            checked_++;
        }

        string Rt(string s) => Decode(Encode(s));
        if (Rt("hi {Greetings} there") != "hi {Greetings} there") problems.Add("token mid-line");
        if (Rt("{Greetings}") != "{Greetings}") problems.Add("token alone");
        if (Rt("{Greetings} x") != "{Greetings} x") problems.Add("token at start");
        if (Rt("x {Greetings}") != "x {Greetings}") problems.Add("token at end");
        if (Rt("not a {token} here") != "not a {token} here") problems.Add("unknown brace preserved");
        if (Rt("unterminated {Greetings") != "unterminated {Greetings") problems.Add("unterminated brace");
        // An unknown key on the wire reads as {?} rather than vanishing.
        var bogus = new byte[] { Delimiter, 0xFF, 0xFF, 0xFF, 0xFF, Delimiter };
        if (Decode(bogus) != "{?}") problems.Add($"unknown key -> '{Decode(bogus)}'");
        // A stray delimiter with no room for a key must not read past the end, and the bytes after it are
        // still real text: emitting {?} and carrying on preserves the line, where swallowing the tail loses it.
        string trunc = Decode(new byte[] { (byte)'a', Delimiter, (byte)'b' });
        if (trunc != "a{?}b") problems.Add($"truncated token -> '{trunc}'");

        return problems.Count == 0
            ? $"PASS {checked_} phrases round-tripped plus 8 edge cases"
            : "FAIL " + string.Join("; ", problems);
    }
}
