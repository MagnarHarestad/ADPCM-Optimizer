using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AdpcmOptimizer;

public sealed class OptimizerEngine
{
    public event Action<string>? Log;
    public event Action<int>? ProgressChanged;

    // How much of the overall 0-100% progress bar the candidate search phase occupies, with
    // the rest reserved for the final full-file encode. The search evaluates many candidates
    // (usually the dominant cost) while the final encode is just one, so it gets the larger
    // share; this is an approximation, not a real time-based split.
    private const int SearchPhasePercent = 85;

    public async Task<OptimizationRunResult> OptimizeAndConvertAsync(
        string inputPath,
        string outputPath,
        ProcessingOptions settings,
        AdpcmOptions adpcmOptions,
        CancellationToken cancellationToken = default)
    {
        var overallClock = Stopwatch.StartNew();
        var startedAt = DateTime.Now;
        Log?.Invoke($"Started: {startedAt:yyyy-MM-dd HH:mm:ss}");
        Log?.Invoke("Loading and preparing source audio (shared across all candidates)...");

        // Loading + resampling can take a real amount of time on a longer file -- run it off
        // the UI thread so the window stays responsive instead of freezing until it's done.
        double sourceLufs = 0.0, sourceTp = 0.0;
        var baseAudio = await Task.Run(() =>
        {
            var source = WavFile.Load(inputPath, cancellationToken);
            var measuring = MeasureSourceAsync(source, cancellationToken);
            var prepared = AudioPreprocessor.PrepareBase(source, settings, cancellationToken);
            (sourceLufs, sourceTp) = measuring.GetAwaiter().GetResult();
            Log?.Invoke($"Original file: {sourceLufs:F2} LUFS, {sourceTp:F2} dBTP");
            return prepared;
        }, cancellationToken).ConfigureAwait(false);

        // Preview of what the currently configured (baseline) settings alone would produce,
        // logged up front for visibility -- NOT necessarily what the search ends up encoding.
        // The search can select a different lowpass cutoff than this baseline, which changes
        // the signal's crest factor and therefore the achievable LUFS/True Peak after gain
        // staging, so the winning candidate's actual result (logged again near the end, right
        // before "Final encoding...") can legitimately differ from this preview.
        var baselineAudio = AudioPreprocessor.FinishFromBase(baseAudio, settings, out var baselineNormalization, cancellationToken);
        Log?.Invoke($"Prepared audio (baseline lowpass, before search): {baselineNormalization.AchievedLufs:F2} LUFS, {baselineNormalization.AchievedTruePeakDbtp:F2} dBTP");
        LogNormalizationResult(baselineNormalization, sourceLufs, sourceTp);

        double totalDurationSeconds = baseAudio.SampleCount / (double)baseAudio.SampleRate;
        var excerptPlan = ExcerptPlanner.Compute(totalDurationSeconds, adpcmOptions.ExcerptCoveragePercent, adpcmOptions.ExcerptSegmentSeconds);
        var scoringAudio = ExcerptPlanner.Extract(baseAudio, excerptPlan);

        Log?.Invoke(excerptPlan.IsWholeFile
            ? $"Scoring candidates against the full {totalDurationSeconds:F1}s file."
            : $"Scoring candidates against {excerptPlan.SegmentCount} x {excerptPlan.SegmentSeconds:F1}s excerpts ({excerptPlan.TotalSeconds:F1}s total, ~{excerptPlan.TotalSeconds / totalDurationSeconds * 100.0:F0}% of {totalDurationSeconds:F1}s). The winning candidate is still encoded on the full file at the end.");

        var candidates = BuildCandidates(settings, adpcmOptions);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var distinctCandidates = candidates.Where(c => seen.Add(CandidateKey(c))).ToList();

        // LookaheadLevel/NoiseShapingEnabled only affect the ADPCM encode step, not this
        // preprocessing stage, so many candidates share the same (lowpass, true-peak ceiling)
        // pair and would otherwise re-run lowpass filtering + LUFS/true-peak measurement
        // from scratch for an identical result. Cache it per distinct pair instead. Keyed
        // against the scoring (possibly excerpted) audio -- the final full-file encode below
        // is prepared separately since it must always run on the complete, un-excerpted file.
        var preparedCache = new ConcurrentDictionary<(bool LowpassEnabled, double LowpassCutoffHz, double TruePeakCeilingDbtp), (AudioBuffer Audio, NormalizationResult Normalization)>();

        // Scoring the whole file means candidates prepare exactly what the baseline preview
        // above and the final encode below prepare - same audio, same options (a candidate's
        // options are the settings with its own lowpass and normalization on). The baseline
        // is handed to the candidates, and the winner's preparation to the final encode,
        // instead of preparing the same audio again.
        if (excerptPlan.IsWholeFile && settings.NormalizeEnabled)
            preparedCache[(settings.LowpassEnabled, settings.LowpassCutoffHz, settings.TruePeakCeilingDbtp)] = (baselineAudio, baselineNormalization);
        var evaluated = new ConcurrentBag<OptimizationResult>();
        var bestLock = new object();
        OptimizationResult? best = null;
        int completed = 0;

        int parallelism = Math.Max(1, Environment.ProcessorCount);
        Log?.Invoke($"Evaluating {distinctCandidates.Count} candidates (up to {parallelism} at a time)...");

        var runClock = Stopwatch.StartNew();
        var etaLock = new object();
        double lastEtaLogSeconds = 0;

        // Per-candidate progress (0-100, written only by the worker that owns that index --
        // safe without locking since each index has exactly one writer), so the bar advances
        // continuously as each in-flight candidate's own encode makes progress, instead of
        // only jumping once per whole candidate completion.
        var candidateProgress = new double[distinctCandidates.Count];
        void ReportSearchProgress()
        {
            double sum = 0.0;
            foreach (double p in candidateProgress)
                sum += p;
            double fraction = candidateProgress.Length == 0 ? 1.0 : sum / (candidateProgress.Length * 100.0);
            ProgressChanged?.Invoke((int)Math.Round(fraction * SearchPhasePercent));
        }

        await Parallel.ForEachAsync(distinctCandidates.Select((c, i) => (Candidate: c, Index: i)), new ParallelOptions
        {
            MaxDegreeOfParallelism = parallelism,
            CancellationToken = cancellationToken,
        },
        (item, ct) =>
        {
            var (candidate, index) = item;
            var result = EvaluateCandidate(scoringAudio, settings, adpcmOptions, candidate, preparedCache,
                pct => { candidateProgress[index] = pct; ReportSearchProgress(); }, ct);
            candidateProgress[index] = 100;
            evaluated.Add(result);

            int done = Interlocked.Increment(ref completed);
            Log?.Invoke($"[{done}/{distinctCandidates.Count}] {candidate}");
            Log?.Invoke($"    SNR={result.SnrDb:F2} dB, PSNR={result.PsnrDb:F2} dB, RMSE(x1000)={result.Rmse * 1000:F3}, Score={result.Score:F2}");
            // The candidate search and the final full-file encode below are two separate
            // phases of one operation -- reporting each as its own independent 0-100% would
            // make the progress bar visibly jump back down partway through instead of
            // advancing smoothly like Convert's does. Search occupies the first
            // SearchPhasePercent of the bar; the final encode fills in the rest.
            ReportSearchProgress();

            // Adaptive ETA: extrapolate from observed throughput so far, refreshed at most
            // every ~20s. A fixed pre-run estimate turned out unreliable in practice since
            // per-candidate cost varies a lot with lookahead depth and the actual audio
            // content, so this self-corrects as real timing data accumulates.
            if (done >= Math.Min(parallelism, distinctCandidates.Count))
            {
                lock (etaLock)
                {
                    double elapsed = runClock.Elapsed.TotalSeconds;
                    if (elapsed - lastEtaLogSeconds >= 20.0 || done == distinctCandidates.Count)
                    {
                        double estimatedTotal = elapsed * distinctCandidates.Count / done;
                        double remaining = Math.Max(0.0, estimatedTotal - elapsed);
                        Log?.Invoke($"    Estimated time remaining: ~{FormatDuration(remaining)} (elapsed {FormatDuration(elapsed)})");
                        lastEtaLogSeconds = elapsed;
                    }
                }
            }

            lock (bestLock)
            {
                if (best is null || result.Score > best.Score)
                    best = result;
            }

            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);

        if (best is null)
            throw new InvalidOperationException("No optimization candidate succeeded.");

        Log?.Invoke($"Best candidate selected: {best.Candidate}");

        var finalPrep = settings.Clone();
        finalPrep.LowpassEnabled = best.Candidate.LowpassEnabled;
        finalPrep.LowpassCutoffHz = best.Candidate.LowpassCutoffHz;
        finalPrep.TruePeakCeilingDbtp = best.Candidate.TruePeakCeilingDbtp;
        finalPrep.NormalizeEnabled = true;

        NormalizationResult normalization;
        AudioBuffer finalAudio;
        if (excerptPlan.IsWholeFile && preparedCache.TryGetValue((finalPrep.LowpassEnabled, finalPrep.LowpassCutoffHz, finalPrep.TruePeakCeilingDbtp), out var preparedBest))
            (finalAudio, normalization) = preparedBest;
        else
            finalAudio = AudioPreprocessor.FinishFromBase(baseAudio, finalPrep, out normalization, cancellationToken);
        Log?.Invoke($"Prepared audio (ready for ADPCM encoding): {normalization.AchievedLufs:F2} LUFS, {normalization.AchievedTruePeakDbtp:F2} dBTP");
        LogNormalizationResult(normalization, sourceLufs, sourceTp);

        if (settings.SilencePaddingEnabled && settings.SilencePaddingSeconds > 0.0)
        {
            finalAudio = finalAudio.PrependSilence(settings.SilencePaddingSeconds);
            Log?.Invoke($"Prepended {settings.SilencePaddingSeconds:0.###}s of silence before the song starts.");
        }
        var finalPcm = finalAudio.ToPcm16(finalPrep.DitherMode);

        Log?.Invoke("Final encoding...");
        byte[] finalBytes = await Task.Run(
            () => AdpcmXqCodec.Encode(finalPcm, best.Candidate.LookaheadLevel, best.Candidate.NoiseShapingEnabled, adpcmOptions.BlockSizePow2,
                progress => ProgressChanged?.Invoke(SearchPhasePercent + (int)Math.Round(progress * (100 - SearchPhasePercent) / 100.0)), cancellationToken),
            cancellationToken).ConfigureAwait(false);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        await File.WriteAllBytesAsync(outputPath, finalBytes, cancellationToken).ConfigureAwait(false);

        // ADPCM's lossy quantization error near peaks can push the reconstructed true peak
        // slightly past what the pre-encode ceiling targeted (confirmed on a real file:
        // ~0.18dB overshoot) -- report what the actual final decoded file measures.
        var decoded = AdpcmXqCodec.Decode(finalBytes);
        double finalLufs = LoudnessMeter.MeasureIntegratedLufs(decoded, cancellationToken);
        double finalTp = TruePeakMeter.MeasureDbtp(decoded, cancellationToken: cancellationToken);
        Log?.Invoke($"Final ADPCM file (decoded): {finalLufs:F2} LUFS, {finalTp:F2} dBTP");

        // `best` is the same object reference stored inside `evaluated` (added there during
        // the search), so mutating it in place would silently overwrite the winning
        // candidate's excerpt-based search score with this full-file re-measurement --
        // corrupting the historical "all candidates" comparison for whichever one won. Build
        // a separate result instead so the search record stays intact.
        var metrics = SignalMetrics.Compare(finalAudio, decoded);
        var finalResult = new OptimizationResult
        {
            Candidate = best.Candidate,
            SnrDb = metrics.SnrDb,
            PsnrDb = metrics.PsnrDb,
            Rmse = metrics.Rmse,
            PeakErrorDb = metrics.PeakErrorDb,
            Score = Score(metrics),
            EncodedPath = outputPath,
            DecodedPath = string.Empty,
        };

        var evaluatedList = evaluated.ToList();
        overallClock.Stop();

        var report = new OptimizationReportRecord
        {
            InputPath = inputPath,
            OutputPath = outputPath,
            ElapsedSeconds = overallClock.Elapsed.TotalSeconds,
            Processing = settings,
            Adpcm = adpcmOptions,
            Best = finalResult,
            Evaluated = evaluatedList,
            SourceLufs = sourceLufs,
            SourceTruePeakDbtp = sourceTp,
            PreparedLufs = normalization.AchievedLufs,
            PreparedTruePeakDbtp = normalization.AchievedTruePeakDbtp,
            FinalLufs = finalLufs,
            FinalTruePeakDbtp = finalTp,
        };
        string reportPath = ReportHistoryStore.Save(report);

        Log?.Invoke($"Finished: {DateTime.Now:yyyy-MM-dd HH:mm:ss} (elapsed {FormatDuration(overallClock.Elapsed.TotalSeconds)})");
        ProgressChanged?.Invoke(100);

        return new OptimizationRunResult
        {
            BestResult = finalResult,
            Report = report,
            ReportJsonPath = reportPath,
        };
    }

    public async Task<OptimizationRunResult> ConvertAsync(string inputPath, string outputPath, ProcessingOptions settings, AdpcmOptions adpcmOptions, CancellationToken cancellationToken = default)
    {
        var overallClock = Stopwatch.StartNew();
        var startedAt = DateTime.Now;
        Log?.Invoke($"Started: {startedAt:yyyy-MM-dd HH:mm:ss}");
        Log?.Invoke("Loading and preparing source audio...");

        // Loading + resampling can take a real amount of time on a longer file -- run it off
        // the UI thread so the window stays responsive instead of freezing until it's done.
        NormalizationResult normalization = default;
        double sourceLufs = 0.0, sourceTp = 0.0;
        AudioBuffer? prepared = null;
        var pcm = await Task.Run(() =>
        {
            var source = WavFile.Load(inputPath, cancellationToken);
            var measuring = MeasureSourceAsync(source, cancellationToken);
            prepared = AudioPreprocessor.Prepare(source, settings, out normalization, cancellationToken);
            (sourceLufs, sourceTp) = measuring.GetAwaiter().GetResult();
            Log?.Invoke($"Original file: {sourceLufs:F2} LUFS, {sourceTp:F2} dBTP");

            Log?.Invoke($"Prepared audio (ready for ADPCM encoding): {normalization.AchievedLufs:F2} LUFS, {normalization.AchievedTruePeakDbtp:F2} dBTP");

            if (settings.SilencePaddingEnabled && settings.SilencePaddingSeconds > 0.0)
            {
                prepared = prepared.PrependSilence(settings.SilencePaddingSeconds);
                Log?.Invoke($"Prepended {settings.SilencePaddingSeconds:0.###}s of silence before the song starts.");
            }
            return prepared.ToPcm16(settings.DitherMode);
        }, cancellationToken).ConfigureAwait(false);
        LogNormalizationResult(normalization, sourceLufs, sourceTp);

        Log?.Invoke("Encoding...");
        byte[] encoded = await Task.Run(
            () => AdpcmXqCodec.Encode(pcm, adpcmOptions.LookaheadLevel, adpcmOptions.NoiseShapingEnabled, adpcmOptions.BlockSizePow2,
                progress => ProgressChanged?.Invoke(progress), cancellationToken),
            cancellationToken).ConfigureAwait(false);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        await File.WriteAllBytesAsync(outputPath, encoded, cancellationToken).ConfigureAwait(false);

        // ADPCM's lossy quantization error near peaks can push the reconstructed true peak
        // slightly past what the pre-encode ceiling targeted (confirmed on a real file:
        // ~0.18dB overshoot) -- report what the actual final decoded file measures, not just
        // what was targeted going in.
        var decoded = AdpcmXqCodec.Decode(encoded);
        double finalLufs = LoudnessMeter.MeasureIntegratedLufs(decoded, cancellationToken);
        double finalTp = TruePeakMeter.MeasureDbtp(decoded, cancellationToken: cancellationToken);
        Log?.Invoke($"Final ADPCM file (decoded): {finalLufs:F2} LUFS, {finalTp:F2} dBTP");

        var metrics = SignalMetrics.Compare(prepared!, decoded);
        var candidate = new OptimizationCandidate
        {
            LookaheadLevel = adpcmOptions.LookaheadLevel,
            NoiseShapingEnabled = adpcmOptions.NoiseShapingEnabled,
            LowpassEnabled = settings.LowpassEnabled,
            LowpassCutoffHz = settings.LowpassCutoffHz,
            TruePeakCeilingDbtp = settings.TruePeakCeilingDbtp,
        };
        var result = new OptimizationResult
        {
            Candidate = candidate,
            SnrDb = metrics.SnrDb,
            PsnrDb = metrics.PsnrDb,
            Rmse = metrics.Rmse,
            PeakErrorDb = metrics.PeakErrorDb,
            Score = Score(metrics),
            EncodedPath = outputPath,
            DecodedPath = string.Empty,
        };

        overallClock.Stop();
        var report = new OptimizationReportRecord
        {
            TimestampUtc = DateTime.UtcNow,
            InputPath = inputPath,
            OutputPath = outputPath,
            ElapsedSeconds = overallClock.Elapsed.TotalSeconds,
            Processing = settings,
            Adpcm = adpcmOptions,
            Best = result,
            Evaluated = new List<OptimizationResult> { result },
            SourceLufs = sourceLufs,
            SourceTruePeakDbtp = sourceTp,
            PreparedLufs = normalization.AchievedLufs,
            PreparedTruePeakDbtp = normalization.AchievedTruePeakDbtp,
            FinalLufs = finalLufs,
            FinalTruePeakDbtp = finalTp,
        };
        string reportPath = ReportHistoryStore.Save(report);

        Log?.Invoke($"Finished: {DateTime.Now:yyyy-MM-dd HH:mm:ss} (elapsed {FormatDuration(overallClock.Elapsed.TotalSeconds)})");
        ProgressChanged?.Invoke(100);

        return new OptimizationRunResult
        {
            BestResult = result,
            Report = report,
            ReportJsonPath = reportPath,
        };
    }

    /// <summary>
    /// Runs the same preprocessing chain as Convert (channel mix, resample, DC offset, lowpass,
    /// LUFS/true-peak normalization, silence padding, dither) but writes a plain 16-bit PCM WAV
    /// instead of ADPCM-encoding it. Not saved to Report History -- there's no ADPCM quality to score.
    /// </summary>
    public async Task ExportWavAsync(string inputPath, string outputPath, ProcessingOptions settings, CancellationToken cancellationToken = default)
    {
        var overallClock = Stopwatch.StartNew();
        Log?.Invoke($"Started: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Log?.Invoke("Loading and preparing source audio...");
        ProgressChanged?.Invoke(0);

        NormalizationResult normalization = default;
        double sourceLufs = 0.0, sourceTp = 0.0;
        await Task.Run(() =>
        {
            var source = WavFile.Load(inputPath, cancellationToken);
            Log?.Invoke($"Source: {source.SampleRate} Hz, {source.ChannelCount} ch, {source.SampleCount / (double)source.SampleRate:F1}s");
            var measuring = MeasureSourceAsync(source, cancellationToken);
            var prepared = AudioPreprocessor.Prepare(source, settings, out normalization, cancellationToken);
            (sourceLufs, sourceTp) = measuring.GetAwaiter().GetResult();
            Log?.Invoke($"Original file: {sourceLufs:F2} LUFS, {sourceTp:F2} dBTP");
            ProgressChanged?.Invoke(15);

            Log?.Invoke($"Prepared audio: {prepared.SampleRate} Hz, {prepared.ChannelCount} ch, {normalization.AchievedLufs:F2} LUFS, {normalization.AchievedTruePeakDbtp:F2} dBTP");
            ProgressChanged?.Invoke(80);

            if (settings.SilencePaddingEnabled && settings.SilencePaddingSeconds > 0.0)
            {
                prepared = prepared.PrependSilence(settings.SilencePaddingSeconds);
                Log?.Invoke($"Prepended {settings.SilencePaddingSeconds:0.###}s of silence before the song starts.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            prepared.ToPcm16(settings.DitherMode).Save(outputPath);
            ProgressChanged?.Invoke(90);
        }, cancellationToken).ConfigureAwait(false);
        LogNormalizationResult(normalization, sourceLufs, sourceTp);

        // Measure what was actually written (after 16-bit quantization + dither), not just the
        // float buffer that went in.
        var written = await Task.Run(() => WavFile.Load(outputPath, cancellationToken), cancellationToken).ConfigureAwait(false);
        double finalLufs = LoudnessMeter.MeasureIntegratedLufs(written, cancellationToken);
        double finalTp = TruePeakMeter.MeasureDbtp(written, cancellationToken: cancellationToken);
        Log?.Invoke($"Exported WAV (16-bit PCM, dither: {settings.DitherMode}): {finalLufs:F2} LUFS, {finalTp:F2} dBTP");
        Log?.Invoke($"Wrote {outputPath}");

        overallClock.Stop();
        Log?.Invoke($"Finished: {DateTime.Now:yyyy-MM-dd HH:mm:ss} (elapsed {FormatDuration(overallClock.Elapsed.TotalSeconds)})");
        ProgressChanged?.Invoke(100);
    }

    /// <summary>
    /// Catalogs a pre-existing ADPCM file (made outside the app, or before some of its fixes)
    /// alongside its original source WAV, into the same Report History as live conversions.
    /// No processing or encoding is performed -- only measurement. <paramref name="adpcmPathRight"/>
    /// lets two mono ADPCM files (left/right) that together make a stereo pair be combined for
    /// analysis, for sets that were split that way instead of encoded as a single stereo file.
    /// <paramref name="rawSampleRateHz"/> is required only for headerless raw ADPCM streams (no
    /// WAV container -- e.g. from the Kalms adpcm-68k-master encoder, see
    /// <see cref="AdpcmXqCodec.DecodeRawMono"/>); ignored for standard ADPCM WAV files, which
    /// carry their own sample rate.
    /// </summary>
    public async Task<OptimizationRunResult> AnalyzeExistingFilesAsync(
        string originalPath,
        string adpcmPath,
        string? adpcmPathRight,
        int? rawSampleRateHz = null,
        CancellationToken cancellationToken = default)
    {
        var overallClock = Stopwatch.StartNew();
        var startedAt = DateTime.Now;
        Log?.Invoke($"Started: {startedAt:yyyy-MM-dd HH:mm:ss}");
        Log?.Invoke("Analyzing existing files (measurement only -- no processing or encoding is performed)...");

        AudioBuffer DecodeOne(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (AdpcmXqCodec.LooksLikeWavFile(bytes))
                return AdpcmXqCodec.Decode(bytes);

            if (rawSampleRateHz is null or <= 0)
                throw new InvalidOperationException($"'{Path.GetFileName(path)}' has no WAV header -- it's a headerless raw ADPCM stream, and decoding it needs a sample rate to be supplied.");

            Log?.Invoke($"'{Path.GetFileName(path)}' has no WAV header -- decoding as a raw headerless ADPCM stream at {rawSampleRateHz}Hz.");
            return AdpcmXqCodec.DecodeRawMono(bytes, rawSampleRateHz.Value);
        }

        var (decoded, sourceLufs, sourceTp, finalLufs, finalTp, metrics) = await Task.Run(() =>
        {
            var src = WavFile.Load(originalPath, cancellationToken);
            double srcLufs = LoudnessMeter.MeasureIntegratedLufs(src, cancellationToken);
            double srcTp = TruePeakMeter.MeasureDbtp(src, cancellationToken: cancellationToken);
            Log?.Invoke($"Original file: {srcLufs:F2} LUFS, {srcTp:F2} dBTP");

            AudioBuffer dec;
            if (adpcmPathRight != null)
            {
                var left = DecodeOne(adpcmPath);
                var right = DecodeOne(adpcmPathRight);
                if (left.SampleRate != right.SampleRate)
                    throw new InvalidOperationException($"Left ({left.SampleRate}Hz) and right ({right.SampleRate}Hz) ADPCM files have different sample rates and cannot be combined.");

                int frames = Math.Min(left.SampleCount, right.SampleCount);
                var l = new float[frames];
                var r = new float[frames];
                Array.Copy(left.Channels[0], l, frames);
                Array.Copy(right.Channels[0], r, frames);
                dec = new AudioBuffer(left.SampleRate, new[] { l, r });
                Log?.Invoke($"Combined two mono ADPCM files into stereo ({left.SampleCount} / {right.SampleCount} samples, using shortest: {frames}).");
            }
            else
            {
                dec = DecodeOne(adpcmPath);
            }

            double fLufs = LoudnessMeter.MeasureIntegratedLufs(dec, cancellationToken);
            double fTp = TruePeakMeter.MeasureDbtp(dec, cancellationToken: cancellationToken);
            Log?.Invoke($"ADPCM file (decoded): {fLufs:F2} LUFS, {fTp:F2} dBTP");

            // Approximate baseline: channel/rate-match the RAW original to the decoded ADPCM's
            // own format. The exact lowpass cutoff and normalization originally used to create
            // this file aren't recoverable from its header, so this compares against the raw
            // original rather than the fully prepared audio a live Convert run would score
            // against -- SNR/PSNR here are an approximation, not identical to a fresh run's.
            var matched = src.ConvertChannels(dec.ChannelCount).Resample(dec.SampleRate, cancellationToken);
            var m = SignalMetrics.Compare(matched, dec);

            return (dec, srcLufs, srcTp, fLufs, fTp, m);
        }, cancellationToken).ConfigureAwait(false);

        var candidate = new OptimizationCandidate
        {
            LookaheadLevel = -1, // sentinel: unknown, not recoverable from an ADPCM file
            NoiseShapingEnabled = false,
            LowpassCutoffHz = 0,
            TruePeakCeilingDbtp = 0,
        };
        var result = new OptimizationResult
        {
            Candidate = candidate,
            SnrDb = metrics.SnrDb,
            PsnrDb = metrics.PsnrDb,
            Rmse = metrics.Rmse,
            PeakErrorDb = metrics.PeakErrorDb,
            Score = Score(metrics),
            EncodedPath = adpcmPathRight != null ? $"{adpcmPath} + {adpcmPathRight}" : adpcmPath,
            DecodedPath = string.Empty,
        };

        overallClock.Stop();
        var report = new OptimizationReportRecord
        {
            TimestampUtc = DateTime.UtcNow,
            InputPath = originalPath,
            OutputPath = result.EncodedPath,
            ElapsedSeconds = overallClock.Elapsed.TotalSeconds,
            Processing = new ProcessingOptions { SampleRate = decoded.SampleRate, Stereo = decoded.ChannelCount == 2 },
            Adpcm = new AdpcmOptions(),
            Best = result,
            Evaluated = new List<OptimizationResult> { result },
            SourceLufs = sourceLufs,
            SourceTruePeakDbtp = sourceTp,
            PreparedLufs = double.NaN,
            PreparedTruePeakDbtp = double.NaN,
            FinalLufs = finalLufs,
            FinalTruePeakDbtp = finalTp,
            IsAnalyzedFromExistingFiles = true,
        };
        string reportPath = ReportHistoryStore.Save(report);

        Log?.Invoke("Note: encoder settings and SNR/PSNR are approximate -- see the saved report for details.");
        Log?.Invoke($"Finished: {DateTime.Now:yyyy-MM-dd HH:mm:ss} (elapsed {FormatDuration(overallClock.Elapsed.TotalSeconds)})");
        ProgressChanged?.Invoke(100);

        return new OptimizationRunResult
        {
            BestResult = result,
            Report = report,
            ReportJsonPath = reportPath,
        };
    }

    private void LogNormalizationResult(NormalizationResult n, double rawSourceLufs, double rawSourceTp)
    {
        if (!n.NormalizationEnabled)
            return;

        bool reachedTarget = Math.Abs(n.AchievedLufs - n.TargetLufs) < 0.05;

        // When the target isn't reached, the shortfall is usually explained by a crest factor
        // (peak-to-loudness gap) that widened somewhere in processing -- most commonly the
        // lowpass filter, which removes high-frequency content the K-weighted LUFS measurement
        // weights heavily (a high-shelf boost above ~2kHz) but that contributes comparatively
        // little to the sample/true peak. A pure gain change shifts peak and LUFS by the same
        // dB amount, so AchievedTruePeakDbtp - AchievedLufs is the crest factor both before and
        // after gain -- comparing it to the raw original's own crest factor (logged earlier as
        // "Original file: ...") shows whether -- and how much -- it widened.
        string CrestExplanation()
        {
            double rawCrest = rawSourceTp - rawSourceLufs;
            double postCrest = n.AchievedTruePeakDbtp - n.AchievedLufs;
            if (postCrest <= rawCrest + 0.1)
                return string.Empty;
            return $" This differs from the original file's {rawSourceLufs:F2} LUFS / {rawSourceTp:F2} dBTP mainly because the lowpass filter removed high-frequency content the loudness measurement weights heavily -- widening the peak-to-loudness gap from {rawCrest:F2}dB to {postCrest:F2}dB, which limits how much gain fits before the ceiling.";
        }

        if (n.PrioritizeLufsOverTruePeak)
        {
            if (reachedTarget)
            {
                bool exceedsConfiguredCeiling = n.AchievedTruePeakDbtp > n.TruePeakCeilingDbtp + 0.05;
                string peakNote = exceedsConfiguredCeiling
                    ? $" (exceeds your configured {n.TruePeakCeilingDbtp:F1} dBTP ceiling -- LUFS priority is enabled)"
                    : string.Empty;
                Log?.Invoke($"Normalization: reached target {n.TargetLufs:F1} LUFS. True peak {n.AchievedTruePeakDbtp:F2} dBTP{peakNote}.");
            }
            else
            {
                Log?.Invoke($"Normalization: target {n.TargetLufs:F1} LUFS not fully reached even with LUFS priority enabled -- capped at 0 dBTP (true digital ceiling) to avoid clipping. Achieved {n.AchievedLufs:F2} LUFS.{CrestExplanation()}");
            }
        }
        else if (n.LimitedByHardCeiling)
        {
            Log?.Invoke($"Normalization: target {n.TargetLufs:F1} LUFS not reached -- limited by the {n.TruePeakCeilingDbtp:F1} dBTP true-peak ceiling. Achieved {n.AchievedLufs:F2} LUFS, {n.AchievedTruePeakDbtp:F2} dBTP.{CrestExplanation()}");
        }
        else
        {
            Log?.Invoke($"Normalization: reached target {n.TargetLufs:F1} LUFS (achieved {n.AchievedLufs:F2} LUFS, {n.AchievedTruePeakDbtp:F2} dBTP, ceiling {n.TruePeakCeilingDbtp:F1} dBTP).");
        }
    }

    private static OptimizationResult EvaluateCandidate(
        AudioBuffer baseAudio,
        ProcessingOptions settings,
        AdpcmOptions adpcmOptions,
        OptimizationCandidate candidate,
        ConcurrentDictionary<(bool LowpassEnabled, double LowpassCutoffHz, double TruePeakCeilingDbtp), (AudioBuffer Audio, NormalizationResult Normalization)> preparedCache,
        Action<int>? onProgress,
        CancellationToken cancellationToken)
    {
        var prep = settings.Clone();
        prep.LowpassEnabled = candidate.LowpassEnabled;
        prep.LowpassCutoffHz = candidate.LowpassCutoffHz;
        prep.TruePeakCeilingDbtp = candidate.TruePeakCeilingDbtp;
        prep.NormalizeEnabled = true;

        var prepared = GetOrPrepare(baseAudio, prep, preparedCache, cancellationToken).Audio;
        var pcm = prepared.ToPcm16(prep.DitherMode);

        byte[] encoded = AdpcmXqCodec.Encode(pcm, candidate.LookaheadLevel, candidate.NoiseShapingEnabled, adpcmOptions.BlockSizePow2, onProgress, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var decoded = AdpcmXqCodec.Decode(encoded);
        var metrics = SignalMetrics.Compare(prepared, decoded);

        return new OptimizationResult
        {
            Candidate = candidate,
            SnrDb = metrics.SnrDb,
            PsnrDb = metrics.PsnrDb,
            Rmse = metrics.Rmse,
            PeakErrorDb = metrics.PeakErrorDb,
            Score = Score(metrics),
            EncodedPath = string.Empty,
            DecodedPath = string.Empty,
        };
    }

    private static string FormatDuration(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        if (ts.TotalHours >= 1)
            return $"{(int)ts.TotalHours}h {ts.Minutes}m";
        if (ts.TotalMinutes >= 1)
            return $"{ts.Minutes}m {ts.Seconds}s";
        return $"{ts.Seconds}s";
    }

    private static (AudioBuffer Audio, NormalizationResult Normalization) GetOrPrepare(
        AudioBuffer baseAudio,
        ProcessingOptions prep,
        ConcurrentDictionary<(bool LowpassEnabled, double LowpassCutoffHz, double TruePeakCeilingDbtp), (AudioBuffer Audio, NormalizationResult Normalization)> preparedCache,
        CancellationToken cancellationToken)
    {
        var key = (prep.LowpassEnabled, prep.LowpassCutoffHz, prep.TruePeakCeilingDbtp);
        return preparedCache.GetOrAdd(key, _ => (AudioPreprocessor.FinishFromBase(baseAudio, prep, out var normalization, cancellationToken), normalization));
    }

    // The source's loudness and true peak are only reported - nothing downstream uses them - so
    // they are measured while the audio is being resampled and prepared.
    private static Task<(double Lufs, double TruePeak)> MeasureSourceAsync(AudioBuffer source, CancellationToken cancellationToken)
        => Task.Run(() => (LoudnessMeter.MeasureIntegratedLufs(source, cancellationToken), TruePeakMeter.MeasureDbtp(source, cancellationToken: cancellationToken)), cancellationToken);

    private static double Score(SignalMetricsResult metrics)
        => (metrics.SnrDb * 2.0) + metrics.PsnrDb - (metrics.Rmse * 100.0) - Math.Abs(metrics.PeakErrorDb);

    // The search space used to be a wide 4-dimensional grid (lookahead x noise x lowpass x
    // true-peak-ceiling) plus a refinement pass seeded from the best candidates -- up to
    // several hundred candidates. Two of those dimensions didn't actually need searching:
    // lookahead is monotonic (higher is always equal-or-better quality, it's a pure
    // time/quality tradeoff, not something with a "best value" to discover), and the
    // true-peak ceiling is a mastering/loudness choice, not an ADPCM-compressibility
    // question. Both are now fixed/bounded instead of swept, which is simpler AND doesn't
    // waste time re-deriving answers that were already known analytically. Lookahead is
    // compared at exactly the user-specified levels (AdpcmOptions.OptimizeLookaheadSpec,
    // e.g. "5-7,9,13") rather than every level 0-16, since that still gives a lightweight
    // quality/speed data point without sweeping every level -- how many/which points to check
    // is left to the user instead of fixed at two. Noise shaping remains a real two-way
    // comparison (a genuine perceptual tradeoff, not a monotonic one), and the lowpass
    // cutoff keeps a small handful of values instead of the previous wide sweep + refinement
    // expansion.
    private static List<OptimizationCandidate> BuildCandidates(ProcessingOptions settings, AdpcmOptions adpcm)
    {
        int[] lookaheadLevels = AdpcmOptions.ParseLookaheadSpec(adpcm.OptimizeLookaheadSpec);

        bool[] noise = new bool[] { false, true };
        // Sweeping different cutoffs only means anything when the lowpass filter is actually
        // going to run, so this is only populated when the "Lowpass filter Enable" checkbox is
        // on. (This used to be ignored entirely regardless of the checkbox: EvaluateCandidate
        // hardcoded LowpassEnabled = true for every candidate, so unchecking it in the main
        // form had no effect at all on Optimize & Convert -- fixed separately from the point
        // below.) The exact cutoffs tested are whatever the user typed in "Optimize lowpass
        // cutoffs" (AdpcmOptions.OptimizeLowpassCutoffsSpec), each Nyquist-safety-clamped --
        // see ParseLowpassCutoffsSpec.
        double[] lowpasses = settings.LowpassEnabled
            ? AdpcmOptions.ParseLowpassCutoffsSpec(adpcm.OptimizeLowpassCutoffsSpec, settings.LowpassCutoffHz, settings.SampleRate)
            : Array.Empty<double>();
        double tpCeiling = settings.TruePeakCeilingDbtp;

        var result = new List<OptimizationCandidate>();
        foreach (int l in lookaheadLevels)
        foreach (bool ns in noise)
        {
            // A "no lowpass at all" candidate is always tested for every lookahead/noise
            // combination, regardless of the checkbox -- explicitly requested so the search
            // itself can discover whether skipping the filter entirely ever wins, instead of
            // only ever comparing different flavors of "filtered". With the checkbox off this
            // is the only candidate per combination (lowpasses is empty); with it on, it's
            // tested alongside the cutoff sweep below.
            result.Add(new OptimizationCandidate
            {
                LookaheadLevel = l,
                NoiseShapingEnabled = ns,
                LowpassEnabled = false,
                LowpassCutoffHz = settings.LowpassCutoffHz,
                TruePeakCeilingDbtp = tpCeiling,
            });

            foreach (double lp in lowpasses)
            {
                result.Add(new OptimizationCandidate
                {
                    LookaheadLevel = l,
                    NoiseShapingEnabled = ns,
                    LowpassEnabled = true,
                    LowpassCutoffHz = lp,
                    TruePeakCeilingDbtp = tpCeiling,
                });
            }
        }

        return result;
    }

    private static string CandidateKey(OptimizationCandidate c)
        => $"{c.LookaheadLevel}:{c.NoiseShapingEnabled}:{c.LowpassEnabled}:{c.LowpassCutoffHz:0.##}:{c.TruePeakCeilingDbtp:0.##}";
}
