namespace AdpcmOptimizer.App;

/// <summary>
/// The Help/FAQ text: the design decisions behind each setting, what they do and why, with the
/// measurements taken while building them. A document of blocks - headings, questions,
/// paragraphs and bullets - that HelpWindow styles.
/// </summary>
internal static class HelpContent
{
    public enum Kind { Heading, Question, Paragraph, Bullet }

    public sealed record Block(Kind Kind, string Text);

    public const string Title = "ADPCM Optimizer - Design Choices & FAQ";

    public const string Intro =
        "This page documents the design decisions behind each setting in the app: what it does, why " +
        "it was built that way, and how it affects the quality of your final ADPCM output. It reflects " +
        "real measurements taken during development, not just theory.";

    public static IReadOnlyList<Block> Build()
    {
        var blocks = new List<Block>();
        void H(string title) => blocks.Add(new Block(Kind.Heading, title));
        void Q(string question) => blocks.Add(new Block(Kind.Question, question));
        void P(string body) => blocks.Add(new Block(Kind.Paragraph, body));
        void B(string bullet) => blocks.Add(new Block(Kind.Bullet, bullet));

        H("SAMPLE RATE CONVERSION");
        Q("Why a Kaiser-windowed sinc resampler instead of something simpler?");
        P("Naive (linear-interpolation) resampling introduces audible aliasing and smearing, " +
          "especially when converting from a studio rate like 48kHz down to an Amiga replay rate " +
          "like 28604Hz -- a large ratio change where the errors compound. The app uses a proper " +
          "polyphase, Kaiser-windowed sinc resampler (2048 phases) instead, which is the same class " +
          "of algorithm professional mastering tools use. This is the single biggest lever on overall " +
          "fidelity before ADPCM even enters the picture, since every later stage (lowpass, " +
          "normalization, encoding) operates on whatever the resampler hands it.");

        H("LOW-PASS FILTER");
        Q("Why filter the signal before encoding, and why does the cutoff auto-adjust per Amiga template?");
        P("4-bit IMA/DVI ADPCM has a hard structural limitation: its adaptive step size has to track " +
          "sample-to-sample deltas, and it simply cannot represent fast, high-frequency changes cleanly. " +
          "Left unfiltered, that shows up as audible grain/noise concentrated in the treble -- verified " +
          "directly on a real file during development: clean up to roughly 1.5kHz, badly degraded past " +
          "roughly 7.5kHz once the encoder ran out of headroom to track the deltas.");
        P("A lowpass cutoff set above the target sample rate's Nyquist frequency is a silent no-op -- " +
          "this was an actual bug found and fixed: the old flat 16000Hz default did nothing at all for " +
          "every Amiga period template, since they all target rates well below 32kHz. Selecting an " +
          "Amiga template now auto-suggests a cutoff at roughly 55% of that rate's Nyquist frequency, " +
          "calibrated against the listening-test result above. This is always safe to override manually " +
          "if you want to keep more top end at the cost of a slightly noisier decode.");
        Q("Why did my configured lowpass cutoff sometimes seem to have no effect at all?");
        P("A second, more serious version of the same class of bug, found and fixed: a safety clamp " +
          "meant to keep the cutoff just under Nyquist was accidentally set to only ~49.5% of Nyquist " +
          "instead of ~99% (nyquist * 0.495 instead of nyquist * 0.99 -- an accidental extra halving). " +
          "For any Amiga target rate, that silently capped every cutoff above roughly half of Nyquist " +
          "down to that one fixed value. Confirmed directly on a real file at 28604Hz: three different " +
          "configured cutoffs (7900/9900/11900Hz) all collapsed to the same ~7079Hz filter, producing " +
          "byte-identical filtered audio and identical SNR/LUFS for all three. Since the calibrated " +
          "~55%-of-Nyquist auto-suggestion (above) is always above that buggy 49.5% ceiling, this " +
          "affected every Amiga template's default cutoff too, not just manual overrides above it -- " +
          "fixed by correcting the clamp to ~99% of Nyquist, as originally intended.");

        H("DC-OFFSET CORRECTION");
        Q("What does the \"Enable\" switch and the offset value actually do?");
        P("A DC bias in the source file wastes headroom, can skew loudness and true-peak measurement, " +
          "and (in principle) can cause asymmetric clipping. When enabled, the correction always " +
          "auto-measures the real bias in the file and removes exactly that -- the manual offset field " +
          "is an additional nudge on top of the auto-correction, not a replacement for it. A value of " +
          "\"0\" does NOT mean \"disabled\"; it means \"auto-correct only, no extra manual bias.\" This " +
          "was specifically verified: per-channel correction is independent (so differing left/right " +
          "bias is handled correctly), and it's a pure constant shift with zero waveform distortion.");

        H("SILENCE PADDING");
        Q("What does \"Silence padding before song starts\" do?");
        P("When enabled, it prepends the given number of seconds of pure digital silence to the audio " +
          "before ADPCM encoding, so playback has a lead-in gap before the song actually starts. The " +
          "\"Seconds\" field defaults to 0 (no padding) and the switch defaults off, so existing " +
          "settings/workflows are unaffected unless you turn it on.");
        Q("Does silence padding affect the LUFS/True Peak measurements or the Optimize & Convert candidate search?");
        P("No. It's applied only to the final encoded file -- for a plain Convert, and for the winning " +
          "candidate's final full-file encode in Optimize & Convert -- never to the candidate search " +
          "itself. The \"Original file\" and \"Prepared audio\" LUFS/dBTP log lines describe the real " +
          "song content only, unpadded; only the final \"Final ADPCM file (decoded)\" measurement " +
          "includes the silence lead-in, since that's what the actual output file contains.");

        H("LOUDNESS NORMALIZATION (LUFS) & TRUE PEAK CEILING");
        Q("Why both a LUFS target and a separate True Peak ceiling?");
        P("LUFS controls perceived loudness; True Peak controls how close the reconstructed analog " +
          "waveform gets to full scale (accounting for inter-sample peaks a plain sample-peak reading " +
          "would miss -- the app's true-peak meter uses real oversampling for this, not a naive peak " +
          "scan). Both matter, and they can conflict: pushing louder to hit a LUFS target can force the " +
          "true peak above your ceiling, in which case the ceiling wins and the target LUFS may not be " +
          "fully reached.");
        Q("Why didn't my file actually reach -11 LUFS?");
        P("This is expected behavior, not a bug -- confirmed on a real file: with a -11 LUFS target and " +
          "a -2dBTP ceiling, the file only reached -13.10 LUFS, because pushing further would have " +
          "exceeded -2dBTP. The Log window now reports exactly what happened on every conversion when " +
          "Normalization is enabled, including whether the ceiling was the binding constraint.");
        Q("The log says the achieved LUFS/True Peak differs from the original file's -- why?");
        P("When the target isn't reached, the Normalization log line now explains the most common cause " +
          "directly: the lowpass filter typically widens the gap between peak and loudness (crest " +
          "factor), because it removes high-frequency content the K-weighted LUFS measurement weights " +
          "heavily (a high-shelf boost above ~2kHz) but that contributes comparatively little to the " +
          "sample/true peak. A wider crest factor means less gain fits before the 0dBTP ceiling, so the " +
          "achieved LUFS ends up further from target than the original file's own loudness/peak numbers " +
          "alone would suggest. Whenever this is the likely explanation, the log states the original " +
          "file's crest factor next to the widened one so the difference is visible directly.");
        Q("Does loudness level affect ADPCM quality?");
        P("Measured directly: SNR stayed essentially flat (~31dB) across LUFS targets from -16 to -11, " +
          "confirming ADPCM's adaptive step size tracks the signal's own dynamics rather than a fixed " +
          "quantization floor. So loudness/headroom choices are not a quality lever for ADPCM -- they're " +
          "purely a mastering/level decision.");
        Q("What does \"Prioritize LUFS over True Peak ceiling\" do?");
        P("Normally your configured True Peak ceiling is a hard limit that can prevent reaching the LUFS " +
          "target. Enabling this lets that configured ceiling be exceeded so the LUFS target can still " +
          "be reached -- but 0dBTP (true digital full scale) is always still enforced regardless, since " +
          "16-bit PCM has no headroom above that at all; exceeding it means real sample clipping, not " +
          "just lost mastering margin. Use this per-file when hitting an exact loudness target matters " +
          "more than the extra safety headroom -2dBTP normally provides.");
        Q("Does the True Peak ceiling still hold after ADPCM encoding?");
        P("Not exactly, and this is worth knowing: the ceiling is enforced on the float PCM before " +
          "encoding. ADPCM is lossy, so its quantization error near a peak sample can occasionally push " +
          "the decoded/reconstructed value slightly past the original peak. Measured directly on a real " +
          "file: a -2.0dBTP target landed at -1.817dBTP after the full encode/decode round-trip -- a " +
          "small (~0.18dB) but real overshoot from the lossy step, not from the gain-staging math (which " +
          "is exact on the pre-encode side).");
        Q("Why did the app's LUFS numbers change / get louder after an update?");
        P("A real bug was found and fixed: the loudness meter was averaging power across stereo " +
          "channels instead of summing each channel's own mean-square power (per the ITU-R BS.1770 " +
          "standard), which under-measured loudness by a flat 10*log10(2) = ~3dB for any stereo file. " +
          "Verified against Sony Sound Forge Pro on a real file: the app measured -12.52 LUFS where " +
          "Sound Forge measured -9.39 LUFS -- a -3.13dB delta, matching the bug's exact theoretical " +
          "signature. Fixed and re-verified: -9.51 LUFS, within 0.12dB of Sound Forge. Since " +
          "normalization gain is computed directly from this measurement, every LUFS target was being " +
          "overshot by about 3dB before this fix -- a file targeting -11 LUFS actually ended up close " +
          "to -8 LUFS in reality.");
        Q("What do \"Original file\", \"Prepared audio\", and \"Final ADPCM file\" mean in the log?");
        P("Three checkpoints logged on every Convert or Optimize & Convert run: the source file's " +
          "LUFS/dBTP before any processing, the same measurements right after DSP prep (resample / " +
          "lowpass / DC-offset / normalization) but before ADPCM encoding, and the actual measurements " +
          "of the final encoded-then-decoded file -- which is where the ADPCM overshoot mentioned above " +
          "becomes visible. Comparing all three shows exactly where any gap between what you configured " +
          "and what you actually got came from.");

        H("DITHERING");
        Q("Why dither before quantizing to 16-bit?");
        P("Converting float samples down to 16-bit integer PCM without dithering introduces quantization " +
          "distortion that correlates with the signal (audible as a harsh, program-dependent artifact). " +
          "TPDF (triangular) dithering decorrelates that error into flat noise instead, at a cost of a " +
          "tiny, fixed noise floor increase (far below the level of any of the other choices on this " +
          "page) -- the standard, well-understood trade for clean quantization.");

        H("ADPCM LOOKAHEAD");
        Q("What does the lookahead level control?");
        P("The encoder does a branch-search over several samples ahead before committing to each " +
          "quantization decision, instead of greedily picking the locally-best step every sample. Higher " +
          "lookahead finds better global choices at a real CPU cost -- it is a pure time/quality " +
          "trade-off, not something with a single objectively \"best\" value.");
        Q("Why doesn't Optimize & Convert sweep every lookahead level from 0 to 16?");
        P("Lookahead's effect on quality is monotonic (higher is always equal-or-better), so sweeping " +
          "every level just re-derives an answer that's already known analytically -- wasted search " +
          "time for no extra insight. The \"Optimize lookahead\" field instead lets you specify exactly " +
          "which levels to compare, as a comma-separated list of single values and/or inclusive \"a-b\" " +
          "ranges -- e.g. \"5-7,9,13\" tests exactly {5,6,7,9,13}. This gives a lightweight quality-vs-" +
          "speed data point without exhaustively sweeping every level, which was central to bringing a " +
          "real-world optimization run down from an impractical 9+ hours to about 25 minutes -- how many " +
          "points to spend that budget on is up to you, from a single fixed level up to as many as you " +
          "like.");

        H("ADPCM NOISE SHAPING");
        Q("What does noise shaping do, and why is it a real two-way choice (unlike lookahead)?");
        P("It pushes quantization error toward frequency ranges where it's less perceptually noticeable " +
          "instead of leaving it flat across the spectrum. Unlike lookahead, this is a genuine perceptual " +
          "trade-off rather than a monotonic improvement -- which is why Optimize & Convert always " +
          "compares it on vs. off rather than assuming one side is always better.");

        H("ADPCM BLOCK SIZE");
        Q("What does the block size control?");
        P("Each block starts with an uncompressed reset sample, so smaller blocks recover from " +
          "accumulated error more often at the cost of more overhead bytes per block (worse compression " +
          "ratio); larger blocks compress tighter but let error drift for longer between resets.");
        Q("What are valid values for \"ADPCM block size pow2\", and what happens if I enter something else?");
        P("It's the exponent n in block size = 2^n bytes, and must be a whole number 8-15 (block sizes " +
          "of 256 to 32768 bytes). Unlike most numeric fields in the app, which quietly fall back to a " +
          "default or clamp an out-of-range value, this one -- along with \"Optimize lookahead\" below " +
          "-- fails loudly with a clear error message instead, at the moment you press Convert/Optimize " +
          "or Save Settings. Both directly and silently change what actually gets encoded or searched if " +
          "left to a quiet fallback, which is worse than just telling you the value wasn't understood.");

        H("OPTIMIZE & CONVERT CANDIDATE SEARCH");
        Q("How does the search decide on final settings, and why was it simplified?");
        P("The search used to sweep a wide 4-dimensional grid (lookahead x noise shaping x lowpass x " +
          "true-peak ceiling) plus a refinement pass -- several hundred candidates, and measured at " +
          "9+ hours on a real file. Two of those dimensions didn't need searching at all: lookahead is " +
          "monotonic (see above), and the true-peak ceiling is a mastering/loudness choice, not an " +
          "ADPCM-compressibility question -- searching it was re-deriving something that was never a " +
          "quality variable in the first place. Both are now fixed/bounded instead of swept. Noise " +
          "shaping and a small handful of lowpass values remain genuine search dimensions, since they " +
          "are real perceptual trade-offs. The result: a realistic, real-world run now completes in " +
          "roughly 25 minutes instead of 9+ hours, with no loss of the settings that actually mattered.");
        Q("What does \"Excerpt coverage\" do?");
        P("Instead of encoding the entire file for every candidate during the search, candidates can be " +
          "scored against evenly-distributed excerpts covering a smaller percentage of the file -- much " +
          "faster, and representative enough for comparing candidates against each other. The winning " +
          "candidate is always re-encoded on the complete, full file at the end regardless of this " +
          "setting, so final output quality is never affected by it.");
        Q("Why did a run only test 4 candidates once, when it should test more?");
        P("A real bug, now fixed: the lowpass candidate set (baseline-1000, baseline, baseline+1000) " +
          "was filtered by a hardcoded 8000Hz floor left over from before the lowpass auto-suggestion " +
          "was calibrated to ~55% of Nyquist (see LOW-PASS FILTER above). For a 28604Hz Amiga target " +
          "with a 7900Hz auto-suggested baseline, that floor silently excluded both 6900 and 7900, " +
          "leaving only the 8900 candidate -- a search that looked like it was comparing lookahead and " +
          "noise shaping across 4 candidates was actually only testing a single lowpass value instead " +
          "of three. Fixed by lowering the floor well below any realistic calibrated baseline; the same " +
          "settings now correctly produce 12 candidates (2 lookahead x 2 noise shaping x 3 lowpass).");
        Q("Why did several lowpass candidates all report identical SNR/PSNR/RMSE/Score?");
        P("This was the lowpass clamp bug described under LOW-PASS FILTER above, showing up in the " +
          "search: when every configured lowpass candidate sits above the buggy ~49.5%-of-Nyquist clamp " +
          "ceiling, they all silently collapse to that one fixed cutoff -- so of course they score " +
          "identically, since they're evaluating byte-identical audio. Confirmed and fixed; different " +
          "lowpass candidates now produce genuinely different filtered audio and measurably different " +
          "results, as they should.");
        Q("Why doesn't the per-candidate log line show a True Peak value anymore?");
        P("It used to show \"tp=X dBTP\", but that was always the configured True Peak ceiling, not a " +
          "per-candidate measurement -- the search doesn't sweep the ceiling (see above), so it was " +
          "identical on every single line, and with \"Prioritize LUFS over True Peak ceiling\" enabled " +
          "it wasn't even the value actually enforced (gain can push past it up to the hard 0dBTP " +
          "limit). Printed next to SNR/PSNR/RMSE/Score, which are real per-candidate results, it read " +
          "like a measurement it wasn't -- removed for that reason. The actually-achieved True Peak for " +
          "the winning candidate is still reported, in the \"Prepared audio\"/\"Final ADPCM file\" log " +
          "lines.");
        Q("Does the progress bar reflect the whole Optimize & Convert run?");
        P("Yes, as a single continuous 0-100% bar -- another real fix. The candidate search and the " +
          "final full-file encode used to each report their own independent 0-100%, which made the bar " +
          "visibly jump back down partway through instead of advancing smoothly like Convert's does. " +
          "The search phase now fills roughly the first 85% of the bar and the final encode fills the " +
          "rest, verified never to decrease across a full run.");
        Q("Why does \"Prepared audio (baseline lowpass, before search)\" appear before the candidates " +
          "start, when the real \"Prepared audio (ready for ADPCM encoding)\" line only appears at the " +
          "end?");
        P("They answer different questions and can legitimately show different numbers. The early line " +
          "previews what your currently configured lowpass cutoff alone would produce, logged up front " +
          "purely for visibility. The search can end up picking a different lowpass candidate than that " +
          "baseline, which changes the signal's crest factor and therefore the achievable LUFS/True Peak " +
          "-- so the real result, from whichever candidate actually wins, can only be known once the " +
          "search finishes, which is why that line stays at the end, right before \"Final encoding...\".");
        Q("Why did every candidate have the lowpass filter enabled, even with \"Lowpass filter Enable\" " +
          "off in the main window?");
        P("A real bug, now fixed: EvaluateCandidate (and the final encode) hardcoded LowpassEnabled = " +
          "true for every candidate regardless of that switch, so Optimize & Convert silently applied " +
          "a lowpass filter no matter what -- unchecking it had no effect at all on this workflow (plain " +
          "Convert was never affected; it already used your settings directly). Fixed by threading the " +
          "actual switch state through every candidate.");
        Q("Does the search ever try encoding without the lowpass filter at all?");
        P("Yes, always, for every lookahead/noise-shaping combination -- a \"lowpass=off\" candidate is " +
          "included whether the \"Lowpass filter Enable\" switch is on or off, so the search can " +
          "empirically discover whether skipping the filter entirely ever actually wins for a given " +
          "file, instead of only ever comparing different filtered variants against each other. With " +
          "the switch on, this adds one extra candidate per lookahead/noise pair on top of " +
          "whatever cutoffs are listed in \"Optimize lowpass cutoffs\"; with it off, that cutoff " +
          "list is skipped entirely and \"lowpass=off\" is the only candidate per combination. Total " +
          "candidates = (number of lookahead levels) x 2 (noise on/off) x (number of cutoffs + 1 if the " +
          "switch is on, 1 if off) -- e.g. lookahead spec \"9-11\" (3 levels) with the switch on and " +
          "cutoffs \"6000,6500,7900,9000\" (4 values) comes to 3 x 2 x 5 = 30.");
        Q("How do I control exactly which lowpass cutoffs get tested?");
        P("Type them directly into \"Optimize lowpass cutoffs (Hz)\" as a comma-separated list of exact " +
          "values -- e.g. \"6000,6500,7900,9000\" tests exactly those four cutoffs (plus the always-" +
          "included unfiltered candidate above). This replaced the older baseline +/- step system " +
          "(a single \"Lowpass cutoff (Hz)\" value expanded automatically to three candidates around " +
          "it) with direct control over the exact set -- any number of values, spaced however you like, " +
          "instead of always exactly three evenly-spaced ones. Leaving the field blank falls back to a " +
          "single candidate: the \"Lowpass cutoff (Hz)\" value from the main window. Every value (typed or " +
          "the fallback) is still clamped to a safe margin below the target sample rate's Nyquist " +
          "frequency, same safety net the old system had.");

        H("EMBEDDED ADPCM-XQ ENCODER");
        Q("Why is the ADPCM codec built into the app instead of calling an external adpcm-xq.exe?");
        P("The original workflow shelled out to an external adpcm-xq.exe per candidate, which added real " +
          "process-launch overhead multiplied across every candidate in a search. The app now includes " +
          "a full, validated (byte-exact against the reference tool) in-process C# port of adpcm-xq's " +
          "encoder/decoder core (BSD-3-Clause, David Bryant), including its dynamic noise shaping. This " +
          "removes the external dependency entirely and lets the app report real incremental progress " +
          "and support real mid-encode cancellation, neither of which was possible when shelling out.");
        Q("Does encoding use more than one CPU core?");
        P("Yes, when noise shaping is off: ADPCM blocks reset their own predictor state from scratch " +
          "(the first sample of every block is stored uncompressed, and once lookahead is 3 or higher " +
          "the starting step-index is always freshly re-searched per block too), so independent blocks " +
          "can safely be encoded on different cores in parallel with zero change to the output -- " +
          "verified byte-identical to the old single-threaded result on a real file, with a 3.39x " +
          "speedup on an 8-core machine. With noise shaping on, blocks can't be parallelized this way: " +
          "its error-feedback state genuinely carries from one block into the next (not just a setting, " +
          "but per-sample values only known once the previous block has actually finished encoding). " +
          "The left and right channels of a stereo file never share encoder state, though, so they are " +
          "encoded at the same time on two cores - again byte-identical, about twice as fast. (A related " +
          "idea -- also parallelizing the smaller per-block step-index search -- was tried and measured " +
          "net-neutral to slightly negative, so it was reverted rather than kept for no real benefit.)");
        Q("What else runs on several cores?");
        P("Everything that takes long in preparing and measuring the audio: the resampler, the lowpass " +
          "filter and the true-peak meter all split the file across every core, and the original file's " +
          "loudness and true peak are measured while it is being resampled. Each computes every sample " +
          "exactly as one pass over the file would, so the output, the readings and the scores are " +
          "bit-for-bit what the single-threaded versions gave - verified against them across all the " +
          "app's options. On a 3-minute file and an 8-thread CPU, Optimize & Convert and Convert take " +
          "a quarter to a third of the time they used to, Export Resampled WAV and Analyze about a seventh.");

        H("AMIGA PLAYBACK COMPATIBILITY");
        Q("Has output been checked against real Amiga ADPCM playback code, not just this app's own decoder?");
        P("Yes, against two independent real-world Amiga decoders so far. Mikael Kalms' adpcm-68k " +
          "(codec.cpp/adpcm-player asm) was verified during the \"Analyze Existing Files\" work (see " +
          "that section above) by decoding real pre-existing Kalms-format files with a from-scratch " +
          "port of his exact algorithm. Separately, BriteLite/Dekadence/Hedgehog's \"adpcm-player.asm\" " +
          "IMA player (paired with AudioPCM.h) was checked directly against two real files this app " +
          "produced (28604Hz/period 124): its fixed WAV header offsets, block layout (4-byte predictor+" +
          "index header per channel), samples-per-block formula, index/step tables, and nibble order " +
          "(low nibble first, matching this app's own encoder) all matched exactly.");
        Q("Was any difference found with the Hedgehog/BriteLite player, and does it matter?");
        P("One real but practically invisible difference: that player's delta calculation uses a single " +
          "multiply-then-shift (step*magnitude>>2 + step>>3) where the standard IMA formula (used by " +
          "this app, adpcm-xq, and Kalms' decoder) sums independently-floored terms per bit. These are " +
          "provably not always identical -- they can differ by exactly 1 unit for certain step/nibble " +
          "combinations -- but decoding two real converted files both ways and comparing against the " +
          "actual original audio gave identical SNR to two decimal places either way (16.26dB and " +
          "12.77dB), with the two decode paths differing from each other by only ~2 LSB on average " +
          "(~20-26 LSB at rare peaks) out of a 16-bit signal -- roughly 80+dB below the signal itself, " +
          "far below anything audible. Output produced by this app should sound the same played back " +
          "through either decoder.");

        H("TRUE PEAK MEASUREMENT");
        Q("Why does true-peak measurement use oversampling?");
        P("A plain scan of sample values can never detect inter-sample peaks -- the true analog peak a " +
          "DAC would reconstruct between samples, which can exceed every individual sample value. " +
          "Naive linear interpolation between samples cannot reveal this either (it can only ever read " +
          "at or below the higher of two adjacent points, mathematically incapable of showing overshoot). " +
          "The app uses a proper Nyquist-pinned, Kaiser-windowed oversampler for this measurement, " +
          "verified to correctly detect known overshoot patterns that a naive approach silently misses.");

        H("REPORT HISTORY");
        Q("Why JSON report history instead of an HTML report file?");
        P("Every Optimize & Convert run is saved as a JSON record instead of a one-off HTML file, and " +
          "shown directly in the app's own log window and a dedicated history dialog. That history " +
          "dialog can plot Score/SNR across past runs on the same file and lets you double-click any " +
          "past entry to reload its exact settings back into the main window for re-running or fine-tuning -- " +
          "none of which a static HTML file could support.");
        Q("Can I remove an entry from Report History?");
        P("Yes -- select a row in the history dialog and click \"Delete\" (a confirmation prompt appears " +
          "first, since it permanently removes that run's saved JSON file). Useful for clearing out " +
          "test runs, or superseded \"analyzed\" entries, without leaving them cluttering the Score/SNR " +
          "chart.");
        Q("Will my saved history still work after the app is updated?");
        P("That's a deliberate, ongoing policy, not an accident: every field ever added to the saved " +
          "JSON format (Processing/Adpcm settings, candidates, LUFS/True Peak stages, and so on) is " +
          "required to have a default value that's historically correct for runs made before that field " +
          "existed -- e.g. OptimizationCandidate.LowpassEnabled defaults to true, because every candidate " +
          "encoded before that field existed really did have the lowpass filter forced on (see the " +
          "OPTIMIZE & CONVERT CANDIDATE SEARCH entry above). Existing fields are never renamed or " +
          "repurposed, only added to. This is verified directly against this app's own real saved " +
          "history (not just freshly-created test files) before any schema change ships.");

        H("EXPORT RESAMPLED WAV");
        Q("What does Menu > Export Resampled WAV do?");
        P("Opens a separate window that converts any PCM/float WAV (e.g. 44100Hz) to a plain 16-bit " +
          "PCM WAV at a different sample rate (e.g. 22050Hz) -- no ADPCM involved. It runs the exact " +
          "same processing chain as Convert: channel mix (Stereo/Mono), the Kaiser-windowed sinc " +
          "resampler, DC-offset correction, optional lowpass, LUFS normalization with an oversampled " +
          "True Peak ceiling, optional silence padding, and dithering down to 16-bit. Each stage has " +
          "its own Enable switch, and the window has its own log (Original / Prepared / Exported " +
          "LUFS and dBTP) and progress bar, so the main window stays free while it runs.");
        Q("Does it change my main window's settings?");
        P("No. The export window remembers its own last-used paths and options separately " +
          "(export_wav.json in the app's AppData folder), so a general-purpose export -- which " +
          "typically wants different defaults, e.g. -14 LUFS / -1 dBTP and no extra lowpass -- " +
          "never overwrites your Amiga/ADPCM configuration, and vice versa.");
        Q("Why is the lowpass filter off by default there, and why is True Peak still enforced with Normalization off?");
        P("The resampler already removes everything above the new Nyquist frequency, so an extra " +
          "lowpass is only needed as a deliberate tone/bandwidth choice (the aggressive cutoffs used " +
          "for ADPCM exist to help the ADPCM encoder, which a plain WAV doesn't need). The True Peak " +
          "ceiling is always applied because resampling and filtering can raise inter-sample peaks; " +
          "enforcing it even without normalization guarantees the 16-bit export never clips. " +
          "\"Prioritize LUFS\" only takes effect while Normalization is enabled.");

        H("SAVE & LOAD SETTINGS");
        Q("How is this different from the app just remembering my settings automatically?");
        P("The app already remembers your last-used settings between sessions on its own (via " +
          "\"Report History\"'s \"Load Settings into Form\", or simply reopening the app). Save/Load " +
          "Settings (the ☰ menu button, top right) is a separate, explicit export/import to a JSON file of your choosing " +
          "-- useful for keeping named presets for different projects or target hardware, sharing a " +
          "known-good configuration, or backing one up outside the app's own AppData folder. Saving " +
          "writes the Input/Output paths and the full Processing/Adpcm configuration (sample rate, " +
          "lowpass, normalization, dithering, block size, noise shaping, Optimize & Convert search " +
          "settings, everything in the main window) to the file you pick; loading reads that file straight " +
          "back into the main window, the same way loading a Report History entry does.");
        Q("Will a settings file I save today still load correctly after a future update?");
        P("Yes -- it uses the exact same shared JSON policy as Report History (see above): only ever " +
          "additive schema changes, and every new field gets a default value that's correct for files " +
          "saved before that field existed.");

        H("ANALYZE EXISTING FILES");
        Q("What does \"Analyze Existing Files\" do?");
        P("Catalogs an ADPCM file you already have (made outside the app, or with an older version " +
          "before some of its later fixes) into Report History, alongside its original source WAV. It " +
          "measures LUFS/True Peak on both files directly, and estimates SNR/PSNR by comparing the " +
          "decoded ADPCM against the raw original (channel/rate-matched to the ADPCM file's own format) " +
          "-- no processing or encoding happens, it's measurement only.");
        Q("Why is the result marked as an \"analyzed\" entry instead of a normal conversion record?");
        P("An ADPCM file's own data only ever reveals its sample rate, channel count, and (for a normal " +
          "ADPCM WAV) block size -- it doesn't carry the lowpass cutoff, LUFS target, True Peak ceiling, " +
          "lookahead level, or noise-shaping choice that were used to create it. Those show as \"encoder " +
          "settings unknown\" in the report, and the SNR/PSNR is an approximation (compared against the " +
          "raw original, not the fully prepared audio a live Convert/Optimize run would score against) " +
          "-- distinct enough that it's never confused with a real conversion result.");
        Q("Why does it sometimes ask for a sample rate?");
        P("Some ADPCM files have no WAV container at all -- just a continuous, headerless stream of " +
          "4-bit nibbles (e.g. files produced by Mikael Kalms' adpcm-68k encoder, built for direct " +
          "playback on real Amiga hardware with no header to parse). A file like that carries no sample " +
          "rate of its own, so one has to be supplied to decode it -- the same PAL period dropdown used " +
          "elsewhere in the app (period 177/161/124) is available here for that, or a custom Hz value. " +
          "Standard ADPCM WAV files carry their own rate and don't need this.");
        Q("Why is there a \"two mono files\" option?");
        P("Some encoders (Kalms' adpcm-68k among them) are mono-only, so stereo material gets split into " +
          "two separate files before encoding -- typically named with \"_left\"/\"_right\" or similar. " +
          "Checking this option decodes both files and interleaves them into one stereo buffer for " +
          "measurement, instead of only analyzing a single channel.");
        Q("Does it remember the files I picked last time?");
        P("Yes -- the Original, ADPCM Left/Right paths, the two-mono switch state, and the sample rate " +
          "are all saved after a successful analysis and pre-filled the next time the dialog opens, so " +
          "cataloging several files from the same folder doesn't mean re-browsing every field each time.");
        Q("Can I Preview or A/B Compare a file I just analyzed?");
        P("After a successful analysis, you're asked whether to load its files into the main window's " +
          "Input/Output fields. Saying yes wires up Preview Decoded and A/B Compare to use the exact " +
          "same detection logic as the analysis (headerless raw stream vs. normal WAV, single file vs. " +
          "two mono files combined) -- so both work the same way they do for a file you just converted. " +
          "Editing the Output field afterward, or Browse-ing to a different file, clears the remembered " +
          "right-channel path and sample rate so a stale pairing can't silently carry over to an " +
          "unrelated file.");

        H("PREVIEW & A/B COMPARE");
        Q("What is the A/B Compare spectrum analyzer showing me?");
        P("Three live curves over a log-frequency axis: the original signal (cyan), the decoded ADPCM " +
          "output (orange), and their difference (pink) on its own ±30 dB scale around the midline; the " +
          "legend lights the side you are hearing right now. The frequency axis uses a standard 1-2-5-per- " +
          "decade tick sequence (20, 50, 100, 200, 500, 1k, 2k, 5k, 10k, 20k) rather than one gridline " +
          "per decade, specifically so the 2k-20k range -- where ADPCM quantization differences are " +
          "most audible -- has real landmarks instead of one wide, unlabeled gap.");
        Q("If silence padding is enabled, does A/B Compare stay in sync with it?");
        P("Yes. The decoded ADPCM side already has the real silence baked in (it was encoded that way), " +
          "so A/B Compare prepends the same amount of silence to the Original side before building the " +
          "matched comparison buffers -- otherwise the length-matching trim would play real \"Original\" " +
          "audio against \"Decoded\" silence for the padded duration at the start. It reads the current " +
          "Enable switch and Seconds field, so this only stays correct if they still match what the " +
          "loaded Output file was actually converted with.");
        Q("Why can A and B never drift out of sync when switching?");
        P("Both signals are decoded once into matched, length-aligned buffers up front and read from a " +
          "single shared playback-position counter -- switching which one is audible only changes which " +
          "array is read from, never the position itself. Two independently-clocked players can never " +
          "guarantee that, which is why the app doesn't use two separate players for this.");
        Q("Why did A/B Compare used to take ~8 seconds to start, and now starts almost instantly?");
        P("The preview needs both signals at the same sample rate, which meant resampling the decoded " +
          "ADPCM audio -- and it was reusing the app's own mastering-grade Kaiser-sinc resampler (the " +
          "same one used for actual file conversion), deliberately expensive for maximum fidelity. " +
          "That's overkill for a quick listening comparison: measured at ~8 seconds for a 101-second " +
          "file. Switched to a real-time-oriented resampler (NAudio's WdlResamplingSampleProvider) for " +
          "this preview path only -- same job in under 500ms. The actual ADPCM output is completely " +
          "unaffected; this only changes what you hear in A/B mode.");
        Q("Why did editing the Output field while A/B Compare was running sometimes throw an error " +
          "instead of just stopping playback?");
        P("A real ordering bug, now fixed: the button's handler validated the Input/Output paths before " +
          "checking whether A/B Compare was already running, so an Output field edited mid-playback into " +
          "something invalid made that validation fail and throw before the code ever reached the " +
          "\"stop\" branch -- Preview Original/Decoded already checked in the right order, this one " +
          "didn't. Fixed by checking \"is it already running\" first: pressing \"Stop A/B Compare\" now " +
          "always just stops it, regardless of what's currently typed in the fields.");

        H("USER INTERFACE CONVENTIONS");
        Q("How is the main window laid out?");
        P("Top: the ADPCM OPTIMIZER logo, the blue LCD and the menu button. The LCD's left side shows " +
          "what Convert will produce (sample rate, channels, Amiga template, block size, lookahead, " +
          "noise shaping), kept in step with the fields; its right side shows what the app is doing " +
          "(READY, CONVERTING 42%, A/B with the side you hear, DONE...). Under it, the command bar: " +
          "Convert and Optimize & Convert (the lit, main actions), the three preview commands, and " +
          "Report History on the right - hover any of them for a tooltip. Left pane: every setting, " +
          "in sections (Files / Output format / Processing / ADPCM encoder / Optimize & Convert search / " +
          "Preview); it scrolls on its own if the window is short. Right pane: the log, which turns " +
          "into the live A/B spectrum during A/B Compare. Drag the gap between the panes to resize them. " +
          "Bottom: the status bar, with a progress bar while a job runs. F1 opens this Help.");
        Q("Why does it look like MagSID-Ultra and the D-50 plug-in?");
        P("It shares their design language: a charcoal backdrop, bevelled panels with blue section " +
          "headings over a glowing line, one cyan-blue accent that glows on what is lit or under the " +
          "pointer, LED switches for on/off settings, segment buttons for either/or choices " +
          "(Stereo | Mono, On | Off), and a blue LCD for the target format. The window is Avalonia on " +
          ".NET 10, so the same app runs on Windows, macOS and Linux; every icon is drawn from geometry " +
          "rather than loaded from image files, so it stays sharp at any display scaling.");
        Q("What does the \"Copy from Input\" button next to the Output field do?");
        P("Fills the Output field from the current Input path: if the Input path ends in \".wav\" (case- " +
          "insensitive), it replaces that with \"-adpcm.wav\"; otherwise it appends \"-adpcm.wav\" to the " +
          "whole Input path unchanged. It always overwrites whatever is currently in the Output field, " +
          "unlike Browse Input's own auto-fill (which only ever touches an empty Output field, and uses " +
          "\"_adpcm.wav\" instead) -- this is a separate, explicit action for when you want to reset " +
          "Output to match Input on demand.");
        Q("Why do some buttons change their own label instead of using a separate Stop/Cancel button?");
        P("Convert and Optimize & Convert show \"Cancel\" on themselves while running (instead of a " +
          "separate Cancel button elsewhere); Preview Original, Preview Decoded, and A/B Compare show " +
          "\"Stop Playback\"/\"Stop A/B Compare\" on themselves while active, lit and with a stop " +
          "symbol. This keeps an action and its undo in one place, and it's impossible for the wrong " +
          "Cancel/Stop to be enabled since only the button for whatever is actually running changes.");
        Q("Why are Normalization, Lowpass filter and the others LED switches?");
        P("Each switch sits on the same row as the field(s) it gates (e.g. \"Lowpass filter (o) Enable   " +
          "Lowpass cutoff (Hz) [____]\"), so the relationship between a toggle and what it controls is " +
          "visually immediate; the LED is lit and the name bright when it's on.");
        Q("Why does the lowpass field sometimes change value on its own?");
        P("Two safeguards, both covered above under LOW-PASS FILTER: selecting an Amiga template " +
          "auto-suggests a calibrated cutoff, and on startup (or when loading a history entry) a saved " +
          "cutoff that's provably a no-op for the current sample rate (at or above Nyquist) gets " +
          "corrected automatically. A cutoff that's merely \"not the ideal suggested value\" is never " +
          "touched -- only ones that are definitively broken.");

        H("VERSIONS & UPDATES");
        Q("Which version am I running, and how do I get a newer one?");
        P("The version is in the title bar, under the logo and in About. Every release is published on " +
          "GitHub with its notes, and the website (" + UpdateCheck.Website + ") always offers the " +
          "latest one for Windows, macOS and Linux, with every earlier release and its notes below it.");
        Q("Does the app look for updates by itself?");
        P("Only if you say so. The first time it starts it asks whether to check for a newer version " +
          "each time it starts - off until you say yes, and asked once either way. When it's on and a " +
          "newer release is out, it says so and offers to open the website, and a lit \"vX.Y " +
          "available\" button stays beside the menu button. Change it any time with Menu > Check for " +
          "updates at start, or ask once with Menu > Check for Updates Now. It asks GitHub which " +
          "version is the latest, and nothing else; being offline is never an error - it just " +
          "doesn't find out.");
        Q("Will my settings and history survive an update?");
        P("Yes - they live in the app's own settings folder, not beside the program, and the JSON " +
          "policy above guarantees that a newer version reads what an older one wrote.");

        H("AMIGA PERIOD TEMPLATES");
        Q("Why these specific sample rates?");
        P("They correspond to the recommended PAL replay frequencies for real Amiga hardware:");
        B("Period 177 - 20,039 Hz");
        B("Period 161 - 22,030 Hz");
        B("Period 124 - 28,604 Hz (maximum PAL hardware frequency)");
        P("Selecting a template keeps the whole pipeline -- resampling, lowpass suggestion, and final " +
          "encode -- consistent with real Amiga playback hardware constraints instead of an arbitrary " +
          "studio rate.");

        return blocks;
    }
}
