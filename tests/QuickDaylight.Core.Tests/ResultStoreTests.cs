using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Store;

namespace QuickDaylight.Core.Tests;

public sealed class ResultStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "qd-store-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static RunResult Run(string runId, DateTimeOffset started, params (string Id, int Sda)[] spaces) => new()
    {
        JobName = "test",
        RunId = runId,
        Started = started,
        Engine = "CPU",
        Preset = "Live",
        RadianceParameters = "-ab 4",
        GridSpacing = 0.5,
        WeatherFile = "x.epw",
        NorthAngleDegrees = 0,
        HourRankingKey = "k",
        HourCount = 3650,
        IlluminanceThreshold = 300,
        TimingsSeconds = [],
        Spaces = spaces.Select(s => new SpaceResult
        {
            Id = s.Id,
            Name = "Room " + s.Id,
            Usage = SpaceUsage.Bolig,
            FloorArea = 12,
            SdaPercent = s.Sda,
            SdaFraction = s.Sda / 100.0,
            Category = s.Sda >= 55 ? DaylightCategory.Passed : DaylightCategory.Underperforming,
            OwnSdaPercent = s.Sda,
            GridSpacing = 0.5,
            GridOriginX = 0,
            GridOriginY = 0,
            Points = [new PointResult(0.25, 0.25, 0.85, 0, 0, s.Sda / 100.0)],
        }).ToList(),
    };

    private static StoredRun Stored(RunResult r, string level = "Stue", string? name = null) => new()
    {
        RunId = r.RunId,
        Started = r.Started,
        Name = name,
        Preset = r.Preset,
        Engine = r.Engine,
        RadianceParameters = r.RadianceParameters,
        GridSpacing = r.GridSpacing,
        WeatherFile = r.WeatherFile,
        Level = level,
        Rooms = r.Spaces.Select(s => StoredRoom.From(s, r, level)).ToList(),
    };

    [Fact]
    public void Model_key_uses_creation_guid_and_falls_back_to_path_hash()
    {
        var g = Guid.NewGuid();
        Assert.Equal(g.ToString("N"), ResultStore.ModelKey(g.ToString(), @"C:\a.rvt"));
        var a = ResultStore.ModelKey(null, @"C:\Models\a.rvt");
        Assert.StartsWith("path-", a);
        Assert.Equal(a, ResultStore.ModelKey(Guid.Empty.ToString(), @"c:\models\A.rvt"));
        Assert.NotEqual(a, ResultStore.ModelKey(null, @"C:\Models\b.rvt"));
    }

    [Fact]
    public void Save_keeps_latest_per_room_across_levels_and_reports_change()
    {
        var store = new ResultStore(_root, "m");
        var t0 = DateTimeOffset.Parse("2026-11-26T10:00:00+01:00");
        var first = store.Save(Stored(Run("r1", t0, ("a", 47), ("b", 30)), "Stue"), new StoredModel { Title = "VENT" });
        Assert.All(first, c => Assert.Null(c.PreviousSda));
        Assert.Equal("new", first[0].Text);

        store.Save(Stored(Run("r2", t0.AddHours(1), ("c", 80)), "1. sal"), new StoredModel());
        var changes = store.Save(Stored(Run("r3", t0.AddHours(2), ("a", 58)), "Stue"), new StoredModel());

        var change = Assert.Single(changes);
        Assert.Equal(11, change.Delta);
        Assert.Equal("47 % → 58 % (+11)", change.Text);
        Assert.False(change.WithinNoise);
        Assert.Equal("47 % → 49 % (+2, ≈ unchanged)", new RoomChange("a", 47, null, null, 49).Text);
        Assert.Equal("47 % → 44 % (-3, ≈ unchanged)", new RoomChange("a", 47, null, null, 44).Text);

        var latest = store.LoadLatest().Rooms;
        Assert.Equal(3, latest.Count);
        Assert.Equal(58, latest["a"].SdaPercent);
        Assert.Equal("r3", latest["a"].RunId);
        Assert.Equal(30, latest["b"].SdaPercent); // from an earlier run on the same level
        Assert.Equal("1. sal", latest["c"].Level);
        Assert.Single(latest["a"].Result.CellValues());
        Assert.Equal(["r3", "r2", "r1"], store.Runs().Select(r => r.RunId));
    }

    [Fact]
    public void Prune_keeps_newest_unnamed_runs_and_all_named_ones()
    {
        var store = new ResultStore(_root, "m");
        var t0 = DateTimeOffset.Parse("2026-11-26T10:00:00+01:00");
        store.Save(Stored(Run("named", t0, ("a", 10)), name: "Option A"), new StoredModel(), keep: 2);
        for (var i = 1; i <= 4; i++)
        {
            store.Save(Stored(Run($"r{i}", t0.AddMinutes(i), ("a", 10 + i))), new StoredModel(), keep: 2);
        }

        Assert.Equal(["r4", "r3", "named"], store.Runs().Select(r => r.RunId));
        Assert.Equal(14, store.LoadLatest().Rooms["a"].SdaPercent);
    }

    [Fact]
    public void Stored_room_rebuilds_points_and_previous_result_is_found()
    {
        var store = new ResultStore(_root, "m");
        var t0 = DateTimeOffset.Parse("2026-11-26T10:00:00+01:00");
        store.Save(Stored(Run("r1", t0, ("a", 40))), new StoredModel());
        store.Save(Stored(Run("r2", t0.AddHours(1), ("b", 70))), new StoredModel());
        store.Save(Stored(Run("r3", t0.AddHours(2), ("a", 52))), new StoredModel());

        var latest = store.LoadLatest().Rooms["a"];
        var previous = ResultStore.PreviousOf(latest, store.Runs());
        Assert.Equal(40, previous!.SdaPercent);
        Assert.Null(ResultStore.PreviousOf(store.LoadLatest().Rooms["b"], store.Runs()));

        var space = latest.ToSpaceResult();
        var point = Assert.Single(space.Points);
        Assert.Equal(0.25, point.X, 6);
        Assert.Equal(0.25, point.Y, 6);
        Assert.Equal(0.85, point.Z, 6);
        Assert.Equal(0.52, point.Da, 3);
        Assert.Equal(DaylightCategory.Underperforming, space.Category);

        var run = store.LoadRun("r3")!.ToRunResult([latest]);
        Assert.Equal("Live", run.Preset);
        Assert.Single(run.Spaces);

        store.RenameRun("r3", "Option B");
        Assert.Equal("Option B", store.LoadRun("r3")!.Name);
    }

    [Fact]
    public void Settings_round_trip_in_the_store_folder()
    {
        var store = new ResultStore(_root, "m");
        Assert.Equal("Early stage", store.LoadSettings<AnalysisSettings>("analysis").Template);
        var s = AnalysisTemplate.Documentation.Values with { AmbientBounces = 6 };
        store.SaveSettings("analysis", s);
        Assert.Equal(6, store.LoadSettings<AnalysisSettings>("analysis").AmbientBounces);
    }
}
