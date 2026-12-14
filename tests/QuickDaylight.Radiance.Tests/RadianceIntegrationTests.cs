using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Weather;

namespace QuickDaylight.Radiance.Tests;

/// <summary>End-to-end tests with Radiance; skipped when the binaries are missing.</summary>
public sealed class RadianceIntegrationTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "qd-tests-" + Guid.NewGuid().ToString("N")[..8]);

    private static string DryEpw => Path.Combine(AppContext.BaseDirectory, "weather", "DRY_2001-2010.epw");

    public void Dispose()
    {
        try
        {
            Directory.Delete(temp, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [RadianceFact]
    public async Task Sky_rotation_follows_north_angle()
    {
        var radiance = RadianceInstall.Find();
        var epw = EpwFile.Load(DryEpw);

        // 20 June, 12:00–13:00 solar noon is about 12:10 local standard time in Denmark: sun close to due south.
        var hour = epw.Hours.Single(h => h.Month == 6 && h.Day == 20 && h.Hour == 13).Index;

        // North angle 0: sun towards -Y (azimuth 180° from +Y, clockwise). North at 90° CCW (towards -X):
        // south is +X, which is azimuth 90°.
        Assert.InRange(await BrightestAzimuth(0), 160, 200);
        Assert.InRange(await BrightestAzimuth(90), 70, 110);

        async Task<double> BrightestAzimuth(double north)
        {
            var sky = await SkyMatrix.BuildAsync(radiance, DryEpw, epw, [hour], north, 0.1, Path.Combine(temp, $"sky{north}"), null);
            var best = Enumerable.Range(1, sky.Patches - 1).MaxBy(p => sky.Values[p]);
            return ReinhartMf1Azimuth(best);
        }
    }

    [RadianceFact]
    public async Task Shoebox_live_gives_plausible_sda()
    {
        var result = await Run(new ShoeboxDefinition());
        var space = Assert.Single(result.Spaces);

        Assert.Equal(60, space.Points.Count);
        Assert.Equal(HourSelection.DefaultHourCount, result.HourCount);
        Assert.InRange(space.SdaPercent, 60, 95);

        // DA decreases with distance from the window: front row clearly brighter than back row.
        var front = space.Points.Where(p => p.Row == space.Points.Min(q => q.Row)).Average(p => p.Da);
        var back = space.Points.Where(p => p.Row == space.Points.Max(q => q.Row)).Average(p => p.Da);
        Assert.True(front > back + 0.2, $"front {front:0.00}, back {back:0.00}");
    }

    [RadianceFact]
    public async Task Room_without_window_gets_zero()
    {
        var result = await Run(new ShoeboxDefinition { WindowWidth = 0 });
        Assert.Equal(0, result.Spaces[0].SdaPercent);
        Assert.Equal(DaylightCategory.Underperforming, result.Spaces[0].Category);
        Assert.All(result.Spaces[0].Points, p => Assert.Equal(0, p.Da));
    }

    [RadianceFact]
    public async Task Interior_glazing_passes_daylight_only_when_enabled()
    {
        var box = new ShoeboxDefinition();
        var (surfaces, space, materials) = ShoeboxBuilder.Build(box);
        var partition = new SurfaceDefinition("interior_glass", Br18.DefaultGlass,
            [[0, 2, 0], [box.Width, 2, 0], [box.Width, 2, box.Height], [0, 2, box.Height]])
        {
            IsInteriorGlazing = true,
        };
        var receivingRoom = space with { Id = "rear", Floor = [[0, 2], [box.Width, 2], [box.Width, box.Depth], [0, box.Depth]] };
        var exteriorRoom = space with { Id = "front", Floor = [[0, 0], [box.Width, 0], [box.Width, 2], [0, 2]] };
        var job = new JobDefinition
        {
            Surfaces = [.. surfaces, partition],
            Spaces = [exteriorRoom, receivingRoom],
            Materials = materials,
            EngineMode = RayEngineMode.Cpu,
        };

        var blocked = await Run(job);
        var transmitting = await Run(job with { IncludeBorrowedDaylight = true });
        Assert.All(blocked.Spaces.Single(s => s.Id == "rear").Points, p => Assert.Equal(0, p.Da));
        Assert.Contains(transmitting.Spaces.Single(s => s.Id == "rear").Points, p => p.Da > 0);
        Assert.Contains(blocked.Spaces.Single(s => s.Id == "front").Points, p => p.Da > 0);
        Assert.False(blocked.IncludeBorrowedDaylight);
        Assert.True(transmitting.IncludeBorrowedDaylight);
    }

    [RadianceFact]
    public async Task Smaller_window_and_lower_lt_give_lower_sda()
    {
        var reference = (await Run(new ShoeboxDefinition())).Spaces[0];
        var small = (await Run(new ShoeboxDefinition { WindowWidth = 1.2, WindowHeight = 1.0 })).Spaces[0];
        var dark = (await Run(new ShoeboxDefinition { GlassLt = 0.30 })).Spaces[0];

        Assert.True(small.SdaPercent < reference.SdaPercent - 10, $"small {small.SdaPercent} vs {reference.SdaPercent}");
        Assert.True(dark.SdaPercent < reference.SdaPercent - 10, $"LT 0.30 {dark.SdaPercent} vs {reference.SdaPercent}");
        Assert.True(small.Points.Average(p => p.Da) < reference.Points.Average(p => p.Da));
        Assert.True(dark.Points.Average(p => p.Da) < reference.Points.Average(p => p.Da));
    }

    [AcceleradFact]
    public async Task Accelerad_matches_cpu_on_shoebox()
    {
        var cpu = await Run(new ShoeboxDefinition());
        var gpu = await Run(new ShoeboxDefinition(), RayEngineMode.Gpu);
        var expected = Assert.Single(cpu.Spaces);
        var actual = Assert.Single(gpu.Spaces);

        Assert.Equal("GPU", gpu.Engine);
        Assert.Equal(expected.Points.Count, actual.Points.Count);
        Assert.Equal(expected.Category, actual.Category);
        Assert.InRange(Math.Abs(expected.SdaPercent - actual.SdaPercent), 0, 8);
        Assert.InRange(expected.Points.Zip(actual.Points).Average(p => Math.Abs(p.First.Da - p.Second.Da)), 0, 0.05);
    }

    private Task<RunResult> Run(ShoeboxDefinition box, RayEngineMode engine = RayEngineMode.Cpu) =>
        Run(new JobDefinition { Name = "test", Shoebox = box, EngineMode = engine });

    private async Task<RunResult> Run(JobDefinition job)
    {
        var runner = new AnalysisRunner(RadianceInstall.Find(), new RunOptions
        {
            RunsRoot = Path.Combine(temp, "runs"),
            CacheDir = Path.Combine(temp, "cache"),
            DefaultWeatherFile = DryEpw,
        });
        var (result, folder) = await runner.RunAsync(job);
        Assert.True(File.Exists(Path.Combine(folder, "results.json")));
        return result;
    }

    /// <summary>Centre azimuth (degrees clockwise from +Y) of a Reinhart MF:1 patch (1..145).</summary>
    private static double ReinhartMf1Azimuth(int patch)
    {
        int[] perRow = [30, 30, 24, 24, 18, 12, 6, 1];
        var i = patch - 1;
        foreach (var n in perRow)
        {
            if (i < n)
            {
                return i * 360.0 / n;
            }

            i -= n;
        }

        throw new ArgumentOutOfRangeException(nameof(patch));
    }
}

/// <summary>Opt-in hardware coverage. A configured runtime must succeed on the test workstation.</summary>
internal sealed class AcceleradFactAttribute : FactAttribute
{
    public AcceleradFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("QUICKDAYLIGHT_TEST_GPU") != "1")
        {
            Skip = "Set QUICKDAYLIGHT_TEST_GPU=1 on a workstation with Accelerad and a compatible NVIDIA driver.";
        }
    }
}
