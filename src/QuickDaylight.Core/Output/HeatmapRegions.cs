using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Jobs;

namespace QuickDaylight.Core.Output;

/// <summary>The cells of one colour band in one Space, as outline loops (outer loops counter-clockwise, holes clockwise).</summary>
public sealed record BandRegion(HeatmapBand Band, List<List<Point2>> Loops)
{
    /// <summary>Area of the region (outer loops minus holes), m².</summary>
    public double Area => Loops.Sum(SignedArea);

    public static double SignedArea(IReadOnlyList<Point2> loop)
    {
        double a = 0;
        for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
        {
            a += (loop[j].X * loop[i].Y) - (loop[i].X * loop[j].Y);
        }

        return a / 2;
    }
}

/// <summary>
/// Turns a Space's sensor grid into one region per colour band (brief section 8.3): grid cells with the same band are
/// merged, so a Space gets at most one filled region per band instead of one per cell.
/// </summary>
public static class HeatmapRegions
{
    /// <summary>
    /// Default inset (metres). Revit rejects loops that touch, even at a single corner (two cells of a band meeting
    /// diagonally, or a hole touching the outer edge). Pulling every loop 1 mm into its region keeps them apart.
    /// </summary>
    public const double DefaultInset = 0.001;

    public static List<BandRegion> Build(SpaceResult space, double inset = DefaultInset) =>
        Build(space.Points.Select(p => (p.Column, p.Row, p.Da)), space.GridOriginX, space.GridOriginY, space.GridSpacing, inset, space.GridAngleDegrees);

    public static List<BandRegion> Build(IEnumerable<(int Column, int Row, double Da)> cells, double originX, double originY, double spacing, double inset = 0, double angleDegrees = 0)
    {
        var frame = new Analysis.GridFrame(angleDegrees);
        return cells
            .GroupBy(c => HeatmapBands.ForDaylightAutonomy(c.Da).Index)
            .OrderBy(g => g.Key)
            .Select(g => new BandRegion(
                HeatmapBands.All[g.Key],
                Trace(g.Select(c => (c.Column, c.Row)).ToHashSet())
                    .Select(loop => Inset(loop, inset / spacing).Select(v => frame.ToWorld(originX + (v.X * spacing), originY + (v.Y * spacing))).ToList())
                    .ToList()))
            .ToList();
    }

    /// <summary>Boundary loops of a set of unit cells, in grid vertex coordinates.</summary>
    public static List<List<(int X, int Y)>> Trace(HashSet<(int C, int R)> cells)
    {
        // Directed boundary edges, counter-clockwise around each cell (region on the left).
        var outgoing = new Dictionary<(int, int), List<(int X, int Y)>>();
        void Edge((int, int) from, (int, int) to)
        {
            if (!outgoing.TryGetValue(from, out var list))
            {
                outgoing[from] = list = [];
            }

            list.Add(to);
        }

        foreach (var (c, r) in cells)
        {
            if (!cells.Contains((c, r - 1)))
            {
                Edge((c, r), (c + 1, r));
            }

            if (!cells.Contains((c + 1, r)))
            {
                Edge((c + 1, r), (c + 1, r + 1));
            }

            if (!cells.Contains((c, r + 1)))
            {
                Edge((c + 1, r + 1), (c, r + 1));
            }

            if (!cells.Contains((c - 1, r)))
            {
                Edge((c, r + 1), (c, r));
            }
        }

        var loops = new List<List<(int X, int Y)>>();
        foreach (var start in outgoing.Keys.OrderBy(k => k.Item2).ThenBy(k => k.Item1).ToList())
        {
            while (outgoing.TryGetValue(start, out var first) && first.Count > 0)
            {
                var loop = new List<(int X, int Y)> { start };
                var prev = start;
                var current = first[0];
                first.RemoveAt(0);
                while (current != start)
                {
                    loop.Add(current);
                    var options = outgoing[current];

                    // Where two cells touch only at a corner there are two ways on; turning left keeps loops simple.
                    var dir = (current.Item1 - prev.Item1, current.Item2 - prev.Item2);
                    var next = options.OrderBy(o => TurnRank(dir, (o.X - current.Item1, o.Y - current.Item2))).First();
                    options.Remove(next);
                    prev = current;
                    current = next;
                }

                loops.Add(Simplify(loop));
            }
        }

        return loops;
    }

    /// <summary>
    /// Moves every vertex of a rectilinear loop by <paramref name="d"/> towards the region (the region is always on the
    /// left of the edge direction: outer loops counter-clockwise, holes clockwise). All corners are 90°, so moving
    /// along the sum of the two edges' left normals offsets both edges exactly.
    /// </summary>
    public static List<(double X, double Y)> Inset(List<(int X, int Y)> loop, double d)
    {
        var result = new List<(double X, double Y)>(loop.Count);
        for (var i = 0; i < loop.Count; i++)
        {
            var prev = loop[(i - 1 + loop.Count) % loop.Count];
            var v = loop[i];
            var next = loop[(i + 1) % loop.Count];
            var (n1x, n1y) = LeftNormal(v.X - prev.X, v.Y - prev.Y);
            var (n2x, n2y) = LeftNormal(next.X - v.X, next.Y - v.Y);
            result.Add((v.X + (d * (n1x + n2x)), v.Y + (d * (n1y + n2y))));
        }

        return result;
    }

    private static (double X, double Y) LeftNormal(int dx, int dy) => (-Math.Sign(dy), Math.Sign(dx));

    /// <summary>0 = left turn, 1 = straight, 2 = right turn (3 = back, never happens on a boundary).</summary>
    private static int TurnRank((int X, int Y) incoming, (int X, int Y) outgoing)
    {
        var cross = (incoming.X * outgoing.Y) - (incoming.Y * outgoing.X);
        var dot = (incoming.X * outgoing.X) + (incoming.Y * outgoing.Y);
        return cross > 0 ? 0 : cross == 0 && dot > 0 ? 1 : cross < 0 ? 2 : 3;
    }

    /// <summary>Removes vertices in the middle of straight runs.</summary>
    private static List<(int X, int Y)> Simplify(List<(int X, int Y)> loop)
    {
        var result = new List<(int X, int Y)>();
        for (var i = 0; i < loop.Count; i++)
        {
            var a = loop[(i - 1 + loop.Count) % loop.Count];
            var b = loop[i];
            var c = loop[(i + 1) % loop.Count];
            var cross = ((b.X - a.X) * (c.Y - b.Y)) - ((b.Y - a.Y) * (c.X - b.X));
            if (cross != 0)
            {
                result.Add(b);
            }
        }

        return result;
    }
}

/// <summary>Texts for the plan legend (brief section 8.3).</summary>
public static class PlanLegend
{
    public static string Header(RunResult run) =>
        $"{Disclaimer.Text}\n" +
        $"Point DA (share of the {run.HourCount} brightest hours ≥ {run.IlluminanceThreshold:0} lux)\n" +
        $"Preset: {run.Preset} · Weather file: {run.WeatherFile} · {run.Started:yyyy-MM-dd} · Engine: {run.Engine}";

    public static string BandLabel(HeatmapBand band) => $"{band.FromPercent}–{band.ToPercent} %";
}

/// <summary>Change of a Space's result since the previous run, e.g. "Uncertain → Passed".</summary>
public static class ResultChange
{
    public static string Describe(string? previousCategory, int? previousSda, string? category, int? sda)
    {
        if (string.IsNullOrEmpty(previousCategory) && previousSda is null)
        {
            return string.IsNullOrEmpty(category) ? "" : "new";
        }

        if (!string.Equals(previousCategory, category, StringComparison.Ordinal))
        {
            return $"{(string.IsNullOrEmpty(previousCategory) ? "–" : previousCategory)} → {(string.IsNullOrEmpty(category) ? "–" : category)}";
        }

        return previousSda is { } p && sda is { } s && p != s ? $"{s - p:+0;-0} points" : "";
    }
}
