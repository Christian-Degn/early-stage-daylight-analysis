using QuickDaylight.Core.Weather;

namespace QuickDaylight.Radiance.Tests;

public sealed class SkyIlluminanceTests
{
    [RadianceFact]
    public async Task Sky_matrix_uses_visible_radiance_for_lux()
    {
        var radiance = RadianceInstall.Find();
        var epwPath = Path.Combine(AppContext.BaseDirectory, "weather", "DRY_2001-2010.epw");
        var epw = EpwFile.Load(epwPath);
        var noon = epw.Hours.Single(h => h.Month == 6 && h.Day == 20 && h.Hour == 13).Index;
        using var temp = new TemporarySkyFolder();

        var actual = await SkyMatrix.BuildAsync(radiance, epwPath, epw, [noon], 0, 0.2, temp.Path, null);
        var visible = await radiance.RunAsync("gendaymtx",
            ["-m", "1", "-O0", "-of", "-h", "-r", "0", "-g", "0.2", "0.2", "0.2", "weather.wea"],
            temp.Path, null);
        var expected = SkyMatrix.FromGendaymtx(visible, epw.Hours.Count, [noon]);

        Assert.Contains(expected.Values, value => value > 0);
        Assert.Equal(expected.Values, actual.Values);
    }

    private sealed class TemporarySkyFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("qd-visible-sky-").FullName;

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
