using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Output;
using QuickDaylight.Revit.Model;
using QuickDaylight.Revit.Ui;
using ComboBox = System.Windows.Controls.ComboBox;

namespace QuickDaylight.Revit.Commands;

/// <summary>One row of the results overview (public properties for the WPF grid).</summary>
public sealed class OverviewRow
{
    public string Level { get; init; } = "";
    public string Number { get; init; } = "";
    public string Name { get; init; } = "";
    public string Usage { get; init; } = "";
    public int? Sda { get; init; }
    public string Category { get; init; } = "";
    public string Change { get; init; } = "";
    public string Status { get; init; } = "";
    public string Preset { get; init; } = "";
    public string LastRun { get; init; } = "";
    internal ElementId Id { get; init; } = ElementId.InvalidElementId;
}

/// <summary>List of Spaces with sDA, category, usage, level, status and change since the last run (brief section 6.3).</summary>
[Transaction(TransactionMode.ReadOnly)]
public sealed class ResultsOverviewCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uiapp = commandData.Application;
        var uidoc = uiapp.ActiveUIDocument;
        var doc = uidoc?.Document;
        if (doc is null || doc.IsFamilyDocument || !SpaceParameters.IsSetUp(doc))
        {
            TaskDialog.Show("Early Stage Daylight", "Open a project where Setup has run.");
            return Result.Cancelled;
        }

        var previous = ProjectSettings.Load(doc).Previous;
        var rows = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_MEPSpaces).WhereElementIsNotElementType().Cast<Space>()
            .Where(s => s.Location is not null)
            .Select(s =>
            {
                var current = PreviousResult.Read(s);
                var before = previous.GetValueOrDefault(s.UniqueId);
                return new OverviewRow
                {
                    Level = s.Level?.Name ?? "",
                    Number = SpaceParameters.Number(s),
                    Name = SpaceParameters.Name(s),
                    Usage = SpaceParameters.GetUsage(s).ToString(),
                    Sda = current.Sda,
                    Category = current.Category ?? "",
                    Change = before is null ? "" : ResultChange.Describe(before.Category, before.Sda, current.Category, current.Sda),
                    Status = SpaceParameters.GetText(s, ParameterSchema.Status) ?? "",
                    Preset = SpaceParameters.GetText(s, ParameterSchema.Preset) ?? "",
                    LastRun = SpaceParameters.GetText(s, ParameterSchema.LastRun) ?? "",
                    Id = s.Id,
                };
            })
            .OrderBy(r => r.Level).ThenBy(r => r.Number, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Show(uiapp, uidoc!, rows, ProjectSettings.Load(doc).LastRunFolder);
        return Result.Succeeded;
    }

    private static void Show(UIApplication uiapp, UIDocument uidoc, List<OverviewRow> rows, string? lastRunFolder)
    {
        var w = WindowHelper.Create(uiapp, "Early Stage Daylight – Results overview", 1000, 680);
        var view = CollectionViewSource.GetDefaultView(rows);
        var grid = new DataGrid
        {
            ItemsSource = view,
            IsReadOnly = true,
            AutoGenerateColumns = true,
            CanUserSortColumns = true,
            SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        };
        grid.AutoGeneratingColumn += (_, e) =>
        {
            if (e.PropertyName == nameof(OverviewRow.Sda))
            {
                e.Column.Header = "sDA %";
            }
            else if (e.PropertyName == nameof(OverviewRow.LastRun))
            {
                e.Column.Header = "Last run";
            }
        };

        var filter = new ComboBox { Width = 180, ItemsSource = new[] { "All", "Passed", "Uncertain", "Underperforming", "Excluded", "Not run" }, SelectedIndex = 0 };
        var totals = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        void Refresh()
        {
            var f = (string)filter.SelectedItem;
            view.Filter = o => o is OverviewRow r && f switch
            {
                "All" => true,
                "Excluded" => r.Status == SpaceStatus.Excluded,
                "Not run" => string.IsNullOrEmpty(r.Status),
                _ => r.Category == f,
            };
            totals.Text =
                $"Passed {rows.Count(r => r.Category == nameof(DaylightCategory.Passed))} · " +
                $"Uncertain {rows.Count(r => r.Category == nameof(DaylightCategory.Uncertain))} · " +
                $"Underperforming {rows.Count(r => r.Category == nameof(DaylightCategory.Underperforming))} · " +
                $"Excluded {rows.Count(r => r.Status == SpaceStatus.Excluded)} · Not run {rows.Count(r => string.IsNullOrEmpty(r.Status))} · Total {rows.Count}";
        }

        filter.SelectionChanged += (_, _) => Refresh();
        Refresh();

        grid.MouseDoubleClick += (_, _) =>
        {
            if (grid.SelectedItem is OverviewRow r)
            {
                uidoc.Selection.SetElementIds([r.Id]);
                uidoc.ShowElements(r.Id);
            }
        };

        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(new TextBlock { Text = "Show: ", VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(filter);
        top.Children.Add(totals);

        // The result window of the latest run can be opened again here (with Copy and Open as text).
        var reportFile = lastRunFolder is null ? null : Path.Combine(lastRunFolder, "report.txt");
        var lastReport = WindowHelper.Button("Last run report");
        lastReport.Margin = new Thickness(24, 0, 0, 0);
        lastReport.IsEnabled = reportFile is not null && File.Exists(reportFile);
        lastReport.ToolTip = lastReport.IsEnabled ? reportFile : "No saved report yet (reports are saved from this version on).";
        lastReport.Click += (_, _) =>
        {
            var text = File.ReadAllText(reportFile!);
            var split = text.IndexOf(Environment.NewLine + Environment.NewLine, StringComparison.Ordinal);
            var heading = split > 0 ? text[..split] : "Last run";
            var body = split > 0 ? text[(split + (2 * Environment.NewLine.Length))..] : text;
            ReportWindow.Show(uiapp, "Early Stage Daylight – Last run report", heading, body, reportFile);
        };
        top.Children.Add(lastReport);

        var hint = new TextBlock { Text = "Double-click a row to select and zoom to the Space.", Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(0, 8, 0, 0) };
        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(hint, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(hint);
        root.Children.Add(grid);
        w.Content = root;
        w.ShowDialog();
    }
}

/// <summary>Shows or hides the AVF heatmap in the active plan view, from the results stored in the model.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class HeatmapToggleCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uidoc = commandData.Application.ActiveUIDocument;
        var doc = uidoc?.Document;
        if (doc?.ActiveView is not ViewPlan { GenLevel: not null } view)
        {
            TaskDialog.Show("Early Stage Daylight", "Open a floor plan view first.");
            return Result.Cancelled;
        }

        if (AvfHeatmap.IsShown(view))
        {
            using var hide = new Transaction(doc, "Early Stage Daylight: hide heatmap");
            hide.Start();
            AvfHeatmap.Hide(doc, view);
            hide.Commit();
            return Result.Succeeded;
        }

        using (var t = new Transaction(doc, "Early Stage Daylight: show heatmap"))
        {
            t.Start();
            AvfHeatmap.PrepareViews(doc, [view]);
            t.Commit();
        }

        var shown = AvfHeatmap.Show(doc, view);
        if (shown == 0)
        {
            TaskDialog.Show("Early Stage Daylight", $"No stored results on {view.GenLevel.Name}. Run the analysis first (results are stored from this version on).");
        }

        return Result.Succeeded;
    }
}

/// <summary>
/// Study report (brief section 8.3): a folder with report.html (plans with the heatmap, results table, disclaimer;
/// print to PDF from the browser), the plan images and the Excel file. Meant to be made when a study is finished,
/// because the heatmap display is not saved in the model.
/// </summary>
[Transaction(TransactionMode.Manual)]
public sealed class ExportCommand : IExternalCommand
{
    private static readonly string[] Header =
    [
        "Level", "Number", "Name", "Usage", "Area (m²)", "Glass area (m²)", "Glass / floor (%)",
        "sDA (%)", "Category", "Status", "Preset", "Engine", "Last run", "Anvendelse",
    ];

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uiapp = commandData.Application;
        if (ExtractionCommand.Prepare(uiapp) is not var (doc, link))
        {
            return Result.Cancelled;
        }

        var picker = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Folder for the daylight report",
            InitialDirectory = doc.PathName.Length > 0 ? Path.GetDirectoryName(doc.PathName) : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (picker.ShowDialog() != true)
        {
            return Result.Cancelled;
        }

        var extraction = Extractor.Run(doc, link);
        var export = Export(doc, link.Name, extraction, picker.FolderName);
        if (TaskDialog.Show("Early Stage Daylight", export.Summary + "\nOpen the report now? (Print it to PDF from the browser.)", TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No) == TaskDialogResult.Yes)
        {
            Process.Start(new ProcessStartInfo(export.HtmlFile) { UseShellExecute = true });
        }

        return Result.Succeeded;
    }

    /// <summary>Writes the report folder (HTML, plan images, Excel) from the results written to the Spaces.</summary>
    internal static (string Folder, string HtmlFile, string Summary) Export(Document doc, string linkName, Extraction extraction, string parentFolder)
    {
        var (name, folder) = CreateReportFolder(doc.Title, parentFolder);

        // Areas and glass areas come from the extraction; results from the Space parameters.
        var settings = ProjectSettings.Load(doc);
        var rows = extraction.Spaces
            .Where(s => s.Space.Location is not null)
            .OrderBy(s => s.Space.Level?.ProjectElevation ?? 0).ThenBy(s => SpaceParameters.Number(s.Space), StringComparer.OrdinalIgnoreCase)
            .Select(s =>
            {
                var r = PreviousResult.Read(s.Space);
                var preset = SpaceParameters.GetText(s.Space, ParameterSchema.Preset) ?? "";
                var area = s.FloorArea > 0 ? Math.Round(s.FloorArea, 2) : (double?)null;
                return new ReportRow(
                    s.Space.Level?.Name ?? "",
                    SpaceParameters.Number(s.Space),
                    SpaceParameters.Name(s.Space),
                    SpaceParameters.GetUsage(s.Space).ToString(),
                    area,
                    s.GlassArea > 0 ? Math.Round(s.GlassArea, 2) : null,
                    r.Sda,
                    r.Category ?? "",
                    SpaceParameters.GetText(s.Space, ParameterSchema.Status) ?? "",
                    preset,
                    SpaceParameters.GetText(s.Space, ParameterSchema.LastRun) ?? "")
                {
                    IsDocumentation = r.Sda is not null && QuickDaylight.Core.Disclaimer.IsDocumentationTemplate(preset),
                };
            })
            .ToList();

        // Plan images with the heatmap: the chosen plan views (and their category views, if any).
        var log = new System.Text.StringBuilder();
        var views = settings.PlanViews.Select(id => doc.GetElement(id)).OfType<ViewPlan>().Where(v => v.GenLevel is not null).ToList();
        var categoryViews = views
            .Select(v => new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(c => c.Name == v.Name + CategoryViews.Suffix))
            .Where(v => v is not null).Select(v => v!).ToList();
        var images = new List<ReportImage>();
        if (views.Count == 0)
        {
            log.AppendLine("No plan views chosen yet (choose them in Run), so the report has no plans.");
        }
        else
        {
            using (var t = new Transaction(doc, "Early Stage Daylight: report views"))
            {
                t.Start();
                AvfHeatmap.PrepareViews(doc, views);
                t.Commit();
            }

            var i = 1;
            foreach (var view in views)
            {
                AvfHeatmap.Show(doc, view);
                if (ExportImage(doc, view, folder, $"plan_{i:00}") is { } file)
                {
                    images.Add(new ReportImage($"{view.GenLevel.Name} – {view.Name}", file));
                }
                else
                {
                    log.AppendLine($"⚠ Could not export \"{view.Name}\" as an image.");
                }

                i++;
            }

            foreach (var view in categoryViews)
            {
                if (ExportImage(doc, view, folder, $"plan_{i:00}") is { } file)
                {
                    images.Add(new ReportImage($"{view.GenLevel.Name} – {view.Name}", file));
                }

                i++;
            }
        }

        var runInfo = rows.Select(r => r.Preset).Where(p => p.Length > 0).Distinct().ToList() is { Count: > 0 } presets
            ? $"Preset {string.Join(" / ", presets)} · weather file DRY_2001-2010.epw (unless changed) · Radiance (CPU)"
            : "No results yet";
        return WriteReport(name, folder, new ReportData(doc.Title, linkName, DateTimeOffset.Now, runInfo,
            extraction.Report.NorthAngleDegrees, images, rows)
        {
            HeatmapPalette = LocalStore.LoadHeatmapPalette(LocalStore.For(doc)),
            CurrentGlassSchedule = extraction.Job.GlassSchedule,
            CurrentGlazingPanelOverrides = extraction.Job.GlazingPanelOverrides,
        }, log);
    }

    internal static (string Name, string Folder) CreateReportFolder(string title, string parentFolder)
    {
        var name = string.Concat((title.Length > 0 ? title : "project").Split(Path.GetInvalidFileNameChars()));
        var folder = Path.Combine(parentFolder, $"{name}_dagslys_{DateTime.Now:yyyy-MM-dd_HHmm}");
        Directory.CreateDirectory(folder);
        return (name, folder);
    }

    internal static (string Folder, string HtmlFile, string Summary) WriteReport(
        string name, string folder, ReportData data, System.Text.StringBuilder log)
    {
        var html = HtmlReport.Build(data);
        var htmlFile = Path.Combine(folder, "report.html");
        File.WriteAllText(htmlFile, html, new System.Text.UTF8Encoding(true));

        try
        {
            XlsxWriter.Write(
                Path.Combine(folder, $"{name}_dagslys.xlsx"),
                "Dagslys",
                Header,
                data.Rows.Select(r => (IReadOnlyList<object?>)[r.Level, r.Number, r.Name, r.Usage, r.Area, r.GlassArea, r.GlassRatio is { } g ? Math.Round(g, 1) : null, r.Sda, r.Category, r.Status, r.Preset, "", r.LastRun, r.Use])
                    .Append([data.OutputLabel]),
                [10, 10, 28, 12, 10, 14, 15, 9, 16, 10, 9, 8, 22, 18]);
        }
        catch (IOException ex)
        {
            log.AppendLine($"⚠ Excel file not written: {ex.Message}");
        }

        var summary = $"Report written to\n{folder}\n\n{data.Images.Count} plan image(s), {data.Rows.Count} {data.ZoneName}s.\n{log}";
        return (folder, htmlFile, summary);
    }

    /// <summary>Exports one view as PNG; returns the file name relative to the folder, or null.</summary>
    private static string? ExportImage(Document doc, View view, string folder, string prefix)
    {
        var options = new ImageExportOptions
        {
            ExportRange = ExportRange.SetOfViews,
            FilePath = Path.Combine(folder, prefix),
            ZoomType = ZoomFitType.FitToPage,
            FitDirection = FitDirectionType.Horizontal,
            PixelSize = 2400,
            ImageResolution = ImageResolution.DPI_150,
            HLRandWFViewsFileType = ImageFileType.PNG,
            ShadowViewsFileType = ImageFileType.PNG,
        };
        options.SetViewsAndSheets([view.Id]);
        try
        {
            doc.ExportImage(options);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
        }

        // Revit appends the view type and name to the prefix; rename to a stable name.
        var exported = Directory.GetFiles(folder, prefix + "*.png").FirstOrDefault();
        if (exported is null)
        {
            return null;
        }

        var target = Path.Combine(folder, prefix + ".png");
        if (!string.Equals(exported, target, StringComparison.OrdinalIgnoreCase))
        {
            File.Move(exported, target, overwrite: true);
        }

        return Path.GetFileName(target);
    }
}
