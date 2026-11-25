using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Output;
using QuickDaylight.Radiance;
using QuickDaylight.Revit.Model;
using QuickDaylight.Revit.Ui;

namespace QuickDaylight.Revit.Commands;

/// <summary>
/// Run (Live): extracts the analysis model, runs the out-of-process Worker while Revit stays usable, then writes the
/// results to the Spaces and places tags through an ExternalEvent (brief sections 7–8).
/// </summary>
[Transaction(TransactionMode.Manual)]
public sealed class RunLiveCommand : IExternalCommand
{
    private static ResultWriter? _running;

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uiapp = commandData.Application;
        if (_running is not null)
        {
            TaskDialog.Show("Early Stage Daylight", "An analysis is already running.");
            return Result.Cancelled;
        }

        if (!File.Exists(AddinPaths.WorkerExe))
        {
            TaskDialog.Show("Early Stage Daylight", $"The Worker is missing: {AddinPaths.WorkerExe}");
            return Result.Failed;
        }

        if (ExtractionCommand.Prepare(uiapp) is not var (doc, link))
        {
            return Result.Cancelled;
        }

        var extraction = Extractor.Run(doc, link);
        var settings = ProjectSettings.Load(doc);

        // Scope: selected Spaces (or Spaces of selected tags), extended to their merge groups; otherwise all.
        var selectedIds = SelectedSpaces(uiapp.ActiveUIDocument, doc);
        var analysable = extraction.Spaces.Where(s => s.Analysable).ToList();
        var groupsOfSelected = extraction.Spaces.Where(s => selectedIds.Contains(s.Space.UniqueId) && s.MergeGroup is not null).Select(s => s.MergeGroup).ToHashSet();
        var selectedScope = extraction.Spaces
            .Where(s => selectedIds.Contains(s.Space.UniqueId) || (s.MergeGroup is not null && groupsOfSelected.Contains(s.MergeGroup)))
            .ToList();

        var views = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
            .Where(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan && v.GenLevel is not null)
            .OrderBy(v => v.GenLevel.ProjectElevation).ThenBy(v => v.Name)
            .Select(v => new PlanViewChoice(v.UniqueId, $"{v.GenLevel.Name}  –  {v.Name}", settings.PlanViews.Contains(v.UniqueId)))
            .ToList();

        var choices = RunDialog.Show(uiapp, Preset.Live.Name, selectedScope.Count, analysable.Count, settings.PlaceTags, views);
        if (choices is null)
        {
            return Result.Cancelled;
        }

        var scope = choices.SelectedOnly ? selectedScope : extraction.Spaces;
        var toRun = scope.Where(s => s.Analysable).Select(s => s.Space.UniqueId).ToHashSet();
        if (toRun.Count == 0)
        {
            TaskDialog.Show("Early Stage Daylight", "No analysable Spaces in the selection. Run Model check to see why.");
            return Result.Cancelled;
        }

        var job = extraction.Job with
        {
            Preset = Preset.Live.Name,
            Spaces = extraction.Job.Spaces.Where(s => toRun.Contains(s.Id)).ToList(),
        };

        // Spaces in scope that are not analysed get their results cleared and a status with the reason.
        var notAnalysed = scope.Where(s => !s.Analysable).Select(s => (s.Space.UniqueId, Status: s.Enclosed ? SpaceStatus.Excluded : SpaceStatus.Warning, Reason: Reason(s))).ToList();

        var writer = new ResultWriter(doc, choices, notAnalysed, extraction.Report.ExtractionSeconds);
        writer.Event = ExternalEvent.Create(writer);
        _running = writer;
        writer.Start(uiapp, job);
        return Result.Succeeded;
    }

    internal static void Finished() => _running = null;

    private static string Reason(ExtractedSpace s) =>
        s.UserExcluded ? "excluded by user (DA_Exclude)"
        : !s.Enclosed ? "not enclosed"
        : s.ExteriorGlazing == 0 ? "no windows"
        : "not analysable";

    private static HashSet<string> SelectedSpaces(UIDocument uidoc, Document doc)
    {
        var result = new HashSet<string>();
        foreach (var id in uidoc.Selection.GetElementIds())
        {
            switch (doc.GetElement(id))
            {
                case Space space:
                    result.Add(space.UniqueId);
                    break;
                case SpaceTag { Space: { } tagged }:
                    result.Add(tagged.UniqueId);
                    break;
            }
        }

        return result;
    }
}

/// <summary>Runs the Worker in the background and writes its results back on Revit's API thread.</summary>
internal sealed class ResultWriter : IExternalEventHandler
{
    private readonly Document _doc;
    private readonly RunChoices _choices;
    private readonly List<(string UniqueId, string Status, string Reason)> _notAnalysed;
    private readonly double _extractionSeconds;
    private readonly StringBuilder _stderr = new();
    private Process? _process;
    private ProgressWindow? _progress;
    private string? _runFolder;
    private string? _error;
    private bool _cancelled;
    private int _spaceCount;

    public ResultWriter(Document doc, RunChoices choices, List<(string, string, string)> notAnalysed, double extractionSeconds)
    {
        _doc = doc;
        _choices = choices;
        _notAnalysed = notAnalysed;
        _extractionSeconds = extractionSeconds;
    }

    public ExternalEvent? Event { get; set; }

    public string GetName() => "Early Stage Daylight: write results";

    public void Start(UIApplication uiapp, JobDefinition job)
    {
        _spaceCount = job.Spaces.Count;
        var jobsFolder = Path.Combine(RunOptions.DefaultRoot, "jobs");
        Directory.CreateDirectory(jobsFolder);
        var jobPath = Path.Combine(jobsFolder, $"{DateTime.Now:yyyyMMdd-HHmmss}.json");
        File.WriteAllText(jobPath, JsonSerializer.Serialize(job, Json.Options));

        _progress = new ProgressWindow(uiapp, $"Early Stage Daylight – Live ({_spaceCount} Spaces)", Cancel);
        _progress.Show();

        var psi = new ProcessStartInfo(AddinPaths.WorkerExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("--job");
        psi.ArgumentList.Add(jobPath);

        Task.Run(async () =>
        {
            try
            {
                using var process = new Process { StartInfo = psi };
                process.OutputDataReceived += (_, e) => OnLine(e.Data);
                process.ErrorDataReceived += (_, e) =>
                {
                    if (e.Data is not null)
                    {
                        lock (_stderr)
                        {
                            _stderr.AppendLine(e.Data);
                        }
                    }
                };
                process.Start();
                _process = process;
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                await process.WaitForExitAsync().ConfigureAwait(false);
                if (!_cancelled && _runFolder is null)
                {
                    _error ??= $"The Worker stopped (exit code {process.ExitCode}). {_stderr.ToString().Trim()}";
                }
            }
            catch (Exception ex)
            {
                _error = ex.Message;
            }
            finally
            {
                _process = null;
                _progress?.Close();
                Event?.Raise();
            }
        });
    }

    private void Cancel()
    {
        _cancelled = true;
        try
        {
            _process?.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
    }

    private void OnLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line) || line[0] != '{')
        {
            return;
        }

        try
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            switch (root.GetProperty("type").GetString())
            {
                case "progress":
                    var stage = root.GetProperty("stage").GetString() ?? "";
                    var fraction = root.GetProperty("fraction").GetDouble();
                    var (from, to, text) = stage switch
                    {
                        "weather" => (0.00, 0.03, "Reading the weather file"),
                        "sky" => (0.03, 0.08, "Sky matrix"),
                        "scene" => (0.08, 0.12, "Building the Radiance scene"),
                        "rcontrib" => (0.12, 0.95, "Tracing daylight"),
                        "metrics" => (0.95, 0.99, "Calculating sDA"),
                        _ => (1.0, 1.0, "Finishing"),
                    };
                    _progress?.Report(from + ((to - from) * fraction), $"{text}…  ({_spaceCount} Spaces)");
                    break;
                case "result":
                    _runFolder = root.GetProperty("runFolder").GetString();
                    break;
                case "error":
                    _error = root.GetProperty("message").GetString();
                    break;
            }
        }
        catch (JsonException)
        {
            // Not a JSON line; ignore.
        }
    }

    /// <summary>Runs on Revit's API thread after the Worker has finished.</summary>
    public void Execute(UIApplication app)
    {
        try
        {
            if (_cancelled)
            {
                TaskDialog.Show("Early Stage Daylight", "The analysis was cancelled. Nothing was written.");
                return;
            }

            if (_error is not null || _runFolder is null)
            {
                TaskDialog.Show("Early Stage Daylight", $"The analysis failed: {_error ?? "no result"}");
                return;
            }

            if (!_doc.IsValidObject)
            {
                TaskDialog.Show("Early Stage Daylight", $"The project was closed before the analysis finished. Results are in {_runFolder}.");
                return;
            }

            var run = RunResult.Load(Path.Combine(_runFolder, "results.json"));
            string report;
            try
            {
                report = Write(run);
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Early Stage Daylight", $"The analysis finished, but the results could not be written to the Spaces:\n{ex.Message}\n\nResults are in {_runFolder}.");
                return;
            }

            var counts = run.Spaces.GroupBy(s => s.Category).ToDictionary(g => g.Key, g => g.Count());
            ReportWindow.Show(
                app,
                "Early Stage Daylight – Results",
                $"{run.Spaces.Count} Spaces analysed: {counts.GetValueOrDefault(DaylightCategory.Passed)} Passed, " +
                $"{counts.GetValueOrDefault(DaylightCategory.Uncertain)} Uncertain, {counts.GetValueOrDefault(DaylightCategory.Underperforming)} Underperforming.",
                report);
        }
        finally
        {
            RunLiveCommand.Finished();
        }
    }

    private string Write(RunResult run)
    {
        var sb = new StringBuilder();
        var tagsPlaced = 0;
        var missing = 0;
        var cleared = 0;
        var analysedSpaces = new List<Space>();

        using (var t = WarningSwallower.Start(_doc, "Early Stage Daylight: write results", out _))
        {
            foreach (var r in run.Spaces)
            {
                if (_doc.GetElement(r.Id) is Space space)
                {
                    SpaceParameters.WriteResults(space, ResultParameters.Analysed(r, run));
                    analysedSpaces.Add(space);
                }
                else
                {
                    missing++;
                }
            }

            foreach (var (uid, status, reason) in _notAnalysed)
            {
                if (_doc.GetElement(uid) is Space space)
                {
                    SpaceParameters.WriteResults(space, ResultParameters.NotAnalysed(status, reason, run.Started, run.Preset, run.Engine));
                    cleared++;
                }
            }

            var settings = ProjectSettings.Load(_doc) with { PlanViews = _choices.PlanViews, PlaceTags = _choices.PlaceTags };
            settings.Save(_doc);

            if (_choices.PlaceTags)
            {
                try
                {
                    tagsPlaced = TagPlacer.Place(_doc, analysedSpaces, _choices.PlanViews, sb);
                }
                catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
                {
                    sb.AppendLine($"⚠ Tags could not be placed: {ex.Message}");
                }
            }

            t.Commit();
        }

        sb.Insert(0, BuildSummary(run, tagsPlaced, missing, cleared));
        return sb.ToString();
    }

    private string BuildSummary(RunResult run, int tagsPlaced, int missing, int cleared)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Preset: {run.Preset} ({run.RadianceParameters}, grid {run.GridSpacing} m)   Engine: {run.Engine}   Weather: {run.WeatherFile}");
        sb.AppendLine($"Time: extraction {_extractionSeconds:0.0} s + analysis {run.TimingsSeconds.GetValueOrDefault("total"):0.0} s");
        sb.AppendLine($"Results written to {run.Spaces.Count - missing} Spaces. Not analysed in scope (results cleared): {cleared}. Tags placed: {tagsPlaced}.");
        if (missing > 0)
        {
            sb.AppendLine($"⚠ {missing} Space(s) were deleted during the run.");
        }

        sb.AppendLine($"Run folder: {_runFolder}");
        sb.AppendLine();
        foreach (var s in run.Spaces.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
        {
            var group = s.Group is null ? "" : $"   zone {s.Group} (own {s.OwnSdaPercent}%)";
            sb.AppendLine($"  {s.Name,-36} {s.SdaPercent,4}%  {s.Category,-16} {s.Usage}{group}");
        }

        foreach (var (uid, status, reason) in _notAnalysed.OrderBy(n => n.Reason))
        {
            var label = _doc.GetElement(uid) is Space sp ? $"{SpaceParameters.Number(sp)} {SpaceParameters.Name(sp)}".Trim() : uid;
            sb.AppendLine($"  {label,-36}    –   {status} – {reason}");
        }

        sb.AppendLine();
        return sb.ToString();
    }
}

/// <summary>Places the Early Stage Daylight Space tag in the chosen plan views.</summary>
internal static class TagPlacer
{
    /// <summary>Type of ING_Tag_Space_2,0_Dagslys that shows ING_DA_sDA.</summary>
    public const string SdaTypeName = "Space Name, Number, sDA";

    /// <returns>Number of tags placed.</returns>
    public static int Place(Document doc, IReadOnlyList<Space> spaces, IReadOnlyList<string> viewIds, StringBuilder log)
    {
        var familyName = Path.GetFileNameWithoutExtension(AddinPaths.SpaceTagFamily);
        var family = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(f => f.Name == familyName);
        // The family has a "…, sDA" and a "…, 10pct" type; the analysis result is the sDA one.
        var symbols = family?.GetFamilySymbolIds().Select(id => doc.GetElement(id)).OfType<FamilySymbol>().ToList() ?? [];
        var symbol = symbols.FirstOrDefault(s => s.Name == SdaTypeName)
            ?? symbols.FirstOrDefault(s => s.Name.EndsWith("sDA", StringComparison.OrdinalIgnoreCase))
            ?? symbols.FirstOrDefault(s => !s.Name.Contains("10pct", StringComparison.OrdinalIgnoreCase));
        if (symbol is null)
        {
            log.AppendLine($"⚠ Tags not placed: the family {familyName} with the type \"{SdaTypeName}\" is not loaded. Run Setup.");
            return 0;
        }

        var symbolId = symbol.Id;

        var placed = 0;
        foreach (var uid in viewIds)
        {
            if (doc.GetElement(uid) is not ViewPlan { GenLevel: not null } view)
            {
                continue;
            }

            // SpaceTag cannot be used with OfClass (it is not a native Revit class): filter by category instead.
            // A Space that already has a tag of this family (either type) is not tagged again.
            var ours = new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_MEPSpaceTags).WhereElementIsNotElementType().OfType<SpaceTag>()
                .Where(t => t.GetTypeId() == symbolId || (doc.GetElement(t.GetTypeId()) as FamilySymbol)?.FamilyName == familyName)
                .ToList();
            var tagged = ours.Select(t => t.Space?.Id).Where(id => id is not null).ToHashSet();
            var otherType = ours.Count(t => t.GetTypeId() != symbolId);

            var onLevel = spaces.Where(s => s.LevelId == view.GenLevel.Id).ToList();
            var before = placed;
            foreach (var space in onLevel.Where(s => !tagged.Contains(s.Id)))
            {
                if (space.Location is not LocationPoint lp)
                {
                    continue;
                }

                var tag = doc.Create.NewSpaceTag(space, new UV(lp.Point.X, lp.Point.Y), view);
                if (tag is not null)
                {
                    tag.ChangeTypeId(symbolId);
                    placed++;
                }
            }

            log.AppendLine($"Tags in \"{view.Name}\": {placed - before} placed, {onLevel.Count(s => tagged.Contains(s.Id))} already there ({onLevel.Count} analysed Spaces on {view.GenLevel.Name})." +
                (otherType > 0 ? $" {otherType} existing tag(s) use another type than \"{SdaTypeName}\" and were left unchanged." : ""));
        }

        if (viewIds.Count == 0)
        {
            log.AppendLine("No plan views chosen, so no tags were placed.");
        }

        return placed;
    }
}
