using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Weather;

namespace QuickDaylight.Core;

/// <summary>
/// Labels for daylight output according to the analysis settings used.
/// This tool is for early-stage design checks and does not replace the verified calculation.
/// </summary>
public static class Disclaimer
{
    /// <summary>Danish disclaimer text: "preliminary daylight analysis, not documentation".</summary>
    public const string Text = "Indledende dagslysanalyse – ikke dokumentation";
    public const string DocumentationText = "Dagslysanalyse – dokumentation";
    public const string MixedText = "Dagslysanalyse – dokumentation og indledende resultater";
    public const string GeneralText = "Dagslysanalyse";

    public static bool IsDocumentationTemplate(string? label) =>
        string.Equals(label, AnalysisTemplate.Documentation.Name, StringComparison.OrdinalIgnoreCase);

    public static string ForJob(JobDefinition job, Preset preset)
    {
        var standard = AnalysisTemplate.Documentation.Values;
        return preset.Name == Preset.Verify.Name
            && preset.GridSpacing == standard.GridSpacing
            && preset.RadianceParameters == standard.RadianceParameters
            && job.EdgeOffset == standard.EdgeOffset
            && job.IlluminanceThreshold == standard.IlluminanceThreshold
            && job.GroundReflectance == standard.GroundReflectance
            && !job.IncludeBorrowedDaylight
            && job.HourRankingKey == HourRankingKey.GlobalHorizontalIlluminance
            ? DocumentationText : Text;
    }

    public static string ForResults(IEnumerable<bool> documentation) =>
        documentation.Distinct().ToArray() switch
        {
            [true] => DocumentationText,
            [_, _] => MixedText,
            _ => Text,
        };
}
