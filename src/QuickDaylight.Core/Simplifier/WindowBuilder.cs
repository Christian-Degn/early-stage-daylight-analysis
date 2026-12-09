using System.Collections.Frozen;
using System.Numerics;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Materials;

namespace QuickDaylight.Core.Simplifier;

/// <summary>A plane with orthonormal axes: U along the plane (horizontal where possible), V up the plane, N the normal.</summary>
public readonly record struct PlaneFrame(Vector3 Origin, Vector3 U, Vector3 V, Vector3 N)
{
    /// <summary>Frame through <paramref name="origin"/> with the given normal; U horizontal unless the plane is horizontal.</summary>
    public static PlaneFrame FromNormal(Vector3 origin, Vector3 normal)
    {
        var n = Vector3.Normalize(normal);
        var u = Vector3.Cross(Vector3.UnitZ, n);
        u = u.LengthSquared() < 1e-6 ? Vector3.UnitX : Vector3.Normalize(u);
        var v = Vector3.Normalize(Vector3.Cross(n, u));
        return new PlaneFrame(origin, u, v, n);
    }

    public (double U, double V, double W) ToLocal(Vector3 p)
    {
        var d = p - Origin;
        return (Vector3.Dot(d, U), Vector3.Dot(d, V), Vector3.Dot(d, N));
    }

    public Vector3 ToWorld(double u, double v, double w) =>
        Origin + (U * (float)u) + (V * (float)v) + (N * (float)w);
}

/// <summary>A planar glass face of a window, door or curtain panel, as read from the family geometry.</summary>
public sealed record GlassFace(IReadOnlyList<Vector3> Outline, double Area, Vector3 Normal);

/// <summary>Result of simplifying one glazing element.</summary>
public sealed record SimplifiedWindow(List<Surface> Surfaces, double GlassArea, double OpeningArea, bool UsedFrameFactor, bool NotRectangular)
{
    public IReadOnlyDictionary<string, int> ForcedPanelOfSurface { get; init; } = FrozenDictionary<string, int>.Empty;
}

/// <summary>
/// Parametric window replacement (brief section 5): the family geometry is replaced by glass pane(s) in the glass
/// plane plus a frame filling the rest of the opening. Reveals come from the host wall's own cut geometry.
/// </summary>
public static class WindowBuilder
{
    public const double DefaultFrameFactor = 0.8;

    /// <summary>Faces closer than this (metres) along the normal count as the same pane (e.g. both sides of the glass).</summary>
    private const double SamePaneDistance = 0.10;

    /// <param name="name">Prefix for surface names.</param>
    /// <param name="glassFaces">Glass faces of the element; may be empty (frame factor fallback).</param>
    /// <param name="outlinePoints">Points of the whole element geometry; their extent in the glass plane is the opening.</param>
    /// <param name="fallbackFrame">Plane used when there are no glass faces (e.g. the wall plane through the insertion point).</param>
    public static SimplifiedWindow Build(
        string name,
        IReadOnlyList<GlassFace> glassFaces,
        IReadOnlyList<Vector3> outlinePoints,
        PlaneFrame fallbackFrame,
        string glassMaterial = Br18.DefaultGlass,
        double frameFactor = DefaultFrameFactor,
        IReadOnlyList<GlassFace>? forcedPanels = null)
    {
        var vertical = glassFaces.Where(f => f.Area > 1e-4).ToList();
        PlaneFrame frame;
        var panes = new List<Rect>();
        var notRectangular = false;
        double planeOffset;

        if (vertical.Count == 0)
        {
            frame = fallbackFrame;
            planeOffset = 0;
        }
        else
        {
            // The largest glass face sets the plane; faces roughly parallel to it are panes.
            var main = vertical.MaxBy(f => f.Area)!;
            frame = PlaneFrame.FromNormal(Centroid(main.Outline), main.Normal);
            var parallel = vertical.Where(f => Math.Abs(Vector3.Dot(Vector3.Normalize(f.Normal), frame.N)) > 0.95).ToList();

            // Keep the faces on one side (the first pane cluster nearest the main face) so a double-sided pane counts once.
            var offsets = parallel.Select(f => (Face: f, W: f.Outline.Average(p => frame.ToLocal(p).W))).ToList();
            planeOffset = 0;
            foreach (var (face, w) in offsets)
            {
                var rect = Bounds(face.Outline.Select(p => frame.ToLocal(p)));
                if (face.Area < 0.9 * rect.Area)
                {
                    notRectangular = true;
                }

                panes.Add(rect);
            }

            planeOffset = offsets.Where(o => Math.Abs(o.W) <= SamePaneDistance).Average(o => o.W);
            panes = Normalize(panes);
        }

        var points = outlinePoints.Count > 0 ? outlinePoints : glassFaces.SelectMany(f => f.Outline).ToList();
        var opening = points.Count > 0 ? Bounds(points.Select(p => frame.ToLocal(p))) : default;
        var usedFrameFactor = false;

        if (panes.Count == 0 && forcedPanels is not { Count: > 0 })
        {
            if (opening.Area <= 0)
            {
                return new SimplifiedWindow([], 0, 0, true, false);
            }

            var border = Jobs.ShoeboxBuilder.FrameBorder(opening.Width, opening.Height, frameFactor);
            panes = [new Rect(opening.U0 + border, opening.V0 + border, opening.U1 - border, opening.V1 - border)];
            usedFrameFactor = true;
        }

        // The opening must cover the glass.
        opening = Union([opening, .. panes]);

        var surfaces = new List<Surface>();
        var forcedPieces = new List<Rect>();
        Dictionary<string, int>? panelOfSurface = null;
        if (forcedPanels is { Count: > 0 })
        {
            panelOfSurface = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var panel = 0; panel < forcedPanels.Count; panel++)
            {
                var rect = Bounds(forcedPanels[panel].Outline.Select(p => frame.ToLocal(p)));
                foreach (var piece in RectOps.Subtract(rect, forcedPieces).Where(r => r.Area > 1e-6).ToList())
                {
                    var surfaceName = $"{name}_panel_{panel}_{forcedPieces.Count}";
                    surfaces.Add(Quad(surfaceName, glassMaterial, frame, piece, planeOffset));
                    panelOfSurface.Add(surfaceName, panel);
                    forcedPieces.Add(piece);
                }
            }

            panes = panes.SelectMany(pane => RectOps.Subtract(pane, forcedPieces)).Where(r => r.Area > 1e-6).ToList();
        }

        var i = 0;
        foreach (var pane in panes)
        {
            surfaces.Add(Quad($"{name}_glass_{i++}", glassMaterial, frame, pane, planeOffset));
        }

        i = 0;
        foreach (var r in RectOps.Subtract(opening, forcedPieces.Count == 0 ? panes : [.. panes, .. forcedPieces]))
        {
            if (r.Area > 1e-6)
            {
                surfaces.Add(Quad($"{name}_frame_{i++}", Br18.WindowFrame, frame, r, planeOffset));
            }
        }

        return new SimplifiedWindow(surfaces, panes.Sum(p => p.Area) + forcedPieces.Sum(p => p.Area),
            opening.Area, usedFrameFactor, notRectangular)
        {
            ForcedPanelOfSurface = panelOfSurface ?? (IReadOnlyDictionary<string, int>)FrozenDictionary<string, int>.Empty,
        };
    }

    /// <summary>A closed panel (opaque door) filling the element's extent in the given plane.</summary>
    public static List<Surface> OpaquePanel(string name, IReadOnlyList<Vector3> outlinePoints, PlaneFrame frame, string material)
    {
        if (outlinePoints.Count == 0)
        {
            return [];
        }

        var rect = Bounds(outlinePoints.Select(p => frame.ToLocal(p)));
        return rect.Area <= 1e-6 ? [] : [Quad(name, material, frame, rect, 0)];
    }

    /// <summary>Merges duplicate and overlapping pane rectangles so the result is non-overlapping.</summary>
    public static List<Rect> Normalize(List<Rect> rects)
    {
        var list = rects.Where(r => r.Area > 1e-6).ToList();
        bool merged;
        do
        {
            merged = false;
            for (var a = 0; a < list.Count && !merged; a++)
            {
                for (var b = a + 1; b < list.Count && !merged; b++)
                {
                    if (Overlap(list[a], list[b]))
                    {
                        list[a] = Union([list[a], list[b]]);
                        list.RemoveAt(b);
                        merged = true;
                    }
                }
            }
        }
        while (merged);

        return list;
    }

    private static bool Overlap(Rect a, Rect b) =>
        Math.Min(a.U1, b.U1) - Math.Max(a.U0, b.U0) > 1e-3 && Math.Min(a.V1, b.V1) - Math.Max(a.V0, b.V0) > 1e-3;

    private static Rect Union(IEnumerable<Rect> rects)
    {
        var list = rects.Where(r => r.Area > 0).ToList();
        return list.Count == 0
            ? default
            : new Rect(list.Min(r => r.U0), list.Min(r => r.V0), list.Max(r => r.U1), list.Max(r => r.V1));
    }

    private static Rect Bounds(IEnumerable<(double U, double V, double W)> pts)
    {
        var list = pts.ToList();
        return new Rect(list.Min(p => p.U), list.Min(p => p.V), list.Max(p => p.U), list.Max(p => p.V));
    }

    private static Vector3 Centroid(IReadOnlyList<Vector3> pts) =>
        pts.Aggregate(Vector3.Zero, (s, p) => s + p) / pts.Count;

    private static Surface Quad(string name, string material, PlaneFrame f, Rect r, double w) =>
        new(name, material,
        [
            f.ToWorld(r.U0, r.V0, w),
            f.ToWorld(r.U1, r.V0, w),
            f.ToWorld(r.U1, r.V1, w),
            f.ToWorld(r.U0, r.V1, w),
        ]);
}
