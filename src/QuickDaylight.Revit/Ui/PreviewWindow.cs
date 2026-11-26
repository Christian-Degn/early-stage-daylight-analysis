using System.Globalization;
using System.Numerics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Autodesk.Revit.UI;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Model;
using QuickDaylight.Core.Output;
using QuickDaylight.Core.Simplifier;
using QuickDaylight.Revit.Model;
using DB = Autodesk.Revit.DB;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Grid = System.Windows.Controls.Grid;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBox = System.Windows.Controls.TextBox;
using WColor = System.Windows.Media.Color;

namespace QuickDaylight.Revit.Ui;

/// <summary>
/// Preview of the analysis model (brief section 6.2), built with WPF 3D: rotate (left drag), pan (right drag),
/// zoom (wheel); click a surface, window or Space to edit it. Modal, so edits run inside the command's API context.
/// </summary>
internal sealed class PreviewWindow
{
    private readonly UIApplication _uiapp;
    private readonly DB.Document _doc;
    private readonly LinkedModel _link;
    private readonly Window _window;
    private readonly Viewport3D _viewport = new() { ClipToBounds = true };
    private readonly ModelVisual3D _scene = new();
    private readonly PerspectiveCamera _camera = new() { FieldOfView = 45, NearPlaneDistance = 0.1, FarPlaneDistance = 5000 };
    private readonly StackPanel _selection = new();
    private readonly TextBlock _stats = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock _north = new() { TextWrapping = TextWrapping.Wrap };
    private readonly RadioButton _full = new() { Content = "Full model (reflectance / LT)", IsChecked = true, Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton _spaces = new() { Content = "Spaces only", Margin = new Thickness(0, 2, 0, 2) };
    private readonly ComboBox _colorBy = new() { ItemsSource = new[] { "Colour by category", "Colour by usage" }, SelectedIndex = 0, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };

    // Picking: each mesh maps its triangles to a surface index or a Space.
    private readonly Dictionary<MeshGeometry3D, List<int>> _surfaceOfTriangle = [];
    private readonly Dictionary<MeshGeometry3D, List<ExtractedSpace>> _spaceOfTriangle = [];
    private ModelVisual3D? _highlight;

    private Extraction _extraction = null!;
    private Point3D _target;
    private double _yaw = -135, _pitch = 35, _distance = 100;
    private Point _mouseDown;
    private Point _mouseLast;
    private bool _dragging;

    public PreviewWindow(UIApplication uiapp, DB.Document doc, LinkedModel link)
    {
        _uiapp = uiapp;
        _doc = doc;
        _link = link;
        _window = WindowHelper.Create(uiapp, "Early Stage Daylight – Preview", 1300, 820);
        _window.WindowState = WindowState.Maximized;
        _viewport.Camera = _camera;
        _viewport.Children.Add(_scene);
        _window.Content = Layout();
    }

    public void ShowDialog()
    {
        Reload(resetCamera: true);
        _window.ShowDialog();
    }

    // ------------------------------------------------------------------ layout

    private UIElement Layout()
    {
        var host = new Border { Background = new SolidColorBrush(WColor.FromRgb(245, 246, 248)), Child = _viewport };
        host.MouseDown += OnMouseDown;
        host.MouseMove += OnMouseMove;
        host.MouseUp += OnMouseUp;
        host.MouseWheel += (_, e) =>
        {
            _distance = Math.Clamp(_distance * (e.Delta > 0 ? 0.85 : 1.18), 1, 3000);
            UpdateCamera();
        };

        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(Header("View"));
        panel.Children.Add(_full);
        panel.Children.Add(_spaces);
        panel.Children.Add(_colorBy);
        _full.Checked += (_, _) => BuildScene();
        _spaces.Checked += (_, _) => BuildScene();
        _colorBy.SelectionChanged += (_, _) =>
        {
            if (_spaces.IsChecked == true)
            {
                BuildScene();
            }
        };
        panel.Children.Add(new TextBlock { Text = "Left drag: rotate · Right drag: pan · Wheel: zoom · Click: select", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });

        panel.Children.Add(Header("North"));
        panel.Children.Add(_north);
        var northBox = new TextBox { Width = 70 };
        var setNorth = WindowHelper.Button("Set");
        var resetNorth = WindowHelper.Button("From link");
        setNorth.Click += (_, _) =>
        {
            if (double.TryParse(northBox.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var deg))
            {
                SaveOverrides(o => o with { NorthAngleDegrees = deg }, "set north");
            }
        };
        resetNorth.Click += (_, _) => SaveOverrides(o => o with { NorthAngleDegrees = null }, "reset north");
        panel.Children.Add(Row(new TextBlock { Text = "Override (° ccw):", VerticalAlignment = VerticalAlignment.Center }, northBox, setNorth, resetNorth));

        panel.Children.Add(Header("Selection"));
        panel.Children.Add(_selection);
        _selection.Children.Add(new TextBlock { Text = "Click a surface, a window or (in Spaces only) a Space.", Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap });

        panel.Children.Add(Header("Model"));
        panel.Children.Add(_stats);
        var reload = WindowHelper.Button("Reload from Revit");
        reload.HorizontalAlignment = HorizontalAlignment.Left;
        reload.Margin = new Thickness(0, 8, 0, 0);
        reload.Click += (_, _) => Reload(resetCamera: false);
        panel.Children.Add(reload);
        panel.Children.Add(new TextBlock { Text = QuickDaylight.Core.Disclaimer.Text, Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap });

        var side = new ScrollViewer { Content = panel, Width = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Brushes.White };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(side, 1);
        grid.Children.Add(host);
        grid.Children.Add(side);
        return grid;
    }

    private static TextBlock Header(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 14, 0, 4) };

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
        _window.Cursor = Cursors.Wait;
        try
        {
            _extraction = Extractor.Run(_doc, _link);
        }
        finally
        {
            _window.Cursor = null;
        }

        BuildScene();
        UpdateInfo();
        if (resetCamera)
        {
            FitCamera();
        }
    }

    private void UpdateInfo()
    {
        var r = _extraction.Report;
        var overrides = ProjectSettings.Load(_doc).Overrides;
        _north.Text = $"True north: {ModelCheckReport.NorthText(r.NorthAngleDegrees)}" + (overrides.NorthAngleDegrees is null ? " (from the linked model)" : " (override)");

        var sb = new StringBuilder();
        sb.AppendLine($"Spaces: {r.SpaceCount}, analysable {r.AnalysableCount}");
        sb.AppendLine($"Windows / glazing: {r.WindowCount}");
        var noWindows = r.Issues.Count(i => i.Code == IssueCode.NoWindows);
        var notEnclosed = r.Issues.Count(i => i.Code == IssueCode.SpaceNotEnclosed);
        if (noWindows > 0)
        {
            sb.AppendLine($"⚠ {noWindows} Spaces without windows");
        }

        if (notEnclosed > 0)
        {
            sb.AppendLine($"⚠ {notEnclosed} Spaces not enclosed");
        }

        sb.AppendLine($"Overrides in this project: {overrides.Count}");
        sb.AppendLine();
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

    private void BuildScene()
    {
        _scene.Children.Clear();
        _surfaceOfTriangle.Clear();
        _spaceOfTriangle.Clear();
        _highlight = null;

        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(WColor.FromRgb(110, 110, 110)));
        group.Children.Add(new DirectionalLight(WColor.FromRgb(170, 170, 170), new Vector3D(-0.4, -0.6, -1)));
        group.Children.Add(new DirectionalLight(WColor.FromRgb(70, 70, 70), new Vector3D(0.5, 0.3, 0.6)));

        var surfaces = _extraction.Job.Surfaces;
        var spacesMode = _spaces.IsChecked == true;
        var transparent = new List<GeometryModel3D>();

        // Building surfaces, one mesh per material. In Spaces mode only the glass is shown, for orientation.
        foreach (var byMaterial in Enumerable.Range(0, surfaces.Count).GroupBy(i => surfaces[i].Material))
        {
            var isGlass = byMaterial.Key.StartsWith('g');
            if (spacesMode && !isGlass)
            {
                continue;
            }

            var mesh = new MeshGeometry3D();
            var triangles = new List<int>();
            foreach (var i in byMaterial)
            {
                AddPolygon(mesh, surfaces[i].Vertices.Select(v => new Vector3((float)v[0], (float)v[1], (float)v[2])).ToList(), triangles, i);
            }

            _surfaceOfTriangle[mesh] = triangles;
            var model = new GeometryModel3D(mesh, MaterialFor(byMaterial.Key)) { BackMaterial = MaterialFor(byMaterial.Key) };
            if (isGlass)
            {
                transparent.Add(model); // drawn last so it does not hide what is behind it
            }
            else
            {
                group.Children.Add(model);
            }
        }

        if (spacesMode)
        {
            foreach (var byColor in _extraction.Spaces.Where(s => s.Floor is not null).GroupBy(SpaceColor))
            {
                var mesh = new MeshGeometry3D();
                var owners = new List<ExtractedSpace>();
                foreach (var s in byColor)
                {
                    var z = (float)s.FloorZ + 0.02f;
                    var before = mesh.Positions.Count / 3;
                    AddPolygon(mesh, s.Floor!.Vertices.Select(p => new Vector3((float)p.X, (float)p.Y, z)).ToList(), null, 0);
                    owners.AddRange(Enumerable.Repeat(s, (mesh.Positions.Count / 3) - before));
                }

                _spaceOfTriangle[mesh] = owners;
                var material = new DiffuseMaterial(new SolidColorBrush(byColor.Key));
                group.Children.Add(new GeometryModel3D(mesh, material) { BackMaterial = material });
            }
        }

        foreach (var t in transparent)
        {
            group.Children.Add(t);
        }

        group.Children.Add(NorthArrow());
        _scene.Content = group;
    }

    /// <summary>Adds a planar polygon as separate triangles (three own vertices each, so a hit's vertex index gives the triangle).</summary>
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

    private static System.Windows.Media.Media3D.Material MaterialFor(string id)
    {
        switch (MaterialIds.Definition(id))
        {
            case GlassMaterial g:
                var blue = (byte)(120 + (100 * g.Lt));
                return new DiffuseMaterial(new SolidColorBrush(WColor.FromArgb(90, 90, blue, 255)));
            case OpaqueMaterial o:
                var grey = (byte)(40 + (200 * Math.Clamp(o.Reflectance, 0, 1)));
                return new DiffuseMaterial(new SolidColorBrush(WColor.FromRgb(grey, grey, grey)));
            default:
                return new DiffuseMaterial(Brushes.LightGray);
        }
    }

    private WColor SpaceColor(ExtractedSpace s)
    {
        if (_colorBy.SelectedIndex == 1)
        {
            return SpaceParameters.GetUsage(s.Space) == SpaceUsage.Arbejdsrum ? WColor.FromRgb(120, 160, 230) : WColor.FromRgb(240, 180, 120);
        }

        if (!s.Analysable)
        {
            return WColor.FromRgb(200, 200, 200);
        }

        return SpaceParameters.GetText(s.Space, ParameterSchema.Category) switch
        {
            nameof(DaylightCategory.Passed) => WColor.FromRgb(110, 200, 90),
            nameof(DaylightCategory.Uncertain) => WColor.FromRgb(255, 220, 60),
            nameof(DaylightCategory.Underperforming) => WColor.FromRgb(230, 70, 60),
            _ => WColor.FromRgb(160, 190, 220),
        };
    }

    /// <summary>A red arrow pointing to true north, next to the model.</summary>
    private Model3D NorthArrow()
    {
        var (min, max) = Bounds();
        var size = Math.Max(2, Math.Max(max.X - min.X, max.Y - min.Y) * 0.06);
        var angle = (_extraction.Report.NorthAngleDegrees + 90) * Math.PI / 180;
        var dir = new Vector3((float)Math.Cos(angle), (float)Math.Sin(angle), 0);
        var side = new Vector3(-dir.Y, dir.X, 0);
        var c = new Vector3((float)(min.X - (size * 1.5)), (float)(max.Y - size), (float)min.Z);
        var s = (float)size;
        var mesh = new MeshGeometry3D();
        AddPolygon(mesh, [c + (dir * s), c - (dir * s * 0.6f) + (side * s * 0.45f), c - (dir * s * 0.3f), c - (dir * s * 0.6f) - (side * s * 0.45f)], null, 0);
        var red = new DiffuseMaterial(new SolidColorBrush(WColor.FromRgb(210, 40, 40)));
        return new GeometryModel3D(mesh, red) { BackMaterial = red };
    }

    private (Vector3 Min, Vector3 Max) Bounds()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in _extraction.Job.Surfaces.SelectMany(s => s.Vertices))
        {
            var p = new Vector3((float)v[0], (float)v[1], (float)v[2]);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }

        return min.X > max.X ? (Vector3.Zero, Vector3.One) : (min, max);
    }

    // ------------------------------------------------------------------ camera

    private void FitCamera()
    {
        var (min, max) = Bounds();
        _target = new Point3D((min.X + max.X) / 2, (min.Y + max.Y) / 2, (min.Z + max.Z) / 2);
        _distance = Math.Max(10, (max - min).Length() * 1.1);
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        var yaw = _yaw * Math.PI / 180;
        var pitch = _pitch * Math.PI / 180;
        var offset = new Vector3D(Math.Cos(pitch) * Math.Cos(yaw), Math.Cos(pitch) * Math.Sin(yaw), Math.Sin(pitch)) * _distance;
        _camera.Position = _target + offset;
        _camera.LookDirection = -offset;
        _camera.UpDirection = new Vector3D(0, 0, 1);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _mouseDown = _mouseLast = e.GetPosition(_viewport);
        _dragging = false;
        ((UIElement)sender).CaptureMouse();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed && e.RightButton != MouseButtonState.Pressed)
        {
            return;
        }

        var p = e.GetPosition(_viewport);
        var d = p - _mouseLast;
        _mouseLast = p;
        if ((p - _mouseDown).Length > 3)
        {
            _dragging = true;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            _yaw -= d.X * 0.4;
            _pitch = Math.Clamp(_pitch + (d.Y * 0.4), -89, 89);
        }
        else
        {
            // Pan in the camera plane.
            var look = _camera.LookDirection;
            look.Normalize();
            var right = Vector3D.CrossProduct(look, new Vector3D(0, 0, 1));
            right.Normalize();
            var up = Vector3D.CrossProduct(right, look);
            var scale = _distance * 0.0015;
            _target += (-right * d.X * scale) + (up * d.Y * scale);
        }

        UpdateCamera();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        ((UIElement)sender).ReleaseMouseCapture();
        if (!_dragging && e.ChangedButton == MouseButton.Left)
        {
            Pick(e.GetPosition(_viewport));
        }
    }

    // ------------------------------------------------------------------ selection and editing

    private void Pick(Point p)
    {
        RayMeshGeometry3DHitTestResult? hit = null;
        VisualTreeHelper.HitTest(_viewport, null, r =>
        {
            if (r is RayMeshGeometry3DHitTestResult m && (_surfaceOfTriangle.ContainsKey(m.MeshHit) || _spaceOfTriangle.ContainsKey(m.MeshHit)))
            {
                hit = m;
                return HitTestResultBehavior.Stop;
            }

            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(p));

        if (hit is null)
        {
            return;
        }

        var triangle = hit.VertexIndex1 / 3;
        if (_spaceOfTriangle.TryGetValue(hit.MeshHit, out var spaces) && triangle < spaces.Count)
        {
            ShowSpace(spaces[triangle]);
        }
        else if (_surfaceOfTriangle.TryGetValue(hit.MeshHit, out var owners) && triangle < owners.Count)
        {
            ShowSurface(owners[triangle]);
        }
    }

    private void Highlight(IEnumerable<IReadOnlyList<Vector3>> polygons)
    {
        if (_highlight is not null)
        {
            _scene.Children.Remove(_highlight);
        }

        var mesh = new MeshGeometry3D();
        foreach (var poly in polygons)
        {
            AddPolygon(mesh, poly.ToList(), null, 0);
        }

        var material = new MaterialGroup();
        material.Children.Add(new DiffuseMaterial(new SolidColorBrush(WColor.FromArgb(160, 255, 200, 0))));
        material.Children.Add(new EmissiveMaterial(new SolidColorBrush(WColor.FromArgb(120, 255, 170, 0))));
        _highlight = new ModelVisual3D { Content = new GeometryModel3D(mesh, material) { BackMaterial = material } };
        _scene.Children.Add(_highlight);
    }

    private void ShowSurface(int index)
    {
        var source = _extraction.Sources[index];
        var sameElement = Enumerable.Range(0, _extraction.Sources.Count).Where(i => _extraction.Sources[i].ElementUid == source.ElementUid).ToList();
        Highlight(sameElement.Select(i => (IReadOnlyList<Vector3>)_extraction.Job.Surfaces[i].Vertices.Select(v => new Vector3((float)v[0], (float)v[1], (float)v[2])).ToList()));
        SelectInRevit(source);

        var overrides = ProjectSettings.Load(_doc).Overrides;
        _selection.Children.Clear();
        _selection.Children.Add(new TextBlock
        {
            Text = $"{source.FamilyType}\nCategory: {source.Category.Replace("OST_", "")} · element {source.ElementId}\n" +
                   (source.RevitMaterial.Length > 0 ? $"Revit material: {source.RevitMaterial}\n" : "") +
                   $"Surface type: {source.SurfaceType}",
            TextWrapping = TextWrapping.Wrap,
        });

        if (source.IsGlass)
        {
            var (lt, layer) = overrides.GlassLt(source, null);
            var material = MaterialIds.Definition(_extraction.Job.Surfaces[index].Material) as GlassMaterial;
            _selection.Children.Add(new TextBlock { Text = $"Glass LT in the model: {material?.Lt ?? lt:0.00} ({LayerText(layer)})", Margin = new Thickness(0, 6, 0, 0) });
            var type = new ComboBox { ItemsSource = Glass.Types.Select(t => $"{t.Name} (LT {t.Lt:0.00})").ToList(), Width = 200 };
            var custom = new TextBox { Width = 60, Text = (material?.Lt ?? lt).ToString("0.00", CultureInfo.InvariantCulture) };
            type.SelectionChanged += (_, _) => custom.Text = Glass.Types[type.SelectedIndex].Lt.ToString("0.00", CultureInfo.InvariantCulture);
            var scope = new ComboBox { ItemsSource = new[] { "This window", $"Family type {source.FamilyType}" }, SelectedIndex = 1, Width = 320 };
            _selection.Children.Add(Row(new TextBlock { Text = "Glass: ", VerticalAlignment = VerticalAlignment.Center }, type));
            _selection.Children.Add(Row(new TextBlock { Text = "LT: ", VerticalAlignment = VerticalAlignment.Center }, custom));
            _selection.Children.Add(Row(scope));
            var apply = WindowHelper.Button("Apply", primary: true);
            var reset = WindowHelper.Button("Reset");
            apply.Click += (_, _) =>
            {
                if (TryValue(custom.Text, 0.01, 1, out var v))
                {
                    SaveOverrides(o => Set(o, scope.SelectedIndex == 0 ? o.GlassElement : o.GlassFamilyType, scope.SelectedIndex == 0 ? source.ElementUid : source.FamilyType, v), "glass LT");
                }
            };
            reset.Click += (_, _) => SaveOverrides(o => Remove(o, scope.SelectedIndex == 0 ? o.GlassElement : o.GlassFamilyType, scope.SelectedIndex == 0 ? source.ElementUid : source.FamilyType), "reset glass LT");
            _selection.Children.Add(Row(apply, reset));
        }
        else
        {
            var (r, layer) = overrides.Reflectance(source);
            _selection.Children.Add(new TextBlock { Text = $"Reflectance: {r:0.00} ({LayerText(layer)})", Margin = new Thickness(0, 6, 0, 0) });
            var value = new TextBox { Width = 60, Text = r.ToString("0.00", CultureInfo.InvariantCulture) };
            var scopes = new List<(string Label, Func<OverrideSet, Dictionary<string, double>> Map, string Key)>
            {
                ("This element", o => o.Element, source.ElementUid),
                ($"Family type {source.FamilyType}", o => o.FamilyType, source.FamilyType),
            };
            if (source.RevitMaterial.Length > 0)
            {
                scopes.Add(($"Revit material {source.RevitMaterial}", o => o.RevitMaterial, source.RevitMaterial));
            }

            scopes.Add(($"All {source.SurfaceType} surfaces", o => o.SurfaceType, source.SurfaceType));
            var scope = new ComboBox { ItemsSource = scopes.Select(s => s.Label).ToList(), SelectedIndex = 1, Width = 320 };
            _selection.Children.Add(Row(new TextBlock { Text = "Reflectance (0–1): ", VerticalAlignment = VerticalAlignment.Center }, value));
            _selection.Children.Add(Row(scope));
            var apply = WindowHelper.Button("Apply", primary: true);
            var reset = WindowHelper.Button("Reset");
            apply.Click += (_, _) =>
            {
                if (TryValue(value.Text, 0, 1, out var v))
                {
                    var s = scopes[scope.SelectedIndex];
                    SaveOverrides(o => Set(o, s.Map(o), s.Key, v), "reflectance");
                }
            };
            reset.Click += (_, _) =>
            {
                var s = scopes[scope.SelectedIndex];
                SaveOverrides(o => Remove(o, s.Map(o), s.Key), "reset reflectance");
            };
            _selection.Children.Add(Row(apply, reset));
        }

        // Simplification of the family type.
        _selection.Children.Add(new TextBlock { Text = "Simplify this family type:", Margin = new Thickness(0, 10, 0, 0) });
        var rules = new[] { "Default (category rule)", nameof(SimplifyRule.Faces), nameof(SimplifyRule.Box), nameof(SimplifyRule.Exclude) };
        var current = overrides.SimplifyFamilyType.TryGetValue(source.FamilyType, out var rule) ? Array.IndexOf(rules, rule.ToString()) : 0;
        var ruleBox = new ComboBox { ItemsSource = rules, SelectedIndex = Math.Max(0, current), Width = 200 };
        var applyRule = WindowHelper.Button("Apply");
        applyRule.Click += (_, _) => SaveOverrides(
            o =>
            {
                if (ruleBox.SelectedIndex == 0)
                {
                    o.SimplifyFamilyType.Remove(source.FamilyType);
                }
                else
                {
                    o.SimplifyFamilyType[source.FamilyType] = Enum.Parse<SimplifyRule>(rules[ruleBox.SelectedIndex]);
                }

                return o;
            },
            "simplification");
        _selection.Children.Add(Row(ruleBox, applyRule));
    }

    private void ShowSpace(ExtractedSpace s)
    {
        Highlight([s.Floor!.Vertices.Select(p => new Vector3((float)p.X, (float)p.Y, (float)s.FloorZ + 0.05f)).ToList()]);
        try
        {
            _uiapp.ActiveUIDocument.Selection.SetElementIds([s.Space.Id]);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
        }

        var sda = SpaceParameters.GetText(s.Space, ParameterSchema.TagParameter);
        var category = SpaceParameters.GetText(s.Space, ParameterSchema.Category);
        _selection.Children.Clear();
        _selection.Children.Add(new TextBlock
        {
            Text = $"Space {s.Label}\nsDA: {(string.IsNullOrEmpty(sda) ? "–" : sda)} {category}\n" +
                   $"Area {s.FloorArea:0.0} m² · glass {s.GlassArea:0.00} m² · {s.ExteriorGlazing} windows" +
                   (s.Analysable ? "" : $"\nNot analysed ({(s.UserExcluded ? "excluded" : !s.Enclosed ? "not enclosed" : "no windows")})"),
            TextWrapping = TextWrapping.Wrap,
        });

        var usage = new ComboBox { ItemsSource = new[] { "Bolig", "Arbejdsrum" }, SelectedIndex = SpaceParameters.GetUsage(s.Space) == SpaceUsage.Arbejdsrum ? 1 : 0, Width = 140 };
        var exclude = new CheckBox { Content = "Exclude from analysis", IsChecked = s.UserExcluded, Margin = new Thickness(0, 4, 0, 4) };
        var glassNames = new[] { "(default)" }.Concat(Glass.Types.Select(t => t.Name)).ToList();
        var currentGlass = Glass.Find(SpaceParameters.GetText(s.Space, ParameterSchema.GlassOverride));
        var glass = new ComboBox { ItemsSource = glassNames, SelectedIndex = currentGlass is null ? 0 : glassNames.IndexOf(currentGlass.Name), Width = 160 };
        var merge = new TextBox { Width = 180, Text = s.MergeGroup ?? "" };
        _selection.Children.Add(Row(new TextBlock { Text = "Usage: ", Width = 90, VerticalAlignment = VerticalAlignment.Center }, usage));
        _selection.Children.Add(exclude);
        _selection.Children.Add(Row(new TextBlock { Text = "Glass: ", Width = 90, VerticalAlignment = VerticalAlignment.Center }, glass));
        _selection.Children.Add(Row(new TextBlock { Text = "Merge group: ", Width = 90, VerticalAlignment = VerticalAlignment.Center }, merge));
        var apply = WindowHelper.Button("Apply", primary: true);
        apply.Click += (_, _) =>
        {
            using (var t = new DB.Transaction(_doc, "Early Stage Daylight: edit Space"))
            {
                t.Start();
                SpaceParameters.SetText(s.Space, ParameterSchema.Usage, (string)usage.SelectedItem);
                s.Space.get_Parameter(ParameterSchema.Exclude.Guid)?.Set(exclude.IsChecked == true ? 1 : 0);
                SpaceParameters.SetText(s.Space, ParameterSchema.GlassOverride, glass.SelectedIndex == 0 ? "" : (string)glass.SelectedItem);
                SpaceParameters.SetText(s.Space, ParameterSchema.MergeGroup, merge.Text.Trim());
                t.Commit();
            }

            Reload(resetCamera: false);
        };
        _selection.Children.Add(Row(apply));
    }

    private void SelectInRevit(SurfaceSource source)
    {
        try
        {
            if (_link.Document.GetElement(new DB.ElementId(source.ElementId)) is { } linked)
            {
                var reference = new DB.Reference(linked).CreateLinkReference(_link.Instance);
                _uiapp.ActiveUIDocument.Selection.SetReferences([reference]);
            }
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or ArgumentException)
        {
            // Selecting linked elements is a convenience only.
        }
    }

    private void SaveOverrides(Func<OverrideSet, OverrideSet> change, string what)
    {
        using (var t = new DB.Transaction(_doc, $"Early Stage Daylight: {what}"))
        {
            t.Start();
            var settings = ProjectSettings.Load(_doc);
            (settings with { Overrides = change(settings.Overrides) }).Save(_doc);
            t.Commit();
        }

        Reload(resetCamera: false);
    }

    private static OverrideSet Set(OverrideSet o, Dictionary<string, double> map, string key, double value)
    {
        map[key] = Math.Round(value, 3);
        return o;
    }

    private static OverrideSet Remove(OverrideSet o, Dictionary<string, double> map, string key)
    {
        map.Remove(key);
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

    private static string LayerText(OverrideLayer layer) => layer switch
    {
        OverrideLayer.Default => "BR18 default",
        OverrideLayer.SurfaceType => "surface type override",
        OverrideLayer.RevitMaterial => "Revit material override",
        OverrideLayer.FamilyType => "family type override",
        OverrideLayer.Element => "element override",
        OverrideLayer.Space => "Space glass override",
        _ => layer.ToString(),
    };
}
