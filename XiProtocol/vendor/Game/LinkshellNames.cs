using System;
using System.Text;

namespace XiHeadless.Game;

/// Linkshell names travel 6-bit packed, most significant bit first (the server's packBitsLE fills each
/// byte from its top bit), up to 20 characters in 15 bytes: a-z are 1 to 26, A-Z
/// 27 to 52, 0-9 53 to 62, and 63 ends the name (the server's EncodeStringLinkshell / DecodeStringLinkshell
/// in common/utils.cpp). Creating a linkshell sends a name this way, and 0x0CC carries it back this way.
public static class LinkshellNames
{
    public static byte[] Encode(string name)
    {
        var outBytes = new byte[15];
        int bit = 0;
        void Put(int v) { for (int i = 5; i >= 0; i--, bit++) if ((v >> i & 1) != 0) outBytes[bit >> 3] |= (byte)(0x80 >> (bit & 7)); }
        int n = 0;
        foreach (char c in name)
        {
            if (n == 20) break;
            int v = c is >= 'a' and <= 'z' ? c - 'a' + 1 : c is >= 'A' and <= 'Z' ? c - 'A' + 27 : c is >= '0' and <= '9' ? c - '0' + 53 : -1;
            if (v < 0) continue;   // the alphabet has no spaces or punctuation
            Put(v); n++;
        }
        if (n < 20) Put(63);
        return outBytes;
    }

    public static string Decode(ReadOnlySpan<byte> b)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 20 && (i * 6 + 6) <= b.Length * 8; i++)
        {
            int v = 0;
            for (int k = 0; k < 6; k++) { int bit = i * 6 + k; v <<= 1; if ((b[bit >> 3] & (0x80 >> (bit & 7))) != 0) v |= 1; }
            if (v is 0 or 63) break;
            sb.Append(v <= 26 ? (char)('a' + v - 1) : v <= 52 ? (char)('A' + v - 27) : v <= 62 ? (char)('0' + v - 53) : '?');
        }
        return sb.ToString();
    }
}
