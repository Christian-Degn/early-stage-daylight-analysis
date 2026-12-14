using QuickDaylight.Core.Jobs;

namespace QuickDaylight.Core.Tests;

public class AnalysisTemplateTests
{
    [Fact]
    public void Templates_match_the_presets()
    {
        Assert.Equal(Preset.Live.RadianceParameters, AnalysisTemplate.EarlyStage.Values.RadianceParameters);
        Assert.Equal(Preset.Verify.RadianceParameters, AnalysisTemplate.Documentation.Values.RadianceParameters);
        Assert.Equal(Preset.Live.GridSpacing, AnalysisTemplate.EarlyStage.Values.GridSpacing);
        Assert.Equal(Preset.Verify.GridSpacing, AnalysisTemplate.Documentation.Values.GridSpacing);
    }

    [Fact]
    public void Changing_one_value_marks_only_that_one_and_reaches_the_job()
    {
        var s = AnalysisTemplate.EarlyStage.Values with { AmbientBounces = 5 };
        Assert.Equal(["-ab"], AnalysisTemplate.EarlyStage.Modified(s));
        Assert.Equal("Early stage (modified: -ab)", s.Label);
        Assert.Equal("Early stage", AnalysisTemplate.EarlyStage.Values.Label);

        var job = s.ApplyTo(new JobDefinition()).ResolvePreset();
        Assert.Equal("Live", job.Name);
        Assert.Equal("-ab 5 -ad 1024 -lw 2e-4", job.RadianceParameters);
        Assert.Equal(0.5, job.GridSpacing);
    }

    [Fact]
    public void Unknown_template_falls_back_to_early_stage()
    {
        Assert.Same(AnalysisTemplate.EarlyStage, AnalysisTemplate.Get("nope"));
        Assert.Same(AnalysisTemplate.Documentation, AnalysisTemplate.Get("documentation"));
    }

    [Fact]
    public void Borrowed_daylight_is_off_in_both_templates_and_reaches_the_job()
    {
        Assert.All(AnalysisTemplate.All, template => Assert.False(template.Values.IncludeBorrowedDaylight));
        var settings = AnalysisTemplate.Documentation.Values with { IncludeBorrowedDaylight = true };
        Assert.Equal(["lånt dagslys"], AnalysisTemplate.Documentation.Modified(settings));
        Assert.True(settings.ApplyTo(new JobDefinition()).IncludeBorrowedDaylight);
    }
}

public class ModelFingerprintTests
{
    private static JobDefinition Job(double x, string material = "r500", double north = 0) => new()
    {
        NorthAngleDegrees = north,
        Surfaces = [new SurfaceDefinition("w", material, [[0, 0, 0], [x, 0, 0], [x, 0, 3]]), new SurfaceDefinition("f", "r200", [[0, 0, 0], [4, 0, 0], [4, 4, 0]])],
    };

    [Fact]
    public void Building_fingerprint_ignores_order_and_sub_millimetre_noise_but_sees_changes()
    {
        var a = ModelFingerprint.Building(Job(4));
        Assert.Equal(a, ModelFingerprint.Building(Job(4.0002)));
        Assert.Equal(a, ModelFingerprint.Building(Job(4) with { Surfaces = Job(4).Surfaces.AsEnumerable().Reverse().ToList() }));
        Assert.NotEqual(a, ModelFingerprint.Building(Job(4.1)));
        Assert.NotEqual(a, ModelFingerprint.Building(Job(4, "r350")));
        Assert.NotEqual(a, ModelFingerprint.Building(Job(4, north: 10)));
    }

    [Fact]
    public void Room_fingerprint_sees_outline_usage_and_group()
    {
        var s = new SpaceDefinition("id", "R", [[0, 0], [4, 0], [4, 4], [0, 4]], 0);
        var f = ModelFingerprint.Room(s);
        Assert.Equal(f, ModelFingerprint.Room(s with { Name = "Renamed" }));
        Assert.NotEqual(f, ModelFingerprint.Room(s with { Floor = [[0, 0], [5, 0], [5, 4], [0, 4]] }));
        Assert.NotEqual(f, ModelFingerprint.Room(s with { Usage = QuickDaylight.Core.Analysis.SpaceUsage.Arbejdsrum }));
        Assert.NotEqual(f, ModelFingerprint.Room(s with { Group = "g1" }));
    }

    [Fact]
    public void Borrowed_daylight_changes_the_scene_fingerprint()
    {
        var original = Job(4, "g730");
        var job = original with { Surfaces = [original.Surfaces[0] with { IsInteriorGlazing = true }, original.Surfaces[1]] };
        var blocked = ModelFingerprint.Building(job);
        Assert.NotEqual(ModelFingerprint.Building(original), blocked);
        Assert.NotEqual(ModelFingerprint.Building(job with { IncludeBorrowedDaylight = true }), blocked);
        Assert.Equal(blocked, ModelFingerprint.Building(job with
        {
            Surfaces = [job.Surfaces[0] with { Material = "g540" }, job.Surfaces[1]],
        }));
    }
}
