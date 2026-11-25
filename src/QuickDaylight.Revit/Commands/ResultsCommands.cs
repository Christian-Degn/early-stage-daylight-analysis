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

        var hint = new TextBlock { Text = "Double-click a row to select and zoom to the Space. " + QuickDaylight.Core.Disclaimer.Text, Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(0, 8, 0, 0) };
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

/// <summary>Excel export: one row per Space (brief section 8.3).</summary>
[Transaction(TransactionMode.ReadOnly)]
public sealed class ExportCommand : IExternalCommand
{
    private static readonly string[] Header =
    [
        "Level", "Number", "Name", "Usage", "Area (m²)", "Glass area (m²)", "Glass / floor (%)",
        "sDA (%)", "Category", "Status", "Preset", "Engine", "Last run",
    ];

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uiapp = commandData.Application;
        if (ExtractionCommand.Prepare(uiapp) is not var (doc, link))
        {
            return Result.Cancelled;
        }

        // The extraction gives the analysis outline area and the exterior glass area per Space.
        var extraction = Extractor.Run(doc, link);
        var rows = extraction.Spaces
            .Where(s => s.Space.Location is not null)
            .OrderBy(s => s.Space.Level?.ProjectElevation ?? 0).ThenBy(s => SpaceParameters.Number(s.Space), StringComparer.OrdinalIgnoreCase)
            .Select(s =>
            {
                var r = PreviousResult.Read(s.Space);
                var area = Math.Round(s.FloorArea, 2);
                return (IReadOnlyList<object?>)
                [
                    s.Space.Level?.Name ?? "",
                    SpaceParameters.Number(s.Space),
                    SpaceParameters.Name(s.Space),
                    SpaceParameters.GetUsage(s.Space).ToString(),
                    area > 0 ? area : null,
                    s.GlassArea > 0 ? Math.Round(s.GlassArea, 2) : null,
                    area > 0 && s.GlassArea > 0 ? Math.Round(100 * s.GlassArea / area, 1) : null,
                    r.Sda,
                    r.Category ?? "",
                    SpaceParameters.GetText(s.Space, ParameterSchema.Status) ?? "",
                    SpaceParameters.GetText(s.Space, ParameterSchema.Preset) ?? "",
                    SpaceParameters.GetText(s.Space, ParameterSchema.Engine) ?? "",
                    SpaceParameters.GetText(s.Space, ParameterSchema.LastRun) ?? "",
                ];
            })
            .ToList();

        var name = string.Concat((doc.Title.Length > 0 ? doc.Title : "project").Split(Path.GetInvalidFileNameChars()));
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export daylight results",
            Filter = "Excel workbook (*.xlsx)|*.xlsx",
            FileName = $"{name}_dagslys_{DateTime.Now:yyyy-MM-dd}.xlsx",
            InitialDirectory = doc.PathName.Length > 0 ? Path.GetDirectoryName(doc.PathName) : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog() != true)
        {
            return Result.Cancelled;
        }

        try
        {
            XlsxWriter.Write(dialog.FileName, "Dagslys", Header, rows.Append([QuickDaylight.Core.Disclaimer.Text]), [10, 10, 28, 12, 10, 14, 15, 9, 16, 10, 9, 8, 22]);
        }
        catch (IOException ex)
        {
            TaskDialog.Show("Early Stage Daylight", $"Could not write the file (is it open in Excel?):\n{ex.Message}");
            return Result.Failed;
        }

        var answer = TaskDialog.Show("Early Stage Daylight", $"Exported {rows.Count} Spaces to\n{dialog.FileName}\n\nOpen it now?", TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);
        if (answer == TaskDialogResult.Yes)
        {
            Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
        }

        return Result.Succeeded;
    }
}
