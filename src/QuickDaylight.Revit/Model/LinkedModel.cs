using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Spaces;
using QuickDaylight.Revit.Ui;

namespace QuickDaylight.Revit.Model;

/// <summary>A room read from the linked model, converted to host coordinates (metres).</summary>
internal sealed record LinkedRoom(
    Room Room,
    RoomInfo Info,
    Polygon2? Floor,
    double FloorZ,
    double Height,
    IReadOnlyCollection<string> SeparationLineIds,
    bool Placed,
    bool Enclosed);

/// <summary>The linked ARK model: its instance, document, transform and final phase.</summary>
internal sealed class LinkedModel
{
    private static readonly Dictionary<string, string> RememberedLink = new(StringComparer.OrdinalIgnoreCase);

    private LinkedModel(RevitLinkInstance instance, Document linkDoc)
    {
        Instance = instance;
        Document = linkDoc;
        Transform = instance.GetTotalTransform();
        Phase = linkDoc.Phases.Size > 0 ? linkDoc.Phases.get_Item(linkDoc.Phases.Size - 1) : null;
    }

    public RevitLinkInstance Instance { get; }

    public Document Document { get; }

    public Transform Transform { get; }

    public Phase? Phase { get; }

    public string Name => Document.Title;

    public static bool HasRooms(Document host) => new FilteredElementCollector(host)
        .OfClass(typeof(RevitLinkInstance))
        .Cast<RevitLinkInstance>()
        .Any(link => link.GetLinkDocument() is { } doc && CountRooms(doc) > 0);

    private static int CountRooms(Document doc) => new FilteredElementCollector(doc)
        .OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().GetElementCount();

    /// <summary>
    /// Picks the linked model with rooms: the only one, the one used last in this session, or asks the user.
    /// Returns null (after telling the user) if there is none or the user cancels.
    /// </summary>
    /// <param name="requireRooms">Only links with rooms (Create/Sync Spaces). Otherwise any loaded link, rooms first.</param>
    public static LinkedModel? Select(UIApplication uiapp, Document doc, bool requireRooms = true, bool askAgain = false)
    {
        var links = new FilteredElementCollector(doc)
            .OfClass(typeof(RevitLinkInstance))
            .Cast<RevitLinkInstance>()
            .Select(l => (Link: l, Doc: l.GetLinkDocument()))
            .Where(x => x.Doc is not null)
            .Select(x => (x.Link, Doc: x.Doc!, Rooms: CountRooms(x.Doc)))
            .Where(x => !requireRooms || x.Rooms > 0)
            .OrderByDescending(x => x.Rooms)
            .ToList();

        if (links.Count == 0)
        {
            TaskDialog.Show("Early Stage Daylight", requireRooms
                ? "No loaded linked model with rooms was found. Link the ARK model (shared coordinates) and make sure it is loaded."
                : "No loaded linked model was found. Link the ARK model (shared coordinates) and make sure it is loaded.");
            return null;
        }

        var key = doc.PathName.Length > 0 ? doc.PathName : doc.Title;
        if (links.Count == 1)
        {
            return new LinkedModel(links[0].Link, links[0].Doc);
        }

        if (!askAgain && RememberedLink.TryGetValue(key, out var uid) && links.FirstOrDefault(l => l.Link.UniqueId == uid) is { Link: not null } remembered)
        {
            return new LinkedModel(remembered.Link, remembered.Doc);
        }

        var index = PickWindow.Pick(uiapp, "Linked model", requireRooms ? "Which linked model holds the rooms?" : "Which linked model holds the building (walls, slabs, windows)?", links.Select(l => $"{l.Link.Name}  ({l.Rooms} rooms)").ToList());
        if (index < 0)
        {
            return null;
        }

        RememberedLink[key] = links[index].Link.UniqueId;
        return new LinkedModel(links[index].Link, links[index].Doc);
    }

    /// <summary>
    /// True north of the linked model in host coordinates: the link's own true north (counter-clockwise from its
    /// project north) plus the rotation of the link instance. Degrees, counter-clockwise from host +Y.
    /// </summary>
    public double NorthAngleDegrees()
    {
        var linkNorth = Extractor.NorthAngle(Document);
        var rotation = Math.Atan2(Transform.BasisX.Y, Transform.BasisX.X) * 180 / Math.PI;
        return Extractor.Normalize(linkNorth + rotation);
    }

    /// <summary>The "Room Bounding" setting of the link type.</summary>
    public bool IsRoomBounding(Document host) =>
        host.GetElement(Instance.GetTypeId())?.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING)?.AsInteger() == 1;

    /// <summary>Turns on "Room Bounding" on the link type. Must run inside a transaction.</summary>
    public bool SetRoomBounding(Document host)
    {
        var p = host.GetElement(Instance.GetTypeId())?.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);
        return p is { IsReadOnly: false } && p.Set(1);
    }

    /// <summary>Elevation of a link level in host coordinates (metres).</summary>
    public double HostElevation(Level level) => RevitConvert.M(Transform.OfPoint(new XYZ(0, 0, level.ProjectElevation)).Z);

    /// <summary>Reads all rooms with outline, height and room separation lines on their boundary.</summary>
    public List<LinkedRoom> ReadRooms()
    {
        var options = new SpatialElementBoundaryOptions { SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish };
        var result = new List<LinkedRoom>();
        foreach (var room in new FilteredElementCollector(Document).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().Cast<Room>())
        {
            var placed = room.Location is LocationPoint;
            var enclosed = placed && room.Area > 0;
            var levelZ = room.Level is { } level ? HostElevation(level) : 0;
            var floorZ = levelZ + RevitConvert.M(room.BaseOffset);
            var location = room.Location is LocationPoint lp ? RevitConvert.P2(Transform.OfPoint(lp.Point)) : default;

            Polygon2? floor = null;
            var separations = new HashSet<string>(StringComparer.Ordinal);
            if (enclosed)
            {
                var loops = room.GetBoundarySegments(options) ?? [];
                var polygons = new List<Polygon2>();
                foreach (var loop in loops)
                {
                    var pts = new List<Point2>();
                    foreach (var seg in loop)
                    {
                        var tess = seg.GetCurve().Tessellate();
                        for (var i = 0; i < tess.Count - 1; i++)
                        {
                            pts.Add(RevitConvert.P2(Transform.OfPoint(tess[i])));
                        }

                        if (Document.GetElement(seg.ElementId) is { Category: { BuiltInCategory: BuiltInCategory.OST_RoomSeparationLines } } line)
                        {
                            separations.Add(line.UniqueId);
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

            var info = new RoomInfo(
                room.UniqueId,
                room.Number ?? "",
                room.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "",
                levelZ,
                location,
                RevitConvert.M(RevitConvert.M(room.Area)),
                floor);

            result.Add(new LinkedRoom(room, info, floor, floorZ, RevitConvert.M(room.UnboundedHeight), separations, placed, enclosed));
        }

        return result;
    }

}
