using System.Text.Json;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Jobs;

namespace QuickDaylight.Core.Output;

/// <summary>
/// A Space's point results as stored in the Revit model (Extensible Storage), so the heatmap can be redrawn after the
/// model is reopened, also by colleagues. Compact: cells are (column, row, DA in ‰) triples.
/// </summary>
public sealed record StoredResult
{
    public int Version { get; init; } = 1;
    public string RunId { get; init; } = "";
    public string Preset { get; init; } = "";
    public bool IsDocumentation { get; init; }
    public string Engine { get; init; } = "";
    public DateTimeOffset Started { get; init; }
    public string WeatherFile { get; init; } = "";
    public double Spacing { get; init; }
    public double OriginX { get; init; }
    public double OriginY { get; init; }

    /// <summary>Grid rotation (degrees); the origin is in the rotated frame.</summary>
    public double Angle { get; init; }

    /// <summary>Height of the sensor plane (metres, host coordinates).</summary>
    public double Z { get; init; }

    public int SdaPercent { get; init; }
    public string Category { get; init; } = "";

    /// <summary>Flattened (column, row, DA ‰) triples.</summary>
    public int[] Cells { get; init; } = [];

    public IEnumerable<(int Column, int Row, double Da)> CellValues()
    {
        for (var i = 0; i + 2 < Cells.Length; i += 3)
        {
            yield return (Cells[i], Cells[i + 1], Cells[i + 2] / 1000.0);
        }
    }

    /// <summary>Cell centre in metres.</summary>
    public Point2 Centre(int column, int row) =>
        new Analysis.GridFrame(Angle).ToWorld(OriginX + ((column + 0.5) * Spacing), OriginY + ((row + 0.5) * Spacing));

    public static StoredResult From(SpaceResult space, RunResult run) => new()
    {
        RunId = run.RunId,
        Preset = run.Preset,
        IsDocumentation = run.Disclaimer == Disclaimer.DocumentationText,
        Engine = run.Engine,
        Started = run.Started,
        WeatherFile = run.WeatherFile,
        Spacing = space.GridSpacing,
        OriginX = space.GridOriginX,
        OriginY = space.GridOriginY,
        Angle = space.GridAngleDegrees,
        Z = space.Points.Count > 0 ? space.Points[0].Z : 0,
        SdaPercent = space.SdaPercent,
        Category = space.Category.ToString(),
        Cells = space.Points.SelectMany(p => new[] { p.Column, p.Row, (int)Math.Round(p.Da * 1000) }).ToArray(),
    };

    private static readonly JsonSerializerOptions Compact = new(Json.Options) { WriteIndented = false };

    public string ToJson() => JsonSerializer.Serialize(this, Compact);

    public static StoredResult? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<StoredResult>(json, Compact);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>A connected patch of grid cells: its outer outline and the holes in it (metres).</summary>
public sealed record CellPatch(List<Point2> Outer, List<List<Point2>> Holes);

public static class CellOutlines
{
    /// <summary>
    /// Outlines of all cells of a Space, independent of band, grouped into patches (outer loop + its holes). Used as
    /// the surfaces the AVF heatmap is drawn on, so only the grid cells are coloured. Loops are inset as for filled
    /// regions, so they never touch.
    /// </summary>
    public static List<CellPatch> Build(IEnumerable<(int Column, int Row)> cells, double originX, double originY, double spacing, double inset = HeatmapRegions.DefaultInset, double angleDegrees = 0)
    {
        var frame = new Analysis.GridFrame(angleDegrees);
        var loops = HeatmapRegions.Trace(cells.ToHashSet())
            .Select(l => HeatmapRegions.Inset(l, inset / spacing).Select(v => frame.ToWorld(originX + (v.X * spacing), originY + (v.Y * spacing))).ToList())
            .ToList();
        var outers = loops.Where(l => BandRegion.SignedArea(l) > 0).OrderBy(BandRegion.SignedArea).ToList();
        var patches = outers.Select(o => new CellPatch(o, [])).ToList();
        foreach (var hole in loops.Where(l => BandRegion.SignedArea(l) < 0))
        {
            // The smallest outer loop containing the hole owns it.
            var owner = patches.FirstOrDefault(p => new Polygon2(p.Outer).Contains(hole[0]));
            owner?.Holes.Add(hole);
        }

        return patches;
    }
}
