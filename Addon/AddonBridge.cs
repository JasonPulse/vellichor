using System;

namespace Vellichor.Addon;

/// The one place the addon runtime reaches OUT to the live client for packet injection. Main sets these
/// sinks once (outgoing -> the map connection's Enqueue; incoming -> the parser dispatch). Windower's
/// windower.packets.inject_outgoing/inject_incoming and the Ashita equivalents route through here, so the
/// addon layer never holds a direct reference to the connection. Null sinks (no connection) are no-ops.
public static class AddonBridge
{
    /// Send a synthetic sub-packet to the server (full sub-packet bytes incl. the 4-byte header).
    public static Action<int, byte[]>? InjectOutgoing;
    /// Feed a synthetic sub-packet into the client as if received from the server.
    public static Action<int, byte[]>? InjectIncoming;

    /// Equip an inventory item into an equip slot: (equipSlot 0-15, inventorySlot, bag/container). GearSwap
    /// drives gear changes through this (windower.ffxi.set_equip); Main wires it to the 0x050 equip verb.
    public static Action<int, int, int>? Equip;

    /// Send a typed chat line (windower.chat.input). Wired to the client's own chat submit path so channel
    /// prefixes and auto-translate encoding behave exactly as they do for a human typing it.
    public static Action<string>? ChatInput;

    public static void SendOutgoing(int id, byte[] data) => InjectOutgoing?.Invoke(id, data);
    public static void SendIncoming(int id, byte[] data) => InjectIncoming?.Invoke(id, data);
    public static void DoEquip(int equipSlot, int invSlot, int bag) => Equip?.Invoke(equipSlot, invSlot, bag);
}
