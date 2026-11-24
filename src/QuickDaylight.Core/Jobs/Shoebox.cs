using System.Numerics;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Materials;

namespace QuickDaylight.Core.Jobs;

/// <summary>
/// A rectangular test room. Interior: x ∈ [0, Width], y ∈ [0, Depth], z ∈ [0, Height].
/// The window wall is at y = 0 (facing -Y, i.e. south when the north angle is 0), with the wall extending to
/// y = -WallThickness. Set <see cref="WindowWidth"/> to 0 for a room without windows.
/// </summary>
public sealed record ShoeboxDefinition
{
    public double Width { get; init; } = 4.0;
    public double Depth { get; init; } = 6.0;
    public double Height { get; init; } = 2.6;
    public double WallThickness { get; init; } = 0.3;
    public double WindowWidth { get; init; } = 2.4;
    public double WindowHeight { get; init; } = 1.5;
    public double SillHeight { get; init; } = 0.9;

    /// <summary>Glass area / opening area. The rest of the opening is a frame border.</summary>
    public double FrameFactor { get; init; } = 0.8;

    /// <summary>Position of the glass plane in the wall, 0 = interior face, 1 = exterior face.</summary>
    public double GlassPosition { get; init; } = 0.5;

    public double GlassLt { get; init; } = Glass.Default.Lt;

    public SpaceUsage Usage { get; init; } = SpaceUsage.Bolig;
}

public static class ShoeboxBuilder
{
    public const string SpaceId = "shoebox";
    private const string GlassId = "shoebox_glass";

    public static (List<SurfaceDefinition> Surfaces, SpaceDefinition Space, List<MaterialDefinition> Materials) Build(ShoeboxDefinition b)
    {
        double w = b.Width, d = b.Depth, h = b.Height, t = b.WallThickness;
        var surfaces = new List<Surface>();

        // Floor, ceiling, side and back walls (interior faces).
        surfaces.Add(Quad("floor", Br18.Floor, new(0, 0, 0), new(0, (float)d, 0), new((float)w, (float)d, 0), new((float)w, 0, 0)));
        surfaces.Add(Quad("ceiling", Br18.Ceiling, new(0, 0, (float)h), new((float)w, 0, (float)h), new((float)w, (float)d, (float)h), new(0, (float)d, (float)h)));
        surfaces.Add(Quad("wall_west", Br18.InteriorWall, new(0, 0, 0), new(0, 0, (float)h), new(0, (float)d, (float)h), new(0, (float)d, 0)));
        surfaces.Add(Quad("wall_east", Br18.InteriorWall, new((float)w, 0, 0), new((float)w, (float)d, 0), new((float)w, (float)d, (float)h), new((float)w, 0, (float)h)));
        surfaces.Add(Quad("wall_north", Br18.InteriorWall, new(0, (float)d, 0), new(0, (float)d, (float)h), new((float)w, (float)d, (float)h), new((float)w, (float)d, 0)));

        // Window wall: interior face at y = 0 and exterior face at y = -t, both with the opening cut out.
        var hasWindow = b.WindowWidth > 0 && b.WindowHeight > 0;
        var u0 = (w - b.WindowWidth) / 2;
        var opening = new Rect(u0, b.SillHeight, u0 + b.WindowWidth, b.SillHeight + b.WindowHeight);
        var holes = hasWindow ? new[] { opening } : [];
        var wallRect = new Rect(0, 0, w, h);

        var i = 0;
        foreach (var r in RectOps.Subtract(wallRect, holes))
        {
            surfaces.Add(WallRect($"wall_south_in_{i}", Br18.InteriorWall, r, 0));
            surfaces.Add(WallRect($"wall_south_out_{i}", Br18.ExteriorWall, r, -t));
            i++;
        }

        if (hasWindow)
        {
            var yGlass = -t * b.GlassPosition;
            surfaces.AddRange(Reveals("reveal_in", Br18.InteriorWall, opening, 0, yGlass));
            surfaces.AddRange(Reveals("reveal_out", Br18.ExteriorWall, opening, yGlass, -t));

            // Glass pane centred in the opening with an even frame border so that glass area = FrameFactor × opening.
            var border = FrameBorder(opening.Width, opening.Height, b.FrameFactor);
            var pane = new Rect(opening.U0 + border, opening.V0 + border, opening.U1 - border, opening.V1 - border);
            surfaces.Add(WallRect("glass", GlassId, pane, yGlass));
            var f = 0;
            foreach (var r in RectOps.Subtract(opening, [pane]))
            {
                surfaces.Add(WallRect($"frame_{f++}", Br18.WindowFrame, r, yGlass));
            }
        }

        var space = new SpaceDefinition(
            SpaceId,
            "Shoebox",
            [[0, 0], [w, 0], [w, d], [0, d]],
            0,
            b.Usage);

        return (surfaces.Select(SurfaceDefinition.From).ToList(), space, [new GlassMaterial(GlassId, b.GlassLt)]);
    }

    /// <summary>Even border width so that (w − 2b)(h − 2b) = factor · w · h.</summary>
    public static double FrameBorder(double width, double height, double frameFactor)
    {
        if (frameFactor is <= 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(frameFactor), "Frame factor must be in (0, 1].");
        }

        var s = width + height;
        return (s - Math.Sqrt((s * s) - (4 * width * height * (1 - frameFactor)))) / 4;
    }

    private static Surface Quad(string name, string mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d) => new(name, mat, [a, b, c, d]);

    /// <summary>Rectangle in the plane y = <paramref name="y"/>, with u = x and v = z.</summary>
    private static Surface WallRect(string name, string mat, Rect r, double y)
    {
        float yy = (float)y, x0 = (float)r.U0, x1 = (float)r.U1, z0 = (float)r.V0, z1 = (float)r.V1;
        return Quad(name, mat, new(x0, yy, z0), new(x1, yy, z0), new(x1, yy, z1), new(x0, yy, z1));
    }

    /// <summary>The four reveal faces of an opening between wall planes y = <paramref name="ya"/> and y = <paramref name="yb"/>.</summary>
    private static IEnumerable<Surface> Reveals(string prefix, string mat, Rect o, double ya, double yb)
    {
        float a = (float)ya, b = (float)yb, x0 = (float)o.U0, x1 = (float)o.U1, z0 = (float)o.V0, z1 = (float)o.V1;
        yield return Quad($"{prefix}_sill", mat, new(x0, a, z0), new(x0, b, z0), new(x1, b, z0), new(x1, a, z0));
        yield return Quad($"{prefix}_head", mat, new(x0, a, z1), new(x1, a, z1), new(x1, b, z1), new(x0, b, z1));
        yield return Quad($"{prefix}_left", mat, new(x0, a, z0), new(x0, a, z1), new(x0, b, z1), new(x0, b, z0));
        yield return Quad($"{prefix}_right", mat, new(x1, a, z0), new(x1, b, z0), new(x1, b, z1), new(x1, a, z1));
    }
}
