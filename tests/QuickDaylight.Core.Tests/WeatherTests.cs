using QuickDaylight.Core.Weather;

namespace QuickDaylight.Core.Tests;

public class WeatherTests
{
    private static readonly Lazy<EpwFile> Dry = new(() => EpwFile.Load(TestData.DryEpw));

    [Fact]
    public void Dry_file_has_location_and_8760_hours()
    {
        var epw = Dry.Value;
        Assert.Equal(8760, epw.Hours.Count);
        Assert.Equal("DNK", epw.Location.Country);
        Assert.Equal(55.8764, epw.Location.Latitude, 4);
        Assert.Equal(12.4121, epw.Location.Longitude, 4);
        Assert.Equal(1, epw.Location.TimeZone);
        Assert.Equal(1, epw.Hours[0].Month);
        Assert.Equal(1, epw.Hours[0].Hour);
        Assert.Equal(24, epw.Hours[^1].Hour);
    }

    [Fact]
    public void Dry_file_hour_record_is_parsed()
    {
        // 20 June, hour 12: GHI 782, DNI 729.6, DHI 172, global horizontal illuminance 89442.
        var h = Dry.Value.Hours.Single(x => x.Month == 6 && x.Day == 20 && x.Hour == 12);
        Assert.Equal(782, h.GlobalHorizontalIrradiance);
        Assert.Equal(729.6, h.DirectNormalIrradiance);
        Assert.Equal(172.0, h.DiffuseHorizontalIrradiance);
        Assert.Equal(89442, h.GlobalHorizontalIlluminance);
    }

    [Theory]
    [InlineData(HourRankingKey.GlobalHorizontalIlluminance)]
    [InlineData(HourRankingKey.GlobalHorizontalIrradiance)]
    public void Brightest_half_is_exactly_4380_hours(HourRankingKey key)
    {
        var selected = HourSelection.SelectBrightestHours(Dry.Value.Hours, key);

        Assert.Equal(4380, selected.Length);
        Assert.Equal(4380, selected.Distinct().Count());
        Assert.Equal(selected.Order(), selected);
    }

    [Fact]
    public void Dry_file_uses_illuminance_key()
    {
        Assert.Equal(
            HourRankingKey.GlobalHorizontalIlluminance,
            HourSelection.EffectiveKey(Dry.Value.Hours, HourRankingKey.GlobalHorizontalIlluminance));
    }

    [Fact]
    public void Selected_hours_are_brighter_than_unselected()
    {
        var hours = Dry.Value.Hours;
        var selected = HourSelection.SelectBrightestHours(hours).ToHashSet();
        var minSelected = hours.Where(h => selected.Contains(h.Index)).Min(h => h.GlobalHorizontalIlluminance);
        var maxOther = hours.Where(h => !selected.Contains(h.Index)).Max(h => h.GlobalHorizontalIlluminance);
        Assert.True(minSelected >= maxOther);
    }

    [Fact]
    public void Ties_are_broken_by_hour_index_and_count_is_exact()
    {
        // 10 hours, all equally bright: pick 4 → the first 4.
        var hours = Enumerable.Range(0, 10).Select(i => new EpwHour(i, 1, 1, i + 1, 100, 0, 100, 5000)).ToList();
        Assert.Equal([0, 1, 2, 3], HourSelection.SelectBrightestHours(hours, count: 4));
    }

    [Fact]
    public void Missing_illuminance_falls_back_to_irradiance()
    {
        var hours = new List<EpwHour>
        {
            new(0, 1, 1, 1, 10, 0, 10, 999999),
            new(1, 1, 1, 2, 30, 0, 30, 999999),
            new(2, 1, 1, 3, 20, 0, 20, 999999),
        };
        Assert.Equal(HourRankingKey.GlobalHorizontalIrradiance, HourSelection.EffectiveKey(hours, HourRankingKey.GlobalHorizontalIlluminance));
        Assert.Equal([1, 2], HourSelection.SelectBrightestHours(hours, count: 2));
    }
}
