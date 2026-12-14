using QuickDaylight.Core;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Core.Tests;

public class DisclaimerTests
{
    [Fact]
    public void Text_matches_brief()
    {
        Assert.Equal("Indledende dagslysanalyse – ikke dokumentation", Disclaimer.Text);
    }

    [Fact]
    public void Standard_documentation_settings_have_the_documentation_label()
    {
        var standard = AnalysisTemplate.Documentation.Values.ApplyTo(new JobDefinition());
        var modified = standard with { IlluminanceThreshold = 500 };
        var early = AnalysisTemplate.EarlyStage.Values.ApplyTo(new JobDefinition());

        Assert.Equal(Disclaimer.DocumentationText, Disclaimer.ForJob(standard, standard.ResolvePreset()));
        Assert.Equal(Disclaimer.Text, Disclaimer.ForJob(modified, modified.ResolvePreset()));
        Assert.Equal(Disclaimer.Text, Disclaimer.ForJob(early, early.ResolvePreset()));
        Assert.Equal(Disclaimer.Text, Disclaimer.ForJob(standard with { IncludeBorrowedDaylight = true }, standard.ResolvePreset()));
    }

    [Fact]
    public void Mixed_report_labels_each_result_and_the_study()
    {
        var early = new ReportRow("EST", "1", "A", "Bolig", 20, 2, 60, "Passed", "OK", "Early stage", "");
        var documentation = early with { Number = "2", Preset = "Documentation", IsDocumentation = true };
        var report = new ReportData("Project", "Model", DateTimeOffset.UtcNow, "", 0, [], [early, documentation]);

        Assert.Equal(Disclaimer.MixedText, report.OutputLabel);
        Assert.Contains("<td>Indledende</td>", HtmlReport.Build(report));
        Assert.Contains("<td>Dokumentation</td>", HtmlReport.Build(report));
        Assert.Equal(Disclaimer.DocumentationText, (report with { Rows = [documentation] }).OutputLabel);
    }
}
