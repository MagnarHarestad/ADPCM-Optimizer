using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AdpcmOptimizer;

/// <summary>
/// In-process port of the 4-bit IMA-ADPCM encoder/decoder core from adpcm-xq
/// (https://github.com/dbry/adpcm-xq), Copyright (c) 2024 David Bryant, BSD-3-Clause license.
/// Ported from adpcm-lib.c / adpcm-dns.c to remove the dependency on an external adpcm-xq.exe
/// process and let the optimizer work entirely in memory. Only the 4-bit / mono-or-stereo path
/// is ported, since that is the only configuration this application ever uses (standard IMA
/// ADPCM, matching what adpcm-xq.exe was invoked with: no "-x" exhaustive flag, no custom "-s"
/// shaping weight, no 2/3/5-bit variants).
/// </summary>
public static class AdpcmXqCodec
{
    private const int NoiseShapingOff = 0;
    private const int NoiseShapingStatic = 0x100;
    private const int NoiseShapingDynamic = 0x200;
    private const int NoiseShapingEnabledMask = NoiseShapingDynamic | NoiseShapingStatic;
    private const int LookaheadDepthMask = 0x0ff;
    private const int LookaheadNoBranching = 0x400;

    private const int WaveFormatImaAdpcm = 0x0011;

    // The fewest blocks worth encoding as a run of their own when noise shaping ties them together.
    private const int MinBlocksPerRun = 32;

    internal static readonly int[] StepTable =
    {
        7, 8, 9, 10, 11, 12, 13, 14,
        16, 17, 19, 21, 23, 25, 28, 31,
        34, 37, 41, 45, 50, 55, 60, 66,
        73, 80, 88, 97, 107, 118, 130, 143,
        157, 173, 190, 209, 230, 253, 279, 307,
        337, 371, 408, 449, 494, 544, 598, 658,
        724, 796, 876, 963, 1060, 1166, 1282, 1411,
        1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024,
        3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484,
        7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
        15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794,
        32767,
    };

    private static readonly int[] IndexTable4Bit = { -1, -1, -1, -1, 2, 4, 6, 8 };

    private struct AdpcmChannel
    {
        public int PcmData;
        public int ShapingWeight;
        public int Error;
        public int Index;
    }

    private sealed class AdpcmContext
    {
        public readonly AdpcmChannel[] Channels = new AdpcmChannel[2];
        public readonly LookaheadSearch Search = new();
        public readonly int NumChannels;
        public readonly int SampleRate;
        public readonly int ConfigFlags;
        public short LastShapingWeight;
        public int StaticShapingWeight = 1024;

        public AdpcmContext(int numChannels, int sampleRate, int lookahead, int noiseShaping)
        {
            NumChannels = numChannels;
            SampleRate = sampleRate;
            ConfigFlags = noiseShaping | lookahead;
            for (int ch = 0; ch < numChannels; ch++)
                Channels[ch].Index = -1;
        }

        public void SetShapingWeight(double weight)
        {
            StaticShapingWeight = (int)Math.Floor(weight * 1024.0 + 0.5);
            if (StaticShapingWeight > 1024) StaticShapingWeight = 1024;
            if (StaticShapingWeight < -1023) StaticShapingWeight = -1023;
        }
    }

    // ----------------------------------------------------------------------------------
    // Public API: encode/decode whole in-memory buffers, container included. No file I/O,
    // no external process -- this is what lets the optimizer evaluate a candidate purely
    // in memory instead of round-tripping through disk and a spawned adpcm-xq.exe.
    // ----------------------------------------------------------------------------------

    public static byte[] Encode(Pcm16Buffer pcm, int lookaheadLevel, bool noiseShapingEnabled, int blockSizePow2, Action<int>? onProgress = null, CancellationToken cancellationToken = default)
    {
        const int bps = 4;
        int numChannels = pcm.ChannelCount;
        int sampleRate = pcm.SampleRate;
        int totalSamples = pcm.SampleCount;

        int noiseShapingMode;
        double staticShapingWeight = 0.0;

        if (noiseShapingEnabled)
        {
            if (sampleRate > 64000)
            {
                noiseShapingMode = NoiseShapingStatic;
                staticShapingWeight = 1.0;
            }
            else
            {
                noiseShapingMode = NoiseShapingDynamic;
            }
        }
        else
        {
            noiseShapingMode = NoiseShapingOff;
        }

        int blockSize = AlignBlockSize(1 << blockSizePow2, numChannels, bps, false);
        int samplesPerBlock = BlockSizeToSampleCount(blockSize, numChannels, bps);

        var interleaved = new short[Math.Max(1, totalSamples) * numChannels];
        for (int ch = 0; ch < numChannels; ch++)
        {
            var src = pcm.Channels[ch];
            for (int i = 0; i < totalSamples; i++)
                interleaved[i * numChannels + ch] = src[i];
        }

        // Precompute every block's extent up front (byte-for-byte the same math the old
        // sequential loop did inline) so both the sequential and parallel paths below share
        // identical block boundaries/output offsets -- output layout never depends on which
        // path ran it.
        var blocks = new List<BlockPlan>();
        {
            int remaining = totalSamples;
            int inOffset = 0;
            int outputOffset = 0;
            while (remaining > 0)
            {
                int thisBlockPcmSamples = samplesPerBlock;
                int thisBlockAdpcmSamples = samplesPerBlock;
                int thisBlockSize = blockSize;

                if (thisBlockPcmSamples > remaining)
                {
                    thisBlockPcmSamples = remaining;
                    thisBlockSize = AlignBlockSize(SampleCountToBlockSize(remaining, numChannels, bps), numChannels, bps, true);
                    thisBlockAdpcmSamples = BlockSizeToSampleCount(thisBlockSize, numChannels, bps);
                }

                blocks.Add(new BlockPlan(inOffset, thisBlockPcmSamples, thisBlockAdpcmSamples, thisBlockSize, outputOffset));

                inOffset += thisBlockPcmSamples;
                outputOffset += thisBlockSize;
                remaining -= thisBlockPcmSamples;
            }
        }

        var output = blocks.Count == 0 ? Array.Empty<byte>() : new byte[blocks[^1].OutputByteOffset + blocks[^1].ThisBlockSize];

        (short[] Buffer, int Offset) PrepareBlockInput(in BlockPlan plan)
        {
            if (plan.ThisBlockAdpcmSamples == plan.ThisBlockPcmSamples)
                return (interleaved, plan.PcmOffsetSamples * numChannels);

            // Final block needs more samples than remain to fill its aligned size. Pad
            // deterministically by repeating the last real sample (never read past the end of
            // the real audio, unlike the reference C tool's approach of reading whatever
            // follows in memory -- any conformant decoder ignores these trailing pad samples
            // anyway via the fact chunk's true sample count).
            var blockInput = new short[plan.ThisBlockAdpcmSamples * numChannels];
            int blockInOffset = plan.PcmOffsetSamples * numChannels;
            Array.Copy(interleaved, blockInOffset, blockInput, 0, plan.ThisBlockPcmSamples * numChannels);
            for (int i = plan.ThisBlockPcmSamples; i < plan.ThisBlockAdpcmSamples; i++)
                for (int ch = 0; ch < numChannels; ch++)
                    blockInput[i * numChannels + ch] = interleaved[blockInOffset + (plan.ThisBlockPcmSamples - 1) * numChannels + ch];
            return (blockInput, 0);
        }

        // The dynamic noise-shaping curve of every block: computed from the input alone, each block
        // continuing from the last value of the one before.
        short[]?[] GenerateAllDns()
        {
            var curves = new short[]?[blocks.Count];
            short lastWeight = 0;
            for (int i = 0; i < blocks.Count; i++)
            {
                var (blockInput, blockInOffset) = PrepareBlockInput(blocks[i]);
                curves[i] = GenerateBlockDns(blockInput, blockInOffset, blocks[i].ThisBlockAdpcmSamples, numChannels, sampleRate, ref lastWeight);
            }
            return curves;
        }

        // Blocks can be encoded independently -- in parallel, across cores -- ONLY when both:
        //  - noise shaping is off. Dynamic noise shaping explicitly carries ctx.LastShapingWeight
        //    from one block into the next (see EncodeBlock/GenerateDnsValues), a genuine
        //    sequential dependency. Static noise shaping is excluded too even though its weight
        //    is a fixed constant, since its per-channel error-feedback accumulator (chan.Error)
        //    is never reset at a block boundary and hasn't been verified independent the way
        //    the off/lookahead>=3 combination below has.
        //  - lookahead >= 3. EncodeBlock's own condition for its from-scratch step-index search
        //    is "ctx.Channels[0].Index < 0 || lookahead >= 3" -- with lookahead >= 3 that search
        //    (and the fresh index it produces) runs on every block regardless of any prior
        //    block's ending index, so a brand-new AdpcmContext per block reproduces exactly what
        //    the shared-context sequential path would have done. Below 3, later blocks instead
        //    inherit their starting index from the previous block's ending state, a real
        //    cross-block dependency this fast path does not preserve.
        // PcmData is unconditionally overwritten from the raw input at the top of every block
        // regardless of lookahead, so it never carries state either way. With noise shaping off,
        // ShapingWeight is never assigned away from its zero default, which makes the
        // error-feedback term in EncodeSample4Bit always evaluate to zero -- so chan.Error's
        // value (which normally would carry across blocks) has no effect on the output at all.
        // Net effect: with noise shaping off and lookahead >= 3, a block's encoded bytes depend
        // only on its own input samples -- verified to produce byte-identical output to the
        // sequential path on a real file before this was enabled.
        bool canParallelize = noiseShapingMode == NoiseShapingOff && (lookaheadLevel & LookaheadDepthMask) >= 3 && blocks.Count > 1;

        if (canParallelize)
        {
            int completedBlocks = 0;
            int lastReportedPercent = -1;
            var progressLock = new object();

            Parallel.For(0, blocks.Count, new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount),
                CancellationToken = cancellationToken,
            },
            i =>
            {
                var plan = blocks[i];
                var (blockInput, blockInOffset) = PrepareBlockInput(plan);

                var blockCtx = new AdpcmContext(numChannels, sampleRate, lookaheadLevel & LookaheadDepthMask, noiseShapingMode);
                EncodeBlock(blockCtx, output, plan.OutputByteOffset, blockInput, blockInOffset, plan.ThisBlockAdpcmSamples, cancellationToken);

                if (onProgress != null)
                {
                    int done = Interlocked.Increment(ref completedBlocks);
                    int percent = (int)(done * 100L / blocks.Count);
                    lock (progressLock)
                    {
                        if (percent != lastReportedPercent)
                        {
                            lastReportedPercent = percent;
                            onProgress(percent);
                        }
                    }
                }
            });
        }
        else if (noiseShapingMode == NoiseShapingDynamic && (lookaheadLevel & LookaheadDepthMask) >= 3 && blocks.Count >= 2 * MinBlocksPerRun)
        {
            // Dynamic noise shaping with lookahead >= 3: every block starts from its own first sample
            // and its own step index search, so all that reaches it from the block before is the
            // channel's noise-shaping error (and the shaping curve, worked out for all blocks first;
            // and the step index, for a last block that is nothing but its header sample).
            // So each channel is cut into runs of blocks, encoded at the same time as if the error
            // before them were zero. Then, in order, each run is encoded again from its start with
            // the true error, until a block ends with the error it ended with the first time: from
            // there on everything is what encoding block after block gives. That error fades out
            // within a block or a few, so little is encoded twice - and if it never did, the result
            // would still be right, only slower.
            var dynamicShaping = GenerateAllDns();
            int runLength = Math.Max(MinBlocksPerRun, (blocks.Count + 2 * Environment.ProcessorCount - 1) / (2 * Environment.ProcessorCount));
            int runs = (blocks.Count + runLength - 1) / runLength;
            var ends = new (int Error, int Index)[numChannels][];
            for (int ch = 0; ch < numChannels; ch++)
                ends[ch] = new (int, int)[blocks.Count];

            int completedBlocks = 0;
            int lastReportedPercent = -1;
            var progressLock = new object();
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount), CancellationToken = cancellationToken };

            void EncodeOne(AdpcmContext ctx, int ch, int i)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var plan = blocks[i];
                var (blockInput, blockInOffset) = PrepareBlockInput(plan);
                EncodeBlockChannel(ctx, ch, output, plan.OutputByteOffset, blockInput, blockInOffset, plan.ThisBlockAdpcmSamples, dynamicShaping[i], cancellationToken);
            }

            Parallel.For(0, runs * numChannels, options, job =>
            {
                int ch = job % numChannels;
                int start = job / numChannels * runLength;
                var ctx = new AdpcmContext(numChannels, sampleRate, lookaheadLevel & LookaheadDepthMask, noiseShapingMode);
                for (int i = start; i < Math.Min(start + runLength, blocks.Count); i++)
                {
                    EncodeOne(ctx, ch, i);
                    ends[ch][i] = (ctx.Channels[ch].Error, ctx.Channels[ch].Index);

                    if (onProgress != null)
                    {
                        int done = Interlocked.Increment(ref completedBlocks);
                        int percent = (int)(done * 100L / (blocks.Count * (long)numChannels));
                        lock (progressLock)
                        {
                            if (percent > lastReportedPercent)
                            {
                                lastReportedPercent = percent;
                                onProgress(percent);
                            }
                        }
                    }
                }
            });

            Parallel.For(0, numChannels, options, ch =>
            {
                var ctx = new AdpcmContext(numChannels, sampleRate, lookaheadLevel & LookaheadDepthMask, noiseShapingMode);
                for (int start = runLength; start < blocks.Count; start += runLength)
                {
                    (ctx.Channels[ch].Error, ctx.Channels[ch].Index) = ends[ch][start - 1];
                    for (int i = start; i < blocks.Count; i++)
                    {
                        EncodeOne(ctx, ch, i);
                        var before = ends[ch][i];
                        ends[ch][i] = (ctx.Channels[ch].Error, ctx.Channels[ch].Index);
                        if (ends[ch][i] == before)
                            break;
                    }
                }
            });
        }
        else if (numChannels == 2 && blocks.Count > 1)
        {
            // Stereo that has to run block after block (noise shaping on, or lookahead below 3):
            // the two channels never share encoder state - each has its own predictor, step
            // index and noise-shaping error, and writes its own bytes of every block. The only
            // thing they share is the dynamic noise-shaping curve, which is computed from the
            // input alone (carrying one value from block to block), so it is worked out for all
            // blocks first. Then left and right are encoded at the same time, each in exactly
            // the order the single-threaded loop used: byte-identical output, and stereo now takes
            // about as long as mono (it took twice as long).
            short[]?[]? dynamicShaping = noiseShapingMode == NoiseShapingDynamic ? GenerateAllDns() : null;

            int completedBlocks = 0;
            int lastReportedPercent = -1;
            var progressLock = new object();

            void EncodeChannel(int ch)
            {
                var ctx = new AdpcmContext(numChannels, sampleRate, lookaheadLevel & LookaheadDepthMask, noiseShapingMode);
                ctx.SetShapingWeight(staticShapingWeight);
                for (int i = 0; i < blocks.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var plan = blocks[i];
                    var (blockInput, blockInOffset) = PrepareBlockInput(plan);
                    EncodeBlockChannel(ctx, ch, output, plan.OutputByteOffset, blockInput, blockInOffset, plan.ThisBlockAdpcmSamples, dynamicShaping?[i], cancellationToken);

                    if (onProgress != null)
                    {
                        int done = Interlocked.Increment(ref completedBlocks);
                        int percent = (int)(done * 100L / (blocks.Count * 2L));
                        lock (progressLock)
                        {
                            if (percent > lastReportedPercent)
                            {
                                lastReportedPercent = percent;
                                onProgress(percent);
                            }
                        }
                    }
                }
            }

            var right = Task.Run(() => EncodeChannel(1), cancellationToken);
            try
            {
                EncodeChannel(0);
            }
            finally
            {
                // Always wait for the other channel, so it never outlives this call.
                try { right.Wait(CancellationToken.None); } catch (AggregateException) { }
            }
            if (right.IsFaulted)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(right.Exception!.InnerException!).Throw();
            cancellationToken.ThrowIfCancellationRequested();
        }
        else
        {
            var ctx = new AdpcmContext(numChannels, sampleRate, lookaheadLevel & LookaheadDepthMask, noiseShapingMode);
            ctx.SetShapingWeight(staticShapingWeight);

            int lastReportedPercent = -1;
            foreach (var plan in blocks)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var (blockInput, blockInOffset) = PrepareBlockInput(plan);
                EncodeBlock(ctx, output, plan.OutputByteOffset, blockInput, blockInOffset, plan.ThisBlockAdpcmSamples, cancellationToken);

                if (onProgress != null && totalSamples > 0)
                {
                    int inOffsetAfter = plan.PcmOffsetSamples + plan.ThisBlockPcmSamples;
                    int percent = (int)(inOffsetAfter * 100L / totalSamples);
                    if (percent != lastReportedPercent)
                    {
                        lastReportedPercent = percent;
                        onProgress(percent);
                    }
                }
            }
        }

        return BuildWavFile(output, numChannels, sampleRate, blockSize, samplesPerBlock, totalSamples);
    }

    private readonly struct BlockPlan
    {
        public readonly int PcmOffsetSamples;
        public readonly int ThisBlockPcmSamples;
        public readonly int ThisBlockAdpcmSamples;
        public readonly int ThisBlockSize;
        public readonly int OutputByteOffset;

        public BlockPlan(int pcmOffsetSamples, int thisBlockPcmSamples, int thisBlockAdpcmSamples, int thisBlockSize, int outputByteOffset)
        {
            PcmOffsetSamples = pcmOffsetSamples;
            ThisBlockPcmSamples = thisBlockPcmSamples;
            ThisBlockAdpcmSamples = thisBlockAdpcmSamples;
            ThisBlockSize = thisBlockSize;
            OutputByteOffset = outputByteOffset;
        }
    }

    public static AudioBuffer Decode(byte[] wavBytes)
    {
        const int bps = 4;
        using var ms = new MemoryStream(wavBytes);
        using var br = new BinaryReader(ms, Encoding.ASCII);

        if (ReadFourCC(br) != "RIFF")
            throw new InvalidDataException("Not a RIFF file.");
        _ = br.ReadInt32();
        if (ReadFourCC(br) != "WAVE")
            throw new InvalidDataException("Not a WAVE file.");

        short numChannels = 0;
        int sampleRate = 0;
        int blockAlign = 0;
        int totalSamples = -1;
        byte[]? data = null;

        while (br.BaseStream.Position < br.BaseStream.Length)
        {
            string chunkId = ReadFourCC(br);
            int chunkSize = br.ReadInt32();
            long next = br.BaseStream.Position + chunkSize;

            if (chunkId == "fmt ")
            {
                short formatTag = br.ReadInt16();
                numChannels = br.ReadInt16();
                sampleRate = br.ReadInt32();
                _ = br.ReadInt32(); // bytes per second
                blockAlign = br.ReadInt16();
                _ = br.ReadInt16(); // bits per sample

                if (formatTag != WaveFormatImaAdpcm)
                    throw new NotSupportedException($"Expected WAVE_FORMAT_IMA_ADPCM (0x11), found 0x{formatTag:X}.");
            }
            else if (chunkId == "fact")
            {
                totalSamples = br.ReadInt32();
            }
            else if (chunkId == "data")
            {
                data = br.ReadBytes(chunkSize);
            }

            br.BaseStream.Position = next + (chunkSize & 1);
        }

        if (data is null || numChannels <= 0 || sampleRate <= 0 || blockAlign <= 0)
            throw new InvalidDataException("Invalid ADPCM WAV file.");

        if (totalSamples < 0)
            throw new InvalidDataException("ADPCM WAV file is missing its 'fact' chunk (total sample count).");

        var outCh = new float[numChannels][];
        for (int ch = 0; ch < numChannels; ch++)
            outCh[ch] = new float[totalSamples];

        // BlockAlign from the fmt chunk is the nominal (non-final) block size, exactly as
        // written by Encode. The final block's possibly-shorter size is recomputed on the
        // fly below, mirroring Encode's own AlignBlockSize(..., roundUp:true) call so the
        // two stay self-consistent.
        int blockSize = blockAlign;
        int samplesPerBlock = BlockSizeToSampleCount(blockSize, numChannels, bps);

        var pcmBlock = new short[samplesPerBlock * numChannels];
        int remaining = totalSamples;
        int dataOffset = 0;
        int writtenTotal = 0;

        while (remaining > 0)
        {
            int thisBlockAdpcmSamples = samplesPerBlock;
            int thisBlockSize = blockSize;

            if (thisBlockAdpcmSamples > remaining)
            {
                thisBlockSize = AlignBlockSize(SampleCountToBlockSize(remaining, numChannels, bps), numChannels, bps, true);
                thisBlockAdpcmSamples = BlockSizeToSampleCount(thisBlockSize, numChannels, bps);

                if (pcmBlock.Length < thisBlockAdpcmSamples * numChannels)
                    pcmBlock = new short[thisBlockAdpcmSamples * numChannels];
            }

            if (dataOffset + thisBlockSize > data.Length)
                break;

            int decodedSamples = DecodeBlock(pcmBlock, 0, data, dataOffset, thisBlockSize, numChannels);
            if (decodedSamples <= 0)
                break;

            int usable = Math.Min(decodedSamples, remaining);
            for (int i = 0; i < usable; i++)
                for (int ch = 0; ch < numChannels; ch++)
                    outCh[ch][writtenTotal + i] = pcmBlock[i * numChannels + ch] / 32768f;

            writtenTotal += usable;
            remaining -= usable;
            dataOffset += thisBlockSize;
        }

        if (writtenTotal < totalSamples)
            for (int ch = 0; ch < numChannels; ch++)
                Array.Resize(ref outCh[ch], writtenTotal);

        return new AudioBuffer(sampleRate, outCh);
    }

    /// <summary>
    /// Decodes a raw, headerless 4-bit IMA/DVI ADPCM stream as produced by the "Kalms"
    /// adpcm-68k-master encoder (github: adpcm-68k, Codec/codec.cpp's plain <c>encode()</c>) --
    /// not a WAV file at all: no RIFF container, no per-block header or resync, just a
    /// continuous run of nibble-packed samples for the whole file, starting from an all-zero
    /// predictor/step-index state. That encoder is mono-only, so stereo material is split into
    /// two separate raw mono files (see <see cref="OptimizerEngine.AnalyzeExistingFilesAsync"/>).
    /// Verified directly against that project's codec.cpp reference decode(): step/index tables
    /// are identical to this class's own <see cref="StepTable"/>/<see cref="IndexTable4Bit"/>,
    /// but the nibble order is the reverse of this class's own block-based <see cref="DecodeBlock"/>
    /// -- high nibble of each byte decodes first, then the low nibble.
    /// </summary>
    public static AudioBuffer DecodeRawMono(byte[] data, int sampleRate)
    {
        int numSamples = data.Length * 2;
        var output = new float[numSamples];

        int valpred = 0;
        int index = 0;

        for (int i = 0; i < data.Length; i++)
        {
            byte b = data[i];

            valpred = ApplyRawDelta(valpred, b >> 4, ref index);
            output[i * 2] = valpred / 32768f;

            valpred = ApplyRawDelta(valpred, b & 0xf, ref index);
            output[i * 2 + 1] = valpred / 32768f;
        }

        return new AudioBuffer(sampleRate, new[] { output });
    }

    private static int ApplyRawDelta(int valpred, int delta, ref int index)
    {
        int step = StepTable[index];
        int vpdiff = step >> 3;
        if ((delta & 4) != 0) vpdiff += step;
        if ((delta & 2) != 0) vpdiff += step >> 1;
        if ((delta & 1) != 0) vpdiff += step >> 2;

        valpred = (delta & 8) != 0 ? valpred - vpdiff : valpred + vpdiff;
        valpred = Clip(valpred, -32768, 32767);

        index = Clip(index + IndexTable4Bit[delta & 0x7], 0, 88);
        return valpred;
    }

    /// <summary>
    /// True if <paramref name="data"/> starts with a RIFF/WAVE header (a normal ADPCM WAV file
    /// this class's own <see cref="Decode"/> can parse), false if it looks like a headerless raw
    /// stream (e.g. from the Kalms encoder -- see <see cref="DecodeRawMono"/>).
    /// </summary>
    public static bool LooksLikeWavFile(byte[] data)
        => data.Length >= 12 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F';

    /// <summary>
    /// Decodes a single ADPCM file, auto-detecting between a normal ADPCM WAV container (see
    /// <see cref="Decode"/>) and a headerless raw stream (see <see cref="DecodeRawMono"/>).
    /// If <paramref name="rightPath"/> is given, both files are decoded and combined into a
    /// stereo buffer (for material split into two raw mono files -- see
    /// <see cref="OptimizerEngine.AnalyzeExistingFilesAsync"/>). <paramref name="rawSampleRateHz"/>
    /// is required only when a file turns out to be headerless raw ADPCM, which carries no
    /// sample rate of its own.
    /// </summary>
    public static AudioBuffer DecodeFile(string path, string? rightPath = null, int? rawSampleRateHz = null)
    {
        AudioBuffer DecodeOne(string p)
        {
            byte[] bytes = File.ReadAllBytes(p);
            if (LooksLikeWavFile(bytes))
                return Decode(bytes);

            if (rawSampleRateHz is null or <= 0)
                throw new InvalidOperationException($"'{Path.GetFileName(p)}' has no WAV header -- it's a headerless raw ADPCM stream, and decoding it needs a sample rate to be supplied.");

            return DecodeRawMono(bytes, rawSampleRateHz.Value);
        }

        var left = DecodeOne(path);
        if (rightPath is null)
            return left;

        var right = DecodeOne(rightPath);
        if (left.SampleRate != right.SampleRate)
            throw new InvalidOperationException($"Left ({left.SampleRate}Hz) and right ({right.SampleRate}Hz) ADPCM files have different sample rates and cannot be combined.");

        int frames = Math.Min(left.SampleCount, right.SampleCount);
        var l = new float[frames];
        var r = new float[frames];
        Array.Copy(left.Channels[0], l, frames);
        Array.Copy(right.Channels[0], r, frames);
        return new AudioBuffer(left.SampleRate, new[] { l, r });
    }

    private static void EncodeBlock(AdpcmContext ctx, byte[] outbuf, int outOffset, short[] inbuf, int inOffset, int inbufcount, CancellationToken cancellationToken = default)
    {
        if (inbufcount == 0)
            return;

        short[]? dynamicShaping = (ctx.ConfigFlags & NoiseShapingDynamic) != 0
            ? GenerateBlockDns(inbuf, inOffset, inbufcount, ctx.NumChannels, ctx.SampleRate, ref ctx.LastShapingWeight)
            : null;

        // The channels of a block are independent of each other (see the stereo path in Encode).
        for (int ch = 0; ch < ctx.NumChannels; ch++)
            EncodeBlockChannel(ctx, ch, outbuf, outOffset, inbuf, inOffset, inbufcount, dynamicShaping, cancellationToken);
    }

    // The dynamic noise-shaping weights for a block's samples after its header sample: computed
    // from the input alone, continuing from the previous block's last weight.
    private static short[]? GenerateBlockDns(short[] inbuf, int inOffset, int inbufcount, int nch, int sampleRate, ref short lastWeight)
    {
        int count = inbufcount - 1;
        if (count <= 0)
            return null;

        var values = new short[count];
        GenerateDnsValues(inbuf, inOffset + nch, count, nch, sampleRate, values, -512, lastWeight);
        lastWeight = values[count - 1];
        return values;
    }

    // One channel of one block: header (first sample and step index) and its nibbles.
    private static void EncodeBlockChannel(AdpcmContext ctx, int ch, byte[] outbuf, int outOffset, short[] inbuf, int inOffset, int inbufcount,
        short[]? dynamicShaping, CancellationToken cancellationToken)
    {
        int nch = ctx.NumChannels;
        if (inbufcount == 0)
            return;

        ctx.Channels[ch].PcmData = inbuf[inOffset + ch];

        inbufcount--;
        int baseOffset = inOffset + nch;

        // Every channel's index is set in the same blocks, so "this channel has no index yet"
        // is the same test adpcm-xq makes on channel 0.
        if (inbufcount > 0 && (ctx.Channels[ch].Index < 0 || (ctx.ConfigFlags & LookaheadDepthMask) >= 3))
        {
            int flags = 16 | LookaheadNoBranching;
            if ((flags & LookaheadDepthMask) > inbufcount - 1)
                flags = (flags & ~LookaheadDepthMask) + (inbufcount - 1);

            {
                ulong minErr = ulong.MaxValue;
                var errorPerIndex = new ulong[89];
                int bestIndex = 0;

                for (int tindex = 0; tindex <= 88; tindex++)
                {
                    // This depth-16 exploratory search runs on nearly every block once
                    // lookahead >= 3 (not just the first), and a single call can take
                    // multiple seconds -- without a check here, cancellation could only ever
                    // be observed between whole blocks, which is exactly what made Cancel
                    // feel unresponsive during encoding on a real run.
                    //
                    // Tried parallelizing this loop across cores (each of the 89 trials is
                    // independent) expecting it to be the dominant per-block cost -- measured
                    // on a real file it was net-neutral to slightly negative (0.94x-1.03x), not
                    // a win. The actual dominant cost is EncodeChunks' per-sample lookahead
                    // search below, run once per sample in the block (hundreds of times) at the
                    // full configured lookahead depth, not this one-time, heavily-pruned
                    // 89-trial search. Left sequential.
                    if ((tindex & 7) == 0)
                        cancellationToken.ThrowIfCancellationRequested();

                    AdpcmChannel chan = ctx.Channels[ch];
                    chan.Index = tindex;
                    chan.ShapingWeight = 0;

                    errorPerIndex[tindex] = MinError4Bit(chan, nch, inbuf[baseOffset + ch], inbuf, baseOffset + ch, flags, out _, ulong.MaxValue);
                }

                for (int tindex = 0; tindex <= 87; tindex++)
                {
                    ulong terror = errorPerIndex[tindex];
                    if (tindex != 0)
                        terror = (errorPerIndex[tindex - 1] + terror + errorPerIndex[tindex + 1]) / 3;

                    if (terror < minErr)
                    {
                        bestIndex = tindex;
                        minErr = terror;
                    }
                }

                ctx.Channels[ch].Index = bestIndex;
            }
        }

        int header = outOffset + ch * 4;
        outbuf[header + 0] = (byte)(ctx.Channels[ch].PcmData & 0xFF);
        outbuf[header + 1] = (byte)((ctx.Channels[ch].PcmData >> 8) & 0xFF);
        outbuf[header + 2] = (byte)ctx.Channels[ch].Index;
        outbuf[header + 3] = 0;

        if (inbufcount > 0)
            EncodeChunks(ctx, ch, outbuf, outOffset + nch * 4, inbuf, baseOffset, inbufcount, dynamicShaping, cancellationToken);
    }

    private static void EncodeChunks(AdpcmContext ctx, int ch, byte[] outbuf, int outOffset, short[] samples, int inOffset, int inbufcount,
        short[]? dynamicShaping, CancellationToken cancellationToken)
    {
        const int bps = 4;
        int nch = ctx.NumChannels;

        {
            int shiftbits = 0, numbits = 0, j = 0;

            if ((ctx.ConfigFlags & NoiseShapingStatic) != 0)
                ctx.Channels[ch].ShapingWeight = ctx.StaticShapingWeight;

            int sampleOffset = inOffset + ch;

            var search = ctx.Search;
            search.SetSamples(samples, sampleOffset, nch, inbufcount);

            for (int i = 0; i < inbufcount; i++)
            {
                if ((i & 511) == 0)
                    cancellationToken.ThrowIfCancellationRequested();

                if ((ctx.ConfigFlags & NoiseShapingDynamic) != 0)
                    ctx.Channels[ch].ShapingWeight = dynamicShaping![i];

                shiftbits |= EncodeSample(ctx, ch, search, i, samples, sampleOffset, inbufcount - i) << numbits;
                sampleOffset += nch;

                numbits += bps;
                if (numbits >= 8)
                {
                    outbuf[outOffset + (j & ~3) * nch + (ch * 4) + (j & 3)] = (byte)shiftbits;
                    shiftbits >>= 8;
                    numbits -= 8;
                    j++;
                }
            }

            if (numbits != 0)
                outbuf[outOffset + (j & ~3) * nch + (ch * 4) + (j & 3)] = (byte)shiftbits;
        }
    }

    // Lookup tables for the lookahead search, built from the same formulas the search used to
    // evaluate inline - the search runs millions of times per second, and these turn its
    // repeated shifts, adds and clamps into one load each (1.5x faster on one core). Indexed
    // [stepIndex * 8 + (nibble & 7)].
    //  DeltaTable: the magnitude a nibble adds at a step index (step/8 + step/4 + step/2 + step).
    //  NextIndexTable: the step index after that nibble, clamped to 0..88.
    //  TryMask: for each first-choice nibble, the other nibbles adpcm-xq's search also tries -
    //  the four maximum-magnitude ones, and those within 3 quantizer steps of it.
    internal static readonly int[] DeltaTable = BuildDeltaTable();
    internal static readonly int[] NextIndexTable = BuildNextIndexTable();
    internal static readonly ushort[] TryMask = BuildTryMask();

    private static int[] BuildDeltaTable()
    {
        var table = new int[89 * 8];
        for (int index = 0; index <= 88; index++)
        {
            int step = StepTable[index];
            for (int n = 0; n < 8; n++)
            {
                int delta = step >> 3;
                if ((n & 1) != 0) delta += step >> 2;
                if ((n & 2) != 0) delta += step >> 1;
                if ((n & 4) != 0) delta += step;
                table[index * 8 + n] = delta;
            }
        }
        return table;
    }

    private static int[] BuildNextIndexTable()
    {
        var table = new int[89 * 8];
        for (int index = 0; index <= 88; index++)
            for (int n = 0; n < 8; n++)
                table[index * 8 + n] = Clip(index + IndexTable4Bit[n], 0, 88);
        return table;
    }

    private static ushort[] BuildTryMask()
    {
        var masks = new ushort[16];
        for (int nibble = 0; nibble < 16; nibble++)
            for (int test = 0; test < 16; test++)
                if (test != nibble && ((~test & 0x7) == 0 || Math.Abs(NibbleToDelta4(nibble) - NibbleToDelta4(test)) <= 3))
                    masks[nibble] |= (ushort)(1 << test);
        return masks;
    }

    private static int EncodeSample(AdpcmContext ctx, int ch, LookaheadSearch search, int position, short[] samples, int sampleOffset, int numSamplesRemaining)
    {
        ref AdpcmChannel chan = ref ctx.Channels[ch];
        int flags = ctx.ConfigFlags;
        int csample = samples[sampleOffset];

        if ((flags & NoiseShapingEnabledMask) != 0)
            csample = NoiseShape(ref chan, csample);

        if ((flags & LookaheadDepthMask) > numSamplesRemaining - 1)
            flags = (flags & ~LookaheadDepthMask) + (numSamplesRemaining - 1);

        int nibble = search.NextNibble(chan.PcmData, chan.Index, chan.Error, csample, position, flags & LookaheadDepthMask,
            chan.ShapingWeight, (flags & NoiseShapingEnabledMask) != 0);
        if (nibble < 0)
            MinError4Bit(chan, ctx.NumChannels, csample, samples, sampleOffset, flags, out nibble, ulong.MaxValue);

        int entry = chan.Index * 8 + (nibble & 0x07);
        int trialDelta = DeltaTable[entry];

        if ((nibble & 8) != 0)
            chan.PcmData -= trialDelta;
        else
            chan.PcmData += trialDelta;

        chan.Index = NextIndexTable[entry];
        chan.PcmData = Clip16(chan.PcmData);

        if ((flags & NoiseShapingEnabledMask) != 0)
            chan.Error += chan.PcmData;

        return nibble;
    }

    // adpcm-xq's lookahead search (min_error_4bit): the squared error of the best path through
    // the next samples, trying the first-choice nibble and, unless told not to branch, the
    // nibbles near it. The order nibbles are tried in, and the pruning, are unchanged, so the
    // chosen nibbles are exactly adpcm-xq's.
    private static ulong MinError4Bit(in AdpcmChannel pchan, int nch, int csample, short[] samples, int sampleOffset, int flags, out int bestNibble, ulong maxError)
    {
        int delta = csample - pchan.PcmData;
        AdpcmChannel chan = pchan;
        int step = StepTable[chan.Index];
        int nibble;

        // The quantizer: (|delta| * 4 + rounding) / step, capped at 7 - as three comparisons
        // instead of a division. q >= k exactly when num >= k * step, so this is the same q.
        int num = ((delta < 0 ? -delta : delta) << 2) + (step & 3) + ((step & 1) << 1);
        int mag = num >= 4 * step ? 4 : 0;
        if (num >= (mag + 2) * step) mag += 2;
        if (num >= (mag + 1) * step) mag += 1;
        nibble = delta < 0 ? 0x8 | mag : mag;

        int baseEntry = chan.Index * 8;
        int trialDelta = DeltaTable[baseEntry + mag];

        if ((nibble & 8) != 0)
            chan.PcmData -= trialDelta;
        else
            chan.PcmData += trialDelta;

        chan.PcmData = Clip16(chan.PcmData);
        bestNibble = nibble;
        long diff0 = chan.PcmData - csample;
        ulong minError = (ulong)(diff0 * diff0);

        if ((flags & LookaheadDepthMask) == 0 || minError >= maxError)
            return minError;

        chan.Index = NextIndexTable[baseEntry + mag];

        int nextSample = samples[sampleOffset + nch];
        int csample2;
        if ((flags & NoiseShapingEnabledMask) != 0)
        {
            chan.Error += chan.PcmData;
            csample2 = NoiseShape(ref chan, nextSample);
        }
        else
        {
            csample2 = nextSample;
        }

        minError += MinError4Bit(chan, nch, csample2, samples, sampleOffset + nch, flags - 1, out _, maxError - minError);

        if ((flags & LookaheadNoBranching) != 0)
            return minError;

        // LOOKAHEAD_EXHAUSTIVE (0x800) would try every nibble; never set by this app, kept for fidelity.
        int tries = (flags & 0x800) != 0 ? 0xFFFF & ~(1 << nibble) : TryMask[nibble];
        while (tries != 0)
        {
            int testnbl = System.Numerics.BitOperations.TrailingZeroCount(tries); // ascending, as before
            tries &= tries - 1;

            AdpcmChannel c2 = pchan;
            int td = DeltaTable[baseEntry + (testnbl & 7)];

            if ((testnbl & 8) != 0)
                c2.PcmData -= td;
            else
                c2.PcmData += td;

            c2.PcmData = Clip16(c2.PcmData);

            long diff = c2.PcmData - csample;
            ulong error = (ulong)(diff * diff);
            ulong threshold = maxError < minError ? maxError : minError;

            if (error < threshold)
            {
                c2.Index = NextIndexTable[baseEntry + (testnbl & 7)];

                int cs2;
                if ((flags & NoiseShapingEnabledMask) != 0)
                {
                    c2.Error += c2.PcmData;
                    cs2 = NoiseShape(ref c2, nextSample);
                }
                else
                {
                    cs2 = nextSample;
                }

                error += MinError4Bit(c2, nch, cs2, samples, sampleOffset + nch, flags - 1, out _, threshold - error);

                if (error < minError)
                {
                    bestNibble = testnbl;
                    minError = error;
                }
            }
        }

        return minError;
    }

    private static int DecodeBlock(short[] outbuf, int outOffset, byte[] inbuf, int inOffset, int inbufsize, int channels)
    {
        if (inbufsize < channels * 4)
            return 0;

        var pcmdata = new int[2];
        var index = new int[2];
        int samples = 1;
        int outPos = outOffset;
        int inPos = inOffset;

        for (int ch = 0; ch < channels; ch++)
        {
            int v = inbuf[inPos] | (inbuf[inPos + 1] << 8);
            short s = (short)v;
            outbuf[outPos++] = s;
            pcmdata[ch] = s;
            index[ch] = inbuf[inPos + 2];

            if (index[ch] < 0 || index[ch] > 88 || inbuf[inPos + 3] != 0)
                return 0;

            inbufsize -= 4;
            inPos += 4;
        }

        int chunks = inbufsize / (channels * 4);
        samples += chunks * 8;

        while (chunks-- > 0)
        {
            for (int ch = 0; ch < channels; ch++)
            {
                for (int i = 0; i < 4; i++)
                {
                    byte b = inbuf[inPos];
                    int step = StepTable[index[ch]];
                    int delta = step >> 3;

                    if ((b & 1) != 0) delta += step >> 2;
                    if ((b & 2) != 0) delta += step >> 1;
                    if ((b & 4) != 0) delta += step;

                    if ((b & 8) != 0)
                        pcmdata[ch] -= delta;
                    else
                        pcmdata[ch] += delta;

                    index[ch] = Clip(index[ch] + IndexTable4Bit[b & 0x7], 0, 88);
                    pcmdata[ch] = Clip16(pcmdata[ch]);
                    outbuf[outPos + i * 2 * channels] = (short)pcmdata[ch];

                    step = StepTable[index[ch]];
                    delta = step >> 3;

                    if ((b & 0x10) != 0) delta += step >> 2;
                    if ((b & 0x20) != 0) delta += step >> 1;
                    if ((b & 0x40) != 0) delta += step;

                    if ((b & 0x80) != 0)
                        pcmdata[ch] -= delta;
                    else
                        pcmdata[ch] += delta;

                    index[ch] = Clip(index[ch] + IndexTable4Bit[(b >> 4) & 0x7], 0, 88);
                    pcmdata[ch] = Clip16(pcmdata[ch]);
                    outbuf[outPos + (i * 2 + 1) * channels] = (short)pcmdata[ch];

                    inPos++;
                }

                outPos++;
            }

            outPos += channels * 7;
        }

        return samples;
    }

    private static int NoiseShape(ref AdpcmChannel chan, int sample)
    {
        int temp = -((chan.ShapingWeight * chan.Error + 512) >> 10);

        if (chan.ShapingWeight < 0 && temp != 0)
        {
            if (temp == chan.Error)
                temp = temp < 0 ? temp + 1 : temp - 1;

            chan.Error = -sample;
            sample += temp;
        }
        else
        {
            sample += temp;
            chan.Error = -sample;
        }

        return sample;
    }

    // Port of adpcm-dns.c: shifts quantization noise up/down in frequency based on the
    // spectrum of the source signal (15-tap fs/6 split-band filter + box-averaged ratio).
    private const int FilterLength = 15;
    private const int WindowLength = 101;

    private static void GenerateDnsValues(short[] samples, int sampleOffset, int sampleCount, int numChans, int sampleRate,
        short[] values, short minValue, short lastValue)
    {
        const float dbOffset = 7.3f, dbScaler = 64.0f;
        int filteredCount = sampleCount - FilterLength + 1;

        Array.Clear(values, 0, sampleCount);

        if (filteredCount <= 0)
            return;

        var lowFreq = new float[filteredCount];
        var highFreq = new float[filteredCount];

        if (numChans == 1)
        {
            for (int i = 0; i < filteredCount; i++)
            {
                int b = sampleOffset + i;
                float filterSum =
                    (samples[b + 0] + samples[b + 14]) * 0.00150031f +
                    (samples[b + 2] + samples[b + 12]) * -0.01703392f +
                    (samples[b + 3] + samples[b + 11]) * -0.03449186f +
                    (samples[b + 5] + samples[b + 9]) * 0.11776258f +
                    (samples[b + 6] + samples[b + 8]) * 0.26543272f +
                    samples[b + 7] * 0.33366033f;

                highFreq[i] = samples[b + 7] - filterSum;
                lowFreq[i] = filterSum;
            }
        }
        else
        {
            for (int i = 0; i < filteredCount; i++)
            {
                int b = sampleOffset + i * 2;
                float filterSum =
                    (samples[b + 0] + samples[b + 1] + samples[b + 28] + samples[b + 29]) * 0.00150031f +
                    (samples[b + 4] + samples[b + 5] + samples[b + 24] + samples[b + 25]) * -0.01703392f +
                    (samples[b + 6] + samples[b + 7] + samples[b + 22] + samples[b + 23]) * -0.03449186f +
                    (samples[b + 10] + samples[b + 11] + samples[b + 18] + samples[b + 19]) * 0.11776258f +
                    (samples[b + 12] + samples[b + 13] + samples[b + 16] + samples[b + 17]) * 0.26543272f +
                    (samples[b + 14] + samples[b + 15]) * 0.33366033f;

                highFreq[i] = samples[b + 14] + samples[b + 15] - filterSum;
                lowFreq[i] = filterSum;
            }
        }

        for (int i = filteredCount - 1; i > 0; i--)
            lowFreq[i] -= lowFreq[i - 1];

        lowFreq[0] = lowFreq[1];

        WinAverageBuffer(lowFreq, filteredCount, WindowLength >> 1);
        WinAverageBuffer(highFreq, filteredCount, WindowLength >> 1);

        float maxDb = 1024 / dbScaler - dbOffset;
        float minDb = minValue / dbScaler - dbOffset;
        float maxRatio = (float)Math.Pow(10.0, maxDb / 20.0);
        float minRatio = (float)Math.Pow(10.0, minDb / 20.0);

        for (int i = 0; i < filteredCount; i++)
        {
            if (highFreq[i] > 1.0f && lowFreq[i] > 1.0f)
            {
                float ratio = highFreq[i] / lowFreq[i];
                int shapingValue;

                if (ratio >= maxRatio)
                    shapingValue = 1024;
                else if (ratio <= minRatio)
                    shapingValue = minValue;
                else
                    shapingValue = (int)Math.Floor((Math.Log10(ratio) * 20.0 + dbOffset) * dbScaler + 0.5);

                values[i + (FilterLength >> 1)] = (short)shapingValue;
            }
        }

        for (int i = 0; i < FilterLength >> 1; i++)
        {
            values[i] = (short)((values[FilterLength >> 1] * (i + 1) + lastValue * ((FilterLength >> 1) - i) + (FilterLength >> 2))
                / ((FilterLength >> 1) + 1));
        }

        for (int i = filteredCount + (FilterLength >> 1); i < sampleCount; i++)
            values[i] = values[(FilterLength >> 1) + filteredCount - 1];
    }

    private static void WinAverageBuffer(float[] samples, int sampleCount, int halfWidth)
    {
        var output = new float[sampleCount];
        double sum = 0.0;
        int m = 0, n = 0;

        for (int i = 0; i < sampleCount; i++)
        {
            int k = Math.Min(i + halfWidth + 1, sampleCount);
            int j = Math.Max(i - halfWidth, 0);

            while (m < j)
            {
                sum -= (double)samples[m] * samples[m];
                if (sum < 0.0) sum = 0.0;
                m++;
            }

            while (n < k)
            {
                sum += (double)samples[n] * samples[n];
                n++;
            }

            output[i] = (float)Math.Sqrt(sum / (n - m));
        }

        Array.Copy(output, samples, sampleCount);
    }

    private static int NibbleToDelta4(int n) => n < 8 ? n + 1 : 7 - n;

    private static int Clip(int value, int min, int max) => value < min ? min : value > max ? max : value;

    private static short Clip16(int value) => (short)(value < -32768 ? -32768 : value > 32767 ? 32767 : value);

    private static int SampleCountToBlockSize(int sampleCount, int numChans, int bps)
        => ((sampleCount - 1) * bps + 31) / 32 * numChans * 4 + numChans * 4;

    private static int BlockSizeToSampleCount(int blockSize, int numChans, int bps)
        => (blockSize - numChans * 4) / numChans * 8 / bps + 1;

    private static int AlignBlockSize(int blockSize, int numChans, int bps, bool roundUp)
    {
        int sampleCount = BlockSizeToSampleCount(blockSize, numChans, bps) - 1;
        int sampleAlign = (bps & 1) != 0 ? 32 : 32 / bps;

        sampleCount = (sampleCount + (sampleAlign - 1) * (roundUp ? 1 : 0)) / sampleAlign * sampleAlign;
        return SampleCountToBlockSize(sampleCount + 1, numChans, bps);
    }

    private static byte[] BuildWavFile(byte[] adpcmData, int numChannels, int sampleRate, int blockSize, int samplesPerBlock, int totalSamples)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII);

        const int fmtSize = 20;
        const int factSize = 4;
        int bytesPerSecond = (int)((long)sampleRate * blockSize / samplesPerBlock);
        int riffSize = 4 + (8 + fmtSize) + (8 + factSize) + (8 + adpcmData.Length);

        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(riffSize);
        bw.Write(Encoding.ASCII.GetBytes("WAVE"));

        bw.Write(Encoding.ASCII.GetBytes("fmt "));
        bw.Write(fmtSize);
        bw.Write((short)WaveFormatImaAdpcm);
        bw.Write((short)numChannels);
        bw.Write(sampleRate);
        bw.Write(bytesPerSecond);
        bw.Write((short)blockSize);
        bw.Write((short)4);
        bw.Write((short)2);
        bw.Write((short)samplesPerBlock);

        bw.Write(Encoding.ASCII.GetBytes("fact"));
        bw.Write(factSize);
        bw.Write(totalSamples);

        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(adpcmData.Length);
        bw.Write(adpcmData);

        return ms.ToArray();
    }

    private static string ReadFourCC(BinaryReader br) => Encoding.ASCII.GetString(br.ReadBytes(4));
}
