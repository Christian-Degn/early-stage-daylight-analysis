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
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Simplifier;
using Surface = QuickDaylight.Core.Geometry.Surface;
using Zone = QuickDaylight.Core.Model.Zone;

namespace QuickDaylight.Revit.Model;

/// <summary>A host Space or Room as an analysis zone (host coordinates, metres).</summary>
internal sealed record ExtractedSpace(
    SpatialElement Space,
    Polygon2? Floor,
    double FloorZ,
    double TopZ,
    IReadOnlyCollection<string> SeparationLineIds,
    ZoneSettings Settings)
{
    public int ExteriorGlazing { get; set; }

    /// <summary>Independently resolved reference elevation for placing the daylight sensors.</summary>
    public double? SensorFloorZ { get; set; }

    /// <summary>Glass area of the exterior glazing (m²).</summary>
    public double GlassArea { get; set; }

    /// <summary>Floor area of the outline used for the analysis (m²).</summary>
    public double FloorArea => Floor?.Area ?? 0;

    public bool UserExcluded => Settings.Excluded;

    public string? MergeGroup => Settings.MergeGroup;

    public bool Enclosed => Floor is not null && Space.Area > 0;

    public bool Analysable => Enclosed && ExteriorGlazing > 0 && !UserExcluded;

    public string Label => $"{SpaceParameters.Number(Space)} {SpaceParameters.Name(Space)}".Trim();
}

/// <summary>Everything Model check, Diagnostics and Run need from one extraction.</summary>
/// <param name="Sources">Where each surface of <see cref="Job"/> came from (same order), for the preview.</param>
/// <param name="SpaceOfSurface">For glass surfaces: UniqueId of the Space the window is exterior glazing for (else null).</param>
internal sealed record Extraction(JobDefinition Job, ModelCheckReport Report, List<ExtractedSpace> Spaces, List<SurfaceSource> Sources, List<string?> SpaceOfSurface);

/// <summary>A glazing element waiting to be assigned to a Space.</summary>
internal sealed record GlazingProbe(FamilyInstance Element, string Label, string Category, Vector3 Centre, Vector3 Normal, double GlassArea);

/// <summary>
/// Builds the Revit-free analysis model from the chosen zone and geometry sources. Read-only.
/// </summary>
internal sealed partial class Extractor
{
    private readonly Document _host;
    private readonly AnalysisSource _source;
    private readonly SimplifierRules _rules;
    private readonly ModelCheckReport _report = new();
    private readonly List<Surface> _surfaces = [];
    private readonly List<SurfaceSource> _sources = [];
    private readonly Dictionary<long, List<int>> _glassSurfaces = [];
    private readonly Dictionary<long, string> _exteriorSpaceOf = [];
    private readonly OverrideSet _overrides;
    private readonly ILookup<string, GlazingPanelOverride>? _panelsByFamily;
    private readonly Dictionary<GlazingPanelOverride, int> _panelUses = [];
    private readonly HashSet<GlazingPanelOverride> _seenPanels = [];
    private int _invalidOutlines;
    private readonly List<GlazingProbe> _probes = [];
    private readonly Dictionary<long, bool> _isGlassMaterial = [];

    private Extractor(AnalysisSource source, SimplifierRules rules)
    {
        _host = source.Host;
        _source = source;
        _rules = rules;
        _overrides = source.LoadOverrides();
        if (source.Link is { } link && _overrides.GlazingPanels.Count > 0)
        {
            _panelsByFamily = _overrides.GlazingPanels.Where(rule => rule.LinkId == link.Instance.UniqueId)
                .ToLookup(rule => rule.FamilyTypeId, StringComparer.Ordinal);
        }
    }

    public static Extraction Run(Document host, LinkedModel link, SimplifierRules? rules = null) =>
        Run(new AnalysisSource(host, link), rules);

    public static Extraction Run(AnalysisSource source, SimplifierRules? rules = null, ContextSelection? contextSelection = null) =>
        new Extractor(source, rules ?? SimplifierRules.Default).Extract(contextSelection ?? source.LoadContextSelection());

    private Extraction Extract(ContextSelection contextSelection)
    {
        var clock = Stopwatch.StartNew();
        _report.LinkName = _source.Name;
        _report.ZoneName = _source.ZoneName;
        _report.NorthAngleDegrees = _overrides.NorthAngleDegrees ?? _source.NorthAngle;
        var hostNorth = NorthAngle(_host);
        if (!_source.IsArk && Math.Abs(Normalize(hostNorth - _report.NorthAngleDegrees)) > 0.5)
        {
            _report.Add(IssueSeverity.Info, IssueCode.Other,
                $"True north is taken from the linked model ({_report.NorthAngleDegrees:0.0}°). This project's own true north is {hostNorth:0.0}°.");
        }

        if (_source.Link is { } link && !link.IsRoomBounding(_host))
        {
            _report.Add(IssueSeverity.Warning, IssueCode.LinkNotRoomBounding, $"\"{link.Name}\": Spaces are not bounded by the linked walls. Turn on Room Bounding in the link type.");
        }

        // Read the zones of the selected source.
        var spaces = ReadSpaces();
        _report.SpaceCount = spaces.Count;
        foreach (var s in spaces.Where(s => s.Space.Location is null))
        {
            _report.Add(IssueSeverity.Info, _source.IsArk ? IssueCode.RoomNotPlaced : IssueCode.SpaceNotPlaced, s.Label, s.Space.Id.Value, inHost: true);
        }

        foreach (var s in spaces.Where(s => s.Space.Location is not null && !s.Enclosed))
        {
            _report.Add(IssueSeverity.Warning, _source.IsArk ? IssueCode.RoomNotEnclosed : IssueCode.SpaceNotEnclosed, s.Label, s.Space.Id.Value, inHost: true);
        }

        // Read geometry and assign glazing to zones.
        ExtractGeometry(contextSelection);
        if (_panelsByFamily is not null)
        {
            foreach (var rule in _panelsByFamily.SelectMany(group => group).Where(rule => !_seenPanels.Contains(rule)))
            {
                ReportPanelMismatch(rule, null);
            }
            foreach (var rule in _overrides.GlazingPanels.Where(rule => rule.LinkId != _source.Link?.Instance.UniqueId
                && _host.GetElement(rule.LinkId) is not RevitLinkInstance))
            {
                ReportPanelMismatch(rule, null);
            }
        }

        CheckGenericModels();
        var interiorGlazing = AssignGlazing(spaces);
        ResolveGlass(spaces);
        ResolveSensorFloors(spaces);
        ResolveExteriorReflectance();
        ExtractContextGeometry(contextSelection);

        foreach (var s in spaces.Where(s => s.Enclosed && s.ExteriorGlazing == 0 && !s.UserExcluded))
        {
            _report.Add(IssueSeverity.Info, IssueCode.NoWindows, s.Label, s.Space.Id.Value, inHost: true);
        }

        // Merge suggestions: Spaces sharing a space separation line (host) or a room separation line (link).
        var suggestions = MergeSuggestions.Find(spaces
            .Where(s => s.Enclosed && s.SeparationLineIds.Count > 0)
            .Select(s => new RoomSeparations(s.Space.UniqueId, SpaceParameters.Number(s.Space), s.SeparationLineIds))
            .ToList());
        _report.MergeSuggestions.AddRange(suggestions);
        _report.AnalysableCount = spaces.Count(s => s.Analysable);

        var job = new JobDefinition
        {
            Name = _source.IsArk ? _host.Title : $"{_host.Title} – {_source.Name}",
            NorthAngleDegrees = _report.NorthAngleDegrees,
            GlazingPanelOverrides = _panelsByFamily?.SelectMany(group => group)
                .Select(rule => _overrides.PanelUse(rule, _panelUses.GetValueOrDefault(rule))).ToList() ?? [],
            Surfaces = _surfaces.Select((surface, index) => SurfaceDefinition.From(surface) with
            {
                IsInteriorGlazing = interiorGlazing.Contains(index),
            }).ToList(),
            Spaces = spaces.Where(s => s.Analysable).Select(ToSpaceDefinition).ToList(),
        };

        if (_invalidOutlines > 0)
        {
            _report.Add(IssueSeverity.Info, IssueCode.Other, $"{_invalidOutlines} face outline(s) were not valid polygons and were triangulated instead.");
        }

        _report.ExtractionSeconds = clock.Elapsed.TotalSeconds;
        var spaceOfSurface = new string?[_surfaces.Count];
        foreach (var (elementId, indices) in _glassSurfaces)
        {
            if (_exteriorSpaceOf.TryGetValue(elementId, out var uid))
            {
                indices.ForEach(i => spaceOfSurface[i] = uid);
            }
        }

        var spaceGlass = spaces.ToDictionary(space => space.Space.UniqueId, space => space.Settings.Glass);
        job = job with { GlassSchedule = _overrides.GlassSchedule(_sources, spaceOfSurface, spaceGlass) };
        return new Extraction(job, _report, spaces, _sources, [.. spaceOfSurface]);
    }

    private List<ExtractedSpace> ReadSpaces()
    {
        var levels = new FilteredElementCollector(_host).OfClass(typeof(Level)).Cast<Level>().Select(l => RevitConvert.M(l.ProjectElevation)).ToList();
        var options = new SpatialElementBoundaryOptions { SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish };
        var result = new List<ExtractedSpace>();
        var category = _source.IsArk ? BuiltInCategory.OST_Rooms : BuiltInCategory.OST_MEPSpaces;
        var roomSettings = _source.LoadRoomSettings();
        var elements = new FilteredElementCollector(_host).OfCategory(category).WhereElementIsNotElementType().OfType<SpatialElement>();
        foreach (var space in elements)
        {
            if (space is Room roomInModel && !IsRoomInScope(roomInModel))
            {
                continue;
            }

            var (offset, height) = space switch
            {
                Room room => (room.BaseOffset, room.UnboundedHeight),
                Space mep => (mep.BaseOffset, mep.UnboundedHeight),
                _ => (0d, 0d),
            };
            var floorZ = RevitConvert.M((space.Level?.ProjectElevation ?? 0) + offset);
            var top = ZoneLocator.TopOf(floorZ, RevitConvert.M(height), levels);
            Polygon2? floor = null;
            var separations = new HashSet<string>(StringComparer.Ordinal);
            if (space.Location is not null && space.Area > 0)
            {
                var polygons = new List<Polygon2>();
                foreach (var loop in space.GetBoundarySegments(options) ?? [])
                {
                    var pts = new List<Point2>();
                    foreach (var seg in loop)
                    {
                        var tess = seg.GetCurve().Tessellate();
                        for (var i = 0; i < tess.Count - 1; i++)
                        {
                            pts.Add(RevitConvert.P2(tess[i]));
                        }

                        if (SeparationLineKey(seg) is { } key)
                        {
                            separations.Add(key);
                        }
                    }

                    if (pts.Count >= 3)
                    {
                        polygons.Add(new Polygon2(pts));
                    }
                }

                // Outer loop = largest. Inner loops (columns, shafts) are ignored in v1.
                floor = polygons.MaxBy(p => p.Area);
            }

            var settings = _source.IsArk
                ? roomSettings.GetValueOrDefault(space.UniqueId) ?? new ZoneSettings()
                : ZoneSettings.FromSpace(space);
            result.Add(new ExtractedSpace(space, floor, floorZ, top, separations, settings));
        }

        return result;
    }

    private bool IsRoomInScope(Room room) =>
        room.DesignOption is not { IsPrimary: false } &&
        (_source.Phase is not { } phase || room.get_Parameter(BuiltInParameter.ROOM_PHASE_ID)?.AsElementId() == phase.Id);

    /// <summary>A space separation line in the host, or a room separation line in a linked model.</summary>
    private string? SeparationLineKey(BoundarySegment seg)
    {
        var element = _host.GetElement(seg.ElementId);
        if (element is RevitLinkInstance link && seg.LinkElementId != ElementId.InvalidElementId)
        {
            var linked = link.GetLinkDocument()?.GetElement(seg.LinkElementId);
            return linked?.Category?.BuiltInCategory == BuiltInCategory.OST_RoomSeparationLines ? "link:" + linked.UniqueId : null;
        }

        return element?.Category?.BuiltInCategory is BuiltInCategory.OST_MEPSpaceSeparationLines or BuiltInCategory.OST_RoomSeparationLines
            ? "host:" + element.UniqueId
            : null;
    }

    /// <summary>Counts exterior glazing per Space by probing both sides of each glass plane.</summary>
    private HashSet<int> AssignGlazing(List<ExtractedSpace> spaces)
    {
        var byId = spaces.Where(s => s.Enclosed).ToDictionary(s => s.Space.UniqueId);
        var locator = new ZoneLocator(byId.Values.Select(s => new Zone(s.Space.UniqueId, s.Floor!, s.FloorZ, s.TopZ)));
        var inverse = _source.Transform.Inverse;
        long? GeometryRoomAt(Vector3 p) => _source.RoomAt(inverse.OfPoint(ToXyz(p)))?.Id.Value;

        var interior = new HashSet<int>();
        var interiorElements = 0;
        foreach (var probe in _probes)
        {
            var (side, zone) = locator.Classify(probe.Centre, probe.Normal, GeometryRoomAt);
            var elementId = probe.Element.Id.Value;
            if (side != GlazingSide.Interior && probe.Category is ("OST_Doors" or "OST_Windows"))
            {
                // Door/window calculation points can identify rooms even when the centre probes miss them.
                var phase = _source.Phase;
                var from = phase is not null ? probe.Element.get_FromRoom(phase) : probe.Element.FromRoom;
                var to = phase is not null ? probe.Element.get_ToRoom(phase) : probe.Element.ToRoom;
                if (from is not null && to is not null && from.Id != to.Id)
                {
                    side = GlazingSide.Interior;
                }
            }

            switch (side)
            {
                case GlazingSide.Exterior:
                    byId[zone!.Id].ExteriorGlazing++;
                    _exteriorSpaceOf[elementId] = zone.Id;
                    byId[zone.Id].GlassArea += probe.GlassArea;
                    break;
                case GlazingSide.Interior:
                    interiorElements++;
                    if (_glassSurfaces.TryGetValue(elementId, out var panes))
                    {
                        interior.UnionWith(panes);
                    }
                    break;
                case GlazingSide.NoZone when probe.Category == "OST_Windows":
                    _report.Add(IssueSeverity.Info, IssueCode.WindowWithoutRoom, probe.Label, elementId);
                    break;
            }
        }

        if (interiorElements > 0)
        {
            _report.Add(IssueSeverity.Info, IssueCode.InteriorGlazing,
                $"{interiorElements} interior glazed element(s). Transmission is disabled unless “Beregn med lånt dagslys” is enabled.");
        }
        return interior;
    }

    /// <summary>Glass LT per window: element → family type → the Space's DA_GlassOverride → default.</summary>
    private void ResolveGlass(List<ExtractedSpace> spaces)
    {
        var glassOfSpace = spaces.ToDictionary(s => s.Space.UniqueId, s => s.Settings.Glass);
        foreach (var (elementId, indices) in _glassSurfaces)
        {
            var spaceGlass = _exteriorSpaceOf.TryGetValue(elementId, out var uid) ? glassOfSpace.GetValueOrDefault(uid) : null;
            foreach (var i in indices)
            {
                var (lt, _) = _overrides.GlassLt(_sources[i], spaceGlass);
                _surfaces[i] = _surfaces[i] with { MaterialId = MaterialIds.GlassLt(lt) };
            }
        }
    }

    private static SpaceDefinition ToSpaceDefinition(ExtractedSpace s) => new(
        s.Space.UniqueId,
        s.Label,
        s.Floor!.Vertices.Select(p => new[] { p.X, p.Y }).ToArray(),
        s.SensorFloorZ ?? s.FloorZ,
        s.Settings.Usage,
        s.MergeGroup);

    /// <summary>
    /// Angle from project north to true north of a document, counter-clockwise positive. Revit's ProjectPosition.Angle
    /// is the rotation from true north to project north, so true north lies at −Angle from project north.
    /// </summary>
    public static double NorthAngle(Document doc) =>
        -doc.ActiveProjectLocation.GetProjectPosition(XYZ.Zero).Angle * 180 / Math.PI;

    /// <summary>Angle in (−180, 180].</summary>
    public static double Normalize(double degrees)
    {
        var a = degrees % 360;
        return a > 180 ? a - 360 : a <= -180 ? a + 360 : a;
    }

    // ---------------------------------------------------------------- geometry

    private void ExtractGeometry(ContextSelection contextSelection)
    {
        var categories = _rules.Categories.Where(kv => kv.Value != SimplifyRule.Exclude)
            .Select(kv => Enum.TryParse<BuiltInCategory>(kv.Key, out var c) ? c : BuiltInCategory.INVALID)
            .Where(c => c != BuiltInCategory.INVALID)
            .Append(BuiltInCategory.OST_GenericModel)
            .Distinct()
            .ToList();

        var coarse = new Options { DetailLevel = ViewDetailLevel.Medium, ComputeReferences = false, IncludeNonVisibleObjects = false };
        var fine = new Options { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false, IncludeNonVisibleObjects = false };

        var elements = new FilteredElementCollector(_source.Geometry)
            .WhereElementIsNotElementType()
            .WherePasses(new ElementMulticategoryFilter(categories));

        foreach (var e in elements)
        {
            if (!IsCurrent(e))
            {
                continue;
            }

            var key = RevitConvert.CategoryKey(e);
            var familyType = FamilyName(e);
            var generic = key == "OST_GenericModel";
            if (generic && (e.ViewSpecific || !contextSelection.IncludesGenericType(familyType)))
            {
                continue;
            }

            var rule = generic ? _overrides.SimplifyFamilyType.GetValueOrDefault(familyType, SimplifyRule.Faces)
                : _overrides.Rule(_rules, key, familyType);
            var previousCount = _surfaces.Count;
            try
            {
                switch (rule)
                {
                    case SimplifyRule.Faces:
                        if (e is Wall { CurtainGrid: not null })
                        {
                            break; // panels and mullions are their own elements
                        }

                        AddFaces(e, key, coarse, generic);
                        break;

                    case SimplifyRule.Box:
                        AddBox(e, key);
                        break;

                    case SimplifyRule.Glazing when !generic && e is FamilyInstance fi:
                        AddGlazing(fi, key, fine);
                        break;
                }
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
            {
                _report.Add(IssueSeverity.Warning, IssueCode.Other, $"Could not read geometry of {key} {e.Name}: {ex.Message}", e.Id.Value);
            }

            if (generic)
            {
                _report.GenericShadingSurfaces[familyType] = _report.GenericShadingSurfaces.GetValueOrDefault(familyType)
                    + _surfaces.Count - previousCount;
            }
        }
    }

    /// <summary>Skips elements in secondary design options and those not present in the analysis phase.</summary>
    private bool IsCurrent(Element e) => IsCurrent(e, _source.Phase);

    private static bool IsCurrent(Element e, Phase? phase)
    {
        if (e.DesignOption is { IsPrimary: false })
        {
            return false;
        }

        if (phase is null)
        {
            return true;
        }

        return e.GetPhaseStatus(phase.Id) is not (ElementOnPhaseStatus.Past or ElementOnPhaseStatus.Demolished or ElementOnPhaseStatus.Future);
    }

    private void AddFaces(Element e, string key, Options options, bool genericShading)
    {
        var family = FamilyName(e);
        var triangles = 0;
        var n = 0;
        var geometry = e.get_Geometry(options);
        if (geometry is null)
        {
            return;
        }

        IEnumerable<GeometryObject> parts = genericShading ? ContextParts(geometry) : Faces(geometry);
        foreach (var part in parts)
        {
            if (part is Face face)
            {
                foreach (var (points, normal) in Polygons(face))
                {
                    var material = genericShading ? Br18.ExteriorWall : SimplifierRules.MaterialFor(key, normal);
                    AddOpaque(new Surface($"{Short(key)}_{e.Id.Value}_{n++}", material, points), e, key, family, MaterialName(face.MaterialElementId));
                    triangles += points.Count - 2;
                }
            }
            else if (part is Mesh mesh)
            {
                var materialName = MaterialName(mesh.MaterialElementId);
                foreach (var points in MeshPolygons(mesh, _source.Transform))
                {
                    AddOpaque(new Surface($"{Short(key)}_{e.Id.Value}_{n++}", Br18.ExteriorWall, points), e, key, family, materialName);
                    triangles++;
                }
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
        var corners = Corners(bb).Select(c => RevitConvert.V(_source.Transform.OfPoint(c))).ToList();
        var min = corners.Aggregate(Vector3.Min);
        var max = corners.Aggregate(Vector3.Max);
        if (_rules.IsTooSmall(min, max))
        {
            return;
        }

        foreach (var s in SimplifierRules.Box($"{Short(key)}_{e.Id.Value}", SimplifierRules.MaterialFor(key, Vector3.UnitX), min, max))
        {
            AddOpaque(s, e, key, FamilyName(e), "");
        }

        _report.Triangles.Add(Short(key), FamilyName(e), 12);
    }

    private void AddGlazing(FamilyInstance fi, string key, Options options)
    {
        var geometry = fi.get_Geometry(options);
        var glass = new List<GlassFace>();
        var points = new List<Vector3>();
        string? glassMaterial = null;
        foreach (var face in Faces(geometry))
        {
            var mesh = face.Triangulate();
            var verts = Enumerable.Range(0, mesh.Vertices.Count).Select(i => RevitConvert.V(_source.Transform.OfPoint(mesh.Vertices[i]))).ToList();
            points.AddRange(verts);
            if (face is PlanarFace pf && IsGlass(face.MaterialElementId))
            {
                glassMaterial ??= MaterialName(face.MaterialElementId);
                glass.Add(new GlassFace(verts, RevitConvert.M(RevitConvert.M(face.Area)), RevitConvert.V(_source.Transform.OfVector(pf.FaceNormal))));
            }
        }

        if (points.Count == 0)
        {
            return;
        }

        var origin = fi.Location is LocationPoint lp ? RevitConvert.V(_source.Transform.OfPoint(lp.Point)) : points[0];
        var facing = fi.FacingOrientation is { } f && !f.IsZeroLength() ? RevitConvert.V(_source.Transform.OfVector(f)) : Vector3.UnitY;
        var fallback = PlaneFrame.FromNormal(origin, facing);
        var name = $"{Short(key)}_{fi.Id.Value}";
        var family = FamilyName(fi);
        var isDoor = key == "OST_Doors";

        if (glass.Count == 0 && isDoor)
        {
            var panel = WindowBuilder.OpaquePanel(name, points, fallback, Core.Materials.Br18.InteriorWall);
            panel.ForEach(s => AddOpaque(s, fi, key, family, ""));
            _report.Triangles.Add("Doors", family, panel.Count * 2);
            return;
        }

        if (glass.Count == 0 && key == "OST_CurtainWallPanels")
        {
            // Opaque panel (e.g. wall or solid infill).
            var panel = WindowBuilder.OpaquePanel(name, points, fallback, Br18.InteriorWall);
            panel.ForEach(s => AddOpaque(s, fi, key, family, ""));
            _report.Triangles.Add("CurtainWallPanels", family, panel.Count * 2);
            return;
        }

        var forced = key == "OST_Windows" && _panelsByFamily is not null ? FindForcedPanels(fi, geometry) : [];
        var window = WindowBuilder.Build(name, glass, points, fallback, forcedPanels: forced.Count == 0
            ? null : forced.Select(panel => panel.Face).ToList());
        if (forced.Count > 0)
        {
            var applied = window.ForcedPanelOfSurface.Values.ToHashSet();
            for (var i = 0; i < forced.Count; i++)
            {
                var rule = forced[i].Rule;
                if (applied.Contains(i))
                {
                    _panelUses[rule] = _panelUses.GetValueOrDefault(rule) + 1;
                }
                else
                {
                    _report.Add(IssueSeverity.Warning, IssueCode.GlazingPanelOverrideUnmatched,
                        $"No separate projected area for {rule.PanelLabel} in {rule.FamilyType}. Review the glazing correction.", fi.Id.Value);
                }
            }
        }
        foreach (var s in window.Surfaces)
        {
            if (s.MaterialId == Core.Materials.Br18.DefaultGlass)
            {
                // Glass LT is resolved once the window is assigned to a Space (DA_GlassOverride).
                if (!_glassSurfaces.TryGetValue(fi.Id.Value, out var list))
                {
                    _glassSurfaces[fi.Id.Value] = list = [];
                }

                list.Add(_surfaces.Count);
                _surfaces.Add(s);
                _sources.Add(new SurfaceSource(fi.UniqueId, fi.Id.Value, key, family, glassMaterial ?? "", Core.Materials.Br18.DefaultGlass, true)
                {
                    PanelGlassType = window.ForcedPanelOfSurface.TryGetValue(s.Name, out var panel) ? forced[panel].Rule.GlassTypeId : null,
                });
            }
            else
            {
                AddOpaque(s, fi, key, family, "");
            }
        }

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

        // Probe from the centre of the glass (or the element) along the glass normal; assigned to Spaces later.
        var main = glass.MaxBy(g => g.Area) ?? forced.Select(panel => panel.Face).MaxBy(face => face.Area);
        var centre = main is null
            ? points.Aggregate(Vector3.Zero, (sum, p) => sum + p) / points.Count
            : main.Outline.Aggregate(Vector3.Zero, (sum, p) => sum + p) / main.Outline.Count;
        _probes.Add(new GlazingProbe(fi, label, key, centre, main?.Normal ?? facing, window.GlassArea));
    }

    private List<(GlazingPanelOverride Rule, GlassFace Face)> FindForcedPanels(FamilyInstance window, GeometryElement? geometry)
    {
        if (_panelsByFamily is null || !_panelsByFamily.Contains(window.Symbol.UniqueId))
        {
            return [];
        }

        var rules = _panelsByFamily[window.Symbol.UniqueId].Where(rule => rule.MatchesWindow(window.UniqueId))
            .OrderBy(rule => rule.WindowId is null).ToList();
        if (rules.Count == 0)
        {
            return [];
        }

        var panels = LinkedWindowPanels.Read(_source, window, geometry);
        var found = new List<(GlazingPanelOverride, GlassFace)>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            _seenPanels.Add(rule);
            if (keys.Contains(rule.PanelKey))
            {
                continue;
            }

            if (panels.Match(rule.PanelKey) is not { } panel
                || (rule.GlassTypeId is { } glassTypeId && _overrides.FindGlassType(glassTypeId) is null))
            {
                ReportPanelMismatch(rule, window.Id.Value);
                continue;
            }

            keys.Add(rule.PanelKey);
            found.Add((rule, panel.Face));
        }

        return found;
    }

    private void ReportPanelMismatch(GlazingPanelOverride rule, long? id) =>
        _report.Add(IssueSeverity.Warning, IssueCode.GlazingPanelOverrideUnmatched,
            $"Review glazing override for {rule.FamilyType} · {rule.PanelLabel} · {rule.ScopeLabel}. The window, panel or glass type could not be matched uniquely.", id);

    public static IReadOnlyList<string> GenericModelTypes(AnalysisSource source) =>
        new FilteredElementCollector(source.Geometry).OfCategory(BuiltInCategory.OST_GenericModel)
            .WhereElementIsNotElementType()
            .Where(element => !element.ViewSpecific && IsCurrent(element, source.Phase))
            .Select(FamilyName)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private void CheckGenericModels()
    {
        foreach (var fi in new FilteredElementCollector(_source.Geometry).OfCategory(BuiltInCategory.OST_GenericModel).WhereElementIsNotElementType().OfType<FamilyInstance>())
        {
            var name = $"{fi.Symbol?.FamilyName} {fi.Name}";
            if (SimplifierRules.LooksLikeWindow(name) && !_report.GenericShadingSurfaces.ContainsKey(FamilyName(fi)))
            {
                _report.Add(IssueSeverity.Warning, IssueCode.GenericModelLooksLikeWindow, name.Trim(), fi.Id.Value);
            }
        }
    }

    // ---------------------------------------------------------------- helpers

    private void ResolveExteriorReflectance()
    {
        var exposure = new ExteriorExposure(_surfaces);
        for (var i = 0; i < _sources.Count; i++)
        {
            var source = _sources[i];
            if (source.IsGlass || source.SurfaceType == Br18.ExteriorWall)
            {
                continue;
            }

            var twoSided = source.Category is "OST_Windows" or "OST_Doors" or "OST_CurtainWallPanels";
            if (exposure.IsExterior(i, twoSided))
            {
                source = source with { SurfaceType = Br18.ExteriorWall };
                _sources[i] = source;
                _surfaces[i] = _surfaces[i] with { MaterialId = MaterialIds.Opaque(_overrides.Reflectance(source).Reflectance) };
            }
        }
    }

    /// <summary>Adds an opaque surface; its surface type (BR18 id) is replaced by the resolved reflectance.</summary>
    private void AddOpaque(Surface surface, Element e, string category, string familyType, string revitMaterial)
    {
        AddOpaque(surface, new SurfaceSource(e.UniqueId, e.Id.Value, category, familyType, revitMaterial, surface.MaterialId, false));
    }

    private void AddOpaque(Surface surface, SurfaceSource source)
    {
        var (reflectance, _) = _overrides.Reflectance(source);
        _surfaces.Add(surface with { MaterialId = MaterialIds.Opaque(reflectance) });
        _sources.Add(source);
    }

    private readonly Dictionary<long, string> _materialNames = [];

    private string MaterialName(ElementId id)
    {
        if (id == ElementId.InvalidElementId)
        {
            return "";
        }

        if (!_materialNames.TryGetValue(id.Value, out var name))
        {
            name = _source.Geometry.GetElement(id) is Material m ? m.Name : "";
            _materialNames[id.Value] = name;
        }

        return name;
    }

    private bool IsGlass(ElementId materialId)
    {
        if (materialId == ElementId.InvalidElementId)
        {
            return false;
        }

        if (!_isGlassMaterial.TryGetValue(materialId.Value, out var glass))
        {
            glass = _source.Geometry.GetElement(materialId) is Material m && SimplifierRules.IsGlass(m.MaterialClass, m.Name, m.Transparency);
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
    private IEnumerable<(List<Vector3> Points, Vector3 Normal)> Polygons(Face face) => Polygons(face, _source.Transform);

    private IEnumerable<(List<Vector3> Points, Vector3 Normal)> Polygons(Face face, Transform transform)
    {
        // Edge.Tessellate follows each edge's own direction, which is not always the loop direction; reading the
        // edges that way collapsed or misshaped ~20 % of the Vejlsøvej wall faces. CurveLoops are oriented head-to-tail.
        if (face is PlanarFace pf && pf.EdgeLoops.Size == 1 && pf.GetEdgesAsCurveLoops() is { Count: 1 } loops)
        {
            var pts = new List<Vector3>();
            foreach (var curve in loops[0])
            {
                var tess = curve.Tessellate();
                for (var i = 0; i < tess.Count - 1; i++)
                {
                    var p = RevitConvert.V(transform.OfPoint(tess[i]));
                    if (pts.Count == 0 || Vector3.DistanceSquared(pts[^1], p) > 1e-8f)
                    {
                        pts.Add(p);
                    }
                }
            }

            if (pts.Count >= 3 && Vector3.DistanceSquared(pts[0], pts[^1]) <= 1e-8f)
            {
                pts.RemoveAt(pts.Count - 1);
            }

            if (PolygonCheck.IsValid(pts))
            {
                yield return (pts, RevitConvert.V(transform.OfVector(pf.FaceNormal)));
                yield break;
            }

            _invalidOutlines++; // fall back to Revit's triangulation of the face
        }

        var mesh = face.Triangulate();
        for (var i = 0; i < mesh.NumTriangles; i++)
        {
            var t = mesh.get_Triangle(i);
            var a = RevitConvert.V(transform.OfPoint(t.get_Vertex(0)));
            var b = RevitConvert.V(transform.OfPoint(t.get_Vertex(1)));
            var c = RevitConvert.V(transform.OfPoint(t.get_Vertex(2)));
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

}
