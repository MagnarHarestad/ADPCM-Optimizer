using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace AdpcmOptimizer;

/// <summary>
/// The encoder's lookahead search, giving exactly the nibbles of adpcm-xq's min_error_4bit
/// (kept as <c>AdpcmXqCodec.MinError4Bit</c>) in far less time. Both look for the path through the
/// next samples with the smallest squared error, in the same tree of nibbles; what differs is how
/// much of the tree has to be visited:
///  - the best path found for one sample, minus its first step and plus one more, is a path for
///    the next sample too. Its error is known before the search starts, so everything that cannot
///    beat it is skipped from the outset;
///  - nibbles are tried nearest first, so good paths are found early;
///  - a jump the step size cannot catch up with costs an error no path avoids. LeastError works
///    out a lower limit for it from how far the predictor can move, so hopeless paths are left
///    at once instead of at the jump;
///  - the few samples that still need many nodes (nearly all the time went to them) go level by
///    level, where paths that reach the same state are merged: first only the best states, for a
///    good error to beat, then all of them - or depth first when states seldom coincide.
/// When several first nibbles share the smallest error, the one adpcm-xq reaches first is chosen.
/// adpcm-xq gives up on a sample when its first-choice nibble is too far off, which is only
/// right while that nibble is the nearest one. It always is, except where the predictor clips at
/// the 16-bit limits; if the path chosen here passes such a place, <see cref="NextNibble"/> says
/// so (-1) and the caller runs adpcm-xq's own search for that sample.
/// </summary>
internal sealed class LookaheadSearch
{
    // [stepIndex * 16 + nibble]: the signed change << 8 | the next step index.
    private static readonly int[] Moves = BuildMoves();

    // The first-choice nibble is min(7, (|delta| * 4 + bias) / step). Per step index: a
    // multiplier and an addend that give the same quotient with a shift instead of a division.
    private static readonly ulong[] Quantizer = BuildQuantizer();

    // [first choice * 2 + (its result is above the target ? 1 : 0)]: the nibbles to try, nearest
    // first, four bits each from the low end, with their count in the top four bits. Bit 40 + i is
    // set when, if both nibble i - 1 and nibble i are too far off, all after them are too: on each
    // side of the target the error only grows with the distance from the first choice.
    private static readonly ulong[] TryOrder = BuildTryOrder();

    // [stepIndex * 16 + k]: the furthest the predictor can move in k + 1 steps.
    private static readonly int[] Reach = BuildReach();

    private static int[] BuildReach()
    {
        var table = new int[89 * 16];
        for (int index = 0; index < 89; index++)
            for (int k = 0, at = index, sum = 0; k < 16; k++)
            {
                sum += AdpcmXqCodec.DeltaTable[at * 8 + 7];
                at = AdpcmXqCodec.NextIndexTable[at * 8 + 7];
                table[index * 16 + k] = sum;
            }
        return table;
    }

    private const int QuantizerShift = 40;

    private int[] targets = [];
    private int weight;
    private ulong tail;

    /// <summary>Sets the samples to search in: one channel of one block, after its header sample.</summary>
    public void SetSamples(short[] samples, int offset, int stride, int count)
    {
        // With room after them for reading 16 at a time.
        if (targets.Length < count + 16)
            targets = new int[count + 16];
        for (int i = 0; i < count; i++)
            targets[i] = samples[offset + i * stride];
        targets.AsSpan(count).Fill(targets[count - 1]);
        tail = 0;
    }

    private static int[] BuildMoves()
    {
        var table = new int[89 * 16];
        for (int index = 0; index < 89; index++)
            for (int nibble = 0; nibble < 16; nibble++)
            {
                int entry = index * 8 + (nibble & 7);
                int delta = AdpcmXqCodec.DeltaTable[entry];
                table[index * 16 + nibble] = ((nibble & 8) != 0 ? -delta : delta) << 8 | AdpcmXqCodec.NextIndexTable[entry];
            }
        return table;
    }

    private static ulong[] BuildQuantizer()
    {
        var table = new ulong[89 * 2];
        for (int index = 0; index < 89; index++)
        {
            int step = AdpcmXqCodec.StepTable[index];
            ulong reciprocal = ((1UL << QuantizerShift) + (ulong)step - 1) / (ulong)step;
            table[index * 2] = reciprocal * 4;
            table[index * 2 + 1] = reciprocal * (ulong)((step & 3) + ((step & 1) << 1));
        }
        return table;
    }

    private static ulong[] BuildTryOrder()
    {
        // Nibbles in order of the value they give, from the largest fall to the largest rise.
        static int Rank(int nibble) => nibble < 8 ? 8 + nibble : 15 - nibble;

        var table = new ulong[32];
        for (int first = 0; first < 16; first++)
            for (int above = 0; above < 2; above++)
            {
                var order = Enumerable.Range(0, 16)
                    .Where(n => n == first || (AdpcmXqCodec.TryMask[first] >> n & 1) != 0)
                    .OrderBy(n => Math.Abs(Rank(n) - Rank(first)) * 2 + ((Rank(n) < Rank(first)) == (above == 1) ? 0 : 1))
                    .ToArray();
                ulong packed = (ulong)order.Length << 60;
                for (int i = 0; i < order.Length; i++)
                    packed |= (ulong)order[i] << (i * 4);
                for (int i = 1; i < order.Length; i++)
                {
                    bool up = Rank(order[i]) > Rank(first), up1 = Rank(order[i - 1]) > Rank(first);
                    if (i > 1 && up != up1 || order.Skip(i + 1).All(n => Rank(n) > Rank(first) == up))
                        packed |= 1UL << (40 + i);
                }
                table[first * 2 + above] = packed;
            }
        return table;
    }

    private interface IShaping { static abstract bool On { get; } }
    private readonly struct Shaped : IShaping { public static bool On => true; }
    private readonly struct Unshaped : IShaping { public static bool On => false; }

    /// <summary>
    /// The nibble for the sample at <paramref name="position"/> in the targets, whose value after
    /// noise shaping is <paramref name="target"/>, or -1 when adpcm-xq's own search has to decide.
    /// </summary>
    public int NextNibble(int pcm, int index, int error, int target, int position, int depth, int shapingWeight, bool shaping)
    {
        weight = shapingWeight;
        return shaping
            ? Root<Shaped>(pcm, index, error, target, position, depth)
            : Root<Unshaped>(pcm, index, error, target, position, depth);
    }

    private int Root<T>(int pcm, int index, int error, int target, int position, int depth) where T : struct, IShaping
    {
        if (depth == 0)
            return FirstChoice(target - pcm, index);

        ref int next = ref targets[position + 1];
        int first = FirstChoice(target - pcm, index);

        ulong path = tail;
        long best = PathError<T>(pcm, index, error, target, ref next, depth, ref path);
        int bestNibble = (int)(path & 15);
        ulong bestTail = path >> 4;

        nodesLeft = Limit;
        Try<T>(pcm, index, error, target, ref next, depth, first, ref best, ref bestNibble, ref bestTail);

        if (nodesLeft < 0)
        {
            bool complete = Levels<T>(pcm, index, error, target, ref next, depth, first, Width0, ref best, ref bestNibble, ref bestTail, out bool merging);
            // The width cap bounds the memory a sample can take; past it, depth first needs none.
            if (!complete && (merging || !T.On || weight <= 0))
                complete = Levels<T>(pcm, index, error, target, ref next, depth, first, 1 << 17, ref best, ref bestNibble, ref bestTail, out _);
            if (!complete)
            {
                nodesLeft = long.MaxValue;
                Try<T>(pcm, index, error, target, ref next, depth, first, ref best, ref bestNibble, ref bestTail);
            }
        }
        // depth 16 has 17 nibbles; the first is not part of the tail, so 16 fit.
        tail = bestTail;
        int reach = Reach[index * 16 + Math.Min(depth, 15)];
        if (pcm + reach <= 32767 && pcm - reach >= -32768 && depth < 16)
            return bestNibble; // nothing can clip
        return Trusted<T>(pcm, index, error, target, ref next, depth, bestNibble, bestTail) ? bestNibble : -1;
    }

    private void Try<T>(int pcm, int index, int error, int target, ref int next, int depth, int first, ref long best, ref int bestNibble, ref ulong bestTail) where T : struct, IShaping
    {
        ulong order = TryOrder[first * 2 + (Step(pcm, index, first, out _) > target ? 1 : 0)];
        for (int count = (int)(order >> 60); count > 0; count--, order >>= 4)
        {
            int nibble = (int)(order & 15);
            int pcm2 = Step(pcm, index, nibble, out int index2);
            long diff = pcm2 - target;
            // Reached before the current best in adpcm-xq's order: an equal error is enough.
            bool earlier = nibble != bestNibble && bestNibble != first && (nibble == first || nibble < bestNibble);
            long budget = (earlier ? best + 1 : best) - diff * diff;
            if (budget <= 0)
                continue;

            long rest = Below<T>(pcm2, index2, error, ref next, depth - 1, budget, out ulong restPath);
            if (rest < budget)
            {
                best = diff * diff + rest;
                bestNibble = nibble;
                bestTail = restPath;
            }
        }
    }

    // The error of following `path` (made valid: where it leaves the tree, or ends, the first
    // choice is taken instead).
    private long PathError<T>(int pcm, int index, int error, int target, ref int next, int depth, ref ulong path) where T : struct, IShaping
    {
        long sum = 0;
        ulong valid = 0;
        ulong wanted = path;
        for (int i = 0; ; i++)
        {
            int nibble = FirstChoice(target - pcm, index);
            if (i < depth)
            {
                int want = (int)(wanted & 15);
                wanted >>= 4;
                if (i < depth - 1 && (AdpcmXqCodec.TryMask[nibble] >> want & 1) != 0)
                    nibble = want;
            }
            if (i < 16)
                valid |= (ulong)nibble << (i * 4);
            pcm = Step(pcm, index, nibble, out index);
            long diff = pcm - target;
            sum += diff * diff;
            if (i == depth)
                break;
            target = NextTarget<T>(pcm, ref error, Unsafe.Add(ref next, i));
        }
        path = valid;
        return sum;
    }

    // True when, all along the chosen path, the first choice was at least as near as the nibble taken.
    private bool Trusted<T>(int pcm, int index, int error, int target, ref int next, int depth, int nibble, ulong path) where T : struct, IShaping
    {
        for (int i = 0; i < depth; i++)
        {
            int first = FirstChoice(target - pcm, index);
            int taken = Step(pcm, index, nibble, out int index2);
            if (first != nibble && Math.Abs(Step(pcm, index, first, out _) - target) > Math.Abs(taken - target))
                return false;
            pcm = taken;
            index = index2;
            target = NextTarget<T>(pcm, ref error, Unsafe.Add(ref next, i));
            nibble = (int)(path & 15);
            path >>= 4;
        }
        return true;
    }

    // Depth-first nodes before a sample counts as heavy, and the width of the first beam.
    private const int Limit = 3000, Width0 = 256;
    private long nodesLeft;

    private struct State { public long Key; public ulong Id; public int Parent, Nibble; }
    private readonly State[][] levels = new State[17][];

    // Hash table over the level being made: state number + 1, or 0. Each level starts with a small
    // part of the array, so one sample that needed a large table does not slow down the rest.
    private const int FirstSlots = 1024;
    private int[] slots = new int[FirstSlots];
    private int slotCount;

    // Level by level: every distinct state (predictor, step index, next target) reached is followed
    // once, from the best path to it. Key = error * 32 + the first nibble's place in adpcm-xq's
    // order, so equal errors are settled as adpcm-xq settles them. True if no state was left out
    // for exceeding `width`: the answer is then exact, otherwise only a good one.
    private bool Levels<T>(int pcm, int index, int error, int target, ref int next, int depth, int first, int width, ref long best, ref int bestNibble, ref ulong bestTail, out bool merging) where T : struct, IShaping
    {
        long merged = 0, distinct = 0;
        long bound = best << 5 | (uint)(bestNibble == first ? 0 : bestNibble + 1);
        int bestState = -1, lastNibble = 0;
        bool complete = true;
        levels[0] ??= new State[1];
        levels[0][0] = new State { Id = Pack(pcm, index, target), Key = 0 };
        int count = 1;
        for (int d = 0; d < depth; d++)
        {
            var cur = levels[d];
            var nxt = levels[d + 1] ??= new State[1024];
            int made = 0;
            slotCount = FirstSlots;
            Array.Clear(slots, 0, slotCount);
            ref int ahead = ref Unsafe.Add(ref next, d);
            for (int i = 0; i < count; i++)
            {
                ulong id = cur[i].Id;
                long sofar = cur[i].Key;
                int p = (short)(id & 0xFFFF), x = (int)(id >> 16 & 0x7F), t = (int)(id >> 32);
                if (sofar >= bound) continue;
                if (d > 0 && Unreachable<T>(p, x, t, ref Unsafe.Add(ref next, d - 1), depth - d, (bound - sofar >> 5) + 1)) continue;
                int e0 = d == 0 ? error : weight < 0 ? -Unsafe.Add(ref next, d - 1) : -t;
                int f = FirstChoice(t - p, x);
                ulong order = TryOrder[f * 2 + (Step(p, x, f, out _) > t ? 1 : 0)];
                for (int c = (int)(order >> 60); c > 0; c--, order >>= 4)
                {
                    int nibble = (int)(order & 15);
                    int p2 = Step(p, x, nibble, out int x2);
                    long diff = p2 - t;
                    long key = sofar + (diff * diff << 5);
                    if (d == 0) key += nibble == first ? 0 : nibble + 1;
                    if (key >= bound) continue;
                    int e2 = e0;
                    int t2 = NextTarget<T>(p2, ref e2, ahead);
                    if (d == depth - 1)
                    {
                        long diff2 = Step(p2, x2, FirstChoice(t2 - p2, x2), out _) - t2;
                        key += diff2 * diff2 << 5;
                        if (key < bound) { bound = key; bestState = i; lastNibble = nibble; }
                        continue;
                    }
                    ulong id2 = Pack(p2, x2, t2);
                    int mask = slotCount - 1;
                    int h = (int)(id2 * 0x9E3779B97F4A7C15UL >> 40) & mask;
                    while (true)
                    {
                        int at = slots[h] - 1;
                        if (at < 0)
                        {
                            if (made == nxt.Length) { Array.Resize(ref nxt, made * 2); levels[d + 1] = nxt; }
                            nxt[made++] = new State { Key = key, Id = id2, Parent = i, Nibble = nibble };
                            slots[h] = made;
                            if (made * 2 > slotCount) Rehash(nxt, made);
                            break;
                        }
                        ref State o = ref nxt[at];
                        if (o.Id == id2)
                        {
                            merged++;
                            if (key < o.Key) { o.Key = key; o.Parent = i; o.Nibble = nibble; }
                            break;
                        }
                        h = (h + 1) & mask;
                    }
                }
            }
            distinct += made;
            if (made > width)
            {
                complete = false;
                made = KeepBest(nxt, made, width);
            }
            count = made;
        }
        merging = merged * 9 >= distinct;
        if (bestState >= 0)
        {
            ulong path = (ulong)lastNibble;
            for (int d = depth - 1; d > 0; d--)
            {
                ref State st = ref levels[d][bestState];
                path = path << 4 | (uint)st.Nibble;
                bestState = st.Parent;
            }
            bestNibble = (int)(path & 15);
            bestTail = path >> 4;
            best = bound >> 5;
        }
        return complete;
    }

    private static int KeepBest(State[] states, int count, int width)
    {
        var keys = new long[count];
        for (int i = 0; i < count; i++)
            keys[i] = states[i].Key;
        Array.Sort(keys);
        long limit = keys[width - 1];
        int kept = 0;
        for (int i = 0; i < count && kept < width; i++)
            if (states[i].Key <= limit)
                states[kept++] = states[i];
        return kept;
    }

    private void Rehash(State[] states, int count)
    {
        slotCount *= 4;
        if (slots.Length < slotCount)
            slots = new int[slotCount];
        else
            Array.Clear(slots, 0, slotCount);
        int mask = slotCount - 1;
        for (int i = 0; i < count; i++)
        {
            int h = (int)(states[i].Id * 0x9E3779B97F4A7C15UL >> 40) & mask;
            while (slots[h] != 0) h = (h + 1) & mask;
            slots[h] = i + 1;
        }
    }

    private static ulong Pack(int pcm, int index, int target) => (ushort)pcm | (ulong)(uint)index << 16 | (ulong)(uint)target << 32;

    // The smallest error of the samples from `next` on, or anything >= budget if it is not below
    // budget (> 0).
    private long Below<T>(int pcm, int index, int error, ref int next, int depth, long budget, out ulong path) where T : struct, IShaping
    {
        int target = NextTarget<T>(pcm, ref error, next);
        if (depth == 0)
        {
            int only = FirstChoice(target - pcm, index);
            long miss = Step(pcm, index, only, out _) - target;
            path = (ulong)only;
            return miss * miss;
        }

        path = 0;
        if (--nodesLeft < 0 || Unreachable<T>(pcm, index, target, ref next, depth, budget))
            return budget;

        int first = FirstChoice(target - pcm, index);
        int pcm2 = Step(pcm, index, first, out int index2);
        long diff = pcm2 - target;
        long best = budget;
        ulong order = TryOrder[first * 2 + (diff > 0 ? 1 : 0)];
        ulong stops = order >> 40;
        bool missed = false;
        for (int count = (int)(order >> 60); ;)
        {
            long left = best - diff * diff;
            if (left > 0)
            {
                missed = false;
                if (depth == 1)
                {
                    int error2 = error;
                    int target2 = NextTarget<T>(pcm2, ref error2, Unsafe.Add(ref next, 1));
                    int last = FirstChoice(target2 - pcm2, index2);
                    long miss = Step(pcm2, index2, last, out _) - target2;
                    if (miss * miss < left)
                    {
                        best = diff * diff + miss * miss;
                        path = (uint)last << 4 | (order & 15);
                    }
                }
                else
                {
                    long rest = Below<T>(pcm2, index2, error, ref Unsafe.Add(ref next, 1), depth - 1, left, out ulong restPath);
                    if (rest < left)
                    {
                        best = diff * diff + rest;
                        path = restPath << 4 | (order & 15);
                    }
                }
            }
            else if (missed && (stops & 1) != 0)
            {
                return best;
            }
            else
            {
                missed = true;
            }

            if (--count == 0)
                return best;
            order >>= 4;
            stops >>= 1;
            pcm2 = Step(pcm, index, (int)(order & 15), out index2);
            diff = pcm2 - target;
        }
    }

    // Whether the error from `next` on is certain to reach budget, however the nibbles are chosen.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Unreachable<T>(int pcm, int index, int target, ref int next, int depth, long budget) where T : struct, IShaping
    {
        ref int reach = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(Reach), index * 16);
        // Eight samples at a time; those past depth can only call LeastError in vain.
        var at = Vector256.Create(pcm);
        bool far = Vector256.GreaterThanAny(Vector256.Abs(Vector256.LoadUnsafe(ref next) - at), Vector256.LoadUnsafe(ref reach));
        if (depth >= 8)
            far |= Vector256.GreaterThanAny(Vector256.Abs(Vector256.LoadUnsafe(ref next, 8) - at), Vector256.LoadUnsafe(ref reach, 8));
        return far && LeastError<T>(pcm, target, ref next, ref reach, depth) >= budget;
    }

    // A lower limit for that error. The predictor starts at pcm and moves at most reach[k] in k + 1
    // steps, so it misses sample k by at least D[k]. Without noise shaping the error is at least the
    // sum of D squared. With it, a sample's miss is its own error e plus what the shaper carries
    // from the errors before it (a = |weight| / 1024): e[k] + a e[k-1] for a positive weight,
    // e[k] + a e[k-1] + a^2 e[k-2] + ... for a negative one. By Cauchy-Schwarz the sum of e squared
    // is then at least (sum D^2)^2 / (sum g^2), g being D gathered with the same factors. The 4
    // taken off D covers the shaper's rounding, the factor at the end that of the doubles.
    private long LeastError<T>(int pcm, int target, ref int next, ref int reach, int depth) where T : struct, IShaping
    {
        if (!T.On)
        {
            long sum = 0;
            for (int k = 0; k <= depth; k++)
            {
                long miss = Math.Abs(Unsafe.Add(ref next, k) - pcm) - Unsafe.Add(ref reach, k);
                if (miss > 0)
                    sum += miss * miss;
            }
            return sum;
        }

        double a = Math.Abs(weight) / 1024.0;
        double carried = weight < 0 ? Math.Abs(target - next) : 0;
        Span<double> misses = stackalloc double[17];
        misses[0] = Math.Max(0, Math.Abs(target - pcm) - reach);
        double squares = misses[0] * misses[0];
        for (int k = 1; k <= depth; k++)
        {
            carried *= a;
            double miss = Math.Max(0, Math.Abs(Unsafe.Add(ref next, k) - pcm) - Unsafe.Add(ref reach, k) - carried - 4);
            misses[k] = miss;
            squares += miss * miss;
        }
        if (squares == 0)
            return 0;
        double spread = 0, after = 0;
        for (int k = depth; k >= 0; k--)
        {
            double g = misses[k] + a * after;
            spread += g * g;
            after = weight < 0 ? g : misses[k];
        }
        return (long)(squares * squares / spread * 0.999999);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int FirstChoice(int delta, int index)
    {
        ref ulong q = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(Quantizer), index * 2);
        int sign = delta >> 31;
        ulong magnitude = (uint)((delta ^ sign) - sign);
        int quotient = (int)((magnitude * q + Unsafe.Add(ref q, 1)) >> QuantizerShift);
        return (quotient > 7 ? 7 : quotient) | (sign & 8);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Step(int pcm, int index, int nibble, out int nextIndex)
    {
        int move = Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(Moves), index * 16 + nibble);
        nextIndex = move & 0xFF;
        pcm += move >> 8;
        if ((short)pcm != pcm)
            pcm = pcm < 0 ? -32768 : 32767;
        return pcm;
    }

    // The next sample's target after noise shaping (AdpcmXqCodec.NoiseShape), given the noise
    // shaper's error before and after this sample's nibble was chosen.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int NextTarget<T>(int pcm, ref int error, int sample) where T : struct, IShaping
    {
        if (!T.On)
            return sample;

        int w = weight;
        int e = error + pcm;
        int shift = -((w * e + 512) >> 10);
        if (w < 0)
        {
            if (shift != 0 && shift == e)
                shift += shift < 0 ? 1 : -1;
            error = -sample;
            return sample + shift;
        }
        sample += shift;
        error = -sample;
        return sample;
    }
}
