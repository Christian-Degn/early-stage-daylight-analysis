namespace QuickDaylight.Core.Output;

/// <summary>An sRGB colour.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public override string ToString() => $"{R},{G},{B}";
}

/// <summary>One heatmap colour band of point-DA, lower bound inclusive.</summary>
public sealed record HeatmapBand(int Index, int FromPercent, int ToPercent, Rgb Color)
{
    /// <summary>Filled region type name, e.g. <c>DA_00-10</c>, <c>DA_90-100</c>.</summary>
    public string TypeName => $"DA_{FromPercent:00}-{ToPercent:00}";
}

/// <summary>Heatmap bands for point DA: 10 bands of 10 %, from dark purple to pale yellow.</summary>
public static class HeatmapBands
{
    // Sample Matplotlib's Magma at the midpoint of each DA band.
    private static readonly Rgb[] Colors =
    [
        new(6, 5, 26),
        new(37, 18, 85),
        new(81, 18, 124),
        new(120, 34, 129),
        new(161, 48, 126),
        new(202, 62, 114),
        new(237, 90, 95),
        new(252, 137, 97),
        new(254, 183, 126),
        new(253, 231, 169),
    ];

    public static IReadOnlyList<HeatmapBand> All { get; } =
        Colors.Select((c, i) => new HeatmapBand(i, i * 10, i * 10 + 10, c)).ToArray();

    /// <summary>Band for a point DA given as a fraction (0..1). 1.0 falls in the top band.</summary>
    public static HeatmapBand ForDaylightAutonomy(double da)
    {
        var index = (int)Math.Floor(Math.Clamp(da, 0, 1) * 10 + 1e-9);
        return All[Math.Min(index, All.Count - 1)];
    }
}
