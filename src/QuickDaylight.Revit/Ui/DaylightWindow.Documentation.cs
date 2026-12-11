using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickDaylight.Core;
using Autodesk.Revit.DB;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Output;
using QuickDaylight.Core.Store;
using QuickDaylight.Revit.Commands;
using QuickDaylight.Revit.Model;
using CheckBox = System.Windows.Controls.CheckBox;

namespace QuickDaylight.Revit.Ui;

internal sealed partial class DaylightWindow
{
    private UIElement DocumentationPanel()
    {
        var p = NewPanel();
        p.Children.Add(Theme.Section("Level", first: true));
        p.Children.Add(LevelPicker());
        if (_source.IsArk)
        {
            AddReportControls(p, "Export the current Room results as HTML, plan images and Excel.", _current.Count > 0);
            return p;
        }

        p.Children.Add(Theme.Muted("The plan shows each Space's category from its latest result."));
        p.Children.Add(Theme.Row(
            Theme.Row(Theme.Swatch(PlanView.CategoryColor("Passed")), Theme.Text("Passed")),
            Theme.Row(Theme.Swatch(PlanView.CategoryColor("Uncertain")), Theme.Text("  Uncertain")),
            Theme.Row(Theme.Swatch(PlanView.CategoryColor("Underperforming")), Theme.Text("  Underperforming"))));

        // Write to the model: the only place the window changes the model.
        var existing = _current.Values.Where(r => _doc.GetElement(r.Id) is not null).ToList();
        var settings = ProjectSettings.Load(_doc);
        p.Children.Add(Theme.Section("Write to the model"));
        p.Children.Add(Theme.Text($"Writes the latest result of {existing.Count} Spaces (all levels) to the Spaces: sDA, category, status, run date and template, and the point results for the heatmap."));
        if (_stale.Count > 0)
        {
            p.Children.Add(Theme.Muted($"{_stale.Count} outdated result(s) (the model changed after they were computed) are not written. Run them again first."));
        }
        var tags = new CheckBox { Content = "Space tags (sDA %)", IsChecked = settings.PlaceTags, Margin = new Thickness(0, 6, 0, 2) };
        var avf = new CheckBox { Content = "Heatmap (analysis display, fast)", IsChecked = settings.AvfHeatmap, Margin = new Thickness(0, 2, 0, 2) };
        var regions = new CheckBox { Content = "Heatmap as filled regions with legend (saved, for sheets; slower)", IsChecked = settings.FilledRegionHeatmap, Margin = new Thickness(0, 2, 0, 2) };
        var category = new CheckBox { Content = "Category views (copies coloured by category)", IsChecked = settings.CategoryViews, Margin = new Thickness(0, 2, 0, 2) };
        p.Children.Add(tags);
        p.Children.Add(avf);
        p.Children.Add(regions);
        p.Children.Add(category);
        p.Children.Add(Theme.Muted("in these plan views:"));

        var views = new FilteredElementCollector(_doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
            .Where(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan && v.GenLevel is not null && !v.Name.EndsWith(CategoryViews.Suffix, StringComparison.Ordinal))
            .OrderBy(v => v.GenLevel.ProjectElevation).ThenBy(v => v.Name)
            .ToList();
        var levelsWithResults = existing.Select(r => _doc.GetElement(r.Id)).OfType<SpatialElement>().Select(s => s.LevelId).ToHashSet();
        var viewBoxes = new List<(CheckBox Box, ViewPlan View)>();
        var list = new StackPanel();
        foreach (var v in views)
        {
            var box = new CheckBox
            {
                Content = $"{v.GenLevel.Name}  –  {v.Name}",
                IsChecked = settings.PlanViews.Contains(v.UniqueId),
                Margin = new Thickness(4, 1, 0, 1),
                Opacity = levelsWithResults.Contains(v.GenLevel.Id) ? 1 : 0.6,
            };
            viewBoxes.Add((box, v));
            list.Children.Add(box);
        }

        p.Children.Add(new Border
        {
            Child = new ScrollViewer { Content = list, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            BorderBrush = Theme.Brush(Theme.AntiFlash),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4),
        });

        var write = Theme.Primary("Write to model");
        write.IsEnabled = existing.Count > 0 && _worker is null;
        write.Margin = new Thickness(0, 10, 8, 0);
        write.Click += (_, _) => WriteToModel(
            existing,
            new WriteOptions(tags.IsChecked == true, avf.IsChecked == true, regions.IsChecked == true, category.IsChecked == true, viewBoxes.Where(b => b.Box.IsChecked == true).Select(b => b.View.UniqueId).ToList()));
        p.Children.Add(Theme.Row(write));
        p.Children.Add(Theme.Muted("Spaces that cannot be analysed (no windows, not enclosed, excluded) get that status and no sDA. One Revit undo step."));

        AddReportControls(p, "A folder with report.html (print to PDF), plan images with the heatmap and an Excel file, from the results written to the model.", enabled: true);
        return p;
    }

    private void AddReportControls(StackPanel p, string description, bool enabled)
    {
        p.Children.Add(Theme.Section("Report"));
        p.Children.Add(Theme.Text(description));
        var export = Theme.Secondary("Export report…");
        export.IsEnabled = enabled;
        export.Margin = new Thickness(0, 8, 8, 0);
        export.Click += (_, _) => Export();
        p.Children.Add(Theme.Row(export));
    }

    private void WriteToModel(List<StoredRoom> rooms, WriteOptions options)
    {
        if (_source.IsArk)
        {
            return;
        }

        // Each Space keeps the date and template of the run it came from; pruned runs are described by the room itself.
        var results = new List<(SpaceResult, RunResult)>();
        foreach (var group in rooms.GroupBy(r => r.RunId))
        {
            var meta = _runs.FirstOrDefault(r => r.RunId == group.Key) ?? StoredRun.Placeholder(group.First());
            var run = meta.ToRunResult(group);
            results.AddRange(run.Spaces.Select(s => (s, run)));
        }

        var newest = rooms.OrderByDescending(r => r.Result.Started).First();
        var combinedMeta = _runs.FirstOrDefault(r => r.RunId == newest.RunId) ?? StoredRun.Placeholder(newest);
        var combined = combinedMeta.ToRunResult(rooms);
        var notAnalysed = _extraction.Spaces.Where(s => !s.Analysable)
            .Select(s => (s.Space.UniqueId, s.Enclosed ? SpaceStatus.Excluded : SpaceStatus.Warning, Reason(s)))
            .ToList();

        var log = new StringBuilder();
        _window.Cursor = System.Windows.Input.Cursors.Wait;
        try
        {
            if (!SpaceParameters.IsSetUp(_doc) && SetupRunner.Run(_doc) is null)
            {
                Status("Setup failed: Revit did not accept the shared parameters. Nothing was written.");
                return;
            }

            var written = ModelWriter.Write(_doc, results, combined, options, notAnalysed, null, log);
            Status($"Written to the model: {written.Written} Spaces with results, {written.Cleared} without (status only), {written.Tags} tags placed, {written.Regions} heatmap regions.");
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            Status($"Writing to the model failed: {ex.Message}");
            return;
        }
        finally
        {
            _window.Cursor = null;
        }

        if (log.Length > 0)
        {
            ReportWindow.Show(_uiapp, "Dagslys – written to the model", _status.Text, log.ToString());
        }

        RefreshPanel();
    }

    private void Export()
    {
        var picker = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Folder for the daylight report",
            InitialDirectory = _doc.PathName.Length > 0 ? Path.GetDirectoryName(_doc.PathName) : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (picker.ShowDialog(_window) != true)
        {
            return;
        }

        _window.Cursor = System.Windows.Input.Cursors.Wait;
        (string Folder, string HtmlFile, string Summary) export;
        try
        {
            export = _source.IsArk
                ? ExportArkReport(picker.FolderName)
                : ExportCommand.Export(_doc, _source.Name, _extraction, picker.FolderName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            Status($"Export failed: {ex.Message}");
            return;
        }
        finally
        {
            _window.Cursor = null;
        }

        Status($"Report written to {export.Folder}");
        if (MessageBox.Show(_window, export.Summary + "\nOpen the report now? (Print it to PDF from the browser.)", "Dagslys", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
        {
            Process.Start(new ProcessStartInfo(export.HtmlFile) { UseShellExecute = true });
        }
    }

    private (string Folder, string HtmlFile, string Summary) ExportArkReport(string parentFolder)
    {
        var (name, folder) = ExportCommand.CreateReportFolder(_doc.Title, parentFolder);
        var rows = _extraction.Spaces.Where(s => s.Space.Location is not null)
            .OrderBy(s => s.Space.Level?.ProjectElevation ?? 0)
            .ThenBy(s => SpaceParameters.Number(s.Space), StringComparer.OrdinalIgnoreCase)
            .Select(s =>
            {
                var id = s.Space.UniqueId;
                var result = _current.GetValueOrDefault(id);
                var status = result is not null ? "Current"
                    : _stale.Contains(id) ? "Outdated (model changed)"
                    : s.Analysable ? "Not run yet" : Reason(s);
                return new ReportRow(
                    s.Space.Level?.Name ?? "",
                    SpaceParameters.Number(s.Space),
                    SpaceParameters.Name(s.Space),
                    s.Settings.Usage.ToString(),
                    s.FloorArea > 0 ? Math.Round(s.FloorArea, 2) : null,
                    s.GlassArea > 0 ? Math.Round(s.GlassArea, 2) : null,
                    result?.SdaPercent,
                    result?.Category ?? "",
                    status,
                    result is null ? "" : TemplateOf(result),
                    result?.Result.Started.LocalDateTime.ToString("yyyy-MM-dd HH:mm") ?? "")
                {
                    IsDocumentation = result?.IsDocumentation == true,
                };
            })
            .ToList();

        var images = new List<ReportImage>();
        foreach (var level in _levels)
        {
            var data = BuildPlan(level);
            if (data is null || !data.Rooms.Any(room => _current.ContainsKey(room.Id)))
            {
                continue;
            }

            var file = $"plan_{images.Count + 1:00}.png";
            WriteArkPlan(Path.Combine(folder, file), data);
            images.Add(new ReportImage(level.Name, file));
        }

        var runInfo = _current.Values
            .Select(result => $"{TemplateOf(result)} · {result.Result.WeatherFile} · {result.Result.Engine}")
            .Distinct().Order().ToList();
        var report = new ReportData(_doc.Title, _source.Name, DateTimeOffset.Now, string.Join(" / ", runInfo),
            _extraction.Report.NorthAngleDegrees, images, rows)
        {
            ZoneName = _source.ZoneName,
            HeatmapPalette = _plan.HeatmapPalette,
            CurrentGlassSchedule = _extraction.Job.GlassSchedule,
            CurrentGlazingPanelOverrides = _extraction.Job.GlazingPanelOverrides,
        };
        return ExportCommand.WriteReport(name, folder, report, new StringBuilder());
    }

    private void WriteArkPlan(string path, PlanData data)
    {
        const int width = 1600;
        const int height = 900;
        var plan = new PlanView { ZoneNames = _source.ZoneNames, HeatmapPalette = _plan.HeatmapPalette };
        var footer = new TextBlock
        {
            Text = Disclaimer.ForResults(data.Rooms
                .Where(room => _current.ContainsKey(room.Id)).Select(room => _current[room.Id].IsDocumentation)),
            Margin = new Thickness(20, 8, 20, 8),
            FontSize = 14,
            Foreground = Theme.Brush(Theme.DarkSlate),
        };
        var layout = new DockPanel { Background = Theme.Brush(Theme.GhostWhite) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(plan);
        var size = new System.Windows.Size(width, height);
        layout.Measure(size);
        layout.Arrange(new System.Windows.Rect(size));
        plan.Show(data, _current, _stale, fit: true);
        layout.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(layout);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
