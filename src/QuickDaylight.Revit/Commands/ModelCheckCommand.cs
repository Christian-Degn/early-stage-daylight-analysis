using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Model;
using QuickDaylight.Core.Output;
using QuickDaylight.Revit.Model;
using QuickDaylight.Revit.Ui;

namespace QuickDaylight.Revit.Commands;

/// <summary>Shared start-up for commands that extract the analysis model.</summary>
internal static class ExtractionCommand
{
    public static (Document Doc, LinkedModel Link)? Prepare(UIApplication uiapp)
    {
        var doc = uiapp.ActiveUIDocument?.Document;
        if (doc is null || doc.IsFamilyDocument)
        {
            TaskDialog.Show("Early Stage Daylight", "Open a project (not a family).");
            return null;
        }

        if (!SpaceParameters.IsSetUp(doc))
        {
            TaskDialog.Show("Early Stage Daylight", "Run Setup first.");
            return null;
        }

        var link = LinkedModel.Select(uiapp, doc, requireRooms: false);
        return link is null ? null : (doc, link);
    }

    /// <summary>Writes job.json (runnable with the Worker) and modelcheck.json; returns the folder.</summary>
    public static string WriteDiagnostics(Document doc, Extraction extraction)
    {
        var name = string.Concat((doc.Title.Length > 0 ? doc.Title : "project").Split(Path.GetInvalidFileNameChars()));
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "QuickDaylight", "diagnostics", $"{DateTime.Now:yyyyMMdd-HHmmss}_{name}");
        Directory.CreateDirectory(folder);
        QuickDaylight.Radiance.RunStore.Prune(Path.GetDirectoryName(folder)!, 10, [folder], removeWorkingFiles: false);
        File.WriteAllText(Path.Combine(folder, "job.json"), JsonSerializer.Serialize(extraction.Job, Json.Options));
        File.WriteAllText(Path.Combine(folder, "modelcheck.json"), JsonSerializer.Serialize(extraction.Report, Json.Options));
        File.WriteAllText(Path.Combine(folder, "modelcheck.txt"), extraction.Report.ToText(int.MaxValue));
        return folder;
    }
}

/// <summary>Lists model problems, rooms without windows and merge suggestions (brief section 4). Can apply the merges.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class ModelCheckCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uiapp = commandData.Application;
        if (ExtractionCommand.Prepare(uiapp) is not var (doc, link))
        {
            return Result.Cancelled;
        }

        var extraction = Extractor.Run(doc, link);
        var report = extraction.Report;
        var heading = $"{report.AnalysableCount} of {report.SpaceCount} Spaces can be analysed. " +
                      $"{report.Count(IssueSeverity.Error)} error(s), {report.Count(IssueSeverity.Warning)} warning(s).";

        var pending = PendingMerges(extraction);
        var actions = new List<string>();
        if (pending.Count > 0)
        {
            actions.Add($"Apply {pending.Count} merge suggestion(s)");
        }

        actions.Add("Export diagnostics");
        var choice = ReportWindow.Show(uiapp, "Early Stage Daylight – Model check", heading, report.ToText(), [.. actions]);
        var chosen = choice >= 0 ? actions[choice] : null;

        if (chosen?.StartsWith("Apply", StringComparison.Ordinal) == true)
        {
            var count = ApplyMerges(doc, pending);
            TaskDialog.Show("Early Stage Daylight", $"DA_MergeGroup set on {count} Space(s). Merged Spaces are analysed as one zone. Clear DA_MergeGroup on a Space to undo.");
        }
        else if (chosen == "Export diagnostics")
        {
            var folder = ExtractionCommand.WriteDiagnostics(doc, extraction);
            Process.Start("explorer.exe", $"\"{folder}\"");
        }

        return Result.Succeeded;
    }

    /// <summary>Suggestions whose Spaces do not already carry the same merge group.</summary>
    private static List<(MergeSuggestion Suggestion, List<ExtractedSpace> Spaces)> PendingMerges(Extraction extraction)
    {
        var result = new List<(MergeSuggestion, List<ExtractedSpace>)>();
        foreach (var s in extraction.Report.MergeSuggestions)
        {
            var spaces = extraction.Spaces.Where(x => s.RoomUids.Contains(x.Space.UniqueId)).ToList();
            if (spaces.Count > 1 && spaces.Any(x => x.MergeGroup != s.GroupName))
            {
                result.Add((s, spaces));
            }
        }

        return result;
    }

    private static int ApplyMerges(Document doc, List<(MergeSuggestion Suggestion, List<ExtractedSpace> Spaces)> merges)
    {
        var count = 0;
        using var t = new Transaction(doc, "Early Stage Daylight: Apply merge suggestions");
        t.Start();
        foreach (var (suggestion, spaces) in merges)
        {
            foreach (var s in spaces)
            {
                if (SpaceParameters.SetText(s.Space, ParameterSchema.MergeGroup, suggestion.GroupName))
                {
                    count++;
                }
            }
        }

        t.Commit();
        return count;
    }
}

/// <summary>Writes the extracted analysis model and model check as JSON (runnable with the Worker) for debugging.</summary>
[Transaction(TransactionMode.ReadOnly)]
public sealed class DiagnosticsCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        if (ExtractionCommand.Prepare(commandData.Application) is not var (doc, link))
        {
            return Result.Cancelled;
        }

        var extraction = Extractor.Run(doc, link);
        var folder = ExtractionCommand.WriteDiagnostics(doc, extraction);
        Process.Start("explorer.exe", $"\"{folder}\"");
        return Result.Succeeded;
    }
}
