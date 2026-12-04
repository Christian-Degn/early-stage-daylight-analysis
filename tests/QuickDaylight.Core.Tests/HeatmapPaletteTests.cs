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

    [Fact]
    public void Report_legend_uses_the_selected_palette()
    {
        var report = new ReportData("Project", "Model", DateTimeOffset.UtcNow, "", 0, [new("Plan", "plan.png")], [])
        {
            HeatmapPalette = HeatmapPalette.Cividis,
        };

        var html = HtmlReport.Build(report);

        foreach (var band in HeatmapBands.ForPalette(HeatmapPalette.Cividis))
        {
            Assert.Contains($"background:rgb({band.Color})", html);
        }
        Assert.DoesNotContain($"background:rgb({HeatmapBands.All[0].Color})", html);
    }
}
