using System.Globalization;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Materials;

namespace QuickDaylight.Core.Jobs;

/// <summary>
/// The values a run uses (docs/PLAN-UI.md "Settings templates"). A template fills them in; each can then be changed
/// on its own, and <see cref="AnalysisTemplate.Modified"/> tells which differ from the template.
/// </summary>
public sealed record AnalysisSettings
{
    /// <summary>Name of the template the values started from.</summary>
    public string Template { get; init; } = AnalysisTemplate.EarlyStageName;
    public RayEngineMode EngineMode { get; init; } = RayEngineMode.Auto;
    public bool IncludeBorrowedDaylight { get; init; }
    public double GridSpacing { get; init; }
    public int AmbientBounces { get; init; }
    public int AmbientDivisions { get; init; }
    public double LimitWeight { get; init; }
    public double EdgeOffset { get; init; }
    public double IlluminanceThreshold { get; init; }
    public double GroundReflectance { get; init; }

    /// <summary>Radiance ambient parameters, e.g. "-ab 4 -ad 1024 -lw 2e-4".</summary>
    public string RadianceParameters =>
        $"-ab {AmbientBounces} -ad {AmbientDivisions} -lw {LimitWeight.ToString("0.###e0", CultureInfo.InvariantCulture).Replace("e-0", "e-")}";

    /// <summary>The job with these settings. The Worker's preset is the template's base preset (Live / Verify).</summary>
    public JobDefinition ApplyTo(JobDefinition job) => job with
    {
        Preset = AnalysisTemplate.Get(Template).BasePreset.Name,
        EngineMode = EngineMode,
        IncludeBorrowedDaylight = IncludeBorrowedDaylight,
        GridSpacing = GridSpacing,
        RadianceParameters = RadianceParameters,
        EdgeOffset = EdgeOffset,
        IlluminanceThreshold = IlluminanceThreshold,
        GroundReflectance = GroundReflectance,
    };

    /// <summary>"Early stage" or "Early stage (modified: -ab)".</summary>
    public string Label
    {
        get
        {
            var modified = AnalysisTemplate.Get(Template).Modified(this);
            return modified.Count == 0 ? Template : $"{Template} (modified: {string.Join(", ", modified)})";
        }
    }
}

/// <summary>Named starting point for <see cref="AnalysisSettings"/>.</summary>
public sealed record AnalysisTemplate(string Name, Preset BasePreset, AnalysisSettings Values)
{
    /// <summary>Name of the Early stage template (a constant, so default values can use it).</summary>
    public const string EarlyStageName = "Early stage";

    /// <summary>Quick design runs: the Live preset (tuned in phase 1).</summary>
    public static AnalysisTemplate EarlyStage { get; } = new(EarlyStageName, Preset.Live, new AnalysisSettings
    {
        Template = EarlyStageName,
        GridSpacing = 0.5,
        AmbientBounces = 4,
        AmbientDivisions = 1024,
        LimitWeight = 2e-4,
        EdgeOffset = SensorGrid.DefaultEdgeOffset,
        IlluminanceThreshold = DaylightMetrics.DefaultIlluminanceThreshold,
        GroundReflectance = Br18.GroundReflectance,
    });

    /// <summary>
    /// Finer runs (the Verify preset, as the current Honeybee setup). To be calibrated against Grasshopper/Honeybee
    /// and LightStanza on the reference projects (PLAN-UI step 4).
    /// </summary>
    public static AnalysisTemplate Documentation { get; } = new("Documentation", Preset.Verify, new AnalysisSettings
    {
        Template = "Documentation",
        GridSpacing = 0.25,
        AmbientBounces = 5,
        AmbientDivisions = 5000,
        LimitWeight = 2e-4,
        EdgeOffset = SensorGrid.DefaultEdgeOffset,
        IlluminanceThreshold = DaylightMetrics.DefaultIlluminanceThreshold,
        GroundReflectance = Br18.GroundReflectance,
    });

    public static IReadOnlyList<AnalysisTemplate> All { get; } = [EarlyStage, Documentation];

    /// <summary>The template with this name; Early stage if unknown.</summary>
    public static AnalysisTemplate Get(string? name) =>
        All.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) ?? EarlyStage;

    /// <summary>Short names of the values that differ from this template.</summary>
    public IReadOnlyList<string> Modified(AnalysisSettings s)
    {
        var v = Values;
        var list = new List<string>();
        void Check(bool differs, string name)
        {
            if (differs)
            {
                list.Add(name);
            }
        }

        Check(Math.Abs(s.GridSpacing - v.GridSpacing) > 1e-9, "grid");
        Check(s.AmbientBounces != v.AmbientBounces, "-ab");
        Check(s.AmbientDivisions != v.AmbientDivisions, "-ad");
        Check(Math.Abs(s.LimitWeight - v.LimitWeight) > 1e-12, "-lw");
        Check(Math.Abs(s.EdgeOffset - v.EdgeOffset) > 1e-9, "edge zone");
        Check(Math.Abs(s.IlluminanceThreshold - v.IlluminanceThreshold) > 1e-9, "threshold");
        Check(Math.Abs(s.GroundReflectance - v.GroundReflectance) > 1e-9, "ground");
        Check(s.IncludeBorrowedDaylight != v.IncludeBorrowedDaylight, "lånt dagslys");
        return list;
    }
}
