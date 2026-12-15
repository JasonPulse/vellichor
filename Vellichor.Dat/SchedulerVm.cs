using System;
using System.Collections.Generic;

namespace Vellichor.Dat;

/// The effect scheduler interpreter (chunk type 0x07), after FFXiMain's own: dispatcher 0x10057dc0, jump table
/// 0x1005da2c, step loop near 0x10057d1d (~/Code/RE/ffxi-retail/scheduler-ops.md). An op is a u32 header (op in the
/// low byte, its word count in bits 8..12) and its argument words. Word 1's low u16 of EVERY op is a delay in 60 Hz
/// frames, added before the op runs and waited out before the next one, so an op runs at the sum of the delays
/// before it. A scheduler runs on two actors: the one running it (the caster, side 0) and its target (side 1).
///
/// What it collects, per side, into an EffectData: generators started (0x02), motions (0x05), colour changes (0x29 on
/// the runner, 0x2A on its target), sounds (0x0A, 0x0B, 0x53, 0x60, 0xB3 name a 0x3D sequence). Sub-schedulers:
/// 0x03 runs one from the running scheduler's own DAT with the same roles, 0x57 one from the runner's DATs, and 0x09
/// one from the target's DATs with the roles swapped (the target's reaction to a hit). The conditionals branch on
/// the action result the scheduler was started for: 0x6B is a stack expression op, 0x64/0x65 run the 0x69 block
/// after them when the value popped is non-zero and the block after a following 0x67 otherwise, and the parent
/// skips both; 0x6A and 0x67 end the branch that reaches them.
public static class SchedulerVm
{
    /// One actor's DATs, searched in order for a scheduler or sound sequence by name (its own first, then the
    /// common scheduler DAT).
    public sealed class Actor
    {
        public readonly IReadOnlyList<EffectData> Dats;
        internal readonly List<Dictionary<string, (byte[] Payload, string Dir)>> Schedulers = new();
        public Actor(IReadOnlyList<EffectData> dats)
        {
            Dats = dats;
            foreach (var d in dats) Schedulers.Add(EffectDecoder.SchedulersOf(d.Source));
        }
    }

    // An else-if chain nests one level per branch (dam0 tests ten spike kinds before the reaction), so the depth
    // allows long chains; the op budget is what stops a scheduler that calls itself.
    private const int MaxDepth = 64;
    private static readonly Random Pick = new();

    private sealed class Ctx
    {
        public required Actor[] Actors;
        public required EffectData[] Out;
        public required IReadOnlyDictionary<int, int> Vars;
        public int Budget = 20_000;
    }

    /// Run scheduler `name` from `caster`'s DATs. Vars are the action result's variables (0x28 reaction, 0x2A
    /// animation, 0x2F the added effect's kind ...; see ActionVars); a variable not given reads 0. Returns what
    /// plays on the caster and on the target, or null when the caster's DATs have no such scheduler.
    public static (EffectData Caster, EffectData Target)? Run(Actor caster, Actor? target, string name, IReadOnlyDictionary<int, int>? vars = null)
    {
        if (Find(caster, name) is not { } root) return null;
        var c = new Ctx
        {
            Actors = new[] { caster, target ?? new Actor(Array.Empty<EffectData>()) },
            Out = new[] { Merged(caster.Dats), Merged(target?.Dats ?? Array.Empty<EffectData>()) },
            Vars = vars ?? new Dictionary<int, int>(),
        };
        Exec(c, root.Payload, 0, root.Dat, root.Dir, 0f, 0, 0);
        foreach (var o in c.Out) o.Sounds.AddRange(EffectDecoder.GeneratorSounds(o));
        return (c.Out[0], c.Out[1]);
    }

    /// Whether `caster`'s DATs carry scheduler `name`.
    public static bool Has(Actor caster, string name) => Find(caster, name) is not null;

    /// One DAT's "main" timeline, which plays where the effect is placed (a landed spell's DAT).
    public static void RunMain(EffectData e, byte[] main)
    {
        var c = new Ctx { Actors = new[] { new Actor(new[] { e }), new Actor(Array.Empty<EffectData>()) }, Out = new[] { e, new EffectData() }, Vars = new Dictionary<int, int>() };
        Exec(c, main, 0, 0, "", 0f, 0, 0);
        // A spell's DAT colours its target through 0x2A; with one actor here those land on side 1 and are kept.
        e.Tints.AddRange(c.Out[1].Tints);
        e.Sounds.AddRange(EffectDecoder.GeneratorSounds(e));
    }

    /// The variables a melee or ranged result gives the scheduler's 0x6B ops (scheduler-ops.md, its table of
    /// result offsets; names are LandSandBoat's).
    public static Dictionary<int, int> ActionVars(int category, int param, int reaction, int animation, int effect, int knockback,
        int value, int message, int addKind, int addInfo, int addValue, int addMessage,
        int spikeKind, int spikeInfo, int spikeValue, int spikeMessage, bool targetIsCharacter)
        => new()
        {
            [0x21] = category, [0x22] = param,
            [0x28] = reaction & 7, [0x29] = (reaction >> 3) & 3, [0x2A] = animation, [0x2B] = effect, [0x2C] = knockback,
            [0x2D] = value, [0x2E] = message,
            [0x2F] = addKind, [0x30] = addInfo, [0x31] = addValue, [0x32] = addMessage,
            [0x33] = spikeKind, [0x34] = spikeInfo, [0x35] = spikeValue, [0x36] = spikeMessage,
            [0x38] = targetIsCharacter ? 1 : 0,
        };

    private static EffectData Merged(IReadOnlyList<EffectData> dats)
    {
        var run = new EffectData { Source = dats.Count > 0 ? dats[0].Source : Array.Empty<byte>() };
        foreach (var d in dats)
        {
            run.Textures.AddRange(d.Textures); run.Generators.AddRange(d.Generators);
            foreach (var (k, v) in d.Sprites) run.Sprites.TryAdd(k, v);
            foreach (var (k, v) in d.Curves) run.Curves.TryAdd(k, v);
            foreach (var (k, v) in d.Meshes) run.Meshes.TryAdd(k, v);
            foreach (var (k, v) in d.Morphs) run.Morphs.TryAdd(k, v);
            foreach (var (k, v) in d.SoundIds) run.SoundIds.TryAdd(k, v);
        }
        return run;
    }

    private static (byte[] Payload, int Dat, string Dir)? Find(Actor a, string name, int first = -1)
    {
        if (first >= 0 && first < a.Schedulers.Count && a.Schedulers[first].TryGetValue(name, out var own)) return (own.Payload, first, own.Dir);
        for (int i = 0; i < a.Schedulers.Count; i++)
            if (a.Schedulers[i].TryGetValue(name, out var p)) return (p.Payload, i, p.Dir);
        return null;
    }

    private static int? SoundId(Actor a, int dat, string name)
    {
        if (dat >= 0 && dat < a.Dats.Count && a.Dats[dat].SoundIds.TryGetValue(name, out int own)) return own;
        foreach (var d in a.Dats) if (d.SoundIds.TryGetValue(name, out int id)) return id;
        return null;
    }

    /// Run a scheduler's ops [from, the end or the block's close) as one thread on `side`, starting at time `at`.
    private static float Exec(Ctx c, byte[] p, int from, int dat, string dir, float at, int side, int depth, int until = int.MaxValue)
    {
        var ops = EffectDecoder.RawOps(p);
        var stack = new Stack<long>();
        float t = at;
        for (int i = from; i < ops.Count && i < until; i++)
        {
            if (--c.Budget <= 0) return t;
            var (op, w) = ops[i];
            float delay = w.Length > 0 ? (short)(w[0] & 0xFFFF) / 60f : 0f;
            if (delay < 0) delay = 0;
            var o = c.Out[side];
            string name = w.Length > 1 ? EffectDecoder.Id4(w[1]) : "";
            switch (op)
            {
                case 0x02:
                    if (name.Length > 0) o.Timeline.Add((dir.Length > 0 ? dir + "/" + name : name, t, (w[0] >> 16) / 60f));
                    break;
                case 0x05:
                    // Word 2 names the clip family with a wildcard last letter ("d30?" is d300 and d301).
                    if (name.TrimEnd('?') is { Length: > 0 } clip) o.Motions.Add((clip, t));
                    break;
                case 0x29 or 0x2A when w.Length >= 2:
                {
                    uint col = w[1];
                    // 0x29 colours the one running the scheduler, 0x2A its target.
                    var tintOut = op == 0x29 ? o : c.Out[1 - side];
                    tintOut.Tints.Add((op == 0x2A, t, (w[0] >> 16) / 60f,
                        (col & 0xFF) / 128f, ((col >> 8) & 0xFF) / 128f, ((col >> 16) & 0xFF) / 128f, (col >> 24) / 128f));
                    break;
                }
                case 0x0A or 0x0B or 0x53 or 0x60 or 0xB3:
                    if (SoundId(c.Actors[side], dat, name) is int sid) o.Sounds.Add((sid, t));
                    break;
                case 0x03:
                    if (depth < MaxDepth && Find(c.Actors[side], name, dat) is { } sub) Exec(c, sub.Payload, 0, sub.Dat, sub.Dir, t, side, depth + 1);
                    break;
                case 0x57:
                    if (depth < MaxDepth && Find(c.Actors[side], name) is { } own) Exec(c, own.Payload, 0, own.Dat, own.Dir, t, side, depth + 1);
                    break;
                case 0x09:
                    if (depth < MaxDepth && Find(c.Actors[1 - side], name) is { } theirs) Exec(c, theirs.Payload, 0, theirs.Dat, theirs.Dir, t, 1 - side, depth + 1);
                    break;
                case 0x6B when w.Length >= 2:
                    // An operator carries no operand word; a push does.
                    Expr(c, stack, (int)(w[1] >> 16), (int)(w[1] & 0xFFFF), w.Length > 2 ? w[2] : 0);
                    break;
                case 0x64 or 0x65:
                {
                    bool yes = stack.Count > 0 && stack.Pop() != 0;
                    // The 0x69 block right after, then an optional 0x67 and the block after it.
                    if (i + 1 >= ops.Count || ops[i + 1].Op != 0x69) break;
                    int thenEnd = BlockEnd(ops, i + 1);
                    int elseStart = -1, elseEnd = -1;
                    if (thenEnd + 1 < ops.Count && ops[thenEnd + 1].Op == 0x67 && thenEnd + 2 < ops.Count && ops[thenEnd + 2].Op == 0x69)
                    { elseStart = thenEnd + 2; elseEnd = BlockEnd(ops, elseStart); }
                    if (depth < MaxDepth)
                    {
                        if (yes) Exec(c, p, i + 2, dat, dir, t + delay, side, depth + 1, thenEnd);
                        else if (elseStart >= 0) Exec(c, p, elseStart + 1, dat, dir, t + delay, side, depth + 1, elseEnd);
                    }
                    // The parent carries on after both blocks, without waiting for the branch.
                    i = elseEnd >= 0 ? elseEnd : thenEnd;
                    t += delay;
                    continue;
                }
                case 0x3D or 0xAF:
                {
                    // Handler 0x1005d5e9: run one of the ops up to the next 0x3E, picked at random (an empty 0x50 slot
                    // plays nothing: a monster's "vdam" voices one take in four out of seven hits), then carry on after
                    // the 0x3E with its delay in place of this op's. With no 0x3E the ops just run in turn.
                    int close = ops.FindIndex(i + 1, x => x.Op == 0x3E);
                    if (close < 0) break;
                    int n = close - i - 1;
                    if (n > 0 && depth < MaxDepth)
                    {
                        int k = i + 1 + Pick.Next(n);
                        Exec(c, p, k, dat, dir, t, side, depth + 1, k + 1);
                    }
                    i = close;
                    var cw = ops[close].W;
                    t += cw.Length > 0 ? Math.Max((short)(cw[0] & 0xFFFF), (short)0) / 60f : 0f;
                    continue;
                }
                case 0x6A or 0x67:
                    return t;
            }
            t += delay;
        }
        return t;
    }

    /// The index of the 0x6A closing the 0x69 at `open`.
    private static int BlockEnd(List<(int Op, uint[] W)> ops, int open)
    {
        int depth = 0;
        for (int i = open; i < ops.Count; i++)
        {
            if (ops[i].Op == 0x69) depth++;
            else if (ops[i].Op == 0x6A && --depth == 0) return i;
        }
        return ops.Count;
    }

    /// Op 0x6B, handler 0x1005d010: word 2 is (kind << 16 | operator), word 3 the operand. Operator 0x1C pushes: kind 3
    /// a variable, 1 an int, 2 a float. Any other pops A, then B, and pushes B op A.
    private static void Expr(Ctx c, Stack<long> s, int kind, int oper, uint operand)
    {
        if (oper == 0x1C)
        {
            s.Push(kind switch
            {
                3 => c.Vars.TryGetValue((int)operand, out int v) ? v : 0,
                2 => (long)BitConverter.Int32BitsToSingle((int)operand),
                _ => (int)operand,
            });
            return;
        }
        if (s.Count < 2) return;
        long a = s.Pop(), b = s.Pop();
        s.Push(oper switch
        {
            0x05 => b + a, 0x06 => b - a, 0x07 => b * a, 0x08 => a == 0 ? 0 : b / a,
            0x09 => b << (int)(a & 31), 0x0A => b >> (int)(a & 31),
            0x0B => b != a ? 1 : 0, 0x0C => b == a ? 1 : 0, 0x0D => b >= a ? 1 : 0,
            0x0E => b <= a ? 1 : 0, 0x0F => b > a ? 1 : 0, 0x10 => b < a ? 1 : 0,
            0x11 => b & a, 0x12 => b | a,
            _ => 0,
        });
    }
}
