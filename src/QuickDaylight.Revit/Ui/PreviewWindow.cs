using System.IO;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using Autodesk.Revit.UI;
using QuickDaylight.Core.Analysis;
using PreviewBounds = QuickDaylight.Core.Geometry.PreviewBounds;
using PreviewFraming = QuickDaylight.Core.Geometry.PreviewFraming;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Model;
using QuickDaylight.Core.Output;
using QuickDaylight.Core.Store;
using QuickDaylight.Core.Simplifier;
using QuickDaylight.Revit.Model;
using DB = Autodesk.Revit.DB;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Grid = System.Windows.Controls.Grid;
using Rectangle = System.Windows.Shapes.Rectangle;
using TextBox = System.Windows.Controls.TextBox;
using WColor = System.Windows.Media.Color;

namespace QuickDaylight.Revit.Ui;

/// <summary>
/// Preview of the analysis model (brief section 6.2): exactly the surfaces sent to Radiance. WPF 3D.
/// Mouse: left click selects, left drag selects with a rectangle (Ctrl/Shift adds), wheel button pans,
/// Shift + wheel button or right button orbits, wheel zooms. Esc clears the selection, F fits the view.
/// Modal, so edits run inside the command's API context.
/// </summary>
internal sealed class PreviewWindow
{
    private enum ShowMode
    {
        Plain,
        Reflectance,
        GlassLt,
        SpaceCategory,
        SpaceUsage,
    }

    private static readonly string[] ShowLabels = ["Model", "Model – reflectance", "Model – glass LT", "Spaces – category (boxes)", "Spaces – usage (boxes)"];
    private const string GlassColorSettings = "preview-glass-colors";

    private static readonly (string Label, Func<SurfaceSource, bool> Match)[] Filters =
    [
        ("All", _ => true),
        ("Windows / glass", s => s.IsGlass || s.Category == "OST_Windows"),
        ("Walls", s => s.Category == "OST_Walls"),
        ("Floors / roofs / ceilings", s => s.Category is "OST_Floors" or "OST_Roofs" or "OST_Ceilings"),
        ("Doors", s => s.Category == "OST_Doors"),
        ("Curtain wall panels", s => s.Category == "OST_CurtainWallPanels"),
        ("Structure", s => s.Category is "OST_StructuralColumns" or "OST_StructuralFraming" or "OST_Columns"),
    ];

    private readonly UIApplication _uiapp;
    private readonly DB.Document _doc;
    private readonly AnalysisSource _source;
    private readonly Func<string, StoredRoom?>? _currentResult;
    private readonly Window _window;
    private readonly Viewport3D _viewport = new() { ClipToBounds = true };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Rectangle _band = new() { Stroke = Brushes.DodgerBlue, StrokeThickness = 1, Fill = new SolidColorBrush(WColor.FromArgb(40, 30, 144, 255)), Visibility = Visibility.Collapsed };
    private readonly ModelVisual3D _scene = new();
    private readonly PerspectiveCamera _camera = new() { FieldOfView = 45, NearPlaneDistance = 0.1, FarPlaneDistance = 5000 };
    private readonly StackPanel _selectionPanel = new();
    private readonly StackPanel _legend = new();
    private readonly TextBlock _stats = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock _north = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _show = new() { ItemsSource = ShowLabels, SelectedIndex = 0, Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ComboBox _filter = new() { ItemsSource = Filters.Select(f => f.Label).ToList(), SelectedIndex = 0, Width = 220, HorizontalAlignment = HorizontalAlignment.Left };

    private readonly Dictionary<MeshGeometry3D, List<int>> _surfaceOfTriangle = [];
    private readonly Dictionary<MeshGeometry3D, List<ExtractedSpace>> _spaceOfTriangle = [];
    private readonly HashSet<string> _selectedElements = new(StringComparer.Ordinal);
    private readonly HashSet<string> _selectedSpaces = new(StringComparer.Ordinal);
    private ModelVisual3D? _highlight;
    private readonly ModelVisual3D _spaceBoxes = new();

    private Extraction _extraction = null!;
    private List<Vector3> _centroids = [];
    private PreviewBounds _buildingBounds, _sceneBounds;
    private readonly Dictionary<double, WColor> _materialColors = [];
    private readonly Dictionary<int, GlassLegendGroup> _glassGroups = [];
    private readonly Dictionary<string, WColor> _glassColors = new(StringComparer.Ordinal);

    private sealed record GlassLegendGroup(string Key, string Name, double Lt);
    private bool _fitWhenVisible;
    private Point3D _target;
    private double _yaw = -135, _pitch = 35, _distance = 100;
    private Point _mouseDown;
    private Point _mouseLast;
    private bool _dragging;

    public PreviewWindow(UIApplication uiapp, DB.Document doc, LinkedModel link)
        : this(uiapp, new AnalysisSource(doc, link))
    {
    }

    /// <param name="host">
    /// The Dagslys window when the preview is its Model tab: the window then shows <see cref="View"/> and
    /// <see cref="PanelContent"/>, provides the extraction (<see cref="Load"/>) and forwards keys (<see cref="HandleKey"/>).
    /// Null for the classic Preview command, which gets its own window.
    /// </param>
    public PreviewWindow(UIApplication uiapp, AnalysisSource source, Window? host = null, Func<string, StoredRoom?>? currentResult = null)
    {
        _uiapp = uiapp;
        _doc = source.Host;
        _source = source;
        _currentResult = currentResult;
        if (_source.IsArk)
        {
            _show.ItemsSource = ShowLabels.Select(label => label.Replace("Spaces", "Rooms", StringComparison.Ordinal)).ToList();
            _show.SelectedIndex = 0;
        }

        _viewport.Camera = _camera;
        _viewport.Children.Add(_scene);
        _overlay.Children.Add(_band);
        View = BuildView();
        PanelContent = BuildPanel();
        if (host is not null)
        {
            _window = host;
            return;
        }

        _window = WindowHelper.Create(uiapp, "Early Stage Daylight – Preview (analysis model)", 1300, 820);
        _window.WindowState = WindowState.Maximized;
        _window.Resources = Theme.Resources();
        _window.Content = Layout();
        _window.KeyDown += (_, e) => HandleKey(e.Key);
    }

    /// <summary>The 3D view (left part of the window).</summary>
    public UIElement View { get; }

    /// <summary>The side panel's content (not scrolled; the host scrolls it).</summary>
    public StackPanel PanelContent { get; }

    /// <summary>Raised after the preview re-read the model or changed materials (an edit), with the new extraction.</summary>
    public event Action<Extraction>? Extracted;

    public void HandleKey(Key key)
    {
        if (key == Key.Escape)
        {
            ClearSelection();
        }
        else if (key == Key.F && Keyboard.FocusedElement is not TextBox)
        {
            FitCamera();
        }
    }

    /// <summary>Shows an extraction made by the host.</summary>
    public void Load(Extraction extraction, bool resetCamera)
    {
        SetExtraction(extraction);
        if (resetCamera)
        {
            FitCamera();
        }
    }

    private ShowMode Mode => (ShowMode)_show.SelectedIndex;

    private bool SpacesMode => Mode is ShowMode.SpaceCategory or ShowMode.SpaceUsage;

    public void ShowDialog()
    {
        Reload(resetCamera: true);
        _window.ShowDialog();
    }

    // ------------------------------------------------------------------ layout

    private UIElement Layout()
    {
        var side = new ScrollViewer { Content = PanelContent, Width = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Brushes.White };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(side, 1);
        grid.Children.Add(View);
        grid.Children.Add(side);
        return grid;
    }

    private UIElement BuildView()
    {
        var view = new Grid();
        view.Children.Add(_viewport);
        view.Children.Add(_overlay);
        var host = new Border { Background = new SolidColorBrush(WColor.FromRgb(245, 246, 248)), Child = view, Focusable = true };
        host.MouseDown += OnMouseDown;
        host.MouseMove += OnMouseMove;
        host.MouseUp += OnMouseUp;
        host.MouseWheel += (_, e) =>
        {
            var limit = Math.Max(20, PreviewFraming.DistanceToFit(_sceneBounds, _camera.FieldOfView, ViewWidth, ViewHeight) * 2);
            _distance = Math.Clamp(_distance * Math.Pow(0.85, e.Delta / 120.0), 0.35, limit);
            UpdateCamera();
        };
        _viewport.SizeChanged += (_, e) =>
        {
            if (_fitWhenVisible && e.NewSize.Width > 1 && e.NewSize.Height > 1)
            {
                FitCamera();
            }
        };
        return host;
    }

    private StackPanel BuildPanel()
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(Theme.Section("Show", first: true));
        panel.Children.Add(_show);
        _show.SelectionChanged += (_, _) =>
        {
            ClearSelection(redraw: false);
            BuildScene();
        };
        panel.Children.Add(Header("Legend"));
        panel.Children.Add(_legend);

        panel.Children.Add(Header("Select"));
        panel.Children.Add(Row(new TextBlock { Text = "Filter: ", VerticalAlignment = VerticalAlignment.Center, Width = 45 }, _filter));
        panel.Children.Add(new TextBlock
        {
            Text = "Click: select · Drag: rectangle · Ctrl/Shift: add · Esc: clear\nWheel button: pan · Shift+wheel button or right button: orbit · Wheel: zoom · F: fit building",
            Foreground = Brushes.Gray,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 6),
        });
        panel.Children.Add(_selectionPanel);

        panel.Children.Add(Header("North"));
        panel.Children.Add(_north);
        var northBox = new TextBox { Width = 60 };
        var setNorth = WindowHelper.Button("Set");
        var resetNorth = WindowHelper.Button(_source.IsArk ? "From model" : "From link");
        setNorth.Click += (_, _) =>
        {
            if (TryValue(northBox.Text, -360, 360, out var deg))
            {
                SaveOverrides(o => o with { NorthAngleDegrees = deg }, "set north");
            }
        };
        resetNorth.Click += (_, _) => SaveOverrides(o => o with { NorthAngleDegrees = null }, "reset north");
        panel.Children.Add(Row(new TextBlock { Text = "Override (° ccw): ", VerticalAlignment = VerticalAlignment.Center }, northBox, setNorth, resetNorth));

        var reload = WindowHelper.Button("Reload from Revit");
        var fit = WindowHelper.Button("Fit building");
        var fitSelection = WindowHelper.Button("Fit selection");
        var fitAll = WindowHelper.Button("Fit all");
        reload.Click += (_, _) => Reload(resetCamera: false);
        fit.Click += (_, _) => FitCamera();
        fitSelection.Click += (_, _) => FitSelection();
        fitAll.Click += (_, _) => FitCamera(_sceneBounds);
        panel.Children.Add(Row(reload));
        if (!_source.IsArk)
        {
            var review = Theme.Secondary("Review glazing overrides…");
            review.Click += (_, _) => ReviewGlazingOverrides();
            panel.Children.Add(Row(review));
        }
        panel.Children.Add(Row(fit, fitSelection, fitAll));
        panel.Children.Add(new Expander
        {
            Header = new TextBlock { Text = "Model statistics", FontWeight = FontWeights.SemiBold },
            Content = _stats,
            IsExpanded = false,
            Margin = new Thickness(0, 10, 0, 0),
        });
        panel.Children.Add(new TextBlock { Text = "The view shows exactly the surfaces sent to Radiance.", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap });
        return panel;
    }

    private static TextBlock Header(string text) => Theme.Section(text);

    private static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        foreach (var i in items)
        {
            row.Children.Add(i);
        }

        return row;
    }

    // ------------------------------------------------------------------ data

    private void Reload(bool resetCamera)
    {
        Extraction extraction;
        _window.Cursor = Cursors.Wait;
        try
        {
            extraction = Extractor.Run(_source);
        }
        finally
        {
            _window.Cursor = null;
        }

        SetExtraction(extraction);
        if (resetCamera)
        {
            FitCamera();
        }

        Extracted?.Invoke(extraction);
        RefreshResults();
    }

    public void RefreshResults()
    {
        if (_source.IsArk && SpacesMode && Mode != ShowMode.SpaceUsage)
        {
            BuildScene();
            ShowSelection();
        }
    }

    private void SetExtraction(Extraction extraction)
    {
        _extraction = extraction;
        (_buildingBounds, _sceneBounds) = PreviewFraming.GetBounds(extraction.Job.Surfaces, extraction.Sources);
        _centroids = _extraction.Job.Surfaces
            .Select(s => s.Vertices.Aggregate(Vector3.Zero, (sum, v) => sum + new Vector3((float)v[0], (float)v[1], (float)v[2])) / s.Vertices.Length)
            .ToList();
        var uids = _extraction.Sources.Select(s => s.ElementUid).ToHashSet();
        _selectedElements.RemoveWhere(u => !uids.Contains(u));
        BuildScene();
        UpdateInfo();
        ShowSelection();
    }

    private void UpdateInfo()
    {
        var r = _extraction.Report;
        var overrides = _source.LoadOverrides();
        _north.Text = $"True north: {ModelCheckReport.NorthText(r.NorthAngleDegrees)}" + (overrides.NorthAngleDegrees is null ? (_source.IsArk ? " (from the open model)" : " (from the linked model)") : " (override)");

        var sb = new StringBuilder();
        sb.AppendLine($"{_source.ZoneNames}: {r.SpaceCount}, analysable {r.AnalysableCount} · windows/glazing: {r.WindowCount}");
        var noWindows = r.Issues.Count(i => i.Code == IssueCode.NoWindows);
        var notEnclosed = r.Issues.Count(i => i.Code is IssueCode.SpaceNotEnclosed or IssueCode.RoomNotEnclosed);
        if (noWindows > 0)
        {
            sb.AppendLine($"⚠ {noWindows} {_source.ZoneNames} without windows");
        }

        if (notEnclosed > 0)
        {
            sb.AppendLine($"⚠ {notEnclosed} {_source.ZoneNames} not enclosed");
        }

        sb.AppendLine($"Overrides in this project: {overrides.Count}");
        var unmatchedPanels = r.Issues.Count(i => i.Code == IssueCode.GlazingPanelOverrideUnmatched);
        if (unmatchedPanels > 0)
        {
            sb.AppendLine($"⚠ {unmatchedPanels} glazing panel override match(es) to review in Model check");
        }
        sb.AppendLine($"Triangles: {r.Triangles.Total:N0}");
        foreach (var kv in r.Triangles.ByCategory.OrderByDescending(kv => kv.Value))
        {
            sb.AppendLine($"   {kv.Key}: {kv.Value:N0}");
        }

        sb.AppendLine("Heaviest families:");
        foreach (var kv in r.Triangles.Heaviest(6))
        {
            sb.AppendLine($"   {kv.Key}: {kv.Value:N0}");
        }

        _stats.Text = sb.ToString().TrimEnd();
    }

    // ------------------------------------------------------------------ scene

    /// <summary>Reflectance (opaque) or LT (glass) of a surface, from its material id.</summary>
    private double? Value(int surface, bool glass) => MaterialIds.Definition(_extraction.Job.Surfaces[surface].Material) switch
    {
        GlassMaterial g when glass => g.Lt,
        OpaqueMaterial o when !glass => o.Reflectance,
        _ => null,
    };

    private void BuildScene()
    {
        _scene.Children.Clear();
        _surfaceOfTriangle.Clear();
        _spaceOfTriangle.Clear();
        _highlight = null;

        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(WColor.FromRgb(120, 120, 120)));
        group.Children.Add(new DirectionalLight(WColor.FromRgb(160, 160, 160), new Vector3D(-0.4, -0.6, -1)));
        group.Children.Add(new DirectionalLight(WColor.FromRgb(60, 60, 60), new Vector3D(0.5, 0.3, 0.6)));
        var transparent = new List<GeometryModel3D>();
        var surfaces = _extraction.Job.Surfaces;
        var sources = _extraction.Sources;

        _materialColors.Clear();
        _glassGroups.Clear();
        _glassColors.Clear();
        if (Mode == ShowMode.GlassLt)
        {
            BuildGlassColors();
        }
        else if (Mode == ShowMode.Reflectance)
        {
            var values = Enumerable.Range(0, surfaces.Count)
                .Where(index => !sources[index].IsGlass)
                .Select(index => DisplayValue(Value(index, false) ?? 0))
                .Distinct().Order().ToList();
            for (var index = 0; index < values.Count; index++)
            {
                _materialColors.Add(values[index], PreviewColorPicker.DefaultColor(index));
            }
        }

        // Glass types with the same Radiance material can have different preview colors.
        foreach (var byMaterial in Enumerable.Range(0, surfaces.Count)
            .GroupBy(i => (surfaces[i].Material, GlassKey: _glassGroups.GetValueOrDefault(i)?.Key)))
        {
            var first = byMaterial.First();
            var glass = sources[first].IsGlass;
            var value = Value(first, glass);
            System.Windows.Media.Media3D.Material material;
            bool pickable;
            switch (Mode)
            {
                case ShowMode.Plain when !glass:
                    material = Solid(WColor.FromRgb(214, 214, 210));
                    pickable = true;
                    break;
                case ShowMode.Plain:
                    material = Ghost(WColor.FromArgb(120, 110, 165, 235));
                    pickable = true;
                    break;
                case ShowMode.Reflectance when !glass:
                    material = Solid(LegendColor(value ?? 0.5));
                    pickable = true;
                    break;
                case ShowMode.GlassLt when glass:
                    material = Solid(_glassColors[_glassGroups[first].Key]);
                    pickable = true;
                    break;
                case ShowMode.Reflectance:
                    material = Ghost(WColor.FromArgb(70, 120, 170, 255));
                    pickable = true;
                    break;
                case ShowMode.GlassLt:
                    material = Ghost(WColor.FromArgb(28, 150, 150, 150));
                    pickable = false;
                    break;
                default: // Spaces modes: glass drawn separately (assigned / not assigned to a Space)
                    continue;
            }

            var mesh = new MeshGeometry3D();
            var owners = new List<int>();
            foreach (var i in byMaterial)
            {
                AddPolygon(mesh, Vertices(i), owners, i);
            }

            if (pickable)
            {
                _surfaceOfTriangle[mesh] = owners;
            }

            var model = new GeometryModel3D(mesh, material) { BackMaterial = material };
            if (material is DiffuseMaterial { Brush: SolidColorBrush { Color.A: < 255 } })
            {
                transparent.Add(model);
            }
            else
            {
                group.Children.Add(model);
            }
        }

        GeometryModel3D? faintWindows = null;
        if (SpacesMode)
        {
            // Windows: blue where they count as exterior glazing for a Space, faint grey where they do not.
            var assigned = new MeshGeometry3D();
            var unassigned = new MeshGeometry3D();
            for (var i = 0; i < surfaces.Count; i++)
            {
                if (sources[i].IsGlass)
                {
                    AddPolygon(_extraction.SpaceOfSurface[i] is null ? unassigned : assigned, Vertices(i), null, 0);
                }
            }

            group.Children.Add(new GeometryModel3D(assigned, Solid(WColor.FromRgb(40, 110, 230))) { BackMaterial = Solid(WColor.FromRgb(40, 110, 230)) });
            var faint = Ghost(WColor.FromArgb(50, 140, 140, 140));
            faintWindows = new GeometryModel3D(unassigned, faint) { BackMaterial = faint };
        }

        // Transparent last, so what is behind them is drawn first.
        foreach (var t in transparent)
        {
            group.Children.Add(t);
        }

        group.Children.Add(NorthArrow());
        group.Freeze();
        _scene.Content = group;
        _scene.Children.Add(_spaceBoxes); // after the opaque windows: the tinted box walls let them show through
        if (faintWindows is not null)
        {
            _scene.Children.Add(new ModelVisual3D { Content = faintWindows }); // after the boxes' solid floors
        }

        BuildLegend();
        UpdateHighlight();
    }

    /// <summary>Selected Spaces: a colour no category or usage uses (yellow is "Uncertain").</summary>
    private static readonly WColor SpaceSelectionColor = WColor.FromRgb(200, 40, 200);

    /// <summary>
    /// Spaces as coloured boxes (Spaces views only): solid floor, walls and top tinted in the category/usage colour,
    /// so the windows of each Space show through. Each outline is inset 5 cm so neighbouring boxes do not share
    /// (and flicker on) the same wall plane. Selected Spaces are drawn whole in the selection colour.
    /// Rebuilt on its own when the selection changes.
    /// </summary>
    private void BuildSpaceBoxes()
    {
        foreach (var mesh in _spaceOfTriangle.Keys.ToList())
        {
            _spaceOfTriangle.Remove(mesh);
        }

        var group = new Model3DGroup();
        _spaceBoxes.Content = group;
        if (!SpacesMode)
        {
            return;
        }

        var opaque = new List<GeometryModel3D>();
        var transparent = new List<GeometryModel3D>();
        foreach (var byColor in _extraction.Spaces.Where(s => s.Floor is not null)
                     .GroupBy(s => _selectedSpaces.Contains(s.Space.UniqueId) ? SpaceSelectionColor : SpaceColor(s)))
        {
            var selected = byColor.Key == SpaceSelectionColor;
            var floor = new MeshGeometry3D();
            var shell = new MeshGeometry3D();
            var floorOwners = new List<ExtractedSpace>();
            var shellOwners = new List<ExtractedSpace>();
            foreach (var s in byColor)
            {
                var outline = s.Floor!.Inset(0.05);
                if (outline.Count < 3)
                {
                    outline = s.Floor.Vertices;
                }

                var z0 = (float)s.FloorZ + 0.02f;
                var z1 = (float)(s.FloorZ + BoxHeight(s));
                var before = floor.Positions.Count / 3;
                AddPolygon(floor, outline.Select(p => new Vector3((float)p.X, (float)p.Y, z0)).ToList(), null, 0);
                floorOwners.AddRange(Enumerable.Repeat(s, (floor.Positions.Count / 3) - before));

                before = shell.Positions.Count / 3;
                AddPolygon(shell, outline.Select(p => new Vector3((float)p.X, (float)p.Y, z1)).ToList(), null, 0);
                for (var i = 0; i < outline.Count; i++)
                {
                    var a = outline[i];
                    var b = outline[(i + 1) % outline.Count];
                    AddPolygon(shell, [new((float)a.X, (float)a.Y, z0), new((float)b.X, (float)b.Y, z0), new((float)b.X, (float)b.Y, z1), new((float)a.X, (float)a.Y, z1)], null, 0);
                }

                shellOwners.AddRange(Enumerable.Repeat(s, (shell.Positions.Count / 3) - before));
            }

            _spaceOfTriangle[floor] = floorOwners;
            _spaceOfTriangle[shell] = shellOwners;
            System.Windows.Media.Media3D.Material floorMaterial = Solid(byColor.Key);
            var shellColor = WColor.FromArgb((byte)(selected ? 150 : 115), byColor.Key.R, byColor.Key.G, byColor.Key.B);
            System.Windows.Media.Media3D.Material shellMaterial = Ghost(shellColor);
            if (selected)
            {
                var glow = new MaterialGroup();
                glow.Children.Add(Ghost(shellColor));
                glow.Children.Add(new EmissiveMaterial(new SolidColorBrush(WColor.FromArgb(90, byColor.Key.R, byColor.Key.G, byColor.Key.B))));
                shellMaterial = glow;
            }

            opaque.Add(new GeometryModel3D(floor, floorMaterial) { BackMaterial = floorMaterial });
            var shellModel = new GeometryModel3D(shell, shellMaterial) { BackMaterial = shellMaterial };
            if (selected)
            {
                transparent.Add(shellModel); // drawn last, so it is not hidden behind other tinted boxes
            }
            else
            {
                transparent.Insert(0, shellModel);
            }
        }

        foreach (var m in opaque.Concat(transparent))
        {
            group.Children.Add(m);
        }
    }

    private void BuildLegend()
    {
        _legend.Children.Clear();
        var sources = _extraction.Sources;
        void Entry(WColor color, string text, Action? select, Action? editColor = null)
        {
            UIElement swatch;
            if (editColor is null)
            {
                swatch = new Border { Width = 18, Height = 14, Background = new SolidColorBrush(color), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 0) };
            }
            else
            {
                var button = PreviewColorPicker.Swatch(color, $"Change preview color for {text}");
                button.Click += (_, _) => editColor();
                swatch = button;
            }
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Width = 260 };
            var row = Row(swatch, label);
            if (select is not null)
            {
                var b = WindowHelper.Button("Select");
                b.Padding = new Thickness(6, 0, 6, 0);
                b.MinWidth = 0;
                b.Click += (_, _) => select();
                row.Children.Add(b);
            }

            _legend.Children.Add(row);
        }

        if (Mode == ShowMode.Plain)
        {
            Entry(WColor.FromRgb(214, 214, 210), "Opaque surfaces", null);
            Entry(WColor.FromRgb(150, 190, 240), "Glass", null);
            return;
        }

        if (SpacesMode)
        {
            Entry(WColor.FromRgb(40, 110, 230), "Window counted for a Space", null);
            Entry(WColor.FromRgb(200, 200, 200), "Window not counted (interior / no Space)", null);
        }

        if (Mode == ShowMode.GlassLt)
        {
            foreach (var group in _glassGroups.GroupBy(item => item.Value)
                .OrderBy(item => item.Key.Lt).ThenBy(item => item.Key.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.Key.Key, StringComparer.Ordinal))
            {
                var entry = group.Key;
                var elements = group.Select(item => sources[item.Key].ElementUid).Distinct().ToList();
                var color = _glassColors[entry.Key];
                Entry(color, $"LT {entry.Lt:0.00} ({entry.Name}) – {elements.Count} element(s)",
                    () => SelectElements(elements, additive: Keyboard.Modifiers.HasFlag(ModifierKeys.Control)),
                    () => EditGlassColor(entry, color));
            }
            Entry(WColor.FromRgb(225, 225, 225), "Other surfaces (ghosted)", null);
        }
        else if (Mode == ShowMode.Reflectance)
        {
            var groups = Enumerable.Range(0, sources.Count)
                .Where(i => !sources[i].IsGlass)
                .GroupBy(i => DisplayValue(Value(i, false) ?? 0))
                .OrderBy(g => g.Key);
            foreach (var g in groups)
            {
                var elements = g.Select(i => sources[i].ElementUid).Distinct().ToList();
                Entry(
                    LegendColor(g.Key),
                    $"R {g.Key:0.00} – {elements.Count} element(s)",
                    () => SelectElements(elements, additive: Keyboard.Modifiers.HasFlag(ModifierKeys.Control)));
            }

            Entry(WColor.FromRgb(170, 200, 255), "Glass (ghosted)", null);
        }
        else if (Mode == ShowMode.SpaceCategory)
        {
            foreach (var (label, color) in new[] { ("Passed", CategoryColor("Passed")), ("Uncertain", CategoryColor("Uncertain")), ("Underperforming", CategoryColor("Underperforming")), ("Not run yet", CategoryColor("")), ("Not analysed", WColor.FromRgb(200, 200, 200)) })
            {
                var spaces = _extraction.Spaces.Where(s => s.Floor is not null && SpaceColor(s) == color).Select(s => s.Space.UniqueId).ToList();
                Entry(color, $"{label} – {spaces.Count}", () => SelectSpaces(spaces, Keyboard.Modifiers.HasFlag(ModifierKeys.Control)));
            }
        }
        else
        {
            foreach (var usage in new[] { SpaceUsage.Bolig, SpaceUsage.Arbejdsrum })
            {
                var spaces = _extraction.Spaces.Where(s => s.Floor is not null && s.Settings.Usage == usage).Select(s => s.Space.UniqueId).ToList();
                Entry(UsageColor(usage), $"{usage} – {spaces.Count}", () => SelectSpaces(spaces, Keyboard.Modifiers.HasFlag(ModifierKeys.Control)));
            }
        }
    }

    private List<Vector3> Vertices(int surface) =>
        _extraction.Job.Surfaces[surface].Vertices.Select(v => new Vector3((float)v[0], (float)v[1], (float)v[2])).ToList();

    /// <summary>Adds a planar polygon as separate triangles (own vertices, so a hit's vertex index gives the triangle).</summary>
    private static void AddPolygon(MeshGeometry3D mesh, List<Vector3> polygon, List<int>? triangleOwner, int owner)
    {
        var idx = Triangulator.Triangulate(polygon);
        for (var k = 0; k + 2 < idx.Count; k += 3)
        {
            for (var j = 0; j < 3; j++)
            {
                var v = polygon[idx[k + j]];
                mesh.Positions.Add(new Point3D(v.X, v.Y, v.Z));
                mesh.TriangleIndices.Add(mesh.Positions.Count - 1);
            }

            triangleOwner?.Add(owner);
        }
    }

    /// <summary>Box height: up to the next level minus a slab allowance, at least 2.2 m.</summary>
    private static double BoxHeight(ExtractedSpace s) => Math.Clamp(s.TopZ - s.FloorZ - 0.3, 2.2, 8);

    private static DiffuseMaterial Solid(WColor c) => new(new SolidColorBrush(c));

    private static DiffuseMaterial Ghost(WColor c) => new(new SolidColorBrush(c));

    private static double DisplayValue(double value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private WColor LegendColor(double value) =>
        _materialColors.GetValueOrDefault(DisplayValue(value), WColor.FromRgb(120, 120, 120));

    private static WColor WpfColor(Rgb color) => WColor.FromRgb(color.R, color.G, color.B);

    private void BuildGlassColors()
    {
        var overrides = _source.LoadOverrides();
        var spaceGlass = _extraction.Spaces.ToDictionary(space => space.Space.UniqueId, space => space.Settings.Glass);
        var saved = LocalStore.For(_doc).LoadSettings<Dictionary<string, Rgb>>(GlassColorSettings);
        for (var i = 0; i < _extraction.Sources.Count; i++)
        {
            var source = _extraction.Sources[i];
            if (!source.IsGlass)
            {
                continue;
            }

            var glass = overrides.ResolveGlass(source,
                _extraction.SpaceOfSurface[i] is { } space ? spaceGlass.GetValueOrDefault(space) : null);
            var lt = DisplayValue(Value(i, true) ?? glass.Lt);
            var key = glass.TypeId is { } id ? "type:" + id : "lt:" + lt.ToString("0.00", CultureInfo.InvariantCulture);
            _glassGroups[i] = new GlassLegendGroup(key, glass.Name, lt);
        }

        var groups = _glassGroups.Values.Distinct().OrderBy(group => group.Lt)
            .ThenBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(group => group.Key, StringComparer.Ordinal).ToList();
        for (var i = 0; i < groups.Count; i++)
        {
            var key = groups[i].Key;
            _glassColors[key] = saved.TryGetValue(key, out var color) ? WpfColor(color) : PreviewColorPicker.DefaultColor(i);
        }
    }

    private void EditGlassColor(GlassLegendGroup entry, WColor current)
    {
        if (!PreviewColorPicker.Edit(_window, entry.Name, current, out var color))
        {
            return;
        }

        try
        {
            var store = LocalStore.For(_doc);
            var saved = store.LoadSettings<Dictionary<string, Rgb>>(GlassColorSettings);
            if (color is { } custom)
            {
                saved[entry.Key] = custom;
            }
            else
            {
                saved.Remove(entry.Key);
            }
            store.SaveSettings(GlassColorSettings, saved);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(_window, $"Preview color could not be saved: {ex.Message}", "Dagslys");
            return;
        }

        BuildScene();
    }

    private static WColor CategoryColor(string? category) => category switch
    {
        nameof(DaylightCategory.Passed) => WColor.FromRgb(110, 200, 90),
        nameof(DaylightCategory.Uncertain) => WColor.FromRgb(255, 220, 60),
        nameof(DaylightCategory.Underperforming) => WColor.FromRgb(230, 70, 60),
        _ => WColor.FromRgb(160, 190, 220),
    };

    private static WColor UsageColor(SpaceUsage usage) => usage == SpaceUsage.Arbejdsrum ? WColor.FromRgb(120, 160, 230) : WColor.FromRgb(240, 180, 120);

    private WColor SpaceColor(ExtractedSpace s) =>
        Mode == ShowMode.SpaceUsage ? UsageColor(s.Settings.Usage)
        : !s.Analysable ? WColor.FromRgb(200, 200, 200)
        : CategoryColor(Category(s));

    private string? Category(ExtractedSpace zone) => _source.IsArk
        ? _currentResult?.Invoke(zone.Space.UniqueId)?.Category
        : SpaceParameters.GetText(zone.Space, ParameterSchema.Category);

    private Model3D NorthArrow()
    {
        var (min, max) = _buildingBounds;
        var size = (float)Math.Max(2, Math.Max(max.X - min.X, max.Y - min.Y) * 0.06);
        var angle = (_extraction.Report.NorthAngleDegrees + 90) * Math.PI / 180;
        var dir = new Vector3((float)Math.Cos(angle), (float)Math.Sin(angle), 0);
        var side = new Vector3(-dir.Y, dir.X, 0);
        var c = new Vector3(min.X - (size * 1.5f), max.Y - size, min.Z);
        var mesh = new MeshGeometry3D();
        AddPolygon(mesh, [c + (dir * size), c - (dir * size * 0.6f) + (side * size * 0.45f), c - (dir * size * 0.3f), c - (dir * size * 0.6f) - (side * size * 0.45f)], null, 0);
        var red = Solid(WColor.FromRgb(210, 40, 40));
        return new GeometryModel3D(mesh, red) { BackMaterial = red };
    }

    // ------------------------------------------------------------------ camera and mouse

    private double ViewWidth => _viewport.ActualWidth > 1 ? _viewport.ActualWidth : 900;
    private double ViewHeight => _viewport.ActualHeight > 1 ? _viewport.ActualHeight : 650;

    private void FitCamera()
    {
        _fitWhenVisible = _viewport.ActualWidth <= 1 || _viewport.ActualHeight <= 1;
        FitCamera(_buildingBounds);
    }

    private void FitCamera(PreviewBounds bounds)
    {
        var center = bounds.Center;
        _target = new Point3D(center.X, center.Y, center.Z);
        _distance = PreviewFraming.DistanceToFit(bounds, _camera.FieldOfView, ViewWidth, ViewHeight);
        UpdateCamera();
    }

    private void FitSelection()
    {
        var points = _extraction.Sources.Select((source, i) => (source, i))
            .Where(item => _selectedElements.Contains(item.source.ElementUid))
            .SelectMany(item => Vertices(item.i));
        var zonePoints = _extraction.Spaces.Where(zone => _selectedSpaces.Contains(zone.Space.UniqueId) && zone.Floor is not null)
            .SelectMany(zone => zone.Floor!.Vertices.SelectMany(point => new[]
            {
                new Vector3((float)point.X, (float)point.Y, (float)zone.FloorZ),
                new Vector3((float)point.X, (float)point.Y, (float)(zone.FloorZ + BoxHeight(zone))),
            }));
        if (PreviewBounds.From(points.Concat(zonePoints)) is { } bounds)
        {
            _fitWhenVisible = false;
            FitCamera(bounds);
        }
    }

    private void UpdateCamera()
    {
        var yaw = _yaw * Math.PI / 180;
        var pitch = _pitch * Math.PI / 180;
        var offset = new Vector3D(Math.Cos(pitch) * Math.Cos(yaw), Math.Cos(pitch) * Math.Sin(yaw), Math.Sin(pitch)) * _distance;
        _camera.Position = _target + offset;
        _camera.LookDirection = -offset;
        _camera.UpDirection = new Vector3D(0, 0, 1);
        _camera.NearPlaneDistance = Math.Clamp(_distance / 500, 0.01, 10);
        var center = _sceneBounds.Center;
        var sceneOffset = (new Point3D(center.X, center.Y, center.Z) - _camera.Position).Length;
        _camera.FarPlaneDistance = Math.Max(100, sceneOffset + _sceneBounds.Radius + 10);
    }

    /// <summary>Screen position of a model point, or null if it is behind the camera.</summary>
    private Point? ToScreen(Vector3 p)
    {
        var look = _camera.LookDirection;
        look.Normalize();
        var right = Vector3D.CrossProduct(look, new Vector3D(0, 0, 1));
        right.Normalize();
        var up = Vector3D.CrossProduct(right, look);
        var v = new Point3D(p.X, p.Y, p.Z) - _camera.Position;
        var z = Vector3D.DotProduct(v, look);
        if (z <= _camera.NearPlaneDistance)
        {
            return null;
        }

        var w = _viewport.ActualWidth;
        var h = _viewport.ActualHeight;
        var f = (w / 2) / Math.Tan(_camera.FieldOfView * Math.PI / 360);
        return new Point((w / 2) + (f * Vector3D.DotProduct(v, right) / z), (h / 2) - (f * Vector3D.DotProduct(v, up) / z));
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        ((UIElement)sender).Focus();
        _mouseDown = _mouseLast = e.GetPosition(_viewport);
        _dragging = false;
        ((UIElement)sender).CaptureMouse();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(_viewport);
        var d = p - _mouseLast;
        _mouseLast = p;
        if ((p - _mouseDown).Length > 4 && (e.LeftButton == MouseButtonState.Pressed || e.MiddleButton == MouseButtonState.Pressed || e.RightButton == MouseButtonState.Pressed))
        {
            _dragging = true;
        }

        if (e.LeftButton == MouseButtonState.Pressed && _dragging)
        {
            _band.Visibility = Visibility.Visible;
            Canvas.SetLeft(_band, Math.Min(p.X, _mouseDown.X));
            Canvas.SetTop(_band, Math.Min(p.Y, _mouseDown.Y));
            _band.Width = Math.Abs(p.X - _mouseDown.X);
            _band.Height = Math.Abs(p.Y - _mouseDown.Y);
        }
        else if (e.MiddleButton == MouseButtonState.Pressed && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && e.RightButton != MouseButtonState.Pressed)
        {
            var look = _camera.LookDirection;
            look.Normalize();
            var right = Vector3D.CrossProduct(look, new Vector3D(0, 0, 1));
            right.Normalize();
            var up = Vector3D.CrossProduct(right, look);
            var scale = 2 * _distance * Math.Tan(_camera.FieldOfView * Math.PI / 360) / ViewWidth;
            _target += (-right * d.X * scale) + (up * d.Y * scale);
            UpdateCamera();
        }
        else if (e.RightButton == MouseButtonState.Pressed || e.MiddleButton == MouseButtonState.Pressed)
        {
            var degreesPerPixel = 165 / Math.Min(ViewWidth, ViewHeight);
            _yaw -= d.X * degreesPerPixel;
            _pitch = Math.Clamp(_pitch + (d.Y * degreesPerPixel), -89, 89);
            UpdateCamera();
        }
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        ((UIElement)sender).ReleaseMouseCapture();
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        var additive = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (_band.Visibility == Visibility.Visible)
        {
            _band.Visibility = Visibility.Collapsed;
            BoxSelect(new Rect(_mouseDown, e.GetPosition(_viewport)), additive);
        }
        else if (!_dragging)
        {
            Pick(e.GetPosition(_viewport), additive);
        }
    }

    // ------------------------------------------------------------------ selection

    private Func<SurfaceSource, bool> FilterMatch => Filters[Math.Max(0, _filter.SelectedIndex)].Match;

    /// <summary>A surface can be selected if the current view shows it pickable and it passes the filter.</summary>
    private bool Selectable(int surface)
    {
        var s = _extraction.Sources[surface];
        return Mode switch
        {
            ShowMode.Plain or ShowMode.Reflectance => FilterMatch(s),
            ShowMode.GlassLt => s.IsGlass && FilterMatch(s),
            _ => false,
        };
    }

    private void Pick(Point p, bool additive)
    {
        int? surface = null;
        ExtractedSpace? space = null;
        VisualTreeHelper.HitTest(_viewport, null, r =>
        {
            if (r is not RayMeshGeometry3DHitTestResult m)
            {
                return HitTestResultBehavior.Continue;
            }

            var triangle = m.VertexIndex1 / 3;
            if (_spaceOfTriangle.TryGetValue(m.MeshHit, out var spaces) && triangle < spaces.Count)
            {
                space = spaces[triangle];
                return HitTestResultBehavior.Stop;
            }

            if (_surfaceOfTriangle.TryGetValue(m.MeshHit, out var owners) && triangle < owners.Count && Selectable(owners[triangle]))
            {
                surface = owners[triangle];
                return HitTestResultBehavior.Stop;
            }

            return HitTestResultBehavior.Continue; // ghosted or filtered out: look behind it
        }, new PointHitTestParameters(p));

        if (space is not null)
        {
            ToggleOrSet(_selectedSpaces, space.Space.UniqueId, additive);
            _selectedElements.Clear();
        }
        else if (surface is { } i)
        {
            ToggleOrSet(_selectedElements, _extraction.Sources[i].ElementUid, additive);
            _selectedSpaces.Clear();
        }
        else if (!additive)
        {
            ClearSelection(redraw: false);
        }

        SelectionChanged();
    }

    private static void ToggleOrSet(HashSet<string> set, string id, bool additive)
    {
        if (!additive)
        {
            set.Clear();
            set.Add(id);
        }
        else if (!set.Remove(id))
        {
            set.Add(id);
        }
    }

    private void BoxSelect(Rect rect, bool additive)
    {
        if (!additive)
        {
            _selectedElements.Clear();
            _selectedSpaces.Clear();
        }

        if (SpacesMode)
        {
            foreach (var s in _extraction.Spaces.Where(s => s.Floor is not null))
            {
                var c = new Vector3((float)s.Floor!.Vertices.Average(v => v.X), (float)s.Floor.Vertices.Average(v => v.Y), (float)s.FloorZ);
                if (ToScreen(c) is { } sp && rect.Contains(sp))
                {
                    _selectedSpaces.Add(s.Space.UniqueId);
                }
            }
        }
        else
        {
            for (var i = 0; i < _centroids.Count; i++)
            {
                if (Selectable(i) && ToScreen(_centroids[i]) is { } sp && rect.Contains(sp))
                {
                    _selectedElements.Add(_extraction.Sources[i].ElementUid);
                }
            }
        }

        SelectionChanged();
    }

    private void SelectElements(IEnumerable<string> uids, bool additive)
    {
        if (!additive)
        {
            _selectedElements.Clear();
        }

        _selectedSpaces.Clear();
        _selectedElements.UnionWith(uids);
        SelectionChanged();
    }

    private void SelectSpaces(IEnumerable<string> uids, bool additive)
    {
        if (!additive)
        {
            _selectedSpaces.Clear();
        }

        _selectedElements.Clear();
        _selectedSpaces.UnionWith(uids);
        SelectionChanged();
    }

    private void ClearSelection(bool redraw = true)
    {
        _selectedElements.Clear();
        _selectedSpaces.Clear();
        if (redraw)
        {
            SelectionChanged();
        }
    }

    private void SelectionChanged()
    {
        UpdateHighlight();
        ShowSelection();
        SelectInRevit();
    }

    private void UpdateHighlight()
    {
        if (_highlight is not null)
        {
            _scene.Children.Remove(_highlight);
            _highlight = null;
        }

        // Selected Spaces are coloured as whole boxes in BuildSpaceBoxes.
        BuildSpaceBoxes();

        var mesh = new MeshGeometry3D();
        if (_selectedElements.Count > 0)
        {
            for (var i = 0; i < _extraction.Sources.Count; i++)
            {
                if (_selectedElements.Contains(_extraction.Sources[i].ElementUid))
                {
                    AddPolygon(mesh, Vertices(i), null, 0);
                }
            }
        }

        if (mesh.Positions.Count == 0)
        {
            return;
        }

        var material = new MaterialGroup();
        material.Children.Add(new DiffuseMaterial(new SolidColorBrush(WColor.FromArgb(170, 255, 200, 0))));
        material.Children.Add(new EmissiveMaterial(new SolidColorBrush(WColor.FromArgb(110, 255, 160, 0))));
        _highlight = new ModelVisual3D { Content = new GeometryModel3D(mesh, material) { BackMaterial = material } };
        _scene.Children.Add(_highlight);
    }

    private void SelectInRevit()
    {
        try
        {
            var selection = _uiapp.ActiveUIDocument.Selection;
            if (_selectedSpaces.Count > 0)
            {
                selection.SetElementIds(_extraction.Spaces.Where(s => _selectedSpaces.Contains(s.Space.UniqueId)).Select(s => s.Space.Id).ToList());
            }
            else if (_selectedElements.Count is > 0 and <= 500)
            {
                var ids = _extraction.Sources.Where(s => s.ContextLinkId is null && _selectedElements.Contains(s.ElementUid))
                    .Select(s => new DB.ElementId(s.ElementId)).Distinct().ToList();
                if (ids.Count == 0)
                {
                    return;
                }

                if (_source.Link is { } link)
                {
                    var references = ids.Select(id => link.Document.GetElement(id))
                        .Where(e => e is not null)
                        .Select(e => new DB.Reference(e).CreateLinkReference(link.Instance))
                        .ToList();
                    selection.SetReferences(references);
                }
                else
                {
                    selection.SetElementIds(ids);
                }
            }
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or ArgumentException)
        {
            // Selecting in Revit is a convenience only.
        }
    }

    // ------------------------------------------------------------------ editing

    private void ShowSelection()
    {
        _selectionPanel.Children.Clear();
        if (_selectedSpaces.Count > 0)
        {
            ShowSpaces();
        }
        else if (_selectedElements.Count > 0)
        {
            ShowElements();
        }
        else
        {
            _selectionPanel.Children.Add(new TextBlock
            {
                Text = SpacesMode ? $"Select {_source.ZoneNames} to edit usage, exclusion, glass and merge group." : "Select surfaces or windows to edit reflectance, glass LT or simplification.",
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
            });
        }
    }

    private void ShowElements()
    {
        var overrides = _source.LoadOverrides();
        var indices = Enumerable.Range(0, _extraction.Sources.Count).Where(i => _selectedElements.Contains(_extraction.Sources[i].ElementUid)).ToList();
        var sources = indices.Select(i => _extraction.Sources[i]).ToList();
        var glassIdx = indices.Where(i => _extraction.Sources[i].IsGlass).ToList();
        var opaqueIdx = indices.Where(i => !_extraction.Sources[i].IsGlass).ToList();
        var families = sources.Select(s => s.FamilyType).Where(f => f.Length > 0).Distinct().ToList();

        var info = new StringBuilder();
        if (_selectedElements.Count == 1)
        {
            var s = sources[0];
            info.AppendLine(s.FamilyType);
            info.AppendLine($"Category: {s.Category.Replace("OST_", "")} · element {s.ElementId}");
            foreach (var m in sources.Select(x => x.RevitMaterial).Where(m => m.Length > 0).Distinct())
            {
                info.AppendLine($"Revit material: {m}");
            }
        }
        else
        {
            info.AppendLine($"{_selectedElements.Count} elements, {families.Count} family type(s)");
            foreach (var f in families.Take(5))
            {
                info.AppendLine($"   {f}");
            }

            if (families.Count > 5)
            {
                info.AppendLine($"   … and {families.Count - 5} more");
            }
        }

        if (glassIdx.Count > 0)
        {
            info.AppendLine("Glass LT: " + Summary(glassIdx.Select(i => Value(i, true) ?? 0)));
        }

        if (opaqueIdx.Count > 0)
        {
            info.AppendLine("Reflectance: " + Summary(opaqueIdx.Select(i => Value(i, false) ?? 0)));
        }

        _selectionPanel.Children.Add(new TextBlock { Text = info.ToString().TrimEnd(), TextWrapping = TextWrapping.Wrap });
        _selectionPanel.Children.Add(new TextBlock { Text = "Changes apply at once (pick a value, or type and press Enter).", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });

        if (_source.Link is not null && _selectedElements.Count == 1
            && sources[0] is { Category: "OST_Windows", ContextLinkId: null } window
            && overrides.Rule(SimplifierRules.Default, window.Category, window.FamilyType) == SimplifyRule.Glazing)
        {
            var panel = Theme.Secondary("Treat as glazing…");
            panel.Click += (_, _) => TreatPanelAsGlazing(window);
            _selectionPanel.Children.Add(Row(panel));
        }

        var automaticGlass = glassIdx.Where(i => _extraction.Sources[i].PanelGlassType is null).ToList();
        if (automaticGlass.Count > 0)
        {
            var windows = automaticGlass.Select(i => _extraction.Sources[i].ElementUid).Distinct().ToList();
            var familiesWithGlass = automaticGlass.Select(i => _extraction.Sources[i].FamilyType).Where(f => f.Length > 0).Distinct().ToList();
            var spaceGlass = _extraction.Spaces.ToDictionary(zone => zone.Space.UniqueId, zone => zone.Settings.Glass);
            var assigned = automaticGlass.Select(i => overrides.ResolveGlass(_extraction.Sources[i],
                    _extraction.SpaceOfSurface[i] is { } uid ? spaceGlass.GetValueOrDefault(uid) : null).TypeId)
                .Distinct().ToList();
            _selectionPanel.Children.Add(Header("Glass"));
            var scopes = new List<string> { $"Selected windows ({windows.Count})" };
            if (familiesWithGlass.Count > 0)
            {
                scopes.Add($"Their family types ({familiesWithGlass.Count})");
            }

            var scope = new ComboBox { ItemsSource = scopes, SelectedIndex = 0, Width = 260 };
            var catalog = overrides.GlassCatalog.ToList();
            var type = new ComboBox
            {
                ItemsSource = catalog,
                DisplayMemberPath = nameof(ProjectGlassType.Label),
                Width = 210,
                SelectedIndex = assigned.Count == 1 ? catalog.FindIndex(item => item.Id == assigned[0]) : -1,
            };
            var apply = Theme.Secondary("Apply");
            apply.MinWidth = 0;
            apply.IsEnabled = type.SelectedItem is ProjectGlassType;
            type.SelectionChanged += (_, _) => apply.IsEnabled = type.SelectedItem is ProjectGlassType;
            apply.Click += (_, _) =>
            {
                if (type.SelectedItem is ProjectGlassType selected)
                {
                    SaveOverrides(o => SetGlassType(o, scope.SelectedIndex != 0,
                        scope.SelectedIndex == 0 ? windows : familiesWithGlass, selected.Id), "assign glass type", reextract: false);
                }
            };
            var reset = Theme.Secondary("Clear override");
            reset.Click += (_, _) => SaveOverrides(o => SetGlassType(o, scope.SelectedIndex != 0,
                scope.SelectedIndex == 0 ? windows : familiesWithGlass, null), "reset glass type", reextract: false);
            _selectionPanel.Children.Add(Row(new TextBlock { Text = "For", Width = 50, VerticalAlignment = VerticalAlignment.Center }, scope));
            _selectionPanel.Children.Add(Row(new TextBlock { Text = "Type", Width = 50, VerticalAlignment = VerticalAlignment.Center }, type, apply));
            _selectionPanel.Children.Add(Row(EditGlassTypesButton(), reset));
        }

        // Reflectance.
        if (opaqueIdx.Count > 0)
        {
            var opaque = opaqueIdx.Select(i => _extraction.Sources[i]).ToList();
            var elements = opaque.Select(s => s.ElementUid).Distinct().ToList();
            var types = opaque.Select(s => s.FamilyType).Where(f => f.Length > 0).Distinct().ToList();
            var materials = opaque.Select(s => s.RevitMaterial).Where(m => m.Length > 0).Distinct().ToList();
            var surfaceTypes = opaque.Select(s => s.SurfaceType).Distinct().ToList();
            var scopes = new List<(string Label, Func<OverrideSet, Dictionary<string, double>> Map, List<string> Keys)>
            {
                ($"Selected elements ({elements.Count})", o => o.Element, elements),
                ($"Their family types ({types.Count})", o => o.FamilyType, types),
            };
            if (materials.Count > 0)
            {
                scopes.Add(($"Their Revit materials ({string.Join(", ", materials.Take(3))}{(materials.Count > 3 ? " …" : "")})", o => o.RevitMaterial, materials));
            }

            scopes.Add(($"All surfaces of type {string.Join(", ", surfaceTypes)}", o => o.SurfaceType, surfaceTypes));
            _selectionPanel.Children.Add(Header("Reflectance"));
            var scope = new ComboBox { ItemsSource = scopes.Select(s => s.Label).ToList(), SelectedIndex = 0, Width = 300 };
            var value = new TextBox { Width = 60, Text = (Value(opaqueIdx[0], false) ?? 0.5).ToString("0.00", CultureInfo.InvariantCulture) };
            OnCommit(value, text =>
            {
                if (TryValue(text, 0, 1, out var v))
                {
                    var s = scopes[scope.SelectedIndex];
                    SaveOverrides(o => SetAll(s.Map(o), s.Keys, v, o), "reflectance", reextract: false);
                }
            });
            var reset = WindowHelper.Button("Reset to default");
            reset.Click += (_, _) =>
            {
                var s = scopes[scope.SelectedIndex];
                SaveOverrides(o => RemoveAll(s.Map(o), s.Keys, o), "reset reflectance", reextract: false);
            };
            _selectionPanel.Children.Add(Row(new TextBlock { Text = "For: ", Width = 50, VerticalAlignment = VerticalAlignment.Center }, scope));
            _selectionPanel.Children.Add(Row(new TextBlock { Text = "Value (0–1): ", VerticalAlignment = VerticalAlignment.Center }, value, reset));
        }

        // Simplification of the family types (re-reads the model, ≈2 s).
        if (families.Count > 0)
        {
            _selectionPanel.Children.Add(Header($"Simplify family types ({families.Count})"));
            var rules = new[] { "Default (category rule)", nameof(SimplifyRule.Faces), nameof(SimplifyRule.Box), nameof(SimplifyRule.Exclude) };
            var current = families.Count == 1 && overrides.SimplifyFamilyType.TryGetValue(families[0], out var rule) ? Array.IndexOf(rules, rule.ToString()) : 0;
            var ruleBox = new ComboBox { ItemsSource = rules, SelectedIndex = Math.Max(0, current), Width = 200 };
            ruleBox.SelectionChanged += (_, _) => SaveOverrides(
                o =>
                {
                    foreach (var f in families)
                    {
                        if (ruleBox.SelectedIndex == 0)
                        {
                            o.SimplifyFamilyType.Remove(f);
                        }
                        else
                        {
                            o.SimplifyFamilyType[f] = Enum.Parse<SimplifyRule>(rules[ruleBox.SelectedIndex]);
                        }
                    }

                    return o;
                },
                "simplification",
                reextract: true);
            _selectionPanel.Children.Add(Row(ruleBox));
        }
    }

    private void ShowSpaces()
    {
        var spaces = _extraction.Spaces.Where(s => _selectedSpaces.Contains(s.Space.UniqueId)).ToList();
        var info = new StringBuilder();
        if (spaces.Count == 1)
        {
            var s = spaces[0];
            var sda = _source.IsArk ? _currentResult?.Invoke(s.Space.UniqueId)?.SdaPercent.ToString(CultureInfo.InvariantCulture)
                : SpaceParameters.GetText(s.Space, ParameterSchema.TagParameter);
            info.AppendLine($"{_source.ZoneName} {s.Label}");
            info.AppendLine($"sDA: {(string.IsNullOrEmpty(sda) ? "–" : sda)} {Category(s)}");
            info.AppendLine($"Area {s.FloorArea:0.0} m² · glass {s.GlassArea:0.00} m² · {s.ExteriorGlazing} windows");
            if (!s.Analysable)
            {
                info.AppendLine($"Not analysed ({(s.UserExcluded ? "excluded" : !s.Enclosed ? "not enclosed" : "no windows")})");
            }
        }
        else
        {
            info.AppendLine($"{spaces.Count} {_source.ZoneNames}: {string.Join(", ", spaces.Take(8).Select(s => s.Label))}{(spaces.Count > 8 ? " …" : "")}");
        }

        _selectionPanel.Children.Add(new TextBlock { Text = info.ToString().TrimEnd(), TextWrapping = TextWrapping.Wrap });
        _selectionPanel.Children.Add(new TextBlock { Text = "Changes apply at once.", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) });

        var usages = spaces.Select(s => s.Settings.Usage).Distinct().ToList();
        var usage = new ComboBox { ItemsSource = new[] { "(mixed)", "Bolig", "Arbejdsrum" }, SelectedIndex = usages.Count == 1 ? (usages[0] == SpaceUsage.Arbejdsrum ? 2 : 1) : 0, Width = 140 };
        usage.SelectionChanged += (_, _) =>
        {
            if (usage.SelectedIndex > 0)
            {
                var value = usage.SelectedIndex == 2 ? SpaceUsage.Arbejdsrum : SpaceUsage.Bolig;
                EditZones(spaces, s => SpaceParameters.SetText(s.Space, ParameterSchema.Usage, value.ToString()),
                    settings => settings with { Usage = value });
            }
        };

        var excluded = spaces.Select(s => s.UserExcluded).Distinct().ToList();
        var exclude = new CheckBox { Content = "Exclude from analysis", IsChecked = excluded.Count == 1 ? excluded[0] : null, Margin = new Thickness(0, 4, 0, 4) };
        exclude.Click += (_, _) =>
        {
            var value = exclude.IsChecked == true;
            EditZones(spaces, s => s.Space.get_Parameter(ParameterSchema.Exclude.Guid)?.Set(value ? 1 : 0),
                settings => settings with { Excluded = value });
        };

        var catalog = _source.LoadOverrides();
        var defaultChoice = new ProjectGlassType("", "(project default)", catalog.FindGlassType(Glass.Default.Name)?.Lt ?? Glass.Default.Lt);
        var glassChoices = new[] { defaultChoice }.Concat(catalog.GlassCatalog).ToList();
        var glasses = spaces.Select(s => catalog.FindGlassType(s.Settings.Glass)?.Id ?? "").Distinct().ToList();
        var glass = new ComboBox
        {
            ItemsSource = glassChoices,
            DisplayMemberPath = nameof(ProjectGlassType.Label),
            SelectedIndex = glasses.Count == 1 ? glassChoices.FindIndex(item => item.Id == glasses[0]) : -1,
            Width = 210,
        };
        glass.SelectionChanged += (_, _) =>
        {
            if (glass.SelectedItem is ProjectGlassType selected)
            {
                EditZones(spaces, s => SpaceParameters.SetText(s.Space, ParameterSchema.GlassOverride, selected.Id),
                    settings => settings with { Glass = selected.Id.Length == 0 ? null : selected.Id });
            }
        };

        _selectionPanel.Children.Add(Row(new TextBlock { Text = "Usage: ", Width = 90, VerticalAlignment = VerticalAlignment.Center }, usage));
        _selectionPanel.Children.Add(exclude);
        _selectionPanel.Children.Add(Row(new TextBlock { Text = "Glass: ", Width = 90, VerticalAlignment = VerticalAlignment.Center }, glass));
        _selectionPanel.Children.Add(Row(EditGlassTypesButton()));

        _selectionPanel.Children.Add(Header("Merge"));
        var groups = spaces.Select(s => s.MergeGroup ?? "").Distinct().ToList();
        _selectionPanel.Children.Add(new TextBlock { Text = groups.Count == 1 && groups[0].Length > 0 ? $"Merge group: {groups[0]}" : groups.Count == 1 ? "Not merged" : "Mixed merge groups", Foreground = Brushes.Gray });
        var merge = WindowHelper.Button("Merge selected");
        merge.IsEnabled = spaces.Count > 1;
        var name = MergeSuggestions.GroupName(spaces.Select(s => SpaceParameters.Number(s.Space)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        merge.Click += (_, _) => EditZones(spaces, s => SpaceParameters.SetText(s.Space, ParameterSchema.MergeGroup, name),
            settings => settings with { MergeGroup = name });
        var unmerge = WindowHelper.Button("Clear merge");
        unmerge.Click += (_, _) => EditZones(spaces, s => SpaceParameters.SetText(s.Space, ParameterSchema.MergeGroup, ""),
            settings => settings with { MergeGroup = null });
        _selectionPanel.Children.Add(Row(merge, unmerge));
    }

    /// <summary>Commits a text box on Enter or when it loses focus, if the text changed.</summary>
    private static void OnCommit(TextBox box, Action<string> commit)
    {
        var original = box.Text;
        void Commit()
        {
            if (box.Text != original)
            {
                original = box.Text;
                commit(box.Text);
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
    }

    private void EditZones(List<ExtractedSpace> zones, Action<ExtractedSpace> writeParameters, Func<ZoneSettings, ZoneSettings> editLocal)
    {
        if (_source.IsArk)
        {
            try
            {
                _source.SaveRoomSettings(zones, editLocal);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(_window, $"Room settings could not be saved: {ex.Message}", "Dagslys");
                return;
            }
        }
        else
        {
            using var t = new DB.Transaction(_doc, "Early Stage Daylight: edit Spaces");
            t.Start();
            zones.ForEach(writeParameters);
            t.Commit();
        }

        Reload(resetCamera: false);
    }

    private static string Summary(IEnumerable<double> values)
    {
        var groups = values.GroupBy(v => Math.Round(v, 3)).OrderBy(g => g.Key).ToList();
        return string.Join(", ", groups.Take(6).Select(g => g.Key.ToString("0.00", CultureInfo.InvariantCulture) + (groups.Count > 1 ? $" ({g.Count()})" : ""))) + (groups.Count > 6 ? " …" : "");
    }

    /// <param name="reextract">True when the change alters geometry (simplification); otherwise only materials are re-resolved.</param>
    private void SaveOverrides(Func<OverrideSet, OverrideSet> change, string what, bool reextract = true)
    {
        OverrideSet overrides;
        try
        {
            overrides = _source.UpdateOverrides(change, what);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(_window, $"Overrides could not be saved: {ex.Message}", "Dagslys");
            return;
        }

        if (reextract)
        {
            Reload(resetCamera: false);
            return;
        }

        // Same resolution as the extraction, without reading the model again: the view updates at once.
        var glassOfSpace = _extraction.Spaces.ToDictionary(sp => sp.Space.UniqueId, sp => sp.Settings.Glass);
        var surfaces = _extraction.Job.Surfaces.Select((surface, i) =>
        {
            var source = _extraction.Sources[i];
            var id = source.IsGlass
                ? MaterialIds.GlassLt(overrides.GlassLt(source, _extraction.SpaceOfSurface[i] is { } uid ? glassOfSpace.GetValueOrDefault(uid) : null).Lt)
                : MaterialIds.Opaque(overrides.Reflectance(source).Reflectance);
            return surface with { Material = id };
        }).ToList();
        _extraction = _extraction with { Job = _extraction.Job with
            {
                Surfaces = surfaces,
                GlassSchedule = overrides.GlassSchedule(_extraction.Sources, _extraction.SpaceOfSurface, glassOfSpace),
                GlazingPanelOverrides = _extraction.Job.GlazingPanelOverrides.Select(use =>
                {
                    var type = overrides.FindGlassType(use.GlassTypeId);
                    return use with { GlassType = type?.Name ?? "Missing glass type", Lt = type?.Lt };
                }).ToList(),
            } };
        BuildScene();
        UpdateInfo();
        ShowSelection();
        Extracted?.Invoke(_extraction);
        RefreshResults();
    }

    private void TreatPanelAsGlazing(SurfaceSource source)
    {
        if (_source.Link is not { } link || _source.Geometry.GetElement(source.ElementUid) is not DB.FamilyInstance window)
        {
            return;
        }

        WindowPanelGeometry geometry;
        try
        {
            var options = new DB.Options { DetailLevel = DB.ViewDetailLevel.Fine, ComputeReferences = false, IncludeNonVisibleObjects = false };
            geometry = LinkedWindowPanels.Read(_source, window, window.get_Geometry(options));
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            MessageBox.Show(_window, $"The original window geometry could not be read.\n{ex.Message}", "Dagslys");
            return;
        }

        var overrides = _source.LoadOverrides();
        var target = new GlazingPanelOverride(link.Instance.UniqueId, window.Symbol.UniqueId, source.FamilyType,
            window.UniqueId, window.Id.Value, "", "", "");
        var glassIndex = _extraction.Sources.FindIndex(item => item.ElementUid == source.ElementUid && item.IsGlass && item.PanelGlassType is null);
        var spaceId = glassIndex >= 0 ? _extraction.SpaceOfSurface[glassIndex] : null;
        var spaceGlass = _extraction.Spaces.FirstOrDefault(space => space.Space.UniqueId == spaceId)?.Settings.Glass;
        var windowType = overrides.ResolveGlass(source with { PanelGlassType = null }, spaceGlass).TypeId;
        if (GlazingPanelsWindow.Choose(_window, geometry, overrides, target, windowType) is { } rule)
        {
            SaveOverrides(o => o with { GlazingPanels = [.. o.GlazingPanels.Where(item => !item.SameTarget(rule)), rule] },
                "treat window panel as glazing");
        }
    }

    private void ReviewGlazingOverrides()
    {
        var overrides = _source.LoadOverrides();
        var rules = overrides.GlazingPanels.Where(rule => rule.LinkId == _source.Link?.Instance.UniqueId
            || _source.Host.GetElement(rule.LinkId) is not DB.RevitLinkInstance).ToList();
        if (rules.Count == 0)
        {
            MessageBox.Show(_window, "There are no glazing overrides for this link.", "Dagslys");
        }
        else if (GlazingPanelsWindow.Remove(_window, rules, overrides) is { } rule)
        {
            SaveOverrides(o => o with { GlazingPanels = o.GlazingPanels.Where(item => !item.SameTarget(rule)).ToList() },
                "remove glazing panel override");
        }
    }

    public Button EditGlassTypesButton()
    {
        var edit = Theme.Secondary("Edit glass types…");
        edit.Click += (_, _) =>
        {
            var current = _source.LoadOverrides().GlassCatalog;
            if (GlassTypesWindow.Edit(_window, current) is { } updated && !updated.SequenceEqual(current))
            {
                SaveOverrides(o => o with { GlassTypes = updated }, "edit glass types", reextract: false);
            }
        };
        return edit;
    }

    private static OverrideSet SetGlassType(OverrideSet overrides, bool byFamily, IEnumerable<string> keys, string? id)
    {
        var types = byFamily ? overrides.GlassTypeByFamily : overrides.GlassTypeByElement;
        var values = byFamily ? overrides.GlassFamilyType : overrides.GlassElement;
        foreach (var key in keys)
        {
            values.Remove(key);
            if (id is null)
            {
                types.Remove(key);
            }
            else
            {
                types[key] = id;
            }
        }

        return overrides;
    }

    private static OverrideSet SetAll(Dictionary<string, double> map, IEnumerable<string> keys, double value, OverrideSet o)
    {
        foreach (var k in keys)
        {
            map[k] = Math.Round(value, 3);
        }

        return o;
    }

    private static OverrideSet RemoveAll(Dictionary<string, double> map, IEnumerable<string> keys, OverrideSet o)
    {
        foreach (var k in keys)
        {
            map.Remove(k);
        }

        return o;
    }

    private bool TryValue(string text, double min, double max, out double value)
    {
        if (double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= min && value <= max)
        {
            return true;
        }

        MessageBox.Show(_window, $"Enter a value between {min} and {max}.", "Early Stage Daylight");
        return false;
    }
}
