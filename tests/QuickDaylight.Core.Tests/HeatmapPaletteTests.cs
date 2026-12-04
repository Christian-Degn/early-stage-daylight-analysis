using QuickDaylight.Core.Output;

namespace QuickDaylight.Core.Tests;

public sealed class HeatmapPaletteTests
{
    [Fact]
    public void Palettes_share_the_same_bands_and_have_distinct_colors()
    {
        var palettes = Enum.GetValues<HeatmapPalette>();
        Assert.Equal(5, palettes.Length);
        Assert.Equal(5, palettes.Select(palette => HeatmapBands.ForPalette(palette)[0].Color).Distinct().Count());
        foreach (var palette in palettes)
        {
            var bands = HeatmapBands.ForPalette(palette);
            Assert.Equal(HeatmapBands.All.Select(band => band.TypeName), bands.Select(band => band.TypeName));
            Assert.Equal(10, bands.Select(band => band.Color).Distinct().Count());
        }
        Assert.Same(HeatmapBands.All, HeatmapBands.ForPalette((HeatmapPalette)999));
    }

    [Theory]
    [InlineData(HeatmapPalette.RdBu_r)]
    [InlineData(HeatmapPalette.RdYlBu_r)]
    public void Reversed_diverging_palettes_put_blue_at_low_DA(HeatmapPalette palette)
    {
        var bands = HeatmapBands.ForPalette(palette);
        Assert.True(bands[0].Color.B > bands[0].Color.R);
        Assert.True(bands[^1].Color.R > bands[^1].Color.B);
    }

    [Theory]
    [InlineData("Viridis", HeatmapPalette.RdBu_r)]
    [InlineData("Cividis", HeatmapPalette.RdYlBu_r)]
    [InlineData("RdBu_r", HeatmapPalette.RdBu_r)]
    [InlineData("RdYlBu_r", HeatmapPalette.RdYlBu_r)]
    [InlineData("Plasma", HeatmapPalette.Plasma)]
    [InlineData(null, HeatmapPalette.Magma)]
    [InlineData("unknown", HeatmapPalette.Magma)]
    public void Saved_palette_uses_the_current_name_or_its_replacement(string? name, HeatmapPalette palette) =>
        Assert.Equal(palette, HeatmapBands.FromSavedPalette(name));

    [Fact]
    public void Report_legend_uses_the_selected_palette()
    {
        var report = new ReportData("Project", "Model", DateTimeOffset.UtcNow, "", 0, [new("Plan", "plan.png")], [])
        {
            HeatmapPalette = HeatmapPalette.RdBu_r,
        };

        var html = HtmlReport.Build(report);

        foreach (var band in HeatmapBands.ForPalette(HeatmapPalette.RdBu_r))
        {
            Assert.Contains($"background:rgb({band.Color})", html);
        }
        Assert.DoesNotContain($"background:rgb({HeatmapBands.All[0].Color})", html);
    }
}
