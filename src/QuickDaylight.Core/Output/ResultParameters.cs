using System.Globalization;
using QuickDaylight.Core.Jobs;

namespace QuickDaylight.Core.Output;

/// <summary>Values of <c>DA_Status</c>.</summary>
public static class SpaceStatus
{
    public const string Ok = "OK";
    public const string Excluded = "Excluded";
    public const string Warning = "Warning";
}

/// <summary>
/// The parameter values written to one Space after a run (brief section 8.1). Null means "clear the value".
/// </summary>
public sealed record ResultParameters(
    int? Sda,
    string TagText,
    string Category,
    string Status,
    string LastRun,
    string Preset,
    string Engine,
    string? Reason = null)
{
    /// <summary>Values for an analysed Space.</summary>
    public static ResultParameters Analysed(SpaceResult space, RunResult run) => new(
        space.SdaPercent,
        ParameterSchema.TagText(space.SdaPercent),
        space.Category.ToString(),
        SpaceStatus.Ok,
        Timestamp(run.Started),
        run.Disclaimer == Disclaimer.DocumentationText ? AnalysisTemplate.Documentation.Name : run.Preset,
        run.Engine);

    /// <summary>
    /// Values for a Space in the run's scope that was not analysed: results are cleared so no stale sDA is shown.
    /// </summary>
    public static ResultParameters NotAnalysed(string status, string reason, DateTimeOffset started, string preset, string engine) => new(
        null,
        "",
        "",
        status,
        Timestamp(started),
        preset,
        engine,
        reason);

    /// <summary>ISO 8601 local time to the minute, e.g. "2026-11-25T14:03+01:00".</summary>
    public static string Timestamp(DateTimeOffset t) => t.ToString("yyyy-MM-dd'T'HH:mmzzz", CultureInfo.InvariantCulture);
}
