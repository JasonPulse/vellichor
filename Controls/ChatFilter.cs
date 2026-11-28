using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Godot;

namespace Vellichor.Controls;

/// <summary>
/// Retail's two chat filters, applied to other players' lines as the log draws them. The Language Filter
/// (chat.language_filter) replaces common swear words with "????". The Term Filter (chat.term_filter) hides a
/// line that contains any term from user://prohibited.txt unless it also contains one from user://allowed.txt
/// (one term per line, case-insensitive), the two lists retail keeps beside the game.
/// </summary>
public static class ChatFilter
{
    private static readonly Regex Swears = new(
        @"\b(fuck\w*|shit\w*|bitch\w*|cunt\w*|asshole\w*|bastard\w*|dickhead\w*|motherfuck\w*|bullshit)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string[]? _prohibited, _allowed;

    /// The line as it should show, or null when the Term Filter hides it.
    public static string? Apply(string line)
    {
        if (ClientSettings.GetInt("chat.term_filter", 0) == 1 && Hidden(line)) return null;
        if (ClientSettings.GetInt("chat.language_filter", 0) == 1) line = Swears.Replace(line, "????");
        return line;
    }

    private static bool Hidden(string line)
    {
        _prohibited ??= Load("user://prohibited.txt");
        _allowed ??= Load("user://allowed.txt");
        foreach (var t in _prohibited)
            if (line.Contains(t, System.StringComparison.OrdinalIgnoreCase))
            {
                foreach (var a in _allowed) if (line.Contains(a, System.StringComparison.OrdinalIgnoreCase)) return false;
                return true;
            }
        return false;
    }

    private static string[] Load(string res)
    {
        try
        {
            string path = ProjectSettings.GlobalizePath(res);
            if (!File.Exists(path)) return System.Array.Empty<string>();
            var list = new List<string>();
            foreach (var l in File.ReadAllLines(path)) if (l.Trim().Length > 0) list.Add(l.Trim());
            return list.ToArray();
        }
        catch { return System.Array.Empty<string>(); }
    }
}
