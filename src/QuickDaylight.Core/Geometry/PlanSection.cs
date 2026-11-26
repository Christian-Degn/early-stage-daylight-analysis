using System.Numerics;

namespace QuickDaylight.Core.Geometry;

/// <summary>
/// A horizontal section through the analysis model, as in a floor plan: each planar surface cut by the plane
/// z = <c>height</c> gives line segments in plan. Used to draw the building around the analysed rooms.
/// </summary>
public static class PlanSection
{
    /// <summary>Default cut height above the floor (as a plan view's cut plane, below window heads).</summary>
    public const double DefaultCutHeight = 1.0;

    /// <summary>Segments where the plane z = <paramref name="z"/> cuts the polygon. Horizontal polygons give none.</summary>
    public static List<(Point2 A, Point2 B)> Cut(IReadOnlyList<Vector3> polygon, double z)
    {
        var result = new List<(Point2, Point2)>();
        var n = polygon.Count;
        if (n < 3)
        {
            return result;
        }

        // Crossings of the edges with the plane; an edge counts when its ends lie on different sides
        // (half-open: a vertex exactly on the plane counts as above), so a vertex on the plane is counted once.
        var hits = new List<Point2>();
        for (var i = 0; i < n; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % n];
            if ((a.Z >= z) == (b.Z >= z))
            {
                continue;
            }

            var t = (z - a.Z) / (b.Z - a.Z);
            hits.Add(new Point2(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t)));
        }

        if (hits.Count < 2)
        {
            return result;
        }

        // Order the crossings along the cut line and pair them (inside/outside alternate for a simple polygon).
        var dir = new Point2(hits[^1].X - hits[0].X, hits[^1].Y - hits[0].Y);
        if (Math.Abs(dir.X) + Math.Abs(dir.Y) < 1e-12)
        {
            return result;
        }

        hits.Sort((p, q) => ((p.X * dir.X) + (p.Y * dir.Y)).CompareTo((q.X * dir.X) + (q.Y * dir.Y)));
        for (var i = 0; i + 1 < hits.Count; i += 2)
        {
            var (p, q) = (hits[i], hits[i + 1]);
            if (Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y) > 1e-6)
            {
                result.Add((p, q));
            }
        }

        return result;
    }

    /// <summary>All segments of the given surfaces at height <paramref name="z"/>.</summary>
    public static List<(Point2 A, Point2 B)> CutAll(IEnumerable<IReadOnlyList<Vector3>> polygons, double z) =>
        polygons.SelectMany(p => Cut(p, z)).ToList();
}
