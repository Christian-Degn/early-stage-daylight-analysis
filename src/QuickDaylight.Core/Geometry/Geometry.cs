using System.Numerics;

namespace QuickDaylight.Core.Geometry;

/// <summary>A planar polygon in the analysis model (metres, Z up, +Y = project north).</summary>
public sealed record Surface(string Name, string MaterialId, IReadOnlyList<Vector3> Vertices);

/// <summary>A 2D point in plan (metres).</summary>
public readonly record struct Point2(double X, double Y);

/// <summary>A simple (non-self-intersecting) polygon in plan.</summary>
public sealed class Polygon2
{
    public Polygon2(IReadOnlyList<Point2> vertices)
    {
        if (vertices.Count < 3)
        {
            throw new ArgumentException("A polygon needs at least 3 vertices.", nameof(vertices));
        }

        Vertices = vertices;
    }

    public IReadOnlyList<Point2> Vertices { get; }

    public double Area
    {
        get
        {
            double a = 0;
            for (int i = 0, j = Vertices.Count - 1; i < Vertices.Count; j = i++)
            {
                a += (Vertices[j].X * Vertices[i].Y) - (Vertices[i].X * Vertices[j].Y);
            }

            return Math.Abs(a) / 2;
        }
    }

    public (double MinX, double MinY, double MaxX, double MaxY) Bounds =>
        (Vertices.Min(v => v.X), Vertices.Min(v => v.Y), Vertices.Max(v => v.X), Vertices.Max(v => v.Y));

    /// <summary>Even-odd point-in-polygon test.</summary>
    public bool Contains(Point2 p)
    {
        var inside = false;
        for (int i = 0, j = Vertices.Count - 1; i < Vertices.Count; j = i++)
        {
            var a = Vertices[i];
            var b = Vertices[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < ((b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y)) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>Shortest distance from <paramref name="p"/> to the polygon boundary.</summary>
    public double DistanceToBoundary(Point2 p)
    {
        var min = double.MaxValue;
        for (int i = 0, j = Vertices.Count - 1; i < Vertices.Count; j = i++)
        {
            min = Math.Min(min, DistanceToSegment(p, Vertices[j], Vertices[i]));
        }

        return min;
    }

    private static double DistanceToSegment(Point2 p, Point2 a, Point2 b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var len2 = (dx * dx) + (dy * dy);
        var t = len2 == 0 ? 0 : Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / len2, 0, 1);
        double cx = a.X + (t * dx) - p.X, cy = a.Y + (t * dy) - p.Y;
        return Math.Sqrt((cx * cx) + (cy * cy));
    }
}

/// <summary>An axis-aligned rectangle in a wall's local (u, v) coordinates.</summary>
public readonly record struct Rect(double U0, double V0, double U1, double V1)
{
    public double Width => U1 - U0;

    public double Height => V1 - V0;

    public double Area => Width * Height;
}

public static class RectOps
{
    /// <summary>
    /// Splits <paramref name="outer"/> into rectangles that cover it except for the given non-overlapping
    /// <paramref name="holes"/>. Used to cut window openings out of a wall face.
    /// </summary>
    public static List<Rect> Subtract(Rect outer, IReadOnlyList<Rect> holes)
    {
        var us = new SortedSet<double> { outer.U0, outer.U1 };
        foreach (var h in holes)
        {
            us.Add(Math.Clamp(h.U0, outer.U0, outer.U1));
            us.Add(Math.Clamp(h.U1, outer.U0, outer.U1));
        }

        var result = new List<Rect>();
        var uList = us.ToList();
        for (var i = 0; i < uList.Count - 1; i++)
        {
            double u0 = uList[i], u1 = uList[i + 1];
            if (u1 - u0 < 1e-9)
            {
                continue;
            }

            var inSlab = holes.Where(h => h.U0 <= u0 + 1e-9 && h.U1 >= u1 - 1e-9).OrderBy(h => h.V0).ToList();
            var v = outer.V0;
            foreach (var h in inSlab)
            {
                var hv0 = Math.Clamp(h.V0, outer.V0, outer.V1);
                if (hv0 - v > 1e-9)
                {
                    result.Add(new Rect(u0, v, u1, hv0));
                }

                v = Math.Max(v, Math.Clamp(h.V1, outer.V0, outer.V1));
            }

            if (outer.V1 - v > 1e-9)
            {
                result.Add(new Rect(u0, v, u1, outer.V1));
            }
        }

        return result;
    }
}
