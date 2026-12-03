using System.Numerics;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Materials;

namespace QuickDaylight.Core.Geometry;

public readonly record struct PreviewBounds(Vector3 Min, Vector3 Max)
{
    public Vector3 Center => (Min + Max) / 2;

    public double Radius => (Max - Min).Length() / 2;

    public static PreviewBounds? From(IEnumerable<Vector3> points)
    {
        using var e = points.GetEnumerator();
        if (!e.MoveNext())
        {
            return null;
        }

        var min = e.Current;
        var max = min;
        while (e.MoveNext())
        {
            min = Vector3.Min(min, e.Current);
            max = Vector3.Max(max, e.Current);
        }

        return new(min, max);
    }
}

public static class PreviewFraming
{
    public static (PreviewBounds Building, PreviewBounds Scene) GetBounds(
        IReadOnlyList<SurfaceDefinition> surfaces, IReadOnlyList<SurfaceSource> sources)
    {
        var scene = PreviewBounds.From(surfaces.SelectMany(Vertices)) ?? new PreviewBounds(Vector3.Zero, Vector3.One);
        var building = PreviewBounds.From(surfaces.Where((_, index) => sources[index].ContextLinkId is null)
            .SelectMany(Vertices)) ?? scene;
        return (building, scene);
    }

    /// <summary>Fits a bounding sphere within the narrower of the horizontal and vertical view angles.</summary>
    public static double DistanceToFit(PreviewBounds bounds, double horizontalFieldOfView, double width, double height)
    {
        var halfHorizontal = horizontalFieldOfView * Math.PI / 360;
        var halfVertical = Math.Atan(Math.Tan(halfHorizontal) * height / width);
        return Math.Max(1, bounds.Radius * 1.12 / Math.Sin(Math.Min(halfHorizontal, halfVertical)));
    }

    private static IEnumerable<Vector3> Vertices(SurfaceDefinition surface) =>
        surface.Vertices.Select(p => new Vector3((float)p[0], (float)p[1], (float)p[2]));
}
