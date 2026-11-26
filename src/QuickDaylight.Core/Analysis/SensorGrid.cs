using QuickDaylight.Core.Geometry;

namespace QuickDaylight.Core.Analysis;

/// <summary>A sensor point facing up. <see cref="Column"/>/<see cref="Row"/> index the grid cell (for heatmaps).</summary>
public readonly record struct SensorPoint(double X, double Y, double Z, int Column, int Row);

/// <summary>
/// The grid's own frame: world coordinates rotated by −<see cref="AngleDegrees"/> about the world origin, so the grid
/// lines follow the Space's main wall direction.
/// </summary>
public readonly record struct GridFrame(double AngleDegrees)
{
    private double Cos => Math.Cos(AngleDegrees * Math.PI / 180);

    private double Sin => Math.Sin(AngleDegrees * Math.PI / 180);

    public Point2 ToLocal(Point2 p) => new((p.X * Cos) + (p.Y * Sin), (-p.X * Sin) + (p.Y * Cos));

    public Point2 ToWorld(Point2 p) => new((p.X * Cos) - (p.Y * Sin), (p.X * Sin) + (p.Y * Cos));

    public Point2 ToWorld(double x, double y) => ToWorld(new Point2(x, y));
}

/// <summary>Sensor grid for one analysis zone.</summary>
/// <param name="Spacing">Grid spacing in metres (cell size).</param>
/// <param name="OriginX">X of the grid's cell (0, 0) lower-left corner, in the grid frame.</param>
/// <param name="OriginY">Y of the grid's cell (0, 0) lower-left corner, in the grid frame.</param>
/// <param name="AngleDegrees">Rotation of the grid frame (counter-clockwise from world X).</param>
public sealed record SensorGrid(IReadOnlyList<SensorPoint> Points, double Spacing, double OriginX, double OriginY, double AngleDegrees = 0)
{
    /// <summary>Default distance from the room boundary inside which no sensors are placed.</summary>
    public const double DefaultEdgeOffset = 0.5;

    /// <summary>
    /// Creates a grid of cell-centred points over the floor polygon at <paramref name="floorZ"/> +
    /// <paramref name="height"/>. A point is kept only if it lies inside the polygon and at least
    /// <paramref name="edgeOffset"/> from every boundary edge. The grid is aligned to the polygon's main direction
    /// unless <paramref name="angleDegrees"/> is given.
    /// </summary>
    public static SensorGrid Create(Polygon2 floor, double floorZ, double height, double spacing, double edgeOffset = DefaultEdgeOffset, double? angleDegrees = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spacing);
        ArgumentOutOfRangeException.ThrowIfNegative(edgeOffset);

        var angle = angleDegrees ?? GridOrientation.Dominant(floor);
        var frame = new GridFrame(angle);
        var local = new Polygon2(floor.Vertices.Select(frame.ToLocal).ToList());

        var (minX, minY, maxX, maxY) = local.Bounds;
        var cols = (int)Math.Ceiling(((maxX - minX) / spacing) - 1e-9);
        var rows = (int)Math.Ceiling(((maxY - minY) / spacing) - 1e-9);
        var z = floorZ + height;

        var points = new List<SensorPoint>();
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var p = new Point2(minX + ((c + 0.5) * spacing), minY + ((r + 0.5) * spacing));
                if (local.Contains(p) && local.DistanceToBoundary(p) >= edgeOffset - 1e-9)
                {
                    var w = frame.ToWorld(p);
                    points.Add(new SensorPoint(w.X, w.Y, z, c, r));
                }
            }
        }

        return new SensorGrid(points, spacing, minX, minY, angle);
    }
}

/// <summary>Main wall direction of a floor outline, used to align the sensor grid.</summary>
public static class GridOrientation
{
    /// <summary>Angles closer than this to the project axes are snapped to 0 (degrees).</summary>
    public const double SnapDegrees = 0.5;

    /// <summary>
    /// Length-weighted dominant edge direction, folded into [0°, 90°) (a rectangle's two directions give the same
    /// grid). Returns 0 for outlines that already follow the project axes.
    /// </summary>
    public static double Dominant(Polygon2 floor)
    {
        var edges = new List<(double Angle, double Length)>();
        var v = floor.Vertices;
        for (int i = 0, j = v.Count - 1; i < v.Count; j = i++)
        {
            var dx = v[i].X - v[j].X;
            var dy = v[i].Y - v[j].Y;
            var length = Math.Sqrt((dx * dx) + (dy * dy));
            if (length > 1e-6)
            {
                edges.Add((Fold(Math.Atan2(dy, dx) * 180 / Math.PI), length));
            }
        }

        if (edges.Count == 0)
        {
            return 0;
        }

        // The direction with the most wall length within ±2°, refined as the length-weighted mean of those edges.
        double Weight(double a) => edges.Where(e => Distance(e.Angle, a) <= 2).Sum(e => e.Length);
        var best = edges.Select(e => e.Angle).MaxBy(Weight);
        var near = edges.Where(e => Distance(e.Angle, best) <= 2).ToList();
        var mean = best + (near.Sum(e => Signed(e.Angle - best) * e.Length) / near.Sum(e => e.Length));
        var angle = Fold(mean);
        return angle < SnapDegrees || angle > 90 - SnapDegrees ? 0 : Math.Round(angle, 3);
    }

    private static double Fold(double degrees) => ((degrees % 90) + 90) % 90;

    private static double Signed(double d) => ((((d + 45) % 90) + 90) % 90) - 45;

    private static double Distance(double a, double b) => Math.Abs(Signed(a - b));
}
