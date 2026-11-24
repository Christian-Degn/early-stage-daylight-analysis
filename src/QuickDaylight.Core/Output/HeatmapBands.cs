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

/// <summary>Heatmap bands for point DA (brief section 8.3): 10 bands of 10 %, blue → yellow → red.</summary>
public static class HeatmapBands
{
    // Provisional colours until the current legend's colours are supplied.
    private static readonly Rgb[] Colors =
    [
        new(0, 40, 200),
        new(0, 100, 255),
        new(0, 170, 255),
        new(90, 210, 200),
        new(180, 230, 120),
        new(255, 240, 0),
        new(255, 190, 0),
        new(255, 130, 0),
        new(240, 60, 0),
        new(200, 0, 0),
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
