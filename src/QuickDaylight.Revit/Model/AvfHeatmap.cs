using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Analysis;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Mechanical;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Revit.Model;

/// <summary>Stores each Space's point results in the model (Extensible Storage on the Space).</summary>
internal static class ResultStorage
{
    private static readonly Guid SchemaGuid = new("c3e9a5f1-2b47-4d86-9e0a-71f4b6d2c859");
    private const string Field = "Json";

    /// <summary>Saves the result on the Space. Must run inside a transaction.</summary>
    public static void Save(Element space, StoredResult result)
    {
        var entity = new Entity(Schema());
        entity.Set(Field, result.ToJson());
        space.SetEntity(entity);
    }

    /// <summary>Removes a stored result (Space no longer analysed). Must run inside a transaction.</summary>
    public static void Clear(Element space)
    {
        if (Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(SchemaGuid) is { } schema && space.GetEntity(schema).IsValid())
        {
            space.DeleteEntity(schema);
        }
    }

    public static StoredResult? Load(Element space)
    {
        var schema = Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(SchemaGuid);
        if (schema is null)
        {
            return null;
        }

        var entity = space.GetEntity(schema);
        return entity.IsValid() ? StoredResult.FromJson(entity.Get<string>(Field)) : null;
    }

    /// <summary>All Spaces on a level with a stored result.</summary>
    public static List<(Space Space, StoredResult Result)> OnLevel(Document doc, ElementId levelId) =>
        new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_MEPSpaces).WhereElementIsNotElementType().Cast<Space>()
            .Where(s => s.LevelId == levelId)
            .Select(s => (Space: s, Result: Load(s)))
            .Where(x => x.Result is not null)
            .Select(x => (x.Space, x.Result!))
            .ToList();

    private static Schema Schema() => Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(SchemaGuid) ?? Build();

    private static Schema Build()
    {
        var builder = new SchemaBuilder(SchemaGuid);
        builder.SetSchemaName("QuickDaylightResult");
        builder.SetVendorId("INGENIOERNE");
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.AddSimpleField(Field, typeof(string));
        return builder.Finish();
    }
}

/// <summary>
/// The heatmap drawn with Revit's Analysis Visualization Framework: a coloured surface per Space over its grid cells,
/// in the ten point-DA bands, with Revit's legend. Not saved in the file (redrawn from <see cref="ResultStorage"/>).
/// </summary>
internal static class AvfHeatmap
{
    private const string ResultName = "Point DA";

    /// <summary>Creates the display style if missing and assigns it to the views. Must run inside a transaction.</summary>
    public static void PrepareViews(Document doc, IEnumerable<View> views)
    {
        var palette = LocalStore.LoadHeatmapPalette(LocalStore.For(doc));
        var styleName = $"Dagslys – point DA ({palette})";
        var style = new FilteredElementCollector(doc).OfClass(typeof(AnalysisDisplayStyle)).Cast<AnalysisDisplayStyle>()
            .FirstOrDefault(s => s.Name == styleName);
        if (style is null)
        {
            var surface = new AnalysisDisplayColoredSurfaceSettings { ShowGridLines = false, ShowContourLines = false };
            var bands = HeatmapBands.ForPalette(palette);
            var colors = new AnalysisDisplayColorSettings
            {
                ColorSettingsType = AnalysisDisplayStyleColorSettingsType.SolidColorRanges,
                MinColor = ToColor(bands[0].Color),
                MaxColor = ToColor(bands[^1].Color),
            };
            colors.SetIntermediateColors(bands.Skip(1).Take(bands.Count - 2).Select(b => new AnalysisDisplayColorEntry(ToColor(b.Color), b.FromPercent)).ToList());
            var legend = new AnalysisDisplayLegendSettings
            {
                ShowLegend = true,
                NumberOfSteps = 10,
                Rounding = 1,
                ShowDataName = true,
                ShowDataDescription = false,
                ShowUnits = true,
            };
            style = AnalysisDisplayStyle.CreateAnalysisDisplayStyle(doc, styleName, surface, colors, legend);
        }

        foreach (var view in views)
        {
            if (view.AnalysisDisplayStyleId != style.Id)
            {
                view.AnalysisDisplayStyleId = style.Id;
            }
        }
    }

    /// <summary>Draws all stored results on the view's level. Call outside a transaction, after <see cref="PrepareViews"/>.</summary>
    /// <returns>Number of Spaces drawn.</returns>
    public static int Show(Document doc, ViewPlan view)
    {
        var results = ResultStorage.OnLevel(doc, view.GenLevel.Id);

        // Analysis results are not part of the model, but creating the manager may still need an open transaction.
        using var t = doc.IsModifiable ? null : new Transaction(doc, "Early Stage Daylight: heatmap");
        t?.Start();
        var sfm = SpatialFieldManager.GetSpatialFieldManager(view) ?? SpatialFieldManager.CreateSpatialFieldManager(view, 1);
        sfm.Clear();
        var resultIndex = ResultIndex(sfm);

        var drawn = 0;
        foreach (var (_, r) in results)
        {
            var cells = r.CellValues().ToList();
            if (cells.Count == 0)
            {
                continue;
            }

            var z = RevitConvert.Ft(r.Z);
            var patches = CellOutlines.Build(cells.Select(c => (c.Column, c.Row)), r.OriginX, r.OriginY, r.Spacing, angleDegrees: r.Angle);
            var faces = patches.Select(p => TopFace(p, z)).Where(f => f is not null).Select(f => f!).ToList();
            var perFace = faces.Select(_ => (Uvs: new List<UV>(), Values: new List<ValueAtPoint>())).ToList();

            foreach (var (col, row, da) in cells)
            {
                var c = r.Centre(col, row);
                var point = new XYZ(RevitConvert.Ft(c.X), RevitConvert.Ft(c.Y), z);
                for (var i = 0; i < faces.Count; i++)
                {
                    if (faces[i].Project(point) is { Distance: < 1e-3 } hit)
                    {
                        perFace[i].Uvs.Add(hit.UVPoint);
                        perFace[i].Values.Add(new ValueAtPoint([Math.Round(da * 100, 1)]));
                        break;
                    }
                }
            }

            for (var i = 0; i < faces.Count; i++)
            {
                if (perFace[i].Uvs.Count == 0)
                {
                    continue;
                }

                var index = sfm.AddSpatialFieldPrimitive(faces[i], Transform.Identity);
                sfm.UpdateSpatialFieldPrimitive(index, new FieldDomainPointsByUV(perFace[i].Uvs), new FieldValues(perFace[i].Values), resultIndex);
            }

            drawn++;
        }

        t?.Commit();
        return drawn;
    }

    /// <summary>True if the view currently shows an Early Stage Daylight heatmap.</summary>
    public static bool IsShown(View view) => SpatialFieldManager.GetSpatialFieldManager(view) is not null;

    /// <summary>Removes the heatmap from the view. Must run inside a transaction.</summary>
    public static void Hide(Document doc, View view)
    {
        if (SpatialFieldManager.GetSpatialFieldManager(view) is { } sfm)
        {
            doc.Delete(sfm.Id);
        }
    }

    private static int ResultIndex(SpatialFieldManager sfm)
    {
        foreach (var i in sfm.GetRegisteredResults())
        {
            if (sfm.GetResultSchema(i).Name == ResultName)
            {
                return i;
            }
        }

        var schema = new AnalysisResultSchema(ResultName, "Share of the 4380 brightest hours with ≥ 300 lux");
        schema.SetUnits(["%"], [1.0]);
        return sfm.RegisterResult(schema);
    }

    /// <summary>A thin solid over the patch; its upward face is the AVF surface at height <paramref name="z"/>.</summary>
    private static Face? TopFace(CellPatch patch, double z)
    {
        const double thickness = 0.01; // ft
        var loops = new List<CurveLoop> { Loop(patch.Outer, z - thickness) };
        loops.AddRange(patch.Holes.Select(h => Loop(h, z - thickness)));
        try
        {
            var solid = GeometryCreationUtilities.CreateExtrusionGeometry(loops, XYZ.BasisZ, thickness);
            return solid.Faces.Cast<Face>().FirstOrDefault(f => f is PlanarFace { FaceNormal.Z: > 0.99 });
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
        }
    }

    private static CurveLoop Loop(IReadOnlyList<Core.Geometry.Point2> pts, double z)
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

    private static Color ToColor(Rgb c) => new(c.R, c.G, c.B);
}
