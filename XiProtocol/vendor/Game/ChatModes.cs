namespace XiHeadless.Game;

/// The chat log speaks retail's log modes, the numbers the game's Font Colors settings and both addon
/// frameworks use (windower.add_to_chat(mode, ...), Ashita's e.mode). The server speaks channels
/// (chat_message_type.h). This is the one place the two meet.
///
/// The channel-to-mode pairs are Windower's generated chat table (res/chat.lua): each channel has the mode
/// a line from someone else lands in and the mode your own line lands in. The server's "no speaker"
/// channels (13-16, 28) are the same channels without a name, so they take their base channel's mode.
/// A channel with no known mode maps to Unknown rather than a guess.
public static class ChatModes
{
    public const byte Unknown = 0;

    // Your own lines.
    public const byte OwnSay = 1, OwnShout = 2, OwnYell = 3, OwnTell = 4, OwnParty = 5, OwnLinkshell = 6,
                      OwnEmote = 7, OwnLinkshell2 = 213;
    // Lines from others.
    public const byte Say = 9, Shout = 10, Yell = 11, Tell = 12, Party = 13, Linkshell = 14, Emote = 15,
                      System = 200, Linkshell2 = 214;
    // Unity chat (server channel 33), per Windower's chat table: 212 from others, 211 our own.
    public const byte Unity = 212, OwnUnity = 211;
    /// NPC dialog. Ashita's timestamp addon special-cases 150 and 151 as NPC chat.
    public const byte Npc = 150;

    /// A chat line as the game prints it: the sender is part of the line, written the way each channel writes
    /// it. Addons see this whole line (timestamp stamps its start), so it is built before the text hooks run.
    /// Lines with no sender (the emote sentences, which carry the name in their text) and modes that do not
    /// name one are left as they are.
    public static string Format(byte mode, string sender, string msg)
    {
        if (string.IsNullOrEmpty(sender)) return msg;
        return mode switch
        {
            Say or OwnSay or Shout or OwnShout or Yell or OwnYell or Npc => $"{sender} : {msg}",
            Tell => $"{sender}>> {msg}",
            OwnTell => $">>{sender} : {msg}",
            Party or OwnParty => $"({sender}) {msg}",
            Linkshell or OwnLinkshell or Linkshell2 or OwnLinkshell2 => $"<{sender}> {msg}",
            Unity or OwnUnity => $"{sender} : {msg}",
            // A typed emote (/em) reads as a sentence about its sender.
            Emote or OwnEmote => $"{sender} {msg}",
            _ => msg,
        };
    }

    /// The mode a line on this server channel lands in, from someone else (own = false) or from us.
    public static byte FromChannel(byte channel, bool own = false) => channel switch
    {
        0 or 13 => own ? OwnSay : Say,
        1 or 14 => own ? OwnShout : Shout,
        3 => own ? OwnTell : Tell,
        4 or 15 => own ? OwnParty : Party,
        5 or 16 => own ? OwnLinkshell : Linkshell,
        6 or 7 => System,
        8 => own ? OwnEmote : Emote,
        26 => own ? OwnYell : Yell,
        27 or 28 => own ? OwnLinkshell2 : Linkshell2,
        33 => own ? OwnUnity : Unity,
        _ => Unknown,
    };
}
