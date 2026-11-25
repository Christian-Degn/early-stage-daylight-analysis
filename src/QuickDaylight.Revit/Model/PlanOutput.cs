using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using QuickDaylight.Core;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Revit.Model;

/// <summary>Heatmap filled regions and the legend in plan views (brief section 8.3).</summary>
internal static class HeatmapPlacer
{
    /// <returns>Number of filled regions created.</returns>
    public static int Place(Document doc, RunResult run, IReadOnlyList<string> viewIds, StringBuilder log)
    {
        var types = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>()
            .GroupBy(t => t.Name).ToDictionary(g => g.Key, g => g.First().Id);
        if (HeatmapBands.All.Any(b => !types.ContainsKey(b.TypeName)))
        {
            log.AppendLine("⚠ Heatmap not drawn: the filled region types DA_00-10 … DA_90-100 are missing. Run Setup.");
            return 0;
        }

        var spaces = run.Spaces
            .Select(r => (Result: r, Space: doc.GetElement(r.Id) as Space))
            .Where(x => x.Space is not null)
            .ToList();
        var created = 0;

        foreach (var uid in viewIds)
        {
            if (doc.GetElement(uid) is not ViewPlan { GenLevel: not null } view)
            {
                continue;
            }

            var onLevel = spaces.Where(x => x.Space!.LevelId == view.GenLevel.Id).ToList();
            if (onLevel.Count == 0)
            {
                continue;
            }

            // Replace our regions for the Spaces in this run (other Spaces keep theirs) and the legend.
            var runIds = onLevel.Select(x => x.Result.Id).ToHashSet();
            var old = ElementMarker.InView(doc, view, ElementMarker.Heatmap).Where(x => runIds.Contains(x.SpaceUid)).Select(x => x.Element.Id)
                .Concat(ElementMarker.InView(doc, view, ElementMarker.Legend).Select(x => x.Element.Id))
                .ToList();
            doc.Delete(old);

            var plane = new ViewPlane(view);
            var count = 0;
            var failed = new List<string>();
            double maxX = double.MinValue, maxY = double.MinValue;
            foreach (var (result, _) in onLevel)
            {
                foreach (var region in HeatmapRegions.Build(result))
                {
                    FilledRegion filled;
                    try
                    {
                        filled = plane.CreateRegion(doc, types[region.Band.TypeName], region.Loops);
                    }
                    catch (Autodesk.Revit.Exceptions.ArgumentException)
                    {
                        failed.Add($"{result.Name} {region.Band.TypeName}");
                        continue;
                    }

                    ElementMarker.Mark(filled, ElementMarker.Heatmap, result.Id);
                    count++;
                    foreach (var p in region.Loops.SelectMany(l => l))
                    {
                        maxX = Math.Max(maxX, p.X);
                        maxY = Math.Max(maxY, p.Y);
                    }
                }
            }

            if (count > 0)
            {
                Legend(doc, view, run, types, plane, RevitConvert.Ft(maxX), RevitConvert.Ft(maxY));
            }

            created += count;
            log.AppendLine($"Heatmap in \"{view.Name}\": {count} filled regions for {onLevel.Count} Spaces.");
            if (failed.Count > 0)
            {
                log.AppendLine($"⚠ {failed.Count} region(s) could not be drawn: {string.Join(", ", failed.Take(10))}{(failed.Count > 10 ? " …" : "")}");
            }
        }

        return created;
    }

    /// <summary>Disclaimer, run data and the colour bands, to the right of the heatmap.</summary>
    private static void Legend(Document doc, View view, RunResult run, Dictionary<string, ElementId> types, ViewPlane plane, double right, double top0)
    {
        var mm = view.Scale / 304.8; // 1 mm on paper in feet
        var x = right + (15 * mm);
        var y = top0;
        var textType = doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);

        var header = TextNote.Create(doc, view.Id, new XYZ(x, y, plane.Z), Paragraphs(PlanLegend.Header(run)), textType);
        ElementMarker.Mark(header, ElementMarker.Legend);

        var top = y - (18 * mm);
        var box = 5 * mm;
        foreach (var band in HeatmapBands.All.Reverse())
        {
            List<Core.Geometry.Point2> square =
            [
                new(RevitConvert.M(x), RevitConvert.M(top - box)),
                new(RevitConvert.M(x + box), RevitConvert.M(top - box)),
                new(RevitConvert.M(x + box), RevitConvert.M(top)),
                new(RevitConvert.M(x), RevitConvert.M(top)),
            ];
            var region = plane.CreateRegion(doc, types[band.TypeName], [square]);
            ElementMarker.Mark(region, ElementMarker.Legend);
            var label = TextNote.Create(doc, view.Id, new XYZ(x + box + (2 * mm), top, plane.Z), PlanLegend.BandLabel(band), textType);
            ElementMarker.Mark(label, ElementMarker.Legend);
            top -= box + (1 * mm);
        }
    }

    /// <summary>Revit text uses carriage returns between paragraphs.</summary>
    internal static string Paragraphs(string text) => text.Replace("\r\n", "\r").Replace('\n', '\r');
}

/// <summary>
/// Creates filled regions in a plan view. The curves must lie in the view's plane; the level elevation is tried
/// first, then the view origin and 0, and the height that works is kept for the view.
/// </summary>
internal sealed class ViewPlane
{
    private readonly View _view;
    private readonly List<double> _candidates;

    public ViewPlane(ViewPlan view)
    {
        _view = view;
        _candidates = new[] { view.GenLevel.ProjectElevation, view.Origin.Z, 0.0 }.Distinct().ToList();
        Z = _candidates[0];
    }

    public double Z { get; private set; }

    public FilledRegion CreateRegion(Document doc, ElementId typeId, IReadOnlyList<IReadOnlyList<Core.Geometry.Point2>> loops)
    {
        Exception? last = null;
        foreach (var z in new[] { Z }.Concat(_candidates.Where(c => c != Z)))
        {
            try
            {
                var region = FilledRegion.Create(doc, typeId, _view.Id, loops.Select(l => ToCurveLoop(l, z)).ToList());
                Z = z;
                return region;
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException ex)
            {
                last = ex;
            }
        }

        throw last!;
    }

    private static CurveLoop ToCurveLoop(IReadOnlyList<Core.Geometry.Point2> pts, double z)
    {
        var loop = new CurveLoop();
        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            loop.Append(Line.CreateBound(
                new XYZ(RevitConvert.Ft(a.X), RevitConvert.Ft(a.Y), z),
                new XYZ(RevitConvert.Ft(b.X), RevitConvert.Ft(b.Y), z)));
        }

        return loop;
    }
}

/// <summary>Category views: copies of the chosen plan views with Spaces coloured by DA_Category (brief section 8.3).</summary>
internal static class CategoryViews
{
    public const string SchemeName = "Dagslys – kategori";
    public const string Suffix = " – Dagslys kategori";

    private static readonly (string Value, Color Color)[] Entries =
    [
        (nameof(DaylightCategory.Passed), new Color(110, 200, 90)),
        (nameof(DaylightCategory.Uncertain), new Color(255, 220, 60)),
        (nameof(DaylightCategory.Underperforming), new Color(230, 70, 60)),
    ];

    /// <returns>UniqueIds of the category views (created or existing).</returns>
    public static List<string> Ensure(Document doc, IReadOnlyList<string> viewIds, RunResult run, StringBuilder log)
    {
        var spaces = Category.GetCategory(doc, BuiltInCategory.OST_MEPSpaces);
        var scheme = Scheme(doc, spaces.Id, log);
        if (scheme is null)
        {
            return [];
        }

        var result = new List<string>();
        foreach (var uid in viewIds)
        {
            if (doc.GetElement(uid) is not ViewPlan { GenLevel: not null } source)
            {
                continue;
            }

            var name = source.Name + Suffix;
            var view = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(v => !v.IsTemplate && v.Name == name);
            var isNew = view is null;
            if (view is null)
            {
                if (!source.CanViewBeDuplicated(ViewDuplicateOption.Duplicate))
                {
                    log.AppendLine($"⚠ \"{source.Name}\" cannot be duplicated for a category view.");
                    continue;
                }

                view = (ViewPlan)doc.GetElement(source.Duplicate(ViewDuplicateOption.Duplicate));
                view.Name = name;
            }

            // A view template on the copy could lock the colour scheme.
            view.ViewTemplateId = ElementId.InvalidElementId;
            if (view.CanApplyColorFillScheme(spaces.Id, scheme.Id))
            {
                view.SetColorFillSchemeId(spaces.Id, scheme.Id);
            }

            Show(view, doc, BuiltInCategory.OST_MEPSpaces);
            Show(view, doc, BuiltInCategory.OST_MEPSpaceColorFill);
            Show(view, doc, BuiltInCategory.OST_MEPSpaceInteriorFill);

            ReplaceLegend(doc, view, spaces.Id, run);
            result.Add(view.UniqueId);
            log.AppendLine($"Category view \"{name}\": {(isNew ? "created" : "updated")}.");
        }

        return result;
    }

    private static ColorFillScheme? Scheme(Document doc, ElementId spacesId, StringBuilder log)
    {
        var schemes = new FilteredElementCollector(doc).OfClass(typeof(ColorFillScheme)).Cast<ColorFillScheme>().Where(s => s.CategoryId == spacesId).ToList();
        var scheme = schemes.FirstOrDefault(s => s.Name == SchemeName);
        if (scheme is null)
        {
            var template = schemes.FirstOrDefault();
            if (template is null)
            {
                log.AppendLine("⚠ Category views not created: the project has no colour scheme for Spaces to copy. Create any Space colour scheme once (Analyze › Color Fill), then run again.");
                return null;
            }

            scheme = (ColorFillScheme)doc.GetElement(template.Duplicate(SchemeName));
        }

        var parameter = SharedParameterElement.Lookup(doc, ParameterSchema.Category.Guid);
        if (parameter is null || !scheme.IsValidParameterDefinitionId(parameter.Id))
        {
            log.AppendLine("⚠ Category views not created: DA_Category cannot be used for a Space colour scheme. Run Setup.");
            return null;
        }

        scheme.ParameterDefinition = parameter.Id;
        scheme.Title = "sDA (Early Stage Daylight)";
        var solid = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
            .FirstOrDefault(f => f.GetFillPattern() is { IsSolidFill: true, Target: FillPatternTarget.Drafting });

        var entries = new List<ColorFillSchemeEntry>();
        foreach (var (value, color) in Entries)
        {
            var entry = new ColorFillSchemeEntry(StorageType.String) { Color = color, IsVisible = true };
            if (solid is not null)
            {
                entry.FillPatternId = solid.Id;
            }

            entry.SetStringValue(value);
            entries.Add(entry);
        }

        scheme.SetEntries(entries);
        return scheme;
    }

    private static void ReplaceLegend(Document doc, ViewPlan view, ElementId spacesId, RunResult run)
    {
        doc.Delete(ElementMarker.InView(doc, view, ElementMarker.Legend).Select(x => x.Element.Id).ToList());
        var outline = view.CropBox;
        var mm = view.Scale / 304.8;
        var corner = view.CropBoxActive && outline is not null
            ? outline.Transform.OfPoint(new XYZ(outline.Max.X, outline.Max.Y, 0)) + new XYZ(10 * mm, 0, 0)
            : XYZ.Zero;
        var z = view.GenLevel.ProjectElevation;
        var text = TextNote.Create(doc, view.Id, new XYZ(corner.X, corner.Y, z),
            HeatmapPlacer.Paragraphs($"{Disclaimer.Text}\nsDA category (40 / 60 %) · Preset: {run.Preset} · {run.Started:yyyy-MM-dd}"),
            doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType));
        ElementMarker.Mark(text, ElementMarker.Legend);

        var hasLegend = new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_ColorFillLegends).WhereElementIsNotElementType().Any();
        if (!hasLegend)
        {
            try
            {
                ColorFillLegend.Create(doc, view.Id, spacesId, new XYZ(corner.X, corner.Y - (20 * mm), z));
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                // The colour legend is a convenience; the scheme still applies.
            }
        }
    }

    private static void Show(View view, Document doc, BuiltInCategory bic)
    {
        var category = Category.GetCategory(doc, bic);
        if (category is not null && view.CanCategoryBeHidden(category.Id))
        {
            view.SetCategoryHidden(category.Id, false);
        }
    }
}
