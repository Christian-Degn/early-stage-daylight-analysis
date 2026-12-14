using System.Numerics;
using QuickDaylight.Core.Geometry;

namespace QuickDaylight.Core.Model;

/// <summary>An analysis zone in 3D: floor outline extruded from <see cref="FloorZ"/> to <see cref="TopZ"/> (metres).</summary>
public sealed record Zone(string Id, Polygon2 Floor, double FloorZ, double TopZ);

/// <summary>Where a glazing element sits relative to the zones.</summary>
public enum GlazingSide
{
    /// <summary>A zone on one side and nothing on the other: exterior glazing for that zone.</summary>
    Exterior,

    /// <summary>Zones (or rooms) on both sides.</summary>
    Interior,

    /// <summary>Both probes are inside the same zone.</summary>
    WithinZone,

    /// <summary>No analysis zone on either side.</summary>
    NoZone,
}

/// <summary>
/// Finds the zone (Space) containing a point, using the floor outline in plan and the vertical extent.
/// Used to assign windows to Spaces without relying on the linked model's rooms.
/// </summary>
public sealed class ZoneLocator
{
    private readonly List<(Zone Zone, (double MinX, double MinY, double MaxX, double MaxY) Box, double Area)> _zones;

    public ZoneLocator(IEnumerable<Zone> zones) =>
        _zones = zones.Select(z => (z, z.Floor.Bounds, z.Floor.Area)).OrderBy(z => z.Area).ToList();

    /// <summary>The smallest zone containing the point, or null.</summary>
    public Zone? Find(Vector3 p)
    {
        foreach (var (zone, box, _) in _zones)
        {
            if (p.Z >= zone.FloorZ - 0.05 && p.Z <= zone.TopZ
                && p.X >= box.MinX && p.X <= box.MaxX && p.Y >= box.MinY && p.Y <= box.MaxY
                && zone.Floor.Contains(new Point2(p.X, p.Y)))
            {
                return zone;
            }
        }

        return null;
    }

    /// <summary>Distances (metres) at which points are tested on each side of the glass.</summary>
    public static readonly float[] ProbeDistances = [0.5f, 1.0f];

    /// <summary>
    /// Classifies a glazing element by probing both sides of its glass plane.
    /// <paramref name="linkedRoomAt"/> finds rooms outside the known analysis zones.
    /// </summary>
    public (GlazingSide Side, Zone? Zone) Classify(Vector3 centre, Vector3 normal, Func<Vector3, long?>? linkedRoomAt = null)
    {
        var n = Vector3.Normalize(normal);
        Zone? a = null, b = null;
        long? aRoom = null, bRoom = null;
        foreach (var d in ProbeDistances)
        {
            var pa = centre + (n * d);
            var pb = centre - (n * d);
            a ??= Find(pa);
            b ??= Find(pb);
            aRoom ??= a is null ? linkedRoomAt?.Invoke(pa) : null;
            bRoom ??= b is null ? linkedRoomAt?.Invoke(pb) : null;
        }

        return (a, b) switch
        {
            ({ } z, null) when bRoom is null => (GlazingSide.Exterior, z),
            (null, { } z) when aRoom is null => (GlazingSide.Exterior, z),
            ({ } first, { } second) when first.Id == second.Id => (GlazingSide.WithinZone, null),
            (null, null) when aRoom is not null && bRoom is not null =>
                (aRoom == bRoom ? GlazingSide.WithinZone : GlazingSide.Interior, null),
            (null, null) => (GlazingSide.NoZone, null),
            _ => (GlazingSide.Interior, null),
        };
    }

    /// <summary>
    /// Top of a zone: the next level above its floor, but at least the zone's own height.
    /// With no level above, floor + max(own height, <paramref name="minTopHeight"/>).
    /// </summary>
    public static double TopOf(double floorZ, double ownHeight, IEnumerable<double> levelElevations, double minTopHeight = 4.0)
    {
        var above = levelElevations.Where(z => z > floorZ + 0.5).DefaultIfEmpty(double.NaN).Min();
        var own = floorZ + Math.Max(ownHeight, 0);
        return double.IsNaN(above) ? Math.Max(own, floorZ + minTopHeight) : Math.Max(above, own);
    }
}
