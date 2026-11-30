using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using QuickDaylight.Core.Store;
using QuickDaylight.Revit.Model;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using Visibility = System.Windows.Visibility;

namespace QuickDaylight.Revit.Ui;

/// <summary>A row of the results table (public properties for binding).</summary>
public sealed class ResultRow
{
    public string Id { get; init; } = "";
    public string LevelId { get; init; } = "";
    public string Level { get; init; } = "";
    public string Room { get; init; } = "";
    public string Sda { get; init; } = "";
    public int SortSda { get; init; }
    public string Category { get; init; } = "";
    public string Change { get; init; } = "";
    public string Template { get; init; } = "";
    public string Date { get; init; } = "";
    public string Run { get; init; } = "";
}

internal sealed partial class DaylightWindow
{
    private DataGrid? _table;

    /// <summary>All Spaces of the model with their latest result (rooms without one show why).</summary>
    private UIElement ResultsTable()
    {
        var levelOf = LevelOfSpace();
        var runNames = _runs.ToDictionary(r => r.RunId, r => r.Name);
        var rows = _extraction.Spaces
            .Where(s => s.Floor is not null)
            .Select(s =>
            {
                var level = levelOf[s.Space.UniqueId];
                var room = $"{SpaceParameters.Number(s.Space)} {SpaceParameters.Name(s.Space)}".Trim();
                if (_stale.Contains(s.Space.UniqueId) && _latest.Rooms.TryGetValue(s.Space.UniqueId, out var old))
                {
                    return new ResultRow
                    {
                        Id = s.Space.UniqueId,
                        LevelId = level?.UniqueId ?? "",
                        Level = level?.Name ?? old.Level,
                        Room = room,
                        Sda = $"({old.SdaPercent} %)",
                        SortSda = -1,
                        Category = "Outdated – model changed",
                        Template = TemplateOf(old),
                        Date = old.Result.Started.LocalDateTime.ToString("dd-MM-yyyy HH:mm"),
                        Run = runNames.GetValueOrDefault(old.RunId) ?? "",
                    };
                }

                if (!_current.TryGetValue(s.Space.UniqueId, out var r))
                {
                    return new ResultRow
                    {
                        Id = s.Space.UniqueId,
                        LevelId = level?.UniqueId ?? "",
                        Level = level?.Name ?? "",
                        Room = room,
                        Sda = "–",
                        SortSda = -1,
                        Category = s.Analysable ? "Not run yet" : $"Not analysed ({Reason(s)})",
                    };
                }

                var change = RoomChange.Between(ResultStore.PreviousOf(r, _runs), r);
                return new ResultRow
                {
                    Id = r.Id,
                    LevelId = level?.UniqueId ?? "",
                    Level = level?.Name ?? r.Level,
                    Room = room,
                    Sda = $"{r.SdaPercent} %",
                    SortSda = r.SdaPercent,
                    Category = r.Category,
                    Change = change.PreviousSda is null ? "" : change.Text,
                    Template = TemplateOf(r),
                    Date = r.Result.Started.LocalDateTime.ToString("dd-MM-yyyy HH:mm"),
                    Run = runNames.GetValueOrDefault(r.RunId) ?? "",
                };
            })
            .OrderBy(r => _levels.FindIndex(l => l.Id == r.LevelId)).ThenBy(r => r.Room, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var table = new DataGrid
        {
            ItemsSource = rows,
            AutoGenerateColumns = false,
            IsReadOnly = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = Theme.Brush(Theme.AntiFlash),
            BorderThickness = new Thickness(0),
            Background = Theme.Brush(Theme.White),
            RowBackground = Theme.Brush(Theme.White),
            AlternatingRowBackground = Theme.Brush(Theme.GhostWhite),
            SelectionMode = DataGridSelectionMode.Extended,
            CanUserAddRows = false,
            Margin = new Thickness(0),
        };
        void Column(string header, string path, double width, string? sort = null)
        {
            table.Columns.Add(new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path),
                Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star),
                SortMemberPath = sort ?? path,
            });
        }

        Column("Level", nameof(ResultRow.Level), 150);
        Column("Space", nameof(ResultRow.Room), 0);
        Column("sDA", nameof(ResultRow.Sda), 70, nameof(ResultRow.SortSda));
        Column("Category", nameof(ResultRow.Category), 170);
        Column("Change since previous run", nameof(ResultRow.Change), 230);
        Column("Template", nameof(ResultRow.Template), 170);
        Column("Run", nameof(ResultRow.Date), 120);
        Column("Run name", nameof(ResultRow.Run), 140);

        // Selecting rows selects the rooms in the plan (and switches to their level).
        table.SelectionChanged += (_, _) =>
        {
            var picked = table.SelectedItems.OfType<ResultRow>().ToList();
            if (picked.Count == 0)
            {
                return;
            }

            if (picked[0].LevelId != _levelId && picked[0].LevelId.Length > 0)
            {
                _levelId = picked[0].LevelId;
                RefreshPlan(fit: true);
            }

            _plan.SetSelection(picked.Where(r => r.LevelId == _levelId).Select(r => r.Id), additive: false);
        };
        _table = table;
        return table;
    }

    private UIElement ResultsPanel()
    {
        var p = NewPanel();
        p.Children.Add(Theme.Section("Summary", first: true));
        var levelOf = LevelOfSpace();
        foreach (var level in _levels)
        {
            var results = _extraction.Spaces.Where(s => levelOf[s.Space.UniqueId]?.UniqueId == level.Id && _current.ContainsKey(s.Space.UniqueId))
                .Select(s => _current[s.Space.UniqueId]).ToList();
            var outdated = _extraction.Spaces.Count(s => levelOf[s.Space.UniqueId]?.UniqueId == level.Id && _stale.Contains(s.Space.UniqueId));
            if (results.Count == 0 && outdated == 0 && level.Analysable == 0)
            {
                continue;
            }

            p.Children.Add(Theme.Text(level.Name, bold: true));
            p.Children.Add(Theme.Muted((outdated > 0 ? $"{outdated} result(s) outdated (model changed). " : "") + (results.Count == 0
                ? $"{level.Analysable} analysable {_source.ZoneNames}, no current results."
                : $"{results.Count} of {level.Analysable} analysed: {results.Count(r => r.Category == "Passed")} Passed, {results.Count(r => r.Category == "Uncertain")} Uncertain, " +
                  $"{results.Count(r => r.Category == "Underperforming")} Underperforming. Latest {results.Max(r => r.Result.Started).LocalDateTime:dd-MM-yyyy HH:mm}.")));
        }

        p.Children.Add(Theme.Muted($"Each Space shows its latest result, so a level can mix runs (see the Run column). A result computed before the model changed (geometry, materials, north or the Space itself) is outdated and not shown in the plan. Changes of {RoomChange.NoiseTolerance} points or less are marked ≈ unchanged."));

        // Run history.
        p.Children.Add(Theme.Section("Run history"));
        if (_runs.Count == 0)
        {
            p.Children.Add(Theme.Muted("No runs yet."));
        }

        foreach (var run in _runs)
        {
            p.Children.Add(RunEntry(run));
        }

        p.Children.Add(Theme.Muted($"Named runs are kept until deleted; the last {ResultStore.DefaultKeep} others are kept automatically. The latest result of each Space is always kept."));
        var open = Theme.Secondary("Open results folder");
        open.Click += (_, _) =>
        {
            System.IO.Directory.CreateDirectory(_store.Folder);
            Process.Start(new ProcessStartInfo(_store.Folder) { UseShellExecute = true });
        };
        p.Children.Add(Theme.Row(open));
        return p;
    }

    private UIElement RunEntry(StoredRun run)
    {
        var box = new Border
        {
            BorderBrush = Theme.Brush(Theme.AntiFlash),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 6, 0, 6),
        };
        var stack = new StackPanel();
        var title = run.Name is { Length: > 0 } ? run.Name : "(unnamed)";
        stack.Children.Add(Theme.Text($"{run.Started.LocalDateTime:dd-MM-yyyy HH:mm}  ·  {title}", bold: run.Name is { Length: > 0 }));
        var categories = run.Rooms.GroupBy(r => r.Category).ToDictionary(g => g.Key, g => g.Count());
        stack.Children.Add(Theme.Muted($"{(run.Level.Length > 0 ? run.Level + " · " : "")}{run.Rooms.Count} {_source.ZoneNames} · {(run.Template.Length > 0 ? run.Template : run.Preset)} · " +
                                       $"{categories.GetValueOrDefault("Passed")}/{categories.GetValueOrDefault("Uncertain")}/{categories.GetValueOrDefault("Underperforming")} P/U/U"));

        var nameBox = new TextBox { Text = run.Name ?? "", Width = 190, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 8, 0) };
        var rename = Small(run.Name is { Length: > 0 } ? "Rename" : "Name / keep");
        var save = Small("Save");
        save.Visibility = Visibility.Collapsed;
        var delete = Small("Delete");
        rename.Click += (_, _) =>
        {
            nameBox.Visibility = Visibility.Visible;
            save.Visibility = Visibility.Visible;
            rename.Visibility = Visibility.Collapsed;
            nameBox.Focus();
        };
        save.Click += (_, _) =>
        {
            _store.RenameRun(run.RunId, nameBox.Text);
            LoadStore();
            RefreshPanel();
        };
        delete.Click += (_, _) =>
        {
            if (MessageBox.Show(_window, $"Delete the run of {run.Started.LocalDateTime:dd-MM-yyyy HH:mm} ({title})? The latest result of each Space is kept.", "Dagslys", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                _store.DeleteRun(run.RunId);
                LoadStore();
                RefreshPanel();
            }
        };
        stack.Children.Add(Theme.Row(nameBox, save, rename, delete));
        box.Child = stack;
        return box;
    }

    private static Button Small(string text)
    {
        var b = Theme.Secondary(text);
        b.Padding = new Thickness(8, 1, 8, 1);
        b.MinWidth = 0;
        b.FontSize = 12;
        return b;
    }
}
