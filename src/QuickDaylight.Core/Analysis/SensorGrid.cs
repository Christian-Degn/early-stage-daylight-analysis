using QuickDaylight.Core.Geometry;

namespace QuickDaylight.Core.Analysis;

/// <summary>A sensor point facing up. <see cref="Column"/>/<see cref="Row"/> index the grid cell (for heatmaps).</summary>
public readonly record struct SensorPoint(double X, double Y, double Z, int Column, int Row);

/// <summary>Sensor grid for one analysis zone.</summary>
/// <param name="Spacing">Grid spacing in metres (cell size).</param>
/// <param name="OriginX">X of the grid's cell (0, 0) lower-left corner.</param>
/// <param name="OriginY">Y of the grid's cell (0, 0) lower-left corner.</param>
public sealed record SensorGrid(IReadOnlyList<SensorPoint> Points, double Spacing, double OriginX, double OriginY)
{
    /// <summary>Default distance from the room boundary inside which no sensors are placed.</summary>
    public const double DefaultEdgeOffset = 0.5;

    /// <summary>
    /// Creates a grid of cell-centred points over the floor polygon at <paramref name="floorZ"/> +
    /// <paramref name="height"/>. A point is kept only if it lies inside the polygon and at least
    /// <paramref name="edgeOffset"/> from every boundary edge.
    /// </summary>
    public static SensorGrid Create(Polygon2 floor, double floorZ, double height, double spacing, double edgeOffset = DefaultEdgeOffset)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spacing);
        ArgumentOutOfRangeException.ThrowIfNegative(edgeOffset);

        var (minX, minY, maxX, maxY) = floor.Bounds;
        var cols = (int)Math.Ceiling(((maxX - minX) / spacing) - 1e-9);
        var rows = (int)Math.Ceiling(((maxY - minY) / spacing) - 1e-9);
        var z = floorZ + height;

        var points = new List<SensorPoint>();
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var p = new Point2(minX + ((c + 0.5) * spacing), minY + ((r + 0.5) * spacing));
                if (floor.Contains(p) && floor.DistanceToBoundary(p) >= edgeOffset - 1e-9)
                {
                    points.Add(new SensorPoint(p.X, p.Y, z, c, r));
                }
            }
        }

        return new SensorGrid(points, spacing, minX, minY);
    }
}
