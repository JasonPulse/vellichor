namespace Vellichor.Net;

/// The game's text encoding. Chat and names arrive as Shift-JIS bytes and the client keeps them one byte per
/// character (the Latin-1 view), because addons match on those bytes. Display decodes them here.
public static class ShiftJis
{
    /// Code page 932, from .NET's code-pages provider.
    public static readonly System.Text.Encoding Encoding =
        System.Text.CodePagesEncodingProvider.Instance.GetEncoding(932) ?? System.Text.Encoding.ASCII;

    /// The first byte of a two-byte character.
    public static bool IsLead(int b) => b is >= 0x81 and <= 0x9F or >= 0xE0 and <= 0xFC;

    /// A single-byte half-width katakana.
    public static bool IsHalfWidthKana(int b) => b is >= 0xA1 and <= 0xDF;

    /// Decode the character starting at text[i] (a byte-per-char string). Returns the decoded text and how
    /// many bytes it used, or null when text[i] does not start a Shift-JIS character beyond ASCII.
    public static (string text, int used)? DecodeAt(string text, int i)
    {
        int b = text[i];
        if (b > 0xFF) return null;
        if (IsLead(b) && i + 1 < text.Length && text[i + 1] <= 0xFF)
            return (Encoding.GetString(new[] { (byte)b, (byte)text[i + 1] }), 2);
        if (IsHalfWidthKana(b)) return (Encoding.GetString(new[] { (byte)b }), 1);
        return null;
    }
}
