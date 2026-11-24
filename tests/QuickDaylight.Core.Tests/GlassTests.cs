using QuickDaylight.Core.Materials;

namespace QuickDaylight.Core.Tests;

public class GlassTests
{
    /// <summary>
    /// Forward model of Radiance <c>glass</c> at normal incidence (n = 1.52, two interfaces with
    /// inter-reflection), used to check that the brief's inverse formula round-trips.
    /// </summary>
    private static double NormalTransmittance(double tn)
    {
        const double n = 1.52;
        var r = Math.Pow((n - 1) / (n + 1), 2);
        return tn * (1 - r) * (1 - r) / (1 - (r * r * tn * tn));
    }

    [Theory]
    [InlineData(0.73)]
    [InlineData(0.61)]
    [InlineData(0.54)]
    [InlineData(0.57)]
    [InlineData(0.49)]
    [InlineData(0.88)]
    public void Transmissivity_round_trips_to_lt(double lt)
    {
        var tn = Glass.LtToTransmissivity(lt);
        Assert.InRange(tn, lt, 1.0);
        Assert.Equal(lt, NormalTransmittance(tn), 3);
    }

    [Fact]
    public void Clear_glass_reference_value()
    {
        // Radiance's classic clear glass: 88% transmittance ↔ transmissivity ≈ 0.96.
        Assert.Equal(0.958, Glass.LtToTransmissivity(0.88), 3);
    }

    [Fact]
    public void Klar_is_default_glass()
    {
        Assert.Equal("Klar", Glass.Default.Name);
        Assert.Equal(0.73, Glass.Default.Lt);
        Assert.Equal(5, Glass.Types.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    public void Invalid_lt_throws(double lt)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Glass.LtToTransmissivity(lt));
    }
}
