using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace AdpcmOptimizer;

public sealed class ProcessingOptions
{
    public int SampleRate { get; set; } = 48000;
    public int BitDepth { get; set; } = 16;
    public bool Stereo { get; set; } = true;
    public double TargetLufs { get; set; } = -11.0;
    public double TruePeakCeilingDbtp { get; set; } = -2.0;

    // Normally the true-peak ceiling is a hard limit that can keep the LUFS target from
    // being fully reached. Enabling this lets the configured ceiling be exceeded to reach
    // the LUFS target instead -- 0dBTP (true digital full scale) is still always enforced
    // regardless, since 16-bit PCM has no headroom above that at all.
    public bool PrioritizeLufsOverTruePeak { get; set; } = false;

    public bool LowpassEnabled { get; set; } = true;
    public double LowpassCutoffHz { get; set; } = 16000.0;
    public bool DcOffsetEnabled { get; set; } = true;
    public double DcOffsetValue { get; set; } = 0.0;
    public bool NormalizeEnabled { get; set; } = true;
    public string DitherMode { get; set; } = DitherModes.Tpdf;

    // Applied only to the final encoded file (Convert, or the winning candidate's final
    // encode in Optimize & Convert) -- never to candidate search/evaluation -- so it doesn't
    // affect scoring or the Original/Prepared LUFS-TP measurements.
    public bool SilencePaddingEnabled { get; set; } = false;
    public double SilencePaddingSeconds { get; set; } = 0.0;

    public ProcessingOptions Clone() => (ProcessingOptions)MemberwiseClone();
}

public sealed class AdpcmOptions
{
    public int BlockSizePow2 { get; set; } = 8;
    public bool NoiseShapingEnabled { get; set; } = false;
    public int LookaheadLevel { get; set; } = 10;

    // Which lookahead levels Optimize & Convert tests, as a comma-separated list of single
    // values and/or inclusive "a-b" ranges -- e.g. "5-7,9,13" tests exactly {5,6,7,9,13}.
    // Lookahead's effect on quality is monotonic (higher is always equal-or-better, a pure
    // time/quality tradeoff), so exhaustively sweeping every level rarely reveals anything a
    // couple of representative points wouldn't, but the choice of exactly which/how many
    // points to check is left to the user rather than fixed at two.
    public string OptimizeLookaheadSpec { get; set; } = "9-11";

    // Superseded by OptimizeLookaheadSpec above. Left in place only so JSON files saved before
    // that field existed keep deserializing correctly (see AppJson's compatibility policy) --
    // no longer read by the search itself.
    public int OptimizeLookaheadStart { get; set; } = 9;
    public int OptimizeLookaheadStop { get; set; } = 11;

    /// <summary>
    /// Expands an OptimizeLookaheadSpec string (e.g. "5-7,9,13") into a sorted, deduplicated,
    /// 0-16-clamped set of lookahead levels. Malformed or empty input falls back to a single
    /// sane default rather than an empty candidate set.
    /// </summary>
    public static int[] ParseLookaheadSpec(string? spec)
    {
        var result = new SortedSet<int>();
        if (!string.IsNullOrWhiteSpace(spec))
        {
            foreach (var rawToken in spec.Split(','))
            {
                string token = rawToken.Trim();
                if (token.Length == 0)
                    continue;

                int dash = token.IndexOf('-', 1); // start at 1 so a leading '-' isn't mistaken for a range separator
                if (dash > 0 && int.TryParse(token[..dash], out int a) && int.TryParse(token[(dash + 1)..], out int b))
                {
                    int lo = Math.Min(a, b);
                    int hi = Math.Max(a, b);
                    for (int v = lo; v <= hi; v++)
                        result.Add(Math.Clamp(v, 0, 16));
                }
                else if (int.TryParse(token, out int single))
                {
                    result.Add(Math.Clamp(single, 0, 16));
                }
            }
        }

        if (result.Count == 0)
            result.Add(10);

        return result.ToArray();
    }

    /// <summary>
    /// Throws a clear, user-facing <see cref="FormatException"/> if <paramref name="spec"/>
    /// contains anything that isn't a valid lookahead spec token -- a whole number 0-16, or an
    /// inclusive "a-b" range with both ends 0-16. Used at the UI boundary (ReadAdpcmSettings)
    /// so a typo is caught immediately instead of silently falling back deep inside the search.
    /// ParseLookaheadSpec above stays lenient -- it's also used on already-persisted data (old
    /// settings/report files), a different trust boundary where refusing to load isn't useful.
    /// </summary>
    public static void ValidateLookaheadSpec(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
            throw new FormatException("Optimize lookahead field is empty. Enter whole numbers 0-16, or ranges like 5-7, separated by commas (e.g. 5-7,9,13).");

        static bool InRange(int v) => v >= 0 && v <= 16;

        foreach (var rawToken in spec.Split(','))
        {
            string token = rawToken.Trim();
            if (token.Length == 0)
                throw new FormatException("Optimize lookahead field has an empty entry between commas. Use whole numbers 0-16, or ranges like 5-7, separated by commas (e.g. 5-7,9,13).");

            int dash = token.IndexOf('-', 1);
            if (dash > 0)
            {
                bool validRange = int.TryParse(token[..dash], out int a) && InRange(a)
                    && int.TryParse(token[(dash + 1)..], out int b) && InRange(b);
                if (!validRange)
                    throw new FormatException($"Optimize lookahead field has an invalid range '{token}'. Both ends of a range must be whole numbers 0-16 (e.g. 5-7).");
            }
            else if (!int.TryParse(token, out int single) || !InRange(single))
            {
                throw new FormatException($"Optimize lookahead field has an invalid value '{token}'. Use whole numbers 0-16, or ranges like 5-7, separated by commas (e.g. 5-7,9,13).");
            }
        }
    }

    // Which lowpass cutoffs (Hz) Optimize & Convert tests, as a comma-separated list of exact
    // values -- e.g. "6000,6500,7900,9000" tests exactly those four cutoffs (plus the always-
    // included "no lowpass" candidate -- see BuildCandidates). Blank means "just the single
    // Lowpass cutoff (Hz) value configured above, no additional sweep".
    public string OptimizeLowpassCutoffsSpec { get; set; } = "";

    // Superseded by OptimizeLowpassCutoffsSpec above. Left in place only so JSON files saved
    // before that field existed keep deserializing correctly (see AppJson's compatibility
    // policy) -- no longer read by the search itself.
    public double OptimizeLowpassStepHz { get; set; } = 1000.0;

    /// <summary>
    /// Expands an OptimizeLowpassCutoffsSpec string (e.g. "6000,6500,7900,9000") into a sorted,
    /// deduplicated set of lowpass cutoffs, each clamped to a safe margin below the target
    /// sample rate's Nyquist frequency (same floor/ceiling FIR filter safety net BuildLowpassSet
    /// used to apply). A blank spec falls back to a single candidate: <paramref name="fallbackSingleValueHz"/>
    /// (the main Lowpass cutoff (Hz) field), likewise Nyquist-clamped.
    /// </summary>
    public static double[] ParseLowpassCutoffsSpec(string? spec, double fallbackSingleValueHz, int sampleRate)
    {
        double nyquistSafe = Math.Max(1000.0, sampleRate * 0.495);
        double minCutoff = Math.Min(2000.0, nyquistSafe);

        double Clamp(double hz) => Math.Clamp(hz, minCutoff, nyquistSafe);

        var result = new SortedSet<double>();
        if (!string.IsNullOrWhiteSpace(spec))
        {
            foreach (var rawToken in spec.Split(','))
            {
                string token = rawToken.Trim();
                if (token.Length == 0)
                    continue;
                if (double.TryParse(token, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double hz) && hz > 0)
                    result.Add(Clamp(hz));
            }
        }

        if (result.Count == 0)
            result.Add(Clamp(fallbackSingleValueHz));

        return result.ToArray();
    }

    /// <summary>
    /// Throws a clear, user-facing <see cref="FormatException"/> if <paramref name="spec"/>
    /// contains a token that isn't a valid positive number. Blank is valid (falls back to the
    /// main Lowpass cutoff field -- see ParseLowpassCutoffsSpec). Deliberately does not reject
    /// values above the current Nyquist safety margin -- that's clamped silently and
    /// dynamically in ParseLowpassCutoffsSpec instead, since it depends on the sample rate,
    /// which can legitimately change independently of this field.
    /// </summary>
    public static void ValidateLowpassCutoffsSpec(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
            return;

        foreach (var rawToken in spec.Split(','))
        {
            string token = rawToken.Trim();
            if (token.Length == 0)
                throw new FormatException("Optimize lowpass cutoffs field has an empty entry between commas. Use positive Hz values separated by commas (e.g. 6000,6500,7900,9000), or leave it blank.");

            if (!double.TryParse(token, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double hz) || hz <= 0)
                throw new FormatException($"Optimize lowpass cutoffs field has an invalid value '{token}'. Use positive Hz values separated by commas (e.g. 6000,6500,7900,9000), or leave it blank.");
        }
    }

    // How much of the file the Optimize & Convert candidate search scores against, spread
    // across evenly-distributed excerpts instead of the whole file. 100 = whole file (no
    // excerpting, matches the original behavior). The winning candidate is always encoded
    // in full at the end regardless of this setting -- it only affects search speed.
    public double ExcerptCoveragePercent { get; set; } = 100.0;
    public double ExcerptSegmentSeconds { get; set; } = 3.0;

    public AdpcmOptions Clone() => (AdpcmOptions)MemberwiseClone();
}

public sealed class OptimizationCandidate
{
    public int LookaheadLevel { get; set; }
    public bool NoiseShapingEnabled { get; set; }
    public bool LowpassEnabled { get; set; } = true;
    public double LowpassCutoffHz { get; set; }
    public double TruePeakCeilingDbtp { get; set; }

    public override string ToString()
        // LookaheadLevel < 0 is the sentinel used for entries analyzed from pre-existing ADPCM
        // files -- an ADPCM WAV's header doesn't record the encoder settings used to create it.
        //
        // TruePeakCeilingDbtp is deliberately omitted here: it's a fixed input (never varies
        // across candidates within one Optimize & Convert run -- see BuildCandidates), not a
        // per-candidate result, so printing it next to SNR/PSNR/RMSE/Score (which do vary) reads
        // like a measurement it isn't. With PrioritizeLufsOverTruePeak enabled it's also not
        // even the value actually enforced (gain can push past it, up to the hard 0dBTP ceiling)
        // -- the achieved True Peak per candidate isn't tracked at search time at all, only for
        // the final winning candidate (see the "Prepared audio"/"Final ADPCM file" log lines).
        => LookaheadLevel < 0
            ? "(encoder settings unknown -- analyzed from existing files)"
            : $"lookahead={LookaheadLevel}, noise={(NoiseShapingEnabled ? "on" : "off")}, lowpass={(LowpassEnabled ? LowpassCutoffHz.ToString("0") : "off")}";
}

public sealed class OptimizationResult
{
    public OptimizationCandidate Candidate { get; set; } = new();
    public double SnrDb { get; set; }
    public double PsnrDb { get; set; }
    public double Rmse { get; set; }
    public double PeakErrorDb { get; set; }
    public double Score { get; set; }
    public string EncodedPath { get; set; } = string.Empty;
    public string DecodedPath { get; set; } = string.Empty;

    public override string ToString()
        // RMSE is shown x1000 purely for display readability (e.g. 6.047 instead of
        // 6.047E-003) -- the underlying Rmse value (and Score, which is derived from it) is
        // unaffected, this only changes what's printed.
        => $"{Candidate} | SNR={SnrDb:F2} dB | PSNR={PsnrDb:F2} dB | RMSE(x1000)={Rmse * 1000:F3} | Score={Score:F2}";
}

public sealed class OptimizationRunResult
{
    public OptimizationResult BestResult { get; set; } = new();
    public OptimizationReportRecord Report { get; set; } = new();
    public string ReportJsonPath { get; set; } = string.Empty;
}

/// <summary>
/// Everything about one Optimize &amp; Convert run, saved as JSON so past runs can be
/// browsed and compared later instead of only existing as a one-off HTML file.
/// </summary>
public sealed class OptimizationReportRecord
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string InputPath { get; set; } = string.Empty;
    public string OutputPath { get; set; } = string.Empty;
    public double ElapsedSeconds { get; set; }
    public ProcessingOptions Processing { get; set; } = new();
    public AdpcmOptions Adpcm { get; set; } = new();
    public OptimizationResult Best { get; set; } = new();
    public List<OptimizationResult> Evaluated { get; set; } = new();

    // Loudness/true-peak at each stage of the winning candidate's processing -- Source is the
    // raw input file before any processing, Prepared is right before ADPCM encoding, Final is
    // the actual output measured after a real encode/decode round-trip (which can differ
    // slightly from Prepared due to ADPCM's lossy quantization overshoot near peaks).
    public double SourceLufs { get; set; }
    public double SourceTruePeakDbtp { get; set; }
    public double PreparedLufs { get; set; }
    public double PreparedTruePeakDbtp { get; set; }
    public double FinalLufs { get; set; }
    public double FinalTruePeakDbtp { get; set; }

    // True for entries created by "Analyze existing files" (cataloging a pre-existing ADPCM
    // file + its original WAV) rather than by running a live Convert/Optimize -- these have no
    // Prepared-stage measurement and their encoder settings/SNR are approximate, so callers
    // should label them distinctly instead of presenting them as real conversion results.
    public bool IsAnalyzedFromExistingFiles { get; set; }

    // Populated by ReportHistoryStore.LoadHistory (not persisted in the JSON itself) so a
    // loaded record can be deleted later without re-deriving its file name.
    [JsonIgnore]
    public string? SourceFilePath { get; set; }
}

public static class DitherModes
{
    public const string Tpdf = "Triangular / TPDF";
    public const string Rectangular = "Rectangular";
    public const string HighPassTpdf = "High-pass Triangular";
    public const string None = "None";

    public static readonly string[] All = new string[] { Tpdf, Rectangular, HighPassTpdf, None };
}
