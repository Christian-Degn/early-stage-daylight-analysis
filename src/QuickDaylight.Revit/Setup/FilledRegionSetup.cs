using Autodesk.Revit.DB;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Revit.Setup;

/// <summary>Creates the heatmap filled region types <c>DA_00-10</c> … <c>DA_90-100</c> (brief section 8.3).</summary>
internal static class FilledRegionSetup
{
    private const string Section = "Heatmap filled region types";

    /// <summary>Creates missing types with a solid fill in the band colour. Existing types are left as they are. Must run inside a transaction.</summary>
    public static void Run(Document doc, SetupReport report)
    {
        var types = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().ToList();
        var byName = types.ToDictionary(t => t.Name, StringComparer.Ordinal);

        var missing = HeatmapBands.All.Where(b => !byName.ContainsKey(b.TypeName)).ToList();
        var present = HeatmapBands.All.Count - missing.Count;
        if (present > 0)
        {
            report.Ok(Section, $"{present} of {HeatmapBands.All.Count} already in the project (left unchanged).");
        }

        if (missing.Count == 0)
        {
            return;
        }

        var template = types.FirstOrDefault();
        if (template is null)
        {
            report.Warn(Section, "The project has no filled region type to copy from. Create any filled region type, then run Setup again.");
            return;
        }

        var solid = FindSolidFill(doc);
        if (solid is null)
        {
            report.Warn(Section, "The project has no solid fill pattern.");
            return;
        }

        foreach (var band in missing)
        {
            var type = (FilledRegionType)template.Duplicate(band.TypeName);
            type.ForegroundPatternId = solid.Id;
            type.ForegroundPatternColor = new Color(band.Color.R, band.Color.G, band.Color.B);
            type.BackgroundPatternId = ElementId.InvalidElementId;
            type.IsMasking = false;
            type.LineWeight = 1;
        }

        report.Changed(Section, $"Created {string.Join(", ", missing.Select(b => b.TypeName))}.");
    }

    // Found by property, not name: the name of "<Solid fill>" depends on the Revit language.
    private static FillPatternElement? FindSolidFill(Document doc) =>
        new FilteredElementCollector(doc)
            .OfClass(typeof(FillPatternElement))
            .Cast<FillPatternElement>()
            .FirstOrDefault(f => f.GetFillPattern() is { IsSolidFill: true, Target: FillPatternTarget.Drafting });
}
