using System;

namespace XiHeadless.Game;

/// One result of an action on one target. Field names and widths are Windower's (libs/actions.lua writes
/// the packet back with exactly these), because addons read them by these names; the server's own split
/// of the first 27 bits differs but the totals agree, and value/message sit in the same place either way.
public sealed record ActionResult(
    int Reaction, int Animation, int Effect, int Stagger, int Knockback, int Param, int Message, uint Unknown,
    bool HasAddEffect, int AddEffectAnimation, int AddEffectEffect, int AddEffectParam, int AddEffectMessage,
    bool HasSpikeEffect, int SpikeEffectAnimation, int SpikeEffectEffect, int SpikeEffectParam, int SpikeEffectMessage);

public sealed record ActionTarget(uint Id, ActionResult[] Actions);

/// 0x028 GP_SERV_COMMAND_BATTLE2, decoded once for everyone who reads it: the game parser and Windower's
/// windower.packets.parse_action. Two copies of this decode used to disagree (one started a byte early and
/// read the bits in the wrong order), which is why there is one now.
///
/// The bit stream is LSB-first (the server's unpackBitsBE, see PacketParsers.BitsBE) and starts at byte 5:
/// bytes 0-3 are the sub-packet header and byte 4 is the work size.
public sealed record ActionPacket(int Size, uint Actor, int TargetCount, int Category, int Param, int Unknown,
                                  uint Recast, ActionTarget[] Targets)
{
    /// The 32-bit id of the thing used (spell, ability, weapon skill, item): Windower splits it into a 16-bit
    /// param and 16 unknown bits, the server writes it as one cmd_arg.
    public uint CommandArg => (uint)Param | ((uint)Unknown << 16);

    /// Decode a full 0x028 sub-packet, header included. Short input decodes as zeros rather than throwing.
    public static ActionPacket Decode(ReadOnlySpan<byte> b)
    {
        int bit = 32;
        int Bits(ReadOnlySpan<byte> s, int n) => (int)PacketParsers.BitsBE(s, ref bit, n);
        int size = Bits(b, 8);
        uint actor = (uint)PacketParsers.BitsBE(b, ref bit, 32);
        int targetCount = Bits(b, 10);            // the server's 6-bit count plus 4 always-zero bits
        int category = Bits(b, 4);
        int param = Bits(b, 16);
        int unknown = Bits(b, 16);
        uint recast = (uint)PacketParsers.BitsBE(b, ref bit, 32);

        int n = Math.Min(targetCount, 16);
        var targets = new ActionTarget[n];
        for (int t = 0; t < n; t++)
        {
            uint id = (uint)PacketParsers.BitsBE(b, ref bit, 32);
            int count = Math.Min(Bits(b, 4), 8);
            var actions = new ActionResult[count];
            for (int a = 0; a < count; a++)
            {
                int reaction = Bits(b, 5), animation = Bits(b, 12), effect = Bits(b, 4), stagger = Bits(b, 3),
                    knockback = Bits(b, 3), value = Bits(b, 17), message = Bits(b, 10);
                uint unk = (uint)PacketParsers.BitsBE(b, ref bit, 31);
                bool hasAdd = Bits(b, 1) != 0;
                int aAnim = 0, aEff = 0, aParam = 0, aMsg = 0;
                if (hasAdd) { aAnim = Bits(b, 6); aEff = Bits(b, 4); aParam = Bits(b, 17); aMsg = Bits(b, 10); }
                bool hasSpike = Bits(b, 1) != 0;
                int sAnim = 0, sEff = 0, sParam = 0, sMsg = 0;
                if (hasSpike) { sAnim = Bits(b, 6); sEff = Bits(b, 4); sParam = Bits(b, 14); sMsg = Bits(b, 10); }
                actions[a] = new ActionResult(reaction, animation, effect, stagger, knockback, value, message, unk,
                                              hasAdd, aAnim, aEff, aParam, aMsg, hasSpike, sAnim, sEff, sParam, sMsg);
            }
            targets[t] = new ActionTarget(id, actions);
        }
        return new ActionPacket(size, actor, targetCount, category, param, unknown, recast, targets);
    }
}
