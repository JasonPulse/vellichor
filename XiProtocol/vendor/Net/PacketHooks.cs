using System.Collections.Generic;

namespace XiHeadless.Net;

/// A registered packet handler. Receives the sub-packet id and its raw bytes (including the 4-byte header).
/// Return the bytes to continue with (the same array to pass through, a new array to modify), or null to
/// BLOCK the packet (dropped: incoming is never parsed, outgoing is never sent). Later handlers see the
/// output of earlier ones; once one blocks, the chain stops.
public delegate byte[]? PacketHook(int id, byte[] data);

/// Central interception point for every incoming and outgoing sub-packet. This is the foundation the addon
/// runtime plugs into (Windower "incoming/outgoing chunk", Ashita packet events): register a hook, then
/// observe, rewrite, or drop packets. Kept in the protocol layer so it works with or without the Lua layer.
/// Thread note: hooks run on the network thread (incoming) and the caller's thread (outgoing); keep them
/// fast and do not touch Godot nodes directly from them.
public static class PacketHooks
{
    private static readonly List<PacketHook> _incoming = new();
    private static readonly List<PacketHook> _outgoing = new();

    public static bool HasIncoming { get; private set; }
    public static bool HasOutgoing { get; private set; }

    public static void OnIncoming(PacketHook h) { lock (_incoming) { _incoming.Add(h); HasIncoming = true; } }
    public static void OnOutgoing(PacketHook h) { lock (_outgoing) { _outgoing.Add(h); HasOutgoing = true; } }

    public static void RemoveIncoming(PacketHook h) { lock (_incoming) { _incoming.Remove(h); HasIncoming = _incoming.Count > 0; } }
    public static void RemoveOutgoing(PacketHook h) { lock (_outgoing) { _outgoing.Remove(h); HasOutgoing = _outgoing.Count > 0; } }

    public static void Clear()
    {
        lock (_incoming) { _incoming.Clear(); HasIncoming = false; }
        lock (_outgoing) { _outgoing.Clear(); HasOutgoing = false; }
    }

    /// Run the incoming chain. Returns the (possibly rewritten) bytes to parse, or null to drop the packet.
    public static byte[]? RunIncoming(int id, byte[] data) => Run(_incoming, id, data);

    /// Run the outgoing chain. Returns the (possibly rewritten) bytes to send, or null to drop the packet.
    public static byte[]? RunOutgoing(int id, byte[] data) => Run(_outgoing, id, data);

    private static byte[]? Run(List<PacketHook> hooks, int id, byte[] data)
    {
        PacketHook[] snapshot;
        lock (hooks) snapshot = hooks.ToArray();
        foreach (var h in snapshot)
        {
            byte[]? result;
            try { result = h(id, data); }
            catch { continue; } // a misbehaving addon hook must not break the packet pipeline
            if (result is null) return null; // blocked
            data = result;
        }
        return data;
    }
}
