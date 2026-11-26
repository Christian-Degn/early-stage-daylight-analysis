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
using QuickDaylight.Core.Store;
using QuickDaylight.Radiance;
using QuickDaylight.Revit.Model;
using QuickDaylight.Revit.Ui;

namespace QuickDaylight.Revit.Commands;

/// <summary>
/// Shared flow of Run (Live) and Verify uncertain: extracts the analysis model, runs the out-of-process Worker while
/// Revit stays usable, then writes the results, heatmaps, category views and tags through an ExternalEvent
/// (brief sections 7–8).
/// </summary>
public abstract class RunCommandBase : IExternalCommand
{
    private static ResultWriter? _running;

    protected abstract Preset Preset { get; }

    /// <summary>The default scope when nothing is selected: all analysable Spaces (Live) or the Uncertain ones (Verify).</summary>
    private protected abstract (string Label, Func<ExtractedSpace, bool> Filter) DefaultScope { get; }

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

        // Scope: selected Spaces (or Spaces of selected tags), extended to their merge groups; otherwise the default.
        var selectedIds = SelectedSpaces(uiapp.ActiveUIDocument, doc);
        var (defaultLabel, defaultFilter) = DefaultScope;
        var defaultScope = WithGroups(extraction.Spaces, extraction.Spaces.Where(defaultFilter).Select(s => s.Space.UniqueId).ToHashSet());
        var selectedScope = WithGroups(extraction.Spaces, selectedIds);

        var views = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
            .Where(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan && v.GenLevel is not null && !v.Name.EndsWith(CategoryViews.Suffix, StringComparison.Ordinal))
            .OrderBy(v => v.GenLevel.ProjectElevation).ThenBy(v => v.Name)
            .Select(v => new PlanViewChoice(v.UniqueId, $"{v.GenLevel.Name}  –  {v.Name}", settings.PlanViews.Contains(v.UniqueId)))
            .ToList();

        // Levels with Spaces in the default scope; the active plan view's level is suggested.
        var levelOf = extraction.Spaces.ToDictionary(s => s.Space.UniqueId, s => doc.GetElement(s.Space.LevelId) as Level);
        var levels = extraction.Spaces.Where(s => s.Analysable && defaultFilter(s))
            .GroupBy(s => levelOf[s.Space.UniqueId])
            .Where(g => g.Key is not null)
            .OrderBy(g => g.Key!.ProjectElevation)
            .Select(g => new LevelChoice(g.Key!.UniqueId, g.Key.Name, g.Count()))
            .ToList();
        var suggested = (uiapp.ActiveUIDocument.ActiveView as ViewPlan)?.GenLevel?.UniqueId;

        var choices = RunDialog.Show(
            uiapp,
            Preset.Name,
            $"{defaultLabel} ({defaultScope.Count(s => s.Analysable)})",
            selectedScope.Count,
            settings,
            views,
            levels,
            suggested);
        if (choices is null)
        {
            return Result.Cancelled;
        }

        var scope = choices.SelectedOnly ? selectedScope
            : choices.Level is { } levelId ? WithGroups(extraction.Spaces, extraction.Spaces.Where(s => defaultFilter(s) && levelOf[s.Space.UniqueId]?.UniqueId == levelId).Select(s => s.Space.UniqueId).ToHashSet())
            : defaultScope;
        var toRun = scope.Where(s => s.Analysable).Select(s => s.Space.UniqueId).ToHashSet();
        if (toRun.Count == 0)
        {
            TaskDialog.Show("Early Stage Daylight", choices.SelectedOnly
                ? "No analysable Spaces in the selection. Run Model check to see why."
                : $"No Spaces to run ({defaultLabel.ToLowerInvariant()}).");
            return Result.Cancelled;
        }

        var job = extraction.Job with
        {
            Preset = Preset.Name,
            Spaces = extraction.Job.Spaces.Where(s => toRun.Contains(s.Id)).ToList(),
        };

        // Spaces in scope that are not analysed get their results cleared and a status with the reason.
        var notAnalysed = scope.Where(s => !s.Analysable).Select(s => (s.Space.UniqueId, Status: s.Enclosed ? SpaceStatus.Excluded : SpaceStatus.Warning, Reason: Reason(s))).ToList();

        var levelNames = levelOf.ToDictionary(kv => kv.Key, kv => kv.Value?.Name ?? "");
        var runLevel = choices.Level is null ? "" : levels.First(l => l.UniqueId == choices.Level).Name;
        var writer = new ResultWriter(doc, choices, notAnalysed, extraction.Report.ExtractionSeconds, Preset.Name, levelNames, runLevel);
        writer.Event = ExternalEvent.Create(writer);
        _running = writer;
        writer.Start(uiapp, job);
        return Result.Succeeded;
    }

    internal static void Finished() => _running = null;

    /// <summary>The given Spaces plus all other Spaces of their merge groups.</summary>
    private static List<ExtractedSpace> WithGroups(List<ExtractedSpace> all, HashSet<string> ids)
    {
        var groups = all.Where(s => ids.Contains(s.Space.UniqueId) && s.MergeGroup is not null).Select(s => s.MergeGroup).ToHashSet();
        return all.Where(s => ids.Contains(s.Space.UniqueId) || (s.MergeGroup is not null && groups.Contains(s.MergeGroup))).ToList();
    }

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

/// <summary>Run (Live): quick analysis of all or selected Spaces.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class RunLiveCommand : RunCommandBase
{
    protected override Preset Preset => Preset.Live;

    private protected override (string Label, Func<ExtractedSpace, bool> Filter) DefaultScope => ("All analysable Spaces", s => s.Analysable);
}

/// <summary>Verify uncertain: re-runs the Uncertain (or selected) Spaces with the finer Verify preset.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class VerifyCommand : RunCommandBase
{
    protected override Preset Preset => Preset.Verify;

    private protected override (string Label, Func<ExtractedSpace, bool> Filter) DefaultScope =>
        ("Uncertain Spaces", s => s.Analysable && SpaceParameters.GetText(s.Space, ParameterSchema.Category) == nameof(DaylightCategory.Uncertain));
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
    private readonly string _preset;
    private readonly Dictionary<string, string> _levelNames;
    private readonly string _runLevel;
    private int _spaceCount;
    private Dictionary<string, RoomChange> _changes = [];
    private string? _storeError;

    public ResultWriter(Document doc, RunChoices choices, List<(string, string, string)> notAnalysed, double extractionSeconds, string preset, Dictionary<string, string> levelNames, string runLevel)
    {
        _levelNames = levelNames;
        _runLevel = runLevel;
        _doc = doc;
        _choices = choices;
        _notAnalysed = notAnalysed;
        _extractionSeconds = extractionSeconds;
        _preset = preset;
    }

    public ExternalEvent? Event { get; set; }

    public string GetName() => "Early Stage Daylight: write results";

    public void Start(UIApplication uiapp, JobDefinition job)
    {
        _spaceCount = job.Spaces.Count;
        var jobsFolder = Path.Combine(RunOptions.DefaultRoot, "jobs");
        Directory.CreateDirectory(jobsFolder);
        Cleanup(ProjectSettings.Load(_doc).LastRunFolder, jobsFolder);
        var jobPath = Path.Combine(jobsFolder, $"{DateTime.Now:yyyyMMdd-HHmmss}.json");
        File.WriteAllText(jobPath, JsonSerializer.Serialize(job, Json.Options));

        _progress = new ProgressWindow(uiapp, $"Early Stage Daylight – {_preset} ({_spaceCount} Spaces)", Cancel);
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
                try
                {
                    File.Delete(jobPath); // the run folder has what is needed
                }
                catch (IOException)
                {
                }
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

    /// <summary>Keeps %LOCALAPPDATA%\QuickDaylight small: last runs only, no working files, no stale job inputs.</summary>
    private static void Cleanup(string? lastRunFolder, string jobsFolder)
    {
        RunStore.Prune(Path.Combine(RunOptions.DefaultRoot, "runs"), RunStore.DefaultKeep, lastRunFolder is null ? null : [lastRunFolder]);
        RunStore.Prune(Path.Combine(RunOptions.DefaultRoot, "diagnostics"), 10, removeWorkingFiles: false);
        RunStore.DeleteOldFiles(jobsFolder, TimeSpan.FromHours(1));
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
            SaveToStore(run);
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
            var heading = $"{run.Spaces.Count} Spaces analysed: {counts.GetValueOrDefault(DaylightCategory.Passed)} Passed, " +
                          $"{counts.GetValueOrDefault(DaylightCategory.Uncertain)} Uncertain, {counts.GetValueOrDefault(DaylightCategory.Underperforming)} Underperforming.";

            // Keep the report with the run, so it can be read later without copying from the window.
            var reportFile = Path.Combine(_runFolder, "report.txt");
            try
            {
                File.WriteAllText(reportFile, heading + Environment.NewLine + Environment.NewLine + report, new UTF8Encoding(true));
            }
            catch (IOException)
            {
                reportFile = null;
            }

            ReportWindow.Show(app, "Early Stage Daylight – Results", heading, report, reportFile);
        }
        finally
        {
            RunCommandBase.Finished();
        }
    }

    /// <summary>Keeps the run in the local result store (no data in the model); a failure here never stops the run.</summary>
    private void SaveToStore(RunResult run)
    {
        try
        {
            var store = LocalStore.For(_doc);
            var stored = new StoredRun
            {
                RunId = run.RunId,
                Started = run.Started,
                Name = _choices.RunName,
                Preset = run.Preset,
                Engine = run.Engine,
                RadianceParameters = run.RadianceParameters,
                GridSpacing = run.GridSpacing,
                WeatherFile = run.WeatherFile,
                Level = _runLevel,
                Rooms = run.Spaces.Select(s => StoredRoom.From(s, run, _levelNames.GetValueOrDefault(s.Id, ""))).ToList(),
            };
            _changes = store.Save(stored, LocalStore.ModelInfo(_doc)).ToDictionary(c => c.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _storeError = ex.Message;
        }
    }

    private string Write(RunResult run)
    {
        var sb = new StringBuilder();
        var tagsPlaced = 0;
        var regions = 0;
        var missing = 0;
        var cleared = 0;
        var analysedSpaces = new List<Space>();
        var settings = ProjectSettings.Load(_doc);
        var previous = new Dictionary<string, PreviousResult>(settings.Previous);

        using (var t = WarningSwallower.Start(_doc, "Early Stage Daylight: write results", out _))
        {
            foreach (var r in run.Spaces)
            {
                if (_doc.GetElement(r.Id) is Space space)
                {
                    previous[r.Id] = PreviousResult.Read(space);
                    SpaceParameters.WriteResults(space, ResultParameters.Analysed(r, run));
                    ResultStorage.Save(space, StoredResult.From(r, run));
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
                    previous[uid] = PreviousResult.Read(space);
                    SpaceParameters.WriteResults(space, ResultParameters.NotAnalysed(status, reason, run.Started, run.Preset, run.Engine));
                    ResultStorage.Clear(space);
                    cleared++;
                }
            }

            settings = settings with
            {
                PlanViews = _choices.PlanViews,
                PlaceTags = _choices.PlaceTags,
                AvfHeatmap = _choices.AvfHeatmap,
                FilledRegionHeatmap = _choices.FilledRegionHeatmap,
                CategoryViews = _choices.CategoryViews,
                Previous = previous,
                LastRunFolder = _runFolder,
            };
            settings.Save(_doc);

            // Plan output. Each part is caught on its own so a problem never undoes the results.
            if (_choices.FilledRegionHeatmap)
            {
                regions = Try(sb, "Heatmap (filled regions)", () => HeatmapPlacer.Place(_doc, run, _choices.PlanViews, sb));
            }

            var tagViews = _choices.PlanViews.ToList();
            if (_choices.CategoryViews)
            {
                tagViews.AddRange(Try(sb, "Category views", () => CategoryViews.Ensure(_doc, _choices.PlanViews, run, sb)) ?? []);
            }

            if (_choices.PlaceTags)
            {
                tagsPlaced = Try(sb, "Tags", () => TagPlacer.Place(_doc, analysedSpaces, tagViews, sb));
            }

            if (_choices.AvfHeatmap)
            {
                Try(sb, "Heatmap display style", () =>
                {
                    AvfHeatmap.PrepareViews(_doc, PlanViews(_choices.PlanViews));
                    return 0;
                });
            }

            t.Commit();
        }

        // The AVF heatmap is not part of the model, so it is drawn after the transaction.
        if (_choices.AvfHeatmap)
        {
            foreach (var view in PlanViews(_choices.PlanViews))
            {
                var shown = Try(sb, $"Heatmap in \"{view.Name}\"", () => AvfHeatmap.Show(_doc, view));
                sb.AppendLine($"Heatmap (display) in \"{view.Name}\": {shown} Spaces. Use Heatmap on/off to show it again after reopening the model.");
            }
        }

        sb.Insert(0, BuildSummary(run, tagsPlaced, regions, missing, cleared));
        return sb.ToString();
    }

    private List<ViewPlan> PlanViews(IEnumerable<string> ids) =>
        ids.Select(id => _doc.GetElement(id)).OfType<ViewPlan>().Where(v => v.GenLevel is not null).ToList();

    private static T? Try<T>(StringBuilder log, string what, Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            log.AppendLine($"⚠ {what} failed: {ex.Message}");
            return default;
        }
    }

    private string BuildSummary(RunResult run, int tagsPlaced, int regions, int missing, int cleared)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Preset: {run.Preset} ({run.RadianceParameters}, grid {run.GridSpacing} m)   Engine: {run.Engine}   Weather: {run.WeatherFile}");
        sb.AppendLine($"Time: extraction {_extractionSeconds:0.0} s + analysis {run.TimingsSeconds.GetValueOrDefault("total"):0.0} s");
        sb.AppendLine($"Results written to {run.Spaces.Count - missing} Spaces. Not analysed in scope (results cleared): {cleared}. Tags placed: {tagsPlaced}. Heatmap regions: {regions}.");
        if (missing > 0)
        {
            sb.AppendLine($"⚠ {missing} Space(s) were deleted during the run.");
        }

        sb.AppendLine($"Run folder: {_runFolder}");
        if (_runLevel.Length > 0 || _choices.RunName is not null)
        {
            sb.AppendLine($"Level: {(_runLevel.Length > 0 ? _runLevel : "–")}   Run name: {_choices.RunName ?? "–"}");
        }

        if (_storeError is not null)
        {
            sb.AppendLine($"⚠ The run could not be kept in the local result store: {_storeError}");
        }

        sb.AppendLine();
        sb.AppendLine($"  {"Space",-36} {"sDA",5}  {"Category",-16} {"Usage",-11} Change since its previous run");
        foreach (var s in run.Spaces.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
        {
            var group = s.Group is null ? "" : $"   zone {s.Group} (own {s.OwnSdaPercent}%)";
            var change = _changes.TryGetValue(s.Id, out var c) ? c.Text : "";
            sb.AppendLine($"  {s.Name,-36} {s.SdaPercent,4}%  {s.Category,-16} {s.Usage,-11} {change}{group}");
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
