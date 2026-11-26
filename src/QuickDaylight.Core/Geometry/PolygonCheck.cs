using System.Numerics;

namespace QuickDaylight.Core.Geometry;

/// <summary>
/// Checks a planar 3D polygon before it is written to the scene as one Radiance polygon. A polygon with repeated
/// vertices, crossing edges or no area is rejected so the caller can fall back to a triangulation.
/// </summary>
public static class PolygonCheck
{
    public static bool IsValid(IReadOnlyList<Vector3> polygon, float tolerance = 1e-4f)
    {
        var n = polygon.Count;
        if (n < 3)
        {
            return false;
        }

        // Repeated vertices (anywhere, not only neighbours).
        var tol2 = tolerance * tolerance;
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                if (Vector3.DistanceSquared(polygon[i], polygon[j]) <= tol2)
                {
                    return false;
                }
            }
        }

        var normal = Normal(polygon);
        if (normal.Length() < 1e-6f)
        {
            return false; // no area
        }

        // Crossing edges, in the plane most perpendicular to the normal.
        var ax = Math.Abs(normal.X);
        var ay = Math.Abs(normal.Y);
        var az = Math.Abs(normal.Z);
        Func<Vector3, (double X, double Y)> project = az >= ax && az >= ay ? v => (v.X, v.Y) : ax >= ay ? v => (v.Y, v.Z) : v => (v.Z, v.X);
        var p = polygon.Select(project).ToArray();
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1)
                {
                    continue; // neighbours through the closing edge
                }

                if (Cross(p[i], p[(i + 1) % n], p[j], p[(j + 1) % n]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Newell normal; its length is twice the polygon area.</summary>
    public static Vector3 Normal(IReadOnlyList<Vector3> polygon)
    {
        var normal = Vector3.Zero;
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            normal += new Vector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
        }

        return normal;
    }

    private static bool Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        static double Side((double X, double Y) o, (double X, double Y) p, (double X, double Y) q) =>
            ((p.X - o.X) * (q.Y - o.Y)) - ((p.Y - o.Y) * (q.X - o.X));
        var d1 = Side(a, b, c);
        var d2 = Side(a, b, d);
        var d3 = Side(c, d, a);
        var d4 = Side(c, d, b);
        return d1 * d2 < -1e-12 && d3 * d4 < -1e-12;
    }
}
