using System.Text.Json;
using System.Text.Json.Serialization;

namespace AdpcmOptimizer;

/// <summary>
/// Shared <see cref="JsonSerializerOptions"/> for every persisted model in the app
/// (<see cref="SettingsStore"/>, <see cref="AnalyzeFilesSettingsStore"/>,
/// <see cref="ReportHistoryStore"/>), plus this project's JSON compatibility policy. One
/// wrong assumption here breaks every report a user has ever saved, so the rule is: a JSON
/// file written by an older version of the app must always still load correctly in a newer
/// one, and vice versa wherever reasonably possible.
///
/// Rules for evolving any persisted model (ProcessingOptions, AdpcmOptions,
/// OptimizationCandidate, OptimizationResult, OptimizationReportRecord, AppSettings,
/// AnalyzeFilesSettings, ...):
///
///  1. Only ever ADD properties. Never rename or delete one that has shipped -- old JSON
///     files on a user's disk cannot be migrated in place, and a rename is indistinguishable
///     from a delete-plus-add to both a human diffing the file and to System.Text.Json.
///  2. Never change an existing property's JSON type (e.g. double -> string) or its
///     semantic meaning. If a field's meaning must change, add a new, differently-named
///     property instead and leave the old one alone (even if unused going forward).
///  3. Every new property must have a default value, via a C# field/property initializer,
///     that is correct for "this build didn't have this feature yet" -- not just a type
///     default. Concretely: when OptimizationCandidate.LowpassEnabled was added, it defaults
///     to true, because every candidate ever encoded before that field existed really did
///     have the lowpass filter forced on (see EvaluateCandidate's old hardcoded
///     LowpassEnabled = true). System.Text.Json leaves a property at whatever the
///     parameterless constructor already set it to when the JSON has no matching field, so a
///     correct default here is sufficient for old files to deserialize into an accurate
///     historical record with zero extra code -- confirmed by loading this app's own real,
///     pre-existing report history through the current model.
///  4. New enum/bool/number fields should read as inert/off/unknown when absent, unless (as
///     in rule 3) history dictates a specific non-default value was actually always true.
///  5. Unrecognized properties in the JSON (e.g. a newer file opened by an older build) are
///     ignored by System.Text.Json by default -- forward compatibility needs no extra code
///     as long as nothing overrides that with UnmappedMemberHandling.Disallow.
///  6. Before shipping a schema change, load this app's own real saved history through it
///     (ReportHistoryStore.HistoryDirectory) rather than only testing against freshly-created
///     files -- that's the only way pre-existing real user data actually gets exercised.
/// </summary>
public static class AppJson
{
    /// <summary>
    /// AllowNamedFloatingPointLiterals: some fields can legitimately be NaN/Infinity --
    /// PreparedLufs/PreparedTruePeakDbtp on an "analyzed from existing files" entry (no real
    /// Prepared stage was ever run), and SignalMetricsResult's SnrDb/PsnrDb/PeakErrorDb can hit
    /// +-Infinity at the mathematical extremes (e.g. a perfect zero-error match, or a decode
    /// that's pure silence). System.Text.Json rejects non-finite doubles by default. This is
    /// purely additive -- ordinary finite numbers already in older JSON files still deserialize
    /// exactly as before.
    /// </summary>
    public static readonly JsonSerializerOptions Default = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };
}
