using System.Numerics;
using QuickDaylight.Core.Geometry;

namespace QuickDaylight.Core.Analysis;

/// <summary>A horizontal face projected into the host model's XY coordinates.</summary>
public sealed class HorizontalFloorFace(double elevation, Polygon2 outline)
{
    public double Elevation { get; } = elevation;

    private (double MinX, double MinY, double MaxX, double MaxY) Bounds { get; } = outline.Bounds;

    public static HorizontalFloorFace? From(IReadOnlyList<Vector3> vertices)
    {
        if (vertices.Count < 3 || vertices.Max(v => v.Z) - vertices.Min(v => v.Z) > 0.005)
        {
            return null;
        }

        var polygon = new Polygon2(vertices.Select(v => new Point2(v.X, v.Y)).ToList());
        return polygon.Area > 1e-6 ? new HorizontalFloorFace(vertices.Average(v => (double)v.Z), polygon) : null;
    }

    internal bool Overlaps((double MinX, double MinY, double MaxX, double MaxY) b) =>
        Bounds.MinX < b.MaxX && Bounds.MaxX > b.MinX && Bounds.MinY < b.MaxY && Bounds.MaxY > b.MinY;

    internal bool Covers(Point2 point) => point.X >= Bounds.MinX && point.X <= Bounds.MaxX
        && point.Y >= Bounds.MinY && point.Y <= Bounds.MaxY && outline.Contains(point);
}

public enum SensorFloorSource
{
    VerifiedBoundedFloor,
    PhysicalFloorFallback,
    UnverifiedBoundedFloor,
    SpaceBaseFallback,
}

public readonly record struct SensorFloorResolution(
    double Elevation, double? BoundedElevation, double? PhysicalElevation, SensorFloorSource Source);

/// <summary>Finds one floor elevation that covers the analysis grid.</summary>
public static class SensorFloorResolver
{
    private const double Agreement = 0.02;
    private const double RequiredCoverage = 0.90;
    private const double MaxHeightAbove = 0.75;
    private const double MaxHeightBelow = 0.60;

    public static SensorFloorResolution Resolve(Polygon2 footprint, double spaceBase,
        IReadOnlyList<HorizontalFloorFace> bounded, IReadOnlyList<HorizontalFloorFace> physical)
    {
        var bounds = footprint.Bounds;
        // Start at the documentation grid spacing and cap sampling cost for large rooms.
        var spacing = Math.Max(0.25, Math.Sqrt((bounds.MaxX - bounds.MinX) * (bounds.MaxY - bounds.MinY) / 1600));
        var grid = SensorGrid.Create(footprint, spaceBase, 0, spacing);
        if (grid.Points.Count == 0)
        {
            grid = SensorGrid.Create(footprint, spaceBase, 0, 0.25, 0);
        }

        var probes = grid.Points.Select(point => new Point2(point.X, point.Y)).ToList();
        var boundedZ = DominantElevation(probes, bounded.Where(face => face.Overlaps(bounds)));
        var reference = boundedZ ?? spaceBase;
        var physicalZ = DominantElevation(probes, physical.Where(face =>
            face.Elevation >= reference - MaxHeightBelow && face.Elevation <= reference + MaxHeightAbove && face.Overlaps(bounds)));

        if (boundedZ is { } bound && physicalZ is { } floor && Math.Abs(bound - floor) <= Agreement)
        {
            return new SensorFloorResolution(bound, bound, floor, SensorFloorSource.VerifiedBoundedFloor);
        }

        if (physicalZ is { } physicalFloor)
        {
            return new SensorFloorResolution(physicalFloor, boundedZ, physicalFloor, SensorFloorSource.PhysicalFloorFallback);
        }

        if (boundedZ is { } boundedFloor)
        {
            return new SensorFloorResolution(boundedFloor, boundedFloor, null, SensorFloorSource.UnverifiedBoundedFloor);
        }

        return new SensorFloorResolution(spaceBase, null, null, SensorFloorSource.SpaceBaseFallback);
    }

    private static double? DominantElevation(IReadOnlyList<Point2> probes, IEnumerable<HorizontalFloorFace> faces)
    {
        // A top finish over a structural slab is the local floor, so take the highest candidate at each point.
        var ordered = faces.OrderByDescending(face => face.Elevation).ToList();
        var elevations = probes.Select(point => ordered.Find(face => face.Covers(point)))
            .OfType<HorizontalFloorFace>().Select(face => face.Elevation).Order().ToList();
        if (elevations.Count == 0)
        {
            return null;
        }

        var median = elevations[elevations.Count / 2];
        return elevations.Count(z => Math.Abs(z - median) <= Agreement) >= probes.Count * RequiredCoverage ? median : null;
    }
}
