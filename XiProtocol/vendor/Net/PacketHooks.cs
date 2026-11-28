using System;
using System.Collections.Generic;

namespace XiHeadless.Net;

/// One packet passing through the hook chain. Every handler sees the same object, in registration order.
///
/// This is the shape both addon frameworks need. Windower passes `(id, original, modified, injected, blocked)`
/// and Ashita an event object with `data`, `data_modified`, `injected` and `blocked`; both are views of
/// these fields. Two rules come from how the real frameworks behave, not from taste:
/// - A block does NOT stop the chain. Later handlers still run and see `Blocked = true`, because real addons
///   check it (Ashita's tokens returns early on `e.blocked`). The packet is dropped only if it is still
///   blocked once every handler has run.
/// - `Original` never changes. A handler that wants the untouched wire bytes reads it; `Modified` carries the
///   result of every earlier rewrite.
public sealed class PacketEvent
{
    public int Id { get; init; }
    public byte[] Original { get; init; } = System.Array.Empty<byte>();
    public byte[] Modified { get; set; } = System.Array.Empty<byte>();
    public bool Blocked { get; set; }
    public bool Injected { get; init; }
}

/// A handler that reads and edits the shared event.
public delegate void PacketEventHook(PacketEvent e);

/// The older C# handler shape, still used by protocol-level observers and self-tests: return the bytes to
/// continue with, or null to block. It is adapted onto the event, and it does not run once the packet is
/// already blocked, which is the stop-on-block behaviour those callers were written against.
public delegate byte[]? PacketHook(int id, byte[] data);

/// Central interception point for every incoming and outgoing sub-packet, and the single ordered chain both
/// addon frameworks plug into. Kept in the protocol layer so it works with or without the Lua layer.
/// Thread note: hooks run on the network thread (incoming) and the caller's thread (outgoing); keep them
/// fast and do not touch Godot nodes directly from them.
public static class PacketHooks
{
    private static readonly List<PacketEventHook> _incoming = new();
    private static readonly List<PacketEventHook> _outgoing = new();
    // Lets RemoveIncoming/RemoveOutgoing find the adapter a legacy hook was wrapped in.
    private static readonly Dictionary<PacketHook, PacketEventHook> _adapters = new();

    public static bool HasIncoming { get; private set; }
    public static bool HasOutgoing { get; private set; }

    public static void OnIncomingEvent(PacketEventHook h) { lock (_incoming) { _incoming.Add(h); HasIncoming = true; } }
    public static void OnOutgoingEvent(PacketEventHook h) { lock (_outgoing) { _outgoing.Add(h); HasOutgoing = true; } }

    public static void RemoveIncomingEvent(PacketEventHook h) { lock (_incoming) { _incoming.Remove(h); HasIncoming = _incoming.Count > 0; } }
    public static void RemoveOutgoingEvent(PacketEventHook h) { lock (_outgoing) { _outgoing.Remove(h); HasOutgoing = _outgoing.Count > 0; } }

    public static void OnIncoming(PacketHook h) => OnIncomingEvent(Adapt(h));
    public static void OnOutgoing(PacketHook h) => OnOutgoingEvent(Adapt(h));

    public static void RemoveIncoming(PacketHook h) { if (Unadapt(h) is { } a) lock (_incoming) { _incoming.Remove(a); HasIncoming = _incoming.Count > 0; } }
    public static void RemoveOutgoing(PacketHook h) { if (Unadapt(h) is { } a) lock (_outgoing) { _outgoing.Remove(a); HasOutgoing = _outgoing.Count > 0; } }

    public static void Clear()
    {
        lock (_incoming) { _incoming.Clear(); HasIncoming = false; }
        lock (_outgoing) { _outgoing.Clear(); HasOutgoing = false; }
        lock (_adapters) _adapters.Clear();
    }

    /// Run the incoming chain. Returns the (possibly rewritten) bytes to parse, or null to drop the packet.
    public static byte[]? RunIncoming(int id, byte[] data, bool injected = false) => Run(_incoming, id, data, injected);

    /// Run the outgoing chain. Returns the (possibly rewritten) bytes to send, or null to drop the packet.
    public static byte[]? RunOutgoing(int id, byte[] data, bool injected = false) => Run(_outgoing, id, data, injected);

    private static byte[]? Run(List<PacketEventHook> hooks, int id, byte[] data, bool injected)
    {
        PacketEventHook[] snapshot;
        lock (hooks) snapshot = hooks.ToArray();
        var e = new PacketEvent { Id = id, Original = (byte[])data.Clone(), Modified = data, Injected = injected };
        foreach (var h in snapshot)
        {
            try { h(e); }
            catch { } // a misbehaving addon hook must not break the packet pipeline
        }
        if (e.Blocked) Note(id, "blocked");
        else if (!e.Modified.AsSpan().SequenceEqual(e.Original)) Note(id, "rewritten");
        return e.Blocked ? null : e.Modified;
    }

    // The first block and the first rewrite of each packet id are logged, so a live run shows that an
    // addon acted on real traffic without logging every packet.
    private static readonly HashSet<(int, string)> _noted = new();
    private static void Note(int id, string what)
    {
        lock (_noted) if (!_noted.Add((id, what))) return;
        XiHeadless.Log.Always($"[hooks] 0x{id:X3} {what} by an addon (first time)");
    }

    private static PacketEventHook Adapt(PacketHook h)
    {
        PacketEventHook a = e =>
        {
            if (e.Blocked) return;
            var r = h(e.Id, e.Modified);
            if (r is null) e.Blocked = true; else e.Modified = r;
        };
        lock (_adapters) _adapters[h] = a;
        return a;
    }

    private static PacketEventHook? Unadapt(PacketHook h) { lock (_adapters) return _adapters.TryGetValue(h, out var a) ? a : null; }
}
