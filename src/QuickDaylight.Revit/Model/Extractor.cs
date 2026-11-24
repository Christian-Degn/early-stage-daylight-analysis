using System.Diagnostics;
using System.Numerics;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Mechanical;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Model;
using QuickDaylight.Core.Output;
using QuickDaylight.Core.Simplifier;
using Surface = QuickDaylight.Core.Geometry.Surface;

namespace QuickDaylight.Revit.Model;

/// <summary>A host Space with its linked room and analysis status.</summary>
internal sealed record ExtractedSpace(Space Space, LinkedRoom? Room, int ExteriorGlazing, bool UserExcluded, string? MergeGroup)
{
    public bool Analysable => Room is { Enclosed: true, Floor: not null } && Space.Area > 0 && ExteriorGlazing > 0 && !UserExcluded;
}

/// <summary>Everything Model check, Diagnostics and Run need from one extraction.</summary>
internal sealed record Extraction(JobDefinition Job, ModelCheckReport Report, List<ExtractedSpace> Spaces);

/// <summary>
/// Builds the Revit-free analysis model from the linked ARK model (brief sections 4–5): rooms → zones,
/// glazing → panes + frames, walls/slabs/roofs → planar faces, structure → boxes. Read-only.
/// </summary>
internal sealed class Extractor
{
    private readonly Document _host;
    private readonly LinkedModel _link;
    private readonly SimplifierRules _rules;
    private readonly ModelCheckReport _report = new();
    private readonly List<Surface> _surfaces = [];
    private readonly Dictionary<long, bool> _isGlassMaterial = [];

    private Extractor(Document host, LinkedModel link, SimplifierRules rules)
    {
        _host = host;
        _link = link;
        _rules = rules;
    }

    public static Extraction Run(Document host, LinkedModel link, SimplifierRules? rules = null) =>
        new Extractor(host, link, rules ?? SimplifierRules.Default).Extract();

    private Extraction Extract()
    {
        var clock = Stopwatch.StartNew();
        _report.LinkName = _link.Name;
        _report.NorthAngleDegrees = NorthAngle(_host);

        if (!_link.IsRoomBounding(_host))
        {
            _report.Add(IssueSeverity.Error, IssueCode.LinkNotRoomBounding, $"\"{_link.Name}\": turn on Room Bounding in the link type (Create/Sync Spaces offers to do it).");
        }

        // Rooms.
        var rooms = _link.ReadRooms();
        _report.RoomCount = rooms.Count;
        foreach (var r in rooms.Where(r => !r.Placed))
        {
            _report.Add(IssueSeverity.Info, IssueCode.RoomNotPlaced, $"{Label(r)}", r.Room.Id.Value, Label(r));
        }

        foreach (var r in rooms.Where(r => r.Placed && !r.Enclosed))
        {
            _report.Add(IssueSeverity.Warning, IssueCode.RoomNotEnclosed, $"{Label(r)}", r.Room.Id.Value, Label(r));
        }

        foreach (var r in rooms.Where(r => r.Enclosed && (r.Height < 2.2 || r.Height > 8)))
        {
            _report.Add(IssueSeverity.Warning, IssueCode.OddRoomHeight, $"{Label(r)}: {r.Height:0.00} m", r.Room.Id.Value, Label(r));
        }

        // Geometry and glazing.
        var glazingPerRoom = ExtractGeometry();
        CheckGenericModels();

        // Spaces.
        var roomByUid = rooms.ToDictionary(r => r.Info.UniqueId);
        var spaces = new List<ExtractedSpace>();
        var linkedUids = new HashSet<string>();
        foreach (var space in new FilteredElementCollector(_host).OfCategory(BuiltInCategory.OST_MEPSpaces).WhereElementIsNotElementType().Cast<Space>())
        {
            var uid = SpaceParameters.GetText(space, ParameterSchema.LinkedRoomUid);
            var room = uid is not null && roomByUid.TryGetValue(uid, out var r) ? r : null;
            if (room is null)
            {
                _report.Add(IssueSeverity.Warning, IssueCode.SpaceWithoutRoom, $"Space {SpaceParameters.Number(space)} {SpaceParameters.Name(space)}", space.Id.Value, inHost: true);
            }
            else
            {
                linkedUids.Add(room.Info.UniqueId);
            }

            if (space.Area <= 0 && space.Location is not null)
            {
                _report.Add(IssueSeverity.Warning, IssueCode.SpaceNotEnclosed, $"Space {SpaceParameters.Number(space)} {SpaceParameters.Name(space)}", space.Id.Value, inHost: true);
            }

            var glazing = room is null ? 0 : glazingPerRoom.GetValueOrDefault(room.Info.UniqueId);
            var excluded = SpaceParameters.GetYesNo(space, ParameterSchema.Exclude);
            var group = SpaceParameters.GetText(space, ParameterSchema.MergeGroup);
            var extracted = new ExtractedSpace(space, room, glazing, excluded, string.IsNullOrWhiteSpace(group) ? null : group);
            spaces.Add(extracted);

            if (room is { Enclosed: true } && glazing == 0 && !excluded)
            {
                _report.Add(IssueSeverity.Info, IssueCode.NoWindows, $"{Label(room)}", space.Id.Value, Label(room), inHost: true);
            }
        }

        foreach (var r in rooms.Where(r => r.Enclosed && !linkedUids.Contains(r.Info.UniqueId)))
        {
            _report.Add(IssueSeverity.Warning, IssueCode.RoomWithoutSpace, Label(r), r.Room.Id.Value, Label(r));
        }

        // Merge suggestions among rooms that have Spaces.
        var suggestions = MergeSuggestions.Find(rooms
            .Where(r => r.Enclosed && linkedUids.Contains(r.Info.UniqueId) && r.SeparationLineIds.Count > 0)
            .Select(r => new RoomSeparations(r.Info.UniqueId, r.Info.Number, r.SeparationLineIds))
            .ToList());
        _report.MergeSuggestions.AddRange(suggestions);

        _report.SpaceCount = spaces.Count;
        _report.AnalysableCount = spaces.Count(s => s.Analysable);

        var job = new JobDefinition
        {
            Name = $"{_host.Title} – {_link.Name}",
            NorthAngleDegrees = _report.NorthAngleDegrees,
            Surfaces = _surfaces.Select(SurfaceDefinition.From).ToList(),
            Spaces = spaces.Where(s => s.Analysable).Select(ToSpaceDefinition).ToList(),
        };

        _report.ExtractionSeconds = clock.Elapsed.TotalSeconds;
        return new Extraction(job, _report, spaces);
    }

    private static SpaceDefinition ToSpaceDefinition(ExtractedSpace s) => new(
        s.Space.UniqueId,
        $"{SpaceParameters.Number(s.Space)} {SpaceParameters.Name(s.Space)}".Trim(),
        s.Room!.Floor!.Vertices.Select(p => new[] { p.X, p.Y }).ToArray(),
        s.Room.FloorZ,
        SpaceParameters.GetUsage(s.Space));

    /// <summary>
    /// Angle from project north to true north, counter-clockwise positive. Revit's ProjectPosition.Angle is the
    /// rotation from true north to project north, so true north lies at −Angle from project north.
    /// </summary>
    public static double NorthAngle(Document doc) =>
        -doc.ActiveProjectLocation.GetProjectPosition(XYZ.Zero).Angle * 180 / Math.PI;

    // ---------------------------------------------------------------- geometry

    /// <returns>Exterior glazing elements per room UniqueId.</returns>
    private Dictionary<string, int> ExtractGeometry()
    {
        var categories = _rules.Categories.Where(kv => kv.Value != SimplifyRule.Exclude)
            .Select(kv => Enum.TryParse<BuiltInCategory>(kv.Key, out var c) ? c : BuiltInCategory.INVALID)
            .Where(c => c != BuiltInCategory.INVALID)
            .ToList();

        var glazingPerRoom = new Dictionary<string, int>();
        var coarse = new Options { DetailLevel = ViewDetailLevel.Medium, ComputeReferences = false, IncludeNonVisibleObjects = false };
        var fine = new Options { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false, IncludeNonVisibleObjects = false };

        var elements = new FilteredElementCollector(_link.Document)
            .WhereElementIsNotElementType()
            .WherePasses(new ElementMulticategoryFilter(categories));

        foreach (var e in elements)
        {
            if (!IsCurrent(e))
            {
                continue;
            }

            var key = RevitConvert.CategoryKey(e);
            var rule = _rules.For(key);
            try
            {
                switch (rule)
                {
                    case SimplifyRule.Faces:
                        if (e is Wall { CurtainGrid: not null })
                        {
                            break; // panels and mullions are their own elements
                        }

                        AddFaces(e, key, coarse);
                        break;

                    case SimplifyRule.Box:
                        AddBox(e, key);
                        break;

                    case SimplifyRule.Glazing when e is FamilyInstance fi:
                        if (AddGlazing(fi, key, fine) is { } room)
                        {
                            glazingPerRoom[room] = glazingPerRoom.GetValueOrDefault(room) + 1;
                        }

                        break;
                }
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
            {
                _report.Add(IssueSeverity.Warning, IssueCode.Other, $"Could not read geometry of {key} {e.Name}: {ex.Message}", e.Id.Value);
            }
        }

        return glazingPerRoom;
    }

    /// <summary>Skips elements in secondary design options and those not present in the final phase.</summary>
    private bool IsCurrent(Element e)
    {
        if (e.DesignOption is { IsPrimary: false })
        {
            return false;
        }

        if (_link.Phase is null)
        {
            return true;
        }

        return e.GetPhaseStatus(_link.Phase.Id) is not (ElementOnPhaseStatus.Past or ElementOnPhaseStatus.Demolished or ElementOnPhaseStatus.Future);
    }

    private void AddFaces(Element e, string key, Options options)
    {
        var exterior = e is Wall w && w.WallType.Function == WallFunction.Exterior;
        var family = FamilyName(e);
        var triangles = 0;
        var n = 0;
        foreach (var face in Faces(e.get_Geometry(options)))
        {
            foreach (var (pts, normal) in Polygons(face))
            {
                var surface = new Surface($"{Short(key)}_{e.Id.Value}_{n++}", SimplifierRules.MaterialFor(key, normal, exterior), pts);
                _surfaces.Add(surface);
                triangles += pts.Count - 2;
            }
        }

        _report.Triangles.Add(Short(key), family, triangles);
    }

    private void AddBox(Element e, string key)
    {
        var bb = e.get_BoundingBox(null);
        if (bb is null)
        {
            return;
        }

        // Transform the corners and take the axis-aligned box in host coordinates.
        var corners = Corners(bb).Select(c => RevitConvert.V(_link.Transform.OfPoint(c))).ToList();
        var min = corners.Aggregate(Vector3.Min);
        var max = corners.Aggregate(Vector3.Max);
        if (_rules.IsTooSmall(min, max))
        {
            return;
        }

        var box = SimplifierRules.Box($"{Short(key)}_{e.Id.Value}", SimplifierRules.MaterialFor(key, Vector3.UnitX), min, max);
        _surfaces.AddRange(box);
        _report.Triangles.Add(Short(key), FamilyName(e), 12);
    }

    /// <returns>UniqueId of the room this element glazes to the outside, if any.</returns>
    private string? AddGlazing(FamilyInstance fi, string key, Options options)
    {
        var geometry = fi.get_Geometry(options);
        var glass = new List<GlassFace>();
        var points = new List<Vector3>();
        foreach (var face in Faces(geometry))
        {
            var mesh = face.Triangulate();
            var verts = Enumerable.Range(0, mesh.Vertices.Count).Select(i => RevitConvert.V(_link.Transform.OfPoint(mesh.Vertices[i]))).ToList();
            points.AddRange(verts);
            if (face is PlanarFace pf && IsGlass(face.MaterialElementId))
            {
                glass.Add(new GlassFace(verts, RevitConvert.M(RevitConvert.M(face.Area)), RevitConvert.V(_link.Transform.OfVector(pf.FaceNormal))));
            }
        }

        if (points.Count == 0)
        {
            return null;
        }

        var origin = fi.Location is LocationPoint lp ? RevitConvert.V(_link.Transform.OfPoint(lp.Point)) : points[0];
        var facing = fi.FacingOrientation is { } f && !f.IsZeroLength() ? RevitConvert.V(_link.Transform.OfVector(f)) : Vector3.UnitY;
        var fallback = PlaneFrame.FromNormal(origin, facing);
        var name = $"{Short(key)}_{fi.Id.Value}";
        var family = FamilyName(fi);
        var isDoor = key == "OST_Doors";

        if (glass.Count == 0 && isDoor)
        {
            var panel = WindowBuilder.OpaquePanel(name, points, fallback, Core.Materials.Br18.InteriorWall);
            _surfaces.AddRange(panel);
            _report.Triangles.Add("Doors", family, panel.Count * 2);
            return null;
        }

        if (glass.Count == 0 && key == "OST_CurtainWallPanels")
        {
            // Opaque panel (e.g. wall or solid infill).
            var panel = WindowBuilder.OpaquePanel(name, points, fallback, Core.Materials.Br18.ExteriorWall);
            _surfaces.AddRange(panel);
            _report.Triangles.Add("CurtainWallPanels", family, panel.Count * 2);
            return null;
        }

        var window = WindowBuilder.Build(name, glass, points, fallback);
        _surfaces.AddRange(window.Surfaces);
        _report.Triangles.Add(Short(key), family, window.Surfaces.Count * 2);
        _report.WindowCount++;

        var label = $"{family} [{fi.Id.Value}]";
        if (window.UsedFrameFactor)
        {
            _report.Add(IssueSeverity.Info, IssueCode.WindowWithoutGlass, label, fi.Id.Value);
        }

        if (window.NotRectangular)
        {
            _report.Add(IssueSeverity.Info, IssueCode.WindowNotRectangular, label, fi.Id.Value);
        }

        var normal = glass.Count > 0 ? glass.MaxBy(g => g.Area)!.Normal : facing;
        var room = ExteriorRoom(fi, points, normal);
        if (room is null && key == "OST_Windows")
        {
            _report.Add(IssueSeverity.Info, IssueCode.WindowWithoutRoom, label, fi.Id.Value);
        }

        return room;
    }

    /// <summary>
    /// The room on the inside of an exterior glazing element: FromRoom/ToRoom where one side is a room and the
    /// other is outside; otherwise rooms found by testing points on both sides of the glass.
    /// </summary>
    private string? ExteriorRoom(FamilyInstance fi, List<Vector3> hostPoints, Vector3 hostNormal)
    {
        Room? a = null, b = null;
        if (_link.Phase is not null && fi is not Panel)
        {
            a = fi.get_FromRoom(_link.Phase);
            b = fi.get_ToRoom(_link.Phase);
        }

        if (a is null && b is null)
        {
            var inverse = _link.Transform.Inverse;
            var centre = hostPoints.Aggregate(Vector3.Zero, (s, p) => s + p) / hostPoints.Count;
            var n = Vector3.Normalize(hostNormal);
            foreach (var d in new[] { 0.5f, 1.0f })
            {
                a ??= _link.RoomAt(inverse.OfPoint(ToXyz(centre + (n * d))));
                b ??= _link.RoomAt(inverse.OfPoint(ToXyz(centre - (n * d))));
            }
        }

        return (a, b) switch
        {
            ({ } r, null) => r.UniqueId,
            (null, { } r) => r.UniqueId,
            _ => null, // interior glazing or no room
        };
    }

    private void CheckGenericModels()
    {
        foreach (var fi in new FilteredElementCollector(_link.Document).OfCategory(BuiltInCategory.OST_GenericModel).WhereElementIsNotElementType().OfType<FamilyInstance>())
        {
            var name = $"{fi.Symbol?.FamilyName} {fi.Name}";
            if (SimplifierRules.LooksLikeWindow(name))
            {
                _report.Add(IssueSeverity.Warning, IssueCode.GenericModelLooksLikeWindow, name.Trim(), fi.Id.Value);
            }
        }
    }

    // ---------------------------------------------------------------- helpers

    private bool IsGlass(ElementId materialId)
    {
        if (materialId == ElementId.InvalidElementId)
        {
            return false;
        }

        if (!_isGlassMaterial.TryGetValue(materialId.Value, out var glass))
        {
            glass = _link.Document.GetElement(materialId) is Material m && SimplifierRules.IsGlass(m.MaterialClass, m.Name, m.Transparency);
            _isGlassMaterial[materialId.Value] = glass;
        }

        return glass;
    }

    /// <summary>All faces of solids in the geometry, including nested family instances.</summary>
    private static IEnumerable<Face> Faces(GeometryElement? geometry)
    {
        if (geometry is null)
        {
            yield break;
        }

        foreach (var obj in geometry)
        {
            switch (obj)
            {
                case Solid { Faces.Size: > 0 } solid:
                    foreach (Face face in solid.Faces)
                    {
                        yield return face;
                    }

                    break;
                case GeometryInstance instance:
                    foreach (var face in Faces(instance.GetInstanceGeometry()))
                    {
                        yield return face;
                    }

                    break;
            }
        }
    }

    /// <summary>A planar face with one loop becomes one polygon; anything else is triangulated.</summary>
    private IEnumerable<(List<Vector3> Points, Vector3 Normal)> Polygons(Face face)
    {
        if (face is PlanarFace pf && pf.EdgeLoops.Size == 1)
        {
            var pts = new List<Vector3>();
            foreach (Edge edge in pf.EdgeLoops.get_Item(0))
            {
                var tess = edge.Tessellate();
                for (var i = 0; i < tess.Count - 1; i++)
                {
                    pts.Add(RevitConvert.V(_link.Transform.OfPoint(tess[i])));
                }
            }

            if (pts.Count >= 3)
            {
                yield return (pts, RevitConvert.V(_link.Transform.OfVector(pf.FaceNormal)));
                yield break;
            }
        }

        var mesh = face.Triangulate();
        for (var i = 0; i < mesh.NumTriangles; i++)
        {
            var t = mesh.get_Triangle(i);
            var a = RevitConvert.V(_link.Transform.OfPoint(t.get_Vertex(0)));
            var b = RevitConvert.V(_link.Transform.OfPoint(t.get_Vertex(1)));
            var c = RevitConvert.V(_link.Transform.OfPoint(t.get_Vertex(2)));
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.LengthSquared() > 1e-12f)
            {
                yield return ([a, b, c], normal);
            }
        }
    }

    private static IEnumerable<XYZ> Corners(BoundingBoxXYZ bb)
    {
        foreach (var x in new[] { bb.Min.X, bb.Max.X })
        {
            foreach (var y in new[] { bb.Min.Y, bb.Max.Y })
            {
                foreach (var z in new[] { bb.Min.Z, bb.Max.Z })
                {
                    yield return bb.Transform.OfPoint(new XYZ(x, y, z));
                }
            }
        }
    }

    private static XYZ ToXyz(Vector3 metres) =>
        new(RevitConvert.Ft(metres.X), RevitConvert.Ft(metres.Y), RevitConvert.Ft(metres.Z));

    private static string FamilyName(Element e) => e switch
    {
        FamilyInstance fi => $"{fi.Symbol?.FamilyName}: {fi.Name}",
        _ => $"{RevitConvert.CategoryKey(e)[4..]}: {e.Name}",
    };

    private static string Short(string key) => key.StartsWith("OST_", StringComparison.Ordinal) ? key[4..] : key;

    private static string Label(LinkedRoom r) => $"{r.Info.Number} {r.Info.Name}".Trim();
}
