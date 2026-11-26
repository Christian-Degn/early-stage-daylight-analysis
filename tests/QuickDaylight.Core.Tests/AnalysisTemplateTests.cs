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
}
