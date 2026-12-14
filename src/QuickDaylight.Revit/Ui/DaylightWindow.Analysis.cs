using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Output;
using QuickDaylight.Core.Store;
using QuickDaylight.Revit.Model;
using Grid = System.Windows.Controls.Grid;
using Visibility = System.Windows.Visibility;
using WColor = System.Windows.Media.Color;

namespace QuickDaylight.Revit.Ui;

internal sealed partial class DaylightWindow
{
    private const string Outdated = "Outdated";

    private static readonly string[] Categories = [nameof(DaylightCategory.Passed), nameof(DaylightCategory.Uncertain), nameof(DaylightCategory.Underperforming)];

    private UIElement AnalysisPanel()
    {
        var p = NewPanel();
        p.Children.Add(Theme.Section("Level", first: true));
        p.Children.Add(LevelPicker());
        p.Children.Add(Theme.Muted("The rooms of this level are analysed; the whole building is the geometry (other storeys and wings shade)."));

        // Rooms: selection and select-by-result (replaces "Verify uncertain").
        var rooms = _plan.Data?.Rooms ?? [];
        var selected = rooms.Where(r => _plan.Selected.Contains(r.Id)).ToList();
        p.Children.Add(Theme.Section("Rooms"));
        p.Children.Add(Theme.Text(selected.Count == 0
            ? $"{rooms.Count(r => r.Analysable)} analysable rooms on this level. None selected."
            : selected.Count == 1 ? Describe(selected[0]) : $"{selected.Count} rooms selected ({selected.Count(r => r.Analysable)} analysable)."));
        var all = Theme.Secondary("Select all");
        all.Click += (_, _) => _plan.SetSelection(rooms.Where(r => r.Analysable).Select(r => r.Id), additive: false);
        var none = Theme.Secondary("Clear");
        none.Click += (_, _) => _plan.ClearSelection();
        p.Children.Add(Theme.Row(all, none));

        p.Children.Add(Theme.Section("Results on this level"));
        foreach (var category in Categories.Append("").Append(Outdated))
        {
            var ids = rooms.Where(r => r.Analysable && (category.Length == 0
                    ? !_current.ContainsKey(r.Id) && !_stale.Contains(r.Id)
                    : category == Outdated ? _stale.Contains(r.Id)
                    : _current.TryGetValue(r.Id, out var x) && x.Category == category))
                .Select(r => r.Id).ToList();
            if (category == Outdated && ids.Count == 0)
            {
                continue;
            }

            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var select = Theme.Secondary("Select");
            select.Padding = new Thickness(8, 1, 8, 1);
            select.MinWidth = 0;
            select.IsEnabled = ids.Count > 0;
            select.Click += (_, _) => _plan.SetSelection(ids, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            DockPanel.SetDock(select, Dock.Right);
            row.Children.Add(select);
            var swatch = category == Outdated ? Theme.Swatch(PlanView.OutdatedColor) : Theme.Swatch(PlanView.CategoryColor(category.Length == 0 ? null : category));
            var label = Theme.Row(swatch, Theme.Text($"{(category.Length == 0 ? "Not run yet" : category == Outdated ? "Outdated (model changed)" : category)}: {ids.Count}"));
            label.Margin = new Thickness(0);
            row.Children.Add(label);
            p.Children.Add(row);
        }

        p.Children.Add(Theme.Muted("Tip: select the Uncertain rooms and run them with the Documentation template."));

        p.Children.Add(Theme.Section("Point daylight autonomy"));
        p.Children.Add(BandLegend());

        p.Children.Add(SettingsSection());

        // Run.
        p.Children.Add(Theme.Section("Run"));
        var name = new TextBox();
        p.Children.Add(Theme.Field("Run name", name, 90, "Optional, e.g. \"Option A – larger windows\". Named runs are kept until deleted."));
        var levelRooms = rooms.Count(r => r.Analysable);
        var selectedRooms = selected.Count(r => r.Analysable);
        var runLevel = Theme.Primary($"Run level ({levelRooms})");
        var runSelected = Theme.Secondary($"Run selected ({selectedRooms})");
        runLevel.IsEnabled = _worker is null && levelRooms > 0;
        runSelected.IsEnabled = _worker is null && selectedRooms > 0;
        runLevel.Click += async (_, _) => await RunAsync(rooms.Where(r => r.Analysable).Select(r => r.Id).ToHashSet(), name.Text);
        runSelected.Click += async (_, _) => await RunAsync(selected.Where(r => r.Analysable).Select(r => r.Id).ToHashSet(), name.Text);
        p.Children.Add(Theme.Row(runLevel, runSelected));
        var chooseFromTable = Theme.Secondary("Select from table…");
        chooseFromTable.IsEnabled = _worker is null && _extraction.Report.AnalysableCount > 0;
        chooseFromTable.Click += async (_, _) =>
        {
            var levels = LevelOfSpace();
            var rows = _extraction.Spaces.Where(space => space.Analysable)
                .Select(space => new AnalysisSpaceRow(space.Space.UniqueId, SpaceParameters.Number(space.Space),
                    SpaceParameters.Name(space.Space), levels[space.Space.UniqueId]?.Name ?? "",
                    _plan.Selected.Contains(space.Space.UniqueId))).ToList();
            if (AnalysisSpacePicker.Select(_window, _source.ZoneNames, rows) is { } ids)
            {
                await RunAsync(ids, name.Text);
            }
        };
        p.Children.Add(chooseFromTable);
        p.Children.Add(Theme.Muted("The analysis runs in a separate process; the result is kept on this PC and shown in the plan. " +
                                   $"Changes of {RoomChange.NoiseTolerance} points or less count as unchanged (run-to-run noise)."));
        return p;
    }

    private string Describe(PlanRoom room)
    {
        if (!room.Analysable)
        {
            return $"{room.Label}: not analysed ({room.Reason}).";
        }

        if (_latest.Rooms.TryGetValue(room.Id, out var old) && _stale.Contains(room.Id))
        {
            return $"{room.Label}: the result of {old.Result.Started.LocalDateTime:dd-MM-yyyy HH:mm} ({old.SdaPercent} %) is outdated – the model has changed since. Run again.";
        }

        if (!_current.TryGetValue(room.Id, out var r))
        {
            return $"{room.Label}: not run yet.";
        }

        var change = RoomChange.Between(ResultStore.PreviousOf(r, _runs), r);
        return $"{room.Label}: sDA {r.SdaPercent} % ({r.Category}), {r.Result.Started.LocalDateTime:dd-MM-yyyy HH:mm}, {TemplateOf(r)}. Change: {change.Text}.";
    }

    private static string TemplateOf(StoredRoom r) => r.Template.Length > 0 ? r.Template : r.Result.Preset;

    private UIElement BandLegend()
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        var picker = new ComboBox
        {
            ItemsSource = Enum.GetValues<HeatmapPalette>(),
            SelectedItem = _plan.HeatmapPalette,
        };
        foreach (var _ in HeatmapBands.All)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        }

        void ShowBands(HeatmapPalette palette)
        {
            grid.Children.Clear();
            foreach (var band in HeatmapBands.ForPalette(palette))
            {
                var cell = new Border
                {
                    Height = 14,
                    Background = Theme.Brush(WColor.FromRgb(band.Color.R, band.Color.G, band.Color.B)),
                    ToolTip = $"{band.FromPercent}–{band.ToPercent} %",
                };
                Grid.SetColumn(cell, band.Index);
                grid.Children.Add(cell);
            }
        }

        ShowBands(_plan.HeatmapPalette);
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is HeatmapPalette palette && palette != _plan.HeatmapPalette)
            {
                try
                {
                    LocalStore.SaveHeatmapPalette(_store, palette);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    picker.SelectedItem = _plan.HeatmapPalette;
                    Status($"Heatmap palette could not be saved: {ex.Message}");
                    return;
                }
                _plan.HeatmapPalette = palette;
                ShowBands(palette);
            }
        };

        var labels = new DockPanel();
        var left = Theme.Muted("0 %");
        var right = Theme.Muted("100 % of the hours ≥ threshold");
        DockPanel.SetDock(left, Dock.Left);
        right.HorizontalAlignment = HorizontalAlignment.Right;
        labels.Children.Add(left);
        labels.Children.Add(right);
        var stack = new StackPanel();
        stack.Children.Add(Theme.Field("Palette", picker));
        stack.Children.Add(grid);
        stack.Children.Add(labels);
        return stack;
    }

    // ------------------------------------------------------------------ settings

    private UIElement SettingsSection()
    {
        var s = new StackPanel();
        var template = AnalysisTemplate.Get(_settings.Template);
        s.Children.Add(Theme.Section("Settings"));
        var templates = new ComboBox { ItemsSource = AnalysisTemplate.All.Select(t => t.Name).ToList(), SelectedIndex = AnalysisTemplate.All.ToList().IndexOf(template), Padding = new Thickness(6, 3, 6, 3) };
        templates.SelectionChanged += (_, _) =>
        {
            ApplyAnalysisSettings(AnalysisTemplate.All[templates.SelectedIndex].Values with { EngineMode = _settings.EngineMode });
        };
        s.Children.Add(Theme.Field("Template", templates, 130));
        var modified = template.Modified(_settings);
        s.Children.Add(Theme.Muted(modified.Count == 0
            ? template == AnalysisTemplate.EarlyStage ? "Quick design runs." : "Finer runs for daylight documentation."
            : $"Modified from the template: {string.Join(", ", modified)}."));
        s.Children.Add(Theme.Muted(template == AnalysisTemplate.Documentation && modified.Count == 0
            ? QuickDaylight.Core.Disclaimer.DocumentationText
            : QuickDaylight.Core.Disclaimer.Text));

        var engine = new ComboBox
        {
            ItemsSource = new[] { "Auto", "Force CPU", "Force GPU" },
            SelectedIndex = (int)_settings.EngineMode,
        };
        engine.SelectionChanged += (_, _) =>
        {
            if (engine.SelectedIndex >= 0)
            {
                _settings = _settings with { EngineMode = (RayEngineMode)engine.SelectedIndex };
                SaveUiState();
            }
        };
        s.Children.Add(Theme.Field("Engine", engine, 130,
            "Auto checks Accelerad and falls back to CPU. Force GPU reports a failure if Accelerad cannot run."));

        var borrowed = new CheckBox
        {
            Content = "Beregn med lånt dagslys",
            IsChecked = _settings.IncludeBorrowedDaylight,
            IsEnabled = _worker is null,
            Margin = new Thickness(0, 6, 0, 4),
            ToolTip = "Tillad dagslys gennem glas mellem to rum.",
        };
        borrowed.Checked += (_, _) => ApplyAnalysisSettings(_settings with { IncludeBorrowedDaylight = true });
        borrowed.Unchecked += (_, _) => ApplyAnalysisSettings(_settings with { IncludeBorrowedDaylight = false });
        s.Children.Add(borrowed);

        var v = template.Values;
        s.Children.Add(NumberField("Grid spacing (m)", _settings.GridSpacing, v.GridSpacing, 0.1, 2, x => _settings with { GridSpacing = x }));
        s.Children.Add(NumberField("Ambient bounces -ab", _settings.AmbientBounces, v.AmbientBounces, 1, 8, x => _settings with { AmbientBounces = (int)Math.Round(x) }));
        s.Children.Add(NumberField("Ambient divisions -ad", _settings.AmbientDivisions, v.AmbientDivisions, 128, 65536, x => _settings with { AmbientDivisions = (int)Math.Round(x) }));
        s.Children.Add(NumberField("Limit weight -lw", _settings.LimitWeight, v.LimitWeight, 1e-6, 0.1, x => _settings with { LimitWeight = x }, "0.###e0"));
        s.Children.Add(NumberField("Edge zone (m)", _settings.EdgeOffset, v.EdgeOffset, 0, 2, x => _settings with { EdgeOffset = x }));
        s.Children.Add(NumberField("Threshold (lux)", _settings.IlluminanceThreshold, v.IlluminanceThreshold, 50, 2000, x => _settings with { IlluminanceThreshold = x }));
        s.Children.Add(NumberField("Ground reflectance", _settings.GroundReflectance, v.GroundReflectance, 0, 1, x => _settings with { GroundReflectance = x }));
        if (modified.Count > 0)
        {
            var reset = Theme.Secondary("Reset to template");
            reset.Click += (_, _) =>
            {
                ApplyAnalysisSettings(template.Values with { EngineMode = _settings.EngineMode });
            };
            s.Children.Add(Theme.Row(reset));
        }

        return s;
    }

    private void ApplyAnalysisSettings(AnalysisSettings settings)
    {
        var borrowedDaylightChanged = settings.IncludeBorrowedDaylight != _settings.IncludeBorrowedDaylight;
        _settings = settings;
        SaveUiState();
        if (borrowedDaylightChanged)
        {
            UpdateFingerprints();
            _preview.RefreshResults();
            RefreshPlan(fit: false);
        }
        RefreshPanel();
    }

    /// <summary>A number box: applied on Enter or leaving the field; marked when it differs from the template.</summary>
    private UIElement NumberField(string label, double value, double templateValue, double min, double max, Func<double, AnalysisSettings> apply, string format = "0.###")
    {
        var box = new TextBox { Text = value.ToString(format, CultureInfo.InvariantCulture), Width = 90, HorizontalAlignment = HorizontalAlignment.Left };
        var differs = Math.Abs(value - templateValue) > Math.Abs(templateValue) * 1e-9 + 1e-12;
        if (differs)
        {
            box.BorderBrush = Theme.Brush(Theme.LightTaupe);
            box.BorderThickness = new Thickness(2);
            box.ToolTip = $"Template: {templateValue.ToString(format, CultureInfo.InvariantCulture)}";
        }

        void Commit()
        {
            if (!double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) || x < min || x > max)
            {
                box.Text = value.ToString(format, CultureInfo.InvariantCulture);
                Status($"{label}: enter a value between {min.ToString(CultureInfo.InvariantCulture)} and {max.ToString(CultureInfo.InvariantCulture)}.");
                return;
            }

            if (Math.Abs(x - value) > Math.Abs(value) * 1e-9 + 1e-12)
            {
                _settings = apply(x);
                SaveUiState();
                _window.Dispatcher.BeginInvoke(RefreshPanel); // after the focus change that triggered this
            }
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
            }
        };
        box.LostKeyboardFocus += (_, _) => Commit();
        return Theme.Field(label, box, 150);
    }

    // ------------------------------------------------------------------ run

    /// <summary>Runs the given Spaces (plus the other Spaces of their merge groups) and keeps the result in the store.</summary>
    private async Task RunAsync(HashSet<string> ids, string? runName)
    {
        if (_worker is not null || ids.Count == 0)
        {
            return;
        }

        if (!File.Exists(AddinPaths.WorkerExe))
        {
            Status($"The Worker is missing: {AddinPaths.WorkerExe}");
            return;
        }

        var groups = _extraction.Spaces.Where(s => ids.Contains(s.Space.UniqueId) && s.MergeGroup is not null).Select(s => s.MergeGroup).ToHashSet();
        var scope = _extraction.Spaces
            .Where(s => s.Analysable && (ids.Contains(s.Space.UniqueId) || (s.MergeGroup is not null && groups.Contains(s.MergeGroup))))
            .Select(s => s.Space.UniqueId).ToHashSet();
        var job = _settings.ApplyTo(_extraction.Job with
        {
            Name = string.IsNullOrWhiteSpace(runName) ? "dagslys" : runName.Trim(),
            Spaces = _extraction.Job.Spaces.Where(s => scope.Contains(s.Id)).ToList(),
        });
        var template = _settings.Label;
        var levelOf = LevelOfSpace();
        var levels = scope.Select(id => levelOf.GetValueOrDefault(id)).Where(level => level is not null)
            .DistinctBy(level => level!.UniqueId).ToList();
        var levelName = levels.Count > 1 ? $"Multiple levels ({levels.Count})" : levels.FirstOrDefault()?.Name ?? "";
        var building = _buildingFingerprint; // the model the run is computed on
        var roomPrints = _roomFingerprints;

        _worker = new WorkerProcess();
        _worker.Progress += (f, text) => _window.Dispatcher.BeginInvoke(() =>
        {
            _progress.Value = f;
            Status(text);
        });
        _progress.Value = 0;
        _progress.Visibility = Visibility.Visible;
        _cancel.Visibility = Visibility.Visible;
        RefreshPanel();
        Status($"Starting: {job.Spaces.Count} {_source.ZoneNames}, {template}…");
        var started = DateTime.Now;
        try
        {
            WorkerProcess.Cleanup(null);
            var folder = await _worker.RunAsync(job, job.Spaces.Count);
            if (_closed)
            {
                return; // the window (and the command's Revit API context) is gone; the run folder has the result
            }

            var run = RunResult.Load(Path.Combine(folder, "results.json"));
            var stored = new StoredRun
            {
                RunId = run.RunId,
                Started = run.Started,
                Name = string.IsNullOrWhiteSpace(runName) ? null : runName.Trim(),
                Preset = run.Preset,
                Engine = run.Engine,
                IncludeBorrowedDaylight = run.IncludeBorrowedDaylight,
                RadianceParameters = run.RadianceParameters,
                GridSpacing = run.GridSpacing,
                WeatherFile = run.WeatherFile,
                Level = levelName,
                Template = template,
                GlassSchedule = run.GlassSchedule,
                GlazingPanelOverrides = run.GlazingPanelOverrides,
                Rooms = run.Spaces.Select(s => StoredRoom.From(s, run, levelOf.GetValueOrDefault(s.Id)?.Name ?? "") with
                {
                    Template = template,
                    BuildingFingerprint = building,
                    RoomFingerprint = roomPrints.GetValueOrDefault(s.Id, ""),
                }).ToList(),
            };
            var changes = _store.Save(stored, LocalStore.ModelInfo(_doc));
            WriteRunReport(folder, stored, changes, run.EngineDetail);
            LoadStore();
            _preview.RefreshResults();
            RefreshPlan(fit: false);

            var counts = run.Spaces.GroupBy(s => s.Category).ToDictionary(g => g.Key, g => g.Count());
            var up = changes.Count(c => c.Delta > RoomChange.NoiseTolerance);
            var down = changes.Count(c => c.Delta < -RoomChange.NoiseTolerance);
            Status($"Finished in {(DateTime.Now - started).TotalSeconds:0} s ({run.Engine}): {run.Spaces.Count} {_source.ZoneNames} – {counts.GetValueOrDefault(DaylightCategory.Passed)} Passed, " +
                   $"{counts.GetValueOrDefault(DaylightCategory.Uncertain)} Uncertain, {counts.GetValueOrDefault(DaylightCategory.Underperforming)} Underperforming. " +
                   $"Since the previous run: {up} better, {down} worse, {changes.Count(c => c.WithinNoise)} unchanged (±{RoomChange.NoiseTolerance}), {changes.Count(c => c.PreviousSda is null)} new.");
        }
        catch (WorkerException ex)
        {
            Status(ex.Cancelled ? "The analysis was cancelled." : $"The analysis failed: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Status($"The analysis finished, but its result could not be read or kept: {ex.Message}");
        }
        catch (Exception ex)
        {
            // Called from a button (async void): never let an exception reach Revit.
            Status($"The analysis failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _worker = null;
            _progress.Visibility = Visibility.Collapsed;
            _cancel.Visibility = Visibility.Collapsed;
            RefreshPanel();
        }
    }

    /// <summary>report.txt in the run folder (read after a test round, like the classic Run's report).</summary>
    private void WriteRunReport(string folder, StoredRun run, List<RoomChange> changes, string? engineDetail)
    {
        var byId = changes.ToDictionary(c => c.Id);
        var sb = new StringBuilder();
        var counts = run.Rooms.GroupBy(r => r.Category).ToDictionary(g => g.Key, g => g.Count());
        sb.AppendLine($"{run.Rooms.Count} {_source.ZoneNames} analysed: {counts.GetValueOrDefault("Passed")} Passed, {counts.GetValueOrDefault("Uncertain")} Uncertain, {counts.GetValueOrDefault("Underperforming")} Underperforming.");
        sb.AppendLine();
        sb.AppendLine($"Template: {run.Template} ({run.RadianceParameters}, grid {run.GridSpacing} m)   Engine: {run.Engine}   Weather: {run.WeatherFile}");
        if (run.IncludeBorrowedDaylight is { } borrowedDaylight)
        {
            sb.AppendLine($"Borrowed daylight through interior glazing: {(borrowedDaylight ? "included" : "excluded")}");
        }
        if (!string.IsNullOrWhiteSpace(engineDetail))
        {
            sb.AppendLine(engineDetail);
        }

        sb.AppendLine($"Level: {(run.Level.Length > 0 ? run.Level : "–")}   Run name: {run.Name ?? "–"}   (Dagslys window; nothing written to the model)");
        sb.AppendLine($"Run folder: {folder}");
        sb.AppendLine();
        if (run.GlassSchedule.Count > 0)
        {
            sb.AppendLine("Glass in the extracted model");
            foreach (var glass in run.GlassSchedule)
            {
                sb.AppendLine($"{glass.Name}  LT {glass.Lt:0.00}  ({glass.Elements} element(s))");
            }

            sb.AppendLine();
        }

        if (run.GlazingPanelOverrides.Count > 0)
        {
            sb.AppendLine("Glazing panel overrides in the analysis model");
            foreach (var correction in run.GlazingPanelOverrides)
            {
                var glass = correction.Lt is { } lt ? $"{correction.GlassType} (LT {lt:0.00})" : correction.GlassType;
                sb.AppendLine($"{correction.Scope} · {correction.FamilyType} · {correction.Panel} · {glass} · {correction.Windows} windows");
            }

            sb.AppendLine();
        }

        sb.AppendLine($"  {_source.ZoneName,-36} {"sDA",5}  {"Category",-16} {"Usage",-11} Change since its previous run");
        foreach (var r in run.Rooms.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
        {
            var change = byId.TryGetValue(r.Id, out var c) ? c.Text : "";
            var group = r.Group is null ? "" : $"   zone {r.Group} (own {r.OwnSdaPercent}%)";
            sb.AppendLine($"  {r.Name,-36} {r.SdaPercent,4}%  {r.Category,-16} {r.Usage,-11} {change}{group}");
        }

        sb.AppendLine();
        sb.AppendLine(QuickDaylight.Core.Disclaimer.ForResults(run.Rooms.Select(room => room.IsDocumentation)));

        try
        {
            File.WriteAllText(Path.Combine(folder, "report.txt"), sb.ToString(), new UTF8Encoding(true));
        }
        catch (IOException)
        {
        }
    }
}
