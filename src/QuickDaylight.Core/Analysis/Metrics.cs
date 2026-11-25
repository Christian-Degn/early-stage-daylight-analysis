using System.Numerics;

namespace QuickDaylight.Core.Analysis;

/// <summary>Usage of a Space; sets the sensor grid height.</summary>
public enum SpaceUsage
{
    /// <summary>Dwelling (default), grid height 0.50 m.</summary>
    Bolig,

    /// <summary>Workplace, grid height 0.85 m.</summary>
    Arbejdsrum,
}

public static class SpaceUsageExtensions
{
    public static double GridHeight(this SpaceUsage usage) => usage switch
    {
        SpaceUsage.Arbejdsrum => 0.85,
        _ => 0.50,
    };
}

/// <summary>sDA result category (brief section 8.2).</summary>
public enum DaylightCategory
{
    Underperforming,
    Uncertain,
    Passed,
}

/// <summary>Category thresholds on the integer sDA %. Lower bound inclusive.</summary>
public sealed record CategoryThresholds(int UncertainFrom = 40, int PassedFrom = 60)
{
    public static CategoryThresholds Default { get; } = new();

    public DaylightCategory Categorize(int sdaPercent) =>
        sdaPercent >= PassedFrom ? DaylightCategory.Passed
        : sdaPercent >= UncertainFrom ? DaylightCategory.Uncertain
        : DaylightCategory.Underperforming;
}

/// <summary>Climate-based daylight metrics (brief section 3.1).</summary>
public static class DaylightMetrics
{
    public const double DefaultIlluminanceThreshold = 300;
    public const double DefaultPointFraction = 0.5;

    /// <summary>DA per point: share of hours (0..1) with illuminance at or above the threshold.</summary>
    public static double[] DaylightAutonomy(IReadOnlyList<int> hoursAboveThreshold, int hourCount) =>
        hoursAboveThreshold.Select(n => (double)n / hourCount).ToArray();

    /// <summary>sDA as a fraction (0..1): share of points with DA at or above <paramref name="pointFraction"/>.</summary>
    public static double SpatialDaylightAutonomy(IReadOnlyList<double> da, double pointFraction = DefaultPointFraction) =>
        da.Count == 0 ? 0 : (double)da.Count(d => d >= pointFraction - 1e-12) / da.Count;

    /// <summary>
    /// sDA per space, where spaces with the same group are pooled: the zone's sDA is the share of passing points
    /// over all its spaces' points, and every space in the group gets that value.
    /// </summary>
    public static double[] ZoneSda(IReadOnlyList<(string? Group, IReadOnlyList<double> Da)> spaces, double pointFraction = DefaultPointFraction)
    {
        var pooled = spaces
            .Where(s => !string.IsNullOrWhiteSpace(s.Group))
            .GroupBy(s => s.Group!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => SpatialDaylightAutonomy(g.SelectMany(s => s.Da).ToList(), pointFraction), StringComparer.Ordinal);
        return spaces
            .Select(s => !string.IsNullOrWhiteSpace(s.Group) ? pooled[s.Group!] : SpatialDaylightAutonomy(s.Da, pointFraction))
            .ToArray();
    }

    /// <summary>sDA as an integer percentage, rounded half away from zero.</summary>
    public static int ToPercent(double fraction) => (int)Math.Round(fraction * 100, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Annual illuminance from daylight coefficients and a sky matrix, counted against a threshold.
/// </summary>
public static class AnnualIlluminance
{
    /// <summary>
    /// For each point, counts the hours where <c>sum_p dc[point, p] * sky[hour, p] &gt;= threshold</c>.
    /// </summary>
    /// <param name="dc">Daylight coefficients, row-major [points × patches].</param>
    /// <param name="sky">Sky matrix in lux-weighted units, row-major [hours × patches].</param>
    /// <param name="patches">Number of sky patches (including ground).</param>
    public static int[] CountHoursAbove(ReadOnlySpan<float> dc, ReadOnlySpan<float> sky, int patches, float threshold)
    {
        if (dc.Length % patches != 0 || sky.Length % patches != 0)
        {
            throw new ArgumentException("Matrix sizes are not multiples of the patch count.");
        }

        var points = dc.Length / patches;
        var counts = new int[points];
        var dcArr = dc.ToArray();
        var skyArr = sky.ToArray();
        var hours = skyArr.Length / patches;

        Parallel.For(0, points, i =>
        {
            var row = new ReadOnlySpan<float>(dcArr, i * patches, patches);
            var n = 0;
            for (var h = 0; h < hours; h++)
            {
                if (Dot(row, new ReadOnlySpan<float>(skyArr, h * patches, patches)) >= threshold)
                {
                    n++;
                }
            }

            counts[i] = n;
        });

        return counts;
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var w = Vector<float>.Count;
        var acc = Vector<float>.Zero;
        var i = 0;
        for (; i <= a.Length - w; i += w)
        {
            acc += new Vector<float>(a.Slice(i, w)) * new Vector<float>(b.Slice(i, w));
        }

        var sum = Vector.Dot(acc, Vector<float>.One);
        for (; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }
}
