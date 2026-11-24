using QuickDaylight.Core.Analysis;

namespace QuickDaylight.Core.Tests;

public class MetricsTests
{
    [Theory]
    [InlineData(0, DaylightCategory.Underperforming)]
    [InlineData(39, DaylightCategory.Underperforming)]
    [InlineData(40, DaylightCategory.Uncertain)]
    [InlineData(59, DaylightCategory.Uncertain)]
    [InlineData(60, DaylightCategory.Passed)]
    [InlineData(100, DaylightCategory.Passed)]
    public void Default_categories(int sda, DaylightCategory expected)
    {
        Assert.Equal(expected, CategoryThresholds.Default.Categorize(sda));
    }

    [Fact]
    public void Custom_thresholds()
    {
        var t = new CategoryThresholds(30, 70);
        Assert.Equal(DaylightCategory.Uncertain, t.Categorize(65));
        Assert.Equal(DaylightCategory.Underperforming, t.Categorize(29));
    }

    [Fact]
    public void Da_and_sda()
    {
        var da = DaylightMetrics.DaylightAutonomy([4380, 2190, 2189, 0], 4380);
        Assert.Equal([1.0, 0.5, 2189.0 / 4380, 0.0], da);
        // Points with DA ≥ 50%: the first two of four.
        Assert.Equal(0.5, DaylightMetrics.SpatialDaylightAutonomy(da));
        Assert.Equal(0, DaylightMetrics.SpatialDaylightAutonomy([]));
    }

    [Theory]
    [InlineData(0.596, 60)]
    [InlineData(0.595, 60)]
    [InlineData(0.594, 59)]
    [InlineData(0.005, 1)]
    [InlineData(1.0, 100)]
    public void Percent_rounds_half_away_from_zero(double fraction, int expected)
    {
        Assert.Equal(expected, DaylightMetrics.ToPercent(fraction));
    }

    [Fact]
    public void Usage_grid_heights()
    {
        Assert.Equal(0.50, SpaceUsage.Bolig.GridHeight());
        Assert.Equal(0.85, SpaceUsage.Arbejdsrum.GridHeight());
    }

    [Fact]
    public void Annual_counts_match_naive_multiplication()
    {
        const int points = 7, patches = 146, hours = 500;
        var rnd = new Random(42);
        var dc = Enumerable.Range(0, points * patches).Select(_ => (float)rnd.NextDouble() * 0.02f).ToArray();
        var sky = Enumerable.Range(0, hours * patches).Select(_ => (float)rnd.NextDouble() * 200f).ToArray();

        var counts = AnnualIlluminance.CountHoursAbove(dc, sky, patches, 300);

        for (var i = 0; i < points; i++)
        {
            var expected = 0;
            for (var h = 0; h < hours; h++)
            {
                double e = 0;
                for (var p = 0; p < patches; p++)
                {
                    e += dc[(i * patches) + p] * sky[(h * patches) + p];
                }

                if (e >= 300)
                {
                    expected++;
                }
            }

            // Float vs double summation can flip a value sitting exactly on the threshold.
            Assert.InRange(counts[i], expected - 1, expected + 1);
        }
    }
}
