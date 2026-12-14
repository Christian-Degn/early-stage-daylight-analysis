using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using QuickDaylight.Core;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Model;
using QuickDaylight.Core.Store;
using QuickDaylight.Revit.Commands;
using QuickDaylight.Revit.Model;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using Grid = System.Windows.Controls.Grid;
using TextBox = System.Windows.Controls.TextBox;
using Visibility = System.Windows.Visibility;
using WColor = System.Windows.Media.Color;
using Window = System.Windows.Window;

namespace QuickDaylight.Revit.Ui;

/// <summary>A level with Spaces (the scope of a level run).</summary>
internal sealed record LevelInfo(string Id, string Name, double Elevation, int Spaces, int Analysable)
{
    public string Label(string zoneNames) => $"{Name}  ({Analysable} of {Spaces} {zoneNames} analysable)";
}

/// <summary>
/// The one Dagslys window (docs/PLAN-UI.md): modal; a large view on the left and the information and inputs on the
/// right, the same on every tab. Model: 3D analysis model and materials. Analysis: plan of a level with the heatmap,
/// settings template, run. Results: table and run history. Documentation: write to the model, report.
/// ARK mode uses the same analysis and local results with a report-only tab and local model overrides.
/// </summary>
internal sealed partial class DaylightWindow
{
    private const double PanelWidth = 400;

    private readonly UIApplication _uiapp;
    private readonly Document _doc;
    private readonly AnalysisSource _source;
    private readonly Window _window;
    private readonly ResultStore _store;
    private readonly PreviewWindow _preview;
    private readonly PlanView _plan = new();
    private readonly TextBlock _planTitle = new()
    {
        FontFamily = Theme.Heading,
        FontSize = 16,
        FontWeight = FontWeights.SemiBold,
        Foreground = Theme.Brush(Theme.DarkSlate),
        Margin = new Thickness(16, 12, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        IsHitTestVisible = false,
    };
    private readonly ContentControl _left = new();
    private readonly ScrollViewer _right = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Brush(Theme.Feldgrau), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ProgressBar _progress = new() { Width = 220, Height = 8, Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed, Margin = new Thickness(12, 0, 8, 0), Foreground = Theme.Brush(Theme.LightTaupe), Background = Theme.Brush(Theme.White), BorderThickness = new Thickness(0) };
    private readonly Button _cancel = Theme.Secondary("Cancel");
    private readonly List<(string Name, Func<UIElement> Left, Func<UIElement> Right, TextBlock Header)> _tabList = [];

    private Extraction _extraction;
    private List<LevelInfo> _levels = [];
    private string? _levelId;
    private LatestResults _latest = new();

    /// <summary>Latest results computed on the model as it is now (shown); the others are outdated (hidden).</summary>
    private Dictionary<string, StoredRoom> _current = [];
    private HashSet<string> _stale = [];
    private string _buildingFingerprint = "";
    private Dictionary<string, string> _roomFingerprints = [];
    private List<StoredRun> _runs = [];
    private AnalysisSettings _settings;
    private WorkerProcess? _worker;
    private int _tab;
    private bool _closed;

    public DaylightWindow(UIApplication uiapp, AnalysisSource source, Extraction extraction, string? setupNote)
    {
        _uiapp = uiapp;
        _doc = source.Host;
        _source = source;
        _plan.ZoneNames = source.ZoneNames;
        _extraction = extraction;
        _store = LocalStore.For(_doc);
        _plan.HeatmapPalette = LocalStore.LoadHeatmapPalette(_store);
        _settings = _store.LoadSettings<AnalysisSettings>("analysis");
        if (_settings.GridSpacing <= 0)
        {
            _settings = AnalysisTemplate.EarlyStage.Values;
        }

        _window = WindowHelper.Create(uiapp, "Dagslys – Early Stage Daylight", 1400, 880);
        _window.WindowState = WindowState.Maximized;
        _window.Resources = Theme.Resources();
        _window.FontFamily = Theme.Body;
        _window.Background = Theme.Brush(Theme.White);

        _preview = new PreviewWindow(uiapp, source, _window, id => _current.GetValueOrDefault(id));
        _preview.Extracted += e =>
        {
            _extraction = e;
            UpdateFingerprints();
            BuildLevels();
            RefreshPlan(fit: false);
        };

        _plan.SelectionChanged += () => OnPlanSelection();
        _cancel.Visibility = Visibility.Collapsed;
        _cancel.Click += (_, _) => _worker?.Cancel();

        _tabList.Add(("Model", () => _preview.View, ModelPanel, new TextBlock()));
        _tabList.Add(("Analysis", PlanHost, AnalysisPanel, new TextBlock()));
        _tabList.Add(("Results", ResultsTable, ResultsPanel, new TextBlock()));
        _tabList.Add((_source.IsArk ? "Report" : "Documentation", PlanHost, DocumentationPanel, new TextBlock()));

        _window.Content = Layout();
        _window.PreviewKeyDown += OnKey;
        _window.Closing += (_, e) =>
        {
            if (_worker is not null)
            {
                if (MessageBox.Show(_window, "An analysis is running. Stop it and close?", "Dagslys", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }

                _worker.Cancel();
            }

            SaveUiState();
        };
        _window.Closed += (_, _) => _closed = true;

        UpdateFingerprints();
        LoadStore();
        BuildLevels();
        var ui = _store.LoadSettings<UiState>("window");
        _levelId = _levels.FirstOrDefault(l => l.Id == ui.LevelId)?.Id ?? _levels.FirstOrDefault(l => l.Analysable > 0)?.Id ?? _levels.FirstOrDefault()?.Id;
        _preview.Load(extraction, resetCamera: true);
        RefreshPlan(fit: true);
        var resultLocation = _source.IsArk
            ? "Results and settings are kept on this PC."
            : "Results are kept on this PC; they are written to the model only from the Documentation tab.";
        Status(setupNote ?? (_stale.Count > 0
            ? $"{_stale.Count} earlier result(s) are hidden: the model has changed since they were computed. Run again to see a heatmap."
            : $"{_extraction.Report.AnalysableCount} of {_extraction.Report.SpaceCount} {_source.ZoneNames} can be analysed. {resultLocation}"));
        SelectTab(ui.Tab is >= 0 and < 4 ? ui.Tab : 1);
    }

    public void ShowDialog() => _window.ShowDialog();

    /// <summary>UI state kept per model in the local store.</summary>
    private sealed class UiState
    {
        public string? LevelId { get; set; }
        public int Tab { get; set; } = 1;
    }

    private void SaveUiState()
    {
        try
        {
            _store.SaveSettings("window", new UiState { LevelId = _levelId, Tab = _tab });
            _store.SaveSettings("analysis", _settings);
        }
        catch (IOException)
        {
            // Not important enough to bother the user.
        }
    }

    // ------------------------------------------------------------------ layout

    private UIElement Layout()
    {
        // Header: the blue base with logo and title.
        var header = new DockPanel { Background = Theme.Brush(Theme.DarkSlate), Height = 58, LastChildFill = true };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) };
        if (Theme.Logo(22) is { } logo)
        {
            brand.Children.Add(logo);
            brand.Children.Add(new Border { Width = 1, Height = 26, Background = Theme.Brush(Theme.DarkElectricBlue), Margin = new Thickness(18, 0, 18, 0) });
        }

        brand.Children.Add(new TextBlock { Text = "Dagslys", FontFamily = Theme.Heading, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        brand.Children.Add(new TextBlock { Text = "Early Stage Daylight", FontFamily = Theme.Heading, FontSize = 13, Foreground = Theme.Brush(WColor.FromRgb(0xBE, 0xC9, 0xCA)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 4, 0, 0) });
        DockPanel.SetDock(brand, Dock.Left);
        header.Children.Add(brand);
        var model = new TextBlock
        {
            Text = $"{_doc.Title}  ·  geometry: {_source.Name}",
            Foreground = Theme.Brush(WColor.FromRgb(0xBE, 0xC9, 0xCA)),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 20, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        header.Children.Add(model);

        // Tab strip.
        var strip = new Border { Background = Theme.Brush(Theme.Feldgrau), Child = _tabs, Padding = new Thickness(12, 0, 0, 0) };
        for (var i = 0; i < _tabList.Count; i++)
        {
            var index = i;
            var label = _tabList[i].Header;
            label.Text = _tabList[i].Name;
            label.FontFamily = Theme.Heading;
            label.FontSize = 14;
            label.Foreground = Brushes.White;
            var tab = new Border
            {
                Child = label,
                Padding = new Thickness(18, 10, 18, 8),
                BorderThickness = new Thickness(0, 0, 0, 3),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
            };
            tab.MouseLeftButtonUp += (_, _) => SelectTab(index);
            tab.MouseEnter += (_, _) => label.Opacity = 1;
            tab.MouseLeave += (_, _) => label.Opacity = index == _tab ? 1 : 0.75;
            _tabs.Children.Add(tab);
        }

        // Footer: disclaimer, status and progress.
        var footer = new DockPanel { Background = Theme.Brush(Theme.AntiFlash), Height = 34 };
        var disclaimer = new TextBlock { Text = Disclaimer.GeneralText, Foreground = Theme.Brush(Theme.Cadet), FontFamily = Theme.Heading, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 20, 0) };
        DockPanel.SetDock(disclaimer, Dock.Left);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _cancel.Padding = new Thickness(10, 1, 10, 1);
        right.Children.Add(_progress);
        right.Children.Add(_cancel);
        DockPanel.SetDock(right, Dock.Right);
        footer.Children.Add(disclaimer);
        footer.Children.Add(right);
        footer.Children.Add(_status);

        // Body: large view left, panel right.
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelWidth) });
        var panelBorder = new Border { Child = _right, Background = Theme.Brush(Theme.White), BorderBrush = Theme.Brush(Theme.AntiFlash), BorderThickness = new Thickness(1, 0, 0, 0) };
        Grid.SetColumn(panelBorder, 1);
        body.Children.Add(new Border { Child = _left, Background = Theme.Brush(Theme.GhostWhite) });
        body.Children.Add(panelBorder);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(strip, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(strip);
        root.Children.Add(footer);
        root.Children.Add(body);
        return root;
    }

    private void SelectTab(int index)
    {
        _tab = index;
        for (var i = 0; i < _tabs.Children.Count; i++)
        {
            var tab = (Border)_tabs.Children[i];
            var selected = i == index;
            tab.BorderBrush = selected ? Theme.Brush(Theme.LightTaupe) : Brushes.Transparent;
            var label = _tabList[i].Header;
            label.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            label.Opacity = selected ? 1 : 0.75;
        }

        _left.Content = null; // a view can only have one parent: detach before re-attaching (the plan is shared)
        _left.Content = _tabList[index].Left();
        _right.Content = _tabList[index].Right();
        _plan.Mode = index == 3 && !_source.IsArk ? PlanMode.Category : PlanMode.Heatmap;
        _plan.Redraw();
    }

    /// <summary>Rebuilds the right panel of the current tab (after data changed).</summary>
    private void RefreshPanel()
    {
        if (_closed)
        {
            return;
        }

        if (_tab == 2)
        {
            _left.Content = ResultsTable(); // the table shows the store too
        }

        var offset = _right.VerticalOffset;
        _right.Content = _tabList[_tab].Right();
        _right.ScrollToVerticalOffset(offset);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        if (_tab == 0)
        {
            _preview.HandleKey(e.Key);
        }
        else if (_tab is 1 or 3 && e.Key == Key.Escape)
        {
            _plan.ClearSelection();
        }
        else if (_tab is 1 or 3 && e.Key == Key.F)
        {
            _plan.Fit();
        }
    }

    private void Status(string text) => _status.Text = text;

    private static StackPanel NewPanel() => new() { Margin = new Thickness(20, 18, 20, 24) };

    // ------------------------------------------------------------------ data

    private void LoadStore()
    {
        _latest = _store.LoadLatest();
        _runs = _store.Runs();
        UpdateCurrent();
    }

    /// <summary>Fingerprints of the model as it is now (after every extraction or material change).</summary>
    private void UpdateFingerprints()
    {
        _buildingFingerprint = ModelFingerprint.Building(_extraction.Job with
        {
            IncludeBorrowedDaylight = _settings.IncludeBorrowedDaylight,
        });
        _roomFingerprints = _extraction.Job.Spaces.ToDictionary(s => s.Id, ModelFingerprint.Room);
        UpdateCurrent();
    }

    /// <summary>Splits the latest results into current (shown) and outdated (computed on an earlier model).</summary>
    private void UpdateCurrent()
    {
        _current = _latest.Rooms.Values
            .Where(r => r.IsCurrent(_buildingFingerprint, _roomFingerprints.GetValueOrDefault(r.Id)))
            .ToDictionary(r => r.Id);
        _stale = _latest.Rooms.Keys.Where(id => !_current.ContainsKey(id)).ToHashSet();
    }

    private Dictionary<string, Level?> LevelOfSpace() =>
        _extraction.Spaces.ToDictionary(s => s.Space.UniqueId, s => _doc.GetElement(s.Space.LevelId) as Level);

    private void BuildLevels()
    {
        var levelOf = LevelOfSpace();
        _levels = _extraction.Spaces
            .Where(s => levelOf[s.Space.UniqueId] is not null)
            .GroupBy(s => levelOf[s.Space.UniqueId]!.UniqueId)
            .Select(g =>
            {
                var level = levelOf[g.First().Space.UniqueId]!;
                return new LevelInfo(g.Key, level.Name, level.ProjectElevation, g.Count(), g.Count(s => s.Analysable));
            })
            .OrderBy(l => l.Elevation)
            .ToList();
        if (_levelId is not null && _levels.All(l => l.Id != _levelId))
        {
            _levelId = _levels.FirstOrDefault()?.Id;
        }
    }

    private LevelInfo? CurrentLevel => _levels.FirstOrDefault(l => l.Id == _levelId);

    private List<ExtractedSpace> SpacesOnLevel(string? levelId)
    {
        var levelOf = LevelOfSpace();
        return _extraction.Spaces.Where(s => levelOf[s.Space.UniqueId]?.UniqueId == levelId).ToList();
    }

    private static string Reason(ExtractedSpace s) =>
        s.UserExcluded ? "excluded by user" : !s.Enclosed ? "not enclosed" : s.ExteriorGlazing == 0 ? "no windows" : "not analysable";

    /// <summary>Plan of the current level: Space outlines and the counted windows as plan segments.</summary>
    private PlanData? BuildPlan(LevelInfo? level)
    {
        if (level is null)
        {
            return null;
        }

        var spaces = SpacesOnLevel(level.Id).Where(s => s.Floor is not null).ToList();
        var rooms = spaces.Select(s => new PlanRoom(s.Space.UniqueId, SpaceParameters.Number(s.Space), SpaceParameters.Name(s.Space), s.Floor!, s.Analysable, s.Analysable ? null : Reason(s))).ToList();
        var ids = rooms.Select(r => r.Id).ToHashSet();
        var windows = new List<(Point2, Point2)>();
        for (var i = 0; i < _extraction.Sources.Count; i++)
        {
            if (_extraction.Sources[i].IsGlass && _extraction.SpaceOfSurface[i] is { } uid && ids.Contains(uid))
            {
                var pts = _extraction.Job.Surfaces[i].Vertices.Select(v => new Point2(v[0], v[1])).ToList();
                var best = (pts[0], pts[0]);
                var max = -1.0;
                foreach (var a in pts)
                {
                    foreach (var b in pts)
                    {
                        var d = ((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y));
                        if (d > max)
                        {
                            max = d;
                            best = (a, b);
                        }
                    }
                }

                if (max > 0.01)
                {
                    windows.Add(best);
                }
            }
        }

        // The building around the rooms: a horizontal section through the whole analysis model at ~1 m above the floor.
        var floorZ = spaces.Count > 0 ? spaces.Min(s => s.FloorZ) : level.Elevation * 0.3048; // ProjectElevation is in feet
        var cutZ = floorZ + PlanSection.DefaultCutHeight;
        var context = new List<(Point2, Point2)>();
        var contextGlass = new List<(Point2, Point2)>();
        for (var i = 0; i < _extraction.Job.Surfaces.Count; i++)
        {
            var v = _extraction.Job.Surfaces[i].Vertices;
            if (v.Min(p => p[2]) > cutZ || v.Max(p => p[2]) < cutZ)
            {
                continue;
            }

            var cut = PlanSection.Cut(v.Select(p => new System.Numerics.Vector3((float)p[0], (float)p[1], (float)p[2])).ToList(), cutZ);
            (_extraction.Sources[i].IsGlass ? contextGlass : context).AddRange(cut);
        }

        return new PlanData(level.Id, level.Name, rooms, windows, _extraction.Report.NorthAngleDegrees, context, contextGlass);
    }

    private void RefreshPlan(bool fit)
    {
        var data = BuildPlan(CurrentLevel);
        var ids = data?.Rooms.Select(r => r.Id).ToHashSet() ?? [];
        _plan.Selected.RemoveWhere(id => !ids.Contains(id));
        _planTitle.Text = CurrentLevel?.Name ?? "";
        _plan.Show(data, _current, _stale, fit);
    }

    private void SetLevel(string? levelId)
    {
        if (levelId == _levelId)
        {
            return;
        }

        _levelId = levelId;
        _plan.Selected.Clear();
        RefreshPlan(fit: true);
        RefreshPanel();
    }

    private ComboBox LevelPicker()
    {
        var box = new ComboBox
        {
            ItemsSource = _levels.Select(l => l.Label(_source.ZoneNames)).ToList(),
            SelectedIndex = _levels.FindIndex(l => l.Id == _levelId),
            Padding = new Thickness(6, 3, 6, 3),
        };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0)
            {
                SetLevel(_levels[box.SelectedIndex].Id);
            }
        };
        return box;
    }

    private UIElement PlanHost()
    {
        var hint = new TextBlock
        {
            Text = "Click: select · Drag: rectangle · Ctrl/Shift: add · Esc: clear · Wheel: zoom · Right button: pan · F: fit",
            Foreground = Theme.Brush(Theme.DarkElectricBlue),
            FontSize = 11,
            Margin = new Thickness(12, 8, 12, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
        };
        var title = _planTitle;
        title.Text = CurrentLevel?.Name ?? "";
        if (title.Parent is System.Windows.Controls.Panel oldTitle)
        {
            oldTitle.Children.Remove(title);
        }

        if (_plan.Parent is System.Windows.Controls.Panel old)
        {
            old.Children.Remove(_plan); // shared by the Analysis and Documentation tabs
        }

        var grid = new Grid();
        grid.Children.Add(_plan);
        grid.Children.Add(title);
        grid.Children.Add(hint);
        return grid;
    }

    private void OnPlanSelection()
    {
        if (_tab is 1 or 3)
        {
            RefreshPanel();
        }
    }

    // ------------------------------------------------------------------ Model tab

    private UIElement ModelPanel()
    {
        var p = NewPanel();
        var r = _extraction.Report;
        p.Children.Add(Theme.Section("Model", first: true));
        p.Children.Add(Theme.Text($"Zones: the {_source.ZoneNames} of this model ({r.SpaceCount}, {r.AnalysableCount} analysable)"));
        p.Children.Add(Theme.Text($"Geometry: {(_source.IsArk ? "open model" : "linked model")} {_source.Name}"));
        p.Children.Add(Theme.Text($"Windows / glazing: {r.WindowCount}"));
        p.Children.Add(Theme.Text($"True north: {ModelCheckReport.NorthText(r.NorthAngleDegrees)}"));

        var errors = r.Count(IssueSeverity.Error);
        var warnings = r.Count(IssueSeverity.Warning);
        p.Children.Add(Theme.Section("Model check"));
        p.Children.Add(Theme.Text(errors + warnings == 0 ? "No problems found." : $"{errors} error(s), {warnings} warning(s)."));
        p.Children.Add(new Expander
        {
            Header = new TextBlock { Text = "Details", Foreground = Theme.Brush(Theme.Feldgrau) },
            Content = new TextBox
            {
                Text = r.ToText(25),
                IsReadOnly = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                MaxHeight = 320,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                TextWrapping = TextWrapping.NoWrap,
            },
            Margin = new Thickness(0, 4, 0, 0),
        });

        var diagnostics = Theme.Secondary("Diagnostics export");
        diagnostics.ToolTip = "Writes the analysis model as JSON (for support).";
        diagnostics.Click += (_, _) =>
        {
            ExportDiagnostics();
        };
        var tools = Theme.Row(diagnostics);
        if (!_source.IsArk)
        {
            var sync = Theme.Secondary("Create/Sync Spaces…");
            sync.ToolTip = "Create or update MEP Spaces from the rooms in the linked model.";
            sync.Click += (_, _) =>
            {
                SyncSpacesCommand.Run(_uiapp);
                Reextract();
            };
            tools.Children.Insert(0, sync);
        }

        p.Children.Add(tools);
        AddContextControls(p);
        var shading = Theme.Secondary("Generic model shading…");
        shading.Click += (_, _) => EditGenericShading();
        shading.IsEnabled = _worker is null;
        p.Children.Add(Theme.Row(_preview.EditGlassTypesButton(), shading));
        if (r.GenericShadingSurfaces.Count > 0)
        {
            var count = r.GenericShadingSurfaces.Values.Sum();
            p.Children.Add(Theme.Muted($"Generic model shading: {count:N0} surfaces from {r.GenericShadingSurfaces.Count} type(s)."));
        }

        var outer = new StackPanel();
        outer.Children.Add(p);
        _preview.PanelContent.Margin = new Thickness(20, 0, 20, 24);
        if (_preview.PanelContent.Parent is System.Windows.Controls.Panel old)
        {
            old.Children.Remove(_preview.PanelContent);
        }

        outer.Children.Add(_preview.PanelContent);
        return outer;
    }

    private void EditGenericShading()
    {
        var types = Extractor.GenericModelTypes(_source);
        if (types.Count == 0)
        {
            MessageBox.Show(_window, "No Generic Model types were found in the primary building model.", "Dagslys");
            return;
        }

        var previous = _source.LoadContextSelection();
        if (GenericShadingWindow.Edit(_window, types, previous) is not { } updated ||
            previous.GenericShading.Count == updated.GenericShading.Count &&
            previous.GenericShading.All(pair => updated.GenericShading.TryGetValue(pair.Key, out var value) && value == pair.Value))
        {
            return;
        }

        try
        {
            Reextract(updated);
            Status("Generic model shading updated.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            MessageBox.Show(_window, $"Generic model shading could not be updated: {ex.Message}", "Dagslys",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddContextControls(StackPanel panel)
    {
        var links = _source.LoadedContextLinks();
        var selected = _source.LoadContextSelection();
        if (links.Count == 0 && selected.LinkIds.Count == 0)
        {
            return;
        }

        panel.Children.Add(Theme.Section("Shading context"));
        panel.Children.Add(Theme.Muted("Include only links used as surrounding shading geometry."));
        foreach (var link in links)
        {
            var context = _extraction.Report.ContextLinks.FirstOrDefault(item => item.LinkId == link.Id);
            var check = new System.Windows.Controls.CheckBox
            {
                Content = context is null ? link.Name : $"{link.Name} ({context.SurfaceCount:N0} surfaces)",
                IsChecked = selected.LinkIds.Contains(link.Id),
                IsEnabled = _worker is null,
                Margin = new Thickness(0, 3, 0, 3),
            };
            check.Click += (_, _) =>
            {
                var updated = _source.LoadContextSelection();
                if (check.IsChecked == true)
                {
                    updated.LinkIds.Add(link.Id);
                }
                else
                {
                    updated.LinkIds.Remove(link.Id);
                }

                try
                {
                    Reextract(updated);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Autodesk.Revit.Exceptions.ApplicationException)
                {
                    check.IsChecked = check.IsChecked != true;
                    MessageBox.Show(_window, $"Shading context could not be updated.\n\n{ex.Message}", "Dagslys",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                Status(check.IsChecked == true ? $"Shading context included: {link.Name}" : $"Shading context removed: {link.Name}");
            };
            panel.Children.Add(check);
        }

        var loadedIds = links.Select(link => link.Id).ToHashSet();
        if (selected.LinkIds.Any(id => !loadedIds.Contains(id)))
        {
            panel.Children.Add(Theme.Muted("A previously selected shading link is unloaded or missing. Check Manage Links before running."));
        }
    }

    private void ExportDiagnostics()
    {
        string folder;
        try
        {
            folder = ExtractionCommand.WriteDiagnostics(_doc, _extraction with
            {
                Job = _extraction.Job with { IncludeBorrowedDaylight = _settings.IncludeBorrowedDaylight },
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(_window, $"Diagnostics could not be saved.\n\n{ex.Message}", "Dagslys",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        Status($"Diagnostics written to {folder}");
        if (MessageBox.Show(_window, $"Diagnostics saved to:\n{folder}\n\nOpen the folder?", "Dagslys",
            MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
        {
            try
            {
                Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                MessageBox.Show(_window, $"Diagnostics are saved at:\n{folder}\n\nThe folder could not be opened: {ex.Message}",
                    "Dagslys", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void Reextract(ContextSelection? contextSelection = null)
    {
        _window.Cursor = Cursors.Wait;
        try
        {
            var extraction = Extractor.Run(_source, contextSelection: contextSelection);
            if (contextSelection is not null)
            {
                _source.SaveContextSelection(contextSelection);
            }

            _extraction = extraction;
        }
        finally
        {
            _window.Cursor = null;
        }

        _preview.Load(_extraction, resetCamera: false);
        UpdateFingerprints();
        BuildLevels();
        RefreshPlan(fit: false);
        RefreshPanel();
    }
}
