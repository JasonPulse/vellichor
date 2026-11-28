using System.Collections.Generic;

namespace XiHeadless.Net;

/// One line of chat-log text passing through the hook chain, incoming (about to be added to the log) or
/// outgoing (typed or sent by a macro, about to be run). Every handler sees the same object in order.
///
/// Same two rules as PacketEvent, for the same reason: a block does not stop the chain, and `Original`
/// never changes. Windower's 'incoming text' passes (original, modified, mode, mode_modified, blocked) and
/// Ashita's text_in hands over an event with message, message_modified, mode and mode_modified; both are
/// views of these fields. The mode is the chat-log mode, the same number that picks the line's colour.
public sealed class TextEvent
{
    public int Mode { get; init; }
    public int ModeModified { get; set; }
    public string Original { get; init; } = "";
    public string Modified { get; set; } = "";
    public bool Blocked { get; set; }
    public bool Injected { get; init; }
}

public delegate void TextEventHook(TextEvent e);

/// The text half of the addon pipeline. Incoming runs where every log line enters (WorldState.AddChat), and
/// outgoing runs where every typed or macro line enters, so one hook sees all of either kind.
public static class TextHooks
{
    private static readonly List<TextEventHook> _incoming = new();
    private static readonly List<TextEventHook> _outgoing = new();

    public static bool HasIncoming { get; private set; }
    public static bool HasOutgoing { get; private set; }

    public static void OnIncoming(TextEventHook h) { lock (_incoming) { _incoming.Add(h); HasIncoming = true; } }
    public static void OnOutgoing(TextEventHook h) { lock (_outgoing) { _outgoing.Add(h); HasOutgoing = true; } }

    public static void RemoveIncoming(TextEventHook h) { lock (_incoming) { _incoming.Remove(h); HasIncoming = _incoming.Count > 0; } }
    public static void RemoveOutgoing(TextEventHook h) { lock (_outgoing) { _outgoing.Remove(h); HasOutgoing = _outgoing.Count > 0; } }

    public static void Clear()
    {
        lock (_incoming) { _incoming.Clear(); HasIncoming = false; }
        lock (_outgoing) { _outgoing.Clear(); HasOutgoing = false; }
    }

    /// Run the incoming chain. Returns the finished event; the caller drops the line if it is blocked.
    public static TextEvent RunIncoming(int mode, string text, bool injected = false) => Run(_incoming, mode, text, injected);

    /// Run the outgoing chain. Returns the finished event; the caller drops the line if it is blocked.
    public static TextEvent RunOutgoing(int mode, string text, bool injected = false) => Run(_outgoing, mode, text, injected);

    private static TextEvent Run(List<TextEventHook> hooks, int mode, string text, bool injected)
    {
        TextEventHook[] snapshot;
        lock (hooks) snapshot = hooks.ToArray();
        var e = new TextEvent { Mode = mode, ModeModified = mode, Original = text, Modified = text, Injected = injected };
        foreach (var h in snapshot)
        {
            try { h(e); }
            catch { } // a misbehaving addon hook must not break chat
        }
        return e;
    }
}
