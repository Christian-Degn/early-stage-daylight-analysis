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

public enum HeatmapPalette
{
    Magma,
    RdBu_r,
    Plasma,
    Inferno,
    RdYlBu_r,
}

/// <summary>Ten 10 % point-DA bands, sampled at the midpoint of each band from Matplotlib.</summary>
public static class HeatmapBands
{
    private static readonly Dictionary<HeatmapPalette, IReadOnlyList<HeatmapBand>> Palettes = new()
    {
        [HeatmapPalette.Magma] = Bands([
            new(6, 5, 26), new(37, 18, 85), new(81, 18, 124), new(120, 34, 129), new(161, 48, 126),
            new(202, 62, 114), new(237, 90, 95), new(252, 137, 97), new(254, 183, 126), new(253, 231, 169),
        ]),
        [HeatmapPalette.RdBu_r] = Bands([
            new(18, 73, 132), new(50, 124, 183), new(107, 172, 209), new(177, 213, 231), new(228, 238, 244),
            new(250, 233, 223), new(248, 191, 164), new(228, 128, 102), new(196, 59, 60), new(138, 11, 37),
        ]),
        [HeatmapPalette.Plasma] = Bands([
            new(42, 5, 147), new(86, 1, 164), new(126, 3, 168), new(161, 27, 155), new(191, 57, 132),
            new(214, 85, 109), new(234, 116, 87), new(248, 149, 64), new(254, 186, 44), new(247, 228, 37),
        ]),
        [HeatmapPalette.Inferno] = Bands([
            new(7, 5, 27), new(43, 11, 87), new(87, 16, 110), new(127, 30, 108), new(168, 46, 95),
            new(204, 66, 72), new(234, 99, 42), new(249, 142, 9), new(251, 190, 35), new(241, 239, 117),
        ]),
        [HeatmapPalette.RdYlBu_r] = Bands([
            new(58, 84, 164), new(92, 144, 194), new(144, 195, 221), new(197, 230, 240), new(240, 249, 219),
            new(255, 240, 168), new(253, 199, 120), new(248, 140, 81), new(229, 78, 53), new(189, 23, 38),
        ]),
    };

    public static IReadOnlyList<HeatmapBand> All { get; } = Palettes[HeatmapPalette.Magma];

    public static IReadOnlyList<HeatmapBand> ForPalette(HeatmapPalette palette) =>
        Palettes.GetValueOrDefault(palette) ?? Palettes[HeatmapPalette.Magma];

    /// <summary>Reads the saved palette name, including choices from the original palette selector.</summary>
    public static HeatmapPalette FromSavedPalette(string? name) => name switch
    {
        "Viridis" => HeatmapPalette.RdBu_r,
        "Cividis" => HeatmapPalette.RdYlBu_r,
        _ => Enum.TryParse<HeatmapPalette>(name, ignoreCase: true, out var palette) && Enum.IsDefined(palette)
            ? palette : HeatmapPalette.Magma,
    };

    private static IReadOnlyList<HeatmapBand> Bands(Rgb[] colors) =>
        Array.AsReadOnly(colors.Select((color, i) => new HeatmapBand(i, i * 10, i * 10 + 10, color)).ToArray());

    /// <summary>Band for a point DA given as a fraction (0..1). 1.0 falls in the top band.</summary>
    public static HeatmapBand ForDaylightAutonomy(double da)
    {
        var index = (int)Math.Floor(Math.Clamp(da, 0, 1) * 10 + 1e-9);
        return All[Math.Min(index, All.Count - 1)];
    }
}
