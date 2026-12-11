using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Output;
using QuickDaylight.Core.Store;
using WColor = System.Windows.Media.Color;
using WPoint = System.Windows.Point;
using Rect = System.Windows.Rect;

namespace QuickDaylight.Revit.Ui;

/// <summary>A room (Space) in the plan of one level.</summary>
internal sealed record PlanRoom(string Id, string Number, string Name, Polygon2 Outline, bool Analysable, string? Reason)
{
    public string Label => $"{Number} {Name}".Trim();
}

/// <summary>
/// What the plan of one level shows (metres): rooms, their counted windows (as plan segments), and the building
/// around them as a horizontal section through the analysis model (<see cref="Context"/> opaque, <see cref="ContextGlass"/> glass).
/// </summary>
internal sealed record PlanData(
    string LevelId,
    string LevelName,
    List<PlanRoom> Rooms,
    List<(Point2 A, Point2 B)> Windows,
    double NorthAngleDegrees,
    List<(Point2 A, Point2 B)> Context,
    List<(Point2 A, Point2 B)> ContextGlass);

internal enum PlanMode
{
    /// <summary>Point DA cells in the heatmap bands, sDA per room.</summary>
    Heatmap,

    /// <summary>Rooms filled by category (Passed / Uncertain / Underperforming).</summary>
    Category,
}

/// <summary>
/// 2D plan of one level, drawn directly (no Revit): room outlines, heatmap or category colours from the local
/// store, counted windows, labels with sDA. Wheel zooms, right or wheel button pans, left click selects
/// (Ctrl/Shift adds), left drag selects with a rectangle. F fits, Esc clears (called by the window).
/// </summary>
internal sealed class PlanView : FrameworkElement
{
    private static readonly Brush Background = Theme.Brush(Theme.GhostWhite);
    private static readonly Pen Outline = Freeze(new Pen(Theme.Brush(Theme.DarkElectricBlue), 0.75));
    private static readonly Pen ContextPen = Freeze(new Pen(Theme.Brush(Theme.DarkSlate), 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen ContextGlassPen = Freeze(new Pen(Theme.Brush(WColor.FromRgb(120, 170, 210)), 1.3));
    private static readonly Pen SelectedOutline = Freeze(new Pen(Theme.Brush(Theme.LightTaupe), 3));
    // Windows as a plan symbol (dark frame, light glass line), so they stand out from the heatmap bands.
    private static readonly Pen WindowPen = Freeze(new Pen(Theme.Brush(Theme.DarkSlate), 4.5) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat });
    private static readonly Pen WindowGlassPen = Freeze(new Pen(Theme.Brush(WColor.FromRgb(200, 230, 250)), 1.5) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat });
    private static readonly Pen BandPen = Freeze(new Pen(Theme.Brush(Theme.Cadet), 1) { DashStyle = DashStyles.Dash });
    private static readonly Brush SelectedFill = Theme.Brush(WColor.FromArgb(60, Theme.LightTaupe.R, Theme.LightTaupe.G, Theme.LightTaupe.B));
    private static readonly Brush NotAnalysedFill = Theme.Brush(WColor.FromRgb(232, 232, 232));
    private static readonly Brush RoomFill = Theme.Brush(Theme.White);
    private static readonly Typeface Label = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface LabelLight = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private PlanData? _data;
    private IReadOnlyDictionary<string, StoredRoom> _results = new Dictionary<string, StoredRoom>();
    private IReadOnlySet<string> _stale = new HashSet<string>();

    /// <summary>Fill of a room whose result is outdated (the model changed after it was computed).</summary>
    public static readonly WColor OutdatedColor = WColor.FromRgb(214, 220, 226);
    private readonly List<(int Band, Geometry Geometry)> _cells = [];
    private HeatmapPalette _heatmapPalette = HeatmapPalette.Magma;
    private Brush[] _heatmapBrushes = HeatmapBrushes(HeatmapPalette.Magma);
    private double _scale = 10;
    private Vector _offset;
    private WPoint _down;
    private WPoint _last;
    private bool _panning;
    private bool _banding;
    private Rect _band;

    public PlanView()
    {
        ClipToBounds = true;
        Focusable = true;
        SizeChanged += (_, e) =>
        {
            if (e.PreviousSize.Width < 1)
            {
                Fit();
            }
        };
    }

    public HashSet<string> Selected { get; } = new(StringComparer.Ordinal);

    public PlanMode Mode { get; set; } = PlanMode.Heatmap;

    public HeatmapPalette HeatmapPalette
    {
        get => _heatmapPalette;
        set
        {
            if (value == _heatmapPalette)
            {
                return;
            }
            _heatmapPalette = value;
            _heatmapBrushes = HeatmapBrushes(value);
            InvalidateVisual();
        }
    }

    private static Brush[] HeatmapBrushes(HeatmapPalette palette) => HeatmapBands.ForPalette(palette)
        .Select(band => Theme.Brush(WColor.FromRgb(band.Color.R, band.Color.G, band.Color.B))).ToArray();

    public string ZoneNames { get; set; } = "Spaces";

    /// <summary>Raised after the user changes the selection.</summary>
    public event Action? SelectionChanged;

    public PlanData? Data => _data;

    /// <param name="results">Results computed on the model as it is now (drawn).</param>
    /// <param name="stale">Rooms whose result is outdated: drawn without heatmap, marked "model changed".</param>
    public void Show(PlanData? data, IReadOnlyDictionary<string, StoredRoom> results, IReadOnlySet<string> stale, bool fit)
    {
        var levelChanged = data?.LevelId != _data?.LevelId;
        _data = data;
        _results = results;
        _stale = stale;
        BuildCells();
        if (fit || levelChanged)
        {
            Fit();
        }

        InvalidateVisual();
    }

    public void Redraw() => InvalidateVisual();

    public void Fit()
    {
        if (_data is null || (_data.Rooms.Count == 0 && _data.Context.Count == 0) || ActualWidth < 1)
        {
            return;
        }

        var xs = _data.Rooms.SelectMany(r => r.Outline.Vertices)
            .Concat(_data.Context.SelectMany(s => new[] { s.A, s.B }))
            .ToList();
        double x0 = xs.Min(p => p.X), x1 = xs.Max(p => p.X), y0 = xs.Min(p => p.Y), y1 = xs.Max(p => p.Y);
        var margin = 40.0;
        _scale = Math.Min((ActualWidth - (2 * margin)) / Math.Max(1, x1 - x0), (ActualHeight - (2 * margin)) / Math.Max(1, y1 - y0));
        _scale = Math.Clamp(_scale, 0.5, 400);
        _offset = new Vector((ActualWidth / 2) - (((x0 + x1) / 2) * _scale), (ActualHeight / 2) + (((y0 + y1) / 2) * _scale));
        InvalidateVisual();
    }

    public void ClearSelection()
    {
        if (Selected.Count > 0)
        {
            Selected.Clear();
            InvalidateVisual();
            SelectionChanged?.Invoke();
        }
    }

    public void SetSelection(IEnumerable<string> ids, bool additive)
    {
        if (!additive)
        {
            Selected.Clear();
        }

        Selected.UnionWith(ids);
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    private WPoint ToScreen(Point2 p) => new((p.X * _scale) + _offset.X, (-p.Y * _scale) + _offset.Y);

    private Point2 ToWorld(WPoint p) => new((p.X - _offset.X) / _scale, -(p.Y - _offset.Y) / _scale);

    /// <summary>Heatmap cells in world coordinates, one geometry per band (rebuilt when the data changes).</summary>
    private void BuildCells()
    {
        _cells.Clear();
        if (_data is null)
        {
            return;
        }

        var byBand = new Dictionary<int, StreamGeometry>();
        var contexts = new Dictionary<int, StreamGeometryContext>();
        foreach (var room in _data.Rooms)
        {
            if (!_results.TryGetValue(room.Id, out var r))
            {
                continue;
            }

            var s = r.Result;
            var frame = new GridFrame(s.Angle);
            foreach (var (col, row, da) in s.CellValues())
            {
                var band = HeatmapBands.ForDaylightAutonomy(da).Index;
                if (!contexts.TryGetValue(band, out var ctx))
                {
                    var g = new StreamGeometry();
                    byBand[band] = g;
                    ctx = g.Open();
                    contexts[band] = ctx;
                }

                double u0 = s.OriginX + (col * s.Spacing), v0 = s.OriginY + (row * s.Spacing);
                var a = frame.ToWorld(u0, v0);
                var b = frame.ToWorld(u0 + s.Spacing, v0);
                var c = frame.ToWorld(u0 + s.Spacing, v0 + s.Spacing);
                var d = frame.ToWorld(u0, v0 + s.Spacing);
                ctx.BeginFigure(new WPoint(a.X, -a.Y), true, true);
                ctx.PolyLineTo([new WPoint(b.X, -b.Y), new WPoint(c.X, -c.Y), new WPoint(d.X, -d.Y)], false, false);
            }
        }

        foreach (var (band, ctx) in contexts)
        {
            ctx.Close();
            byBand[band].Freeze();
            _cells.Add((band, byBand[band]));
        }
    }

    public static WColor CategoryColor(string? category) => category switch
    {
        nameof(DaylightCategory.Passed) => WColor.FromRgb(110, 200, 90),
        nameof(DaylightCategory.Uncertain) => WColor.FromRgb(255, 220, 60),
        nameof(DaylightCategory.Underperforming) => WColor.FromRgb(230, 70, 60),
        _ => WColor.FromRgb(205, 215, 225),
    };

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Background, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_data is null)
        {
            DrawCentred(dc, $"No {ZoneNames} on this level.");
            return;
        }

        // Room fills.
        foreach (var room in _data.Rooms)
        {
            var fill = !room.Analysable ? NotAnalysedFill
                : _stale.Contains(room.Id) ? Theme.Brush(OutdatedColor)
                : Mode == PlanMode.Category && _results.TryGetValue(room.Id, out var r) ? Theme.Brush(CategoryColor(r.Category))
                : Mode == PlanMode.Category ? Theme.Brush(CategoryColor(null))
                : RoomFill;
            dc.DrawGeometry(fill, null, Polygon(room.Outline.Vertices));
        }

        // Heatmap cells (world → screen as a transform on the cached geometry).
        if (Mode == PlanMode.Heatmap && _cells.Count > 0)
        {
            dc.PushTransform(new MatrixTransform(_scale, 0, 0, _scale, _offset.X, _offset.Y));
            foreach (var (band, geometry) in _cells)
            {
                dc.DrawGeometry(_heatmapBrushes[band], null, geometry);
            }

            dc.Pop();
        }

        // The building around the rooms: walls, columns and glass cut at about 1 m above the floor.
        DrawSegments(dc, _data.ContextGlass, ContextGlassPen);
        DrawSegments(dc, _data.Context, ContextPen);

        foreach (var room in _data.Rooms)
        {
            var selected = Selected.Contains(room.Id);
            var g = Polygon(room.Outline.Vertices);
            if (selected)
            {
                dc.DrawGeometry(SelectedFill, null, g);
            }

            dc.DrawGeometry(null, selected ? SelectedOutline : Outline, g);
        }

        foreach (var (a, b) in _data.Windows)
        {
            dc.DrawLine(WindowPen, ToScreen(a), ToScreen(b));
            dc.DrawLine(WindowGlassPen, ToScreen(a), ToScreen(b));
        }

        foreach (var room in _data.Rooms)
        {
            DrawLabel(dc, room);
        }

        DrawNorth(dc, _data.NorthAngleDegrees);

        if (_banding)
        {
            dc.DrawRectangle(SelectedFill, BandPen, _band);
        }
    }

    private void DrawSegments(DrawingContext dc, List<(Point2 A, Point2 B)> segments, Pen pen)
    {
        if (segments.Count == 0)
        {
            return;
        }

        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            foreach (var (a, b) in segments)
            {
                ctx.BeginFigure(ToScreen(a), false, false);
                ctx.LineTo(ToScreen(b), true, false);
            }
        }

        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    private void DrawLabel(DrawingContext dc, PlanRoom room)
    {
        var centre = LabelPoint(room.Outline);
        var p = ToScreen(centre);
        var size = Math.Clamp(_scale * 0.35, 8, 13);
        if (_scale < 4)
        {
            return; // too small to read
        }

        var number = new FormattedText(room.Number.Length > 0 ? room.Number : room.Name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LabelLight, size, Theme.Brush(Theme.Feldgrau), 1.0);
        string value;
        if (_results.TryGetValue(room.Id, out var r))
        {
            value = $"{r.SdaPercent} %";
        }
        else
        {
            value = !room.Analysable ? "" : _stale.Contains(room.Id) ? "model changed" : "–";
        }

        var sda = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Label, size + 2, Theme.Brush(Theme.DarkSlate), 1.0);
        var w = Math.Max(number.Width, sda.Width) + 8;
        var h = number.Height + (value.Length > 0 ? sda.Height : 0) + 4;
        var box = new Rect(p.X - (w / 2), p.Y - (h / 2), w, h);
        dc.DrawRoundedRectangle(Theme.Brush(WColor.FromArgb(215, 255, 255, 255)), null, box, 2, 2);
        dc.DrawText(number, new WPoint(p.X - (number.Width / 2), box.Top + 2));
        if (value.Length > 0)
        {
            dc.DrawText(sda, new WPoint(p.X - (sda.Width / 2), box.Top + 2 + number.Height));
        }
    }

    private void DrawNorth(DrawingContext dc, double northDegrees)
    {
        var c = new WPoint(ActualWidth - 36, 40);
        var angle = (northDegrees + 90) * Math.PI / 180; // direction of true north in plan, measured from +X
        var dir = new Vector(Math.Cos(angle), -Math.Sin(angle));
        var side = new Vector(-dir.Y, dir.X);
        var tip = c + (dir * 18);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(tip, true, true);
            ctx.LineTo(c - (dir * 10) + (side * 8), true, false);
            ctx.LineTo(c - (dir * 4), true, false);
            ctx.LineTo(c - (dir * 10) - (side * 8), true, false);
        }

        dc.DrawGeometry(Theme.Brush(Theme.DarkSlate), null, g);
        var n = new FormattedText("N", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Label, 11, Theme.Brush(Theme.DarkSlate), 1.0);
        var np = tip + (dir * 9);
        dc.DrawText(n, new WPoint(np.X - (n.Width / 2), np.Y - (n.Height / 2)));
    }

    private void DrawCentred(DrawingContext dc, string text)
    {
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LabelLight, 14, Theme.Brush(Theme.DarkElectricBlue), 1.0);
        dc.DrawText(t, new WPoint((ActualWidth - t.Width) / 2, (ActualHeight - t.Height) / 2));
    }

    private StreamGeometry Polygon(IReadOnlyList<Point2> pts)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(ToScreen(pts[0]), true, true);
            ctx.PolyLineTo(pts.Skip(1).Select(ToScreen).ToList(), true, false);
        }

        g.Freeze();
        return g;
    }

    /// <summary>Area centroid, or (for odd shapes where it falls outside) the vertex average nudged inside.</summary>
    internal static Point2 LabelPoint(Polygon2 poly)
    {
        var v = poly.Vertices;
        double a = 0, cx = 0, cy = 0;
        for (int i = 0, j = v.Count - 1; i < v.Count; j = i++)
        {
            var cross = (v[j].X * v[i].Y) - (v[i].X * v[j].Y);
            a += cross;
            cx += (v[j].X + v[i].X) * cross;
            cy += (v[j].Y + v[i].Y) * cross;
        }

        if (Math.Abs(a) > 1e-9)
        {
            var c = new Point2(cx / (3 * a), cy / (3 * a));
            if (poly.Contains(c))
            {
                return c;
            }
        }

        // Fall back: the inside point of a coarse scan that is farthest from the boundary.
        var (x0, y0, x1, y1) = poly.Bounds;
        var best = new Point2((x0 + x1) / 2, (y0 + y1) / 2);
        var bestDistance = -1.0;
        for (var i = 1; i < 12; i++)
        {
            for (var j = 1; j < 12; j++)
            {
                var p = new Point2(x0 + ((x1 - x0) * i / 12), y0 + ((y1 - y0) * j / 12));
                if (poly.Contains(p) && poly.DistanceToBoundary(p) is var d && d > bestDistance)
                {
                    best = p;
                    bestDistance = d;
                }
            }
        }

        return best;
    }

    private PlanRoom? RoomAt(WPoint screen)
    {
        if (_data is null)
        {
            return null;
        }

        var p = ToWorld(screen);
        return _data.Rooms.Where(r => r.Outline.Contains(p)).OrderBy(r => r.Outline.Area).FirstOrDefault();
    }

    // ------------------------------------------------------------------ mouse

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        _down = _last = e.GetPosition(this);
        if (e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _panning = true;
            CaptureMouse();
        }
        else if (e.ChangedButton == MouseButton.Left)
        {
            CaptureMouse();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_panning)
        {
            _offset += p - _last;
            InvalidateVisual();
        }
        else if (e.LeftButton == MouseButtonState.Pressed && IsMouseCaptured && (p - _down).Length > 4)
        {
            _banding = true;
            _band = new Rect(_down, p);
            InvalidateVisual();
        }
        else if (Describe(p) is var tip && !Equals(tip, ToolTip as string))
        {
            ToolTip = tip;
        }

        _last = p;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        var additive = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (_panning)
        {
            _panning = false;
        }
        else if (e.ChangedButton == MouseButton.Left && _banding)
        {
            _banding = false;
            var inside = _data?.Rooms.Where(r => _band.Contains(ToScreen(LabelPoint(r.Outline)))).Select(r => r.Id).ToList() ?? [];
            SetSelection(inside, additive);
        }
        else if (e.ChangedButton == MouseButton.Left)
        {
            var room = RoomAt(p);
            if (room is null)
            {
                if (!additive)
                {
                    ClearSelection();
                }
            }
            else
            {
                if (!additive)
                {
                    Selected.Clear();
                    Selected.Add(room.Id);
                }
                else if (!Selected.Remove(room.Id))
                {
                    Selected.Add(room.Id);
                }

                InvalidateVisual();
                SelectionChanged?.Invoke();
            }
        }

        ReleaseMouseCapture();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var p = e.GetPosition(this);
        var world = ToWorld(p);
        _scale = Math.Clamp(_scale * (e.Delta > 0 ? 1.2 : 1 / 1.2), 0.5, 400);
        var after = ToScreen(world);
        _offset += p - after;
        InvalidateVisual();
    }

    /// <summary>Tooltip text for the room under the mouse.</summary>
    public string? Describe(WPoint screen)
    {
        var room = RoomAt(screen);
        if (room is null)
        {
            return null;
        }

        if (_results.TryGetValue(room.Id, out var r))
        {
            return $"{room.Label}: sDA {r.SdaPercent} % ({r.Category}) · {r.Result.Started.LocalDateTime:dd-MM-yyyy HH:mm} · {(r.Template.Length > 0 ? r.Template : r.Result.Preset)}";
        }

        return !room.Analysable ? $"{room.Label}: not analysed ({room.Reason})"
            : _stale.Contains(room.Id) ? $"{room.Label}: result outdated – the model changed after it was computed. Run again."
            : $"{room.Label}: not run yet";
    }

    private static T Freeze<T>(T f)
        where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
