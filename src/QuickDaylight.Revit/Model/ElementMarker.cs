using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace QuickDaylight.Revit.Model;

/// <summary>
/// Marks elements created by the add-in (heatmap regions, legends) with Extensible Storage, so a new run removes
/// only its own elements and never the user's.
/// </summary>
internal static class ElementMarker
{
    private static readonly Guid SchemaGuid = new("4b8e1f2a-7c3d-4e59-9a06-d2f71c8b3e15");

    public const string Heatmap = "heatmap";
    public const string Legend = "legend";

    public static void Mark(Element e, string kind, string spaceUid = "")
    {
        var schema = Schema();
        var entity = new Entity(schema);
        entity.Set("Kind", kind);
        entity.Set("SpaceUid", spaceUid);
        e.SetEntity(entity);
    }

    /// <summary>(Kind, SpaceUid) or null if the element is not ours.</summary>
    public static (string Kind, string SpaceUid)? Read(Element e)
    {
        var schema = Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(SchemaGuid);
        if (schema is null)
        {
            return null;
        }

        var entity = e.GetEntity(schema);
        return entity.IsValid() ? (entity.Get<string>("Kind"), entity.Get<string>("SpaceUid")) : null;
    }

    /// <summary>Our elements of the given kind in a view.</summary>
    public static List<(Element Element, string SpaceUid)> InView(Document doc, View view, string kind) =>
        new FilteredElementCollector(doc, view.Id)
            .WhereElementIsNotElementType()
            .WherePasses(new LogicalOrFilter(
                new ElementClassFilter(typeof(FilledRegion)),
                new ElementClassFilter(typeof(TextNote))))
            .Select(e => (Element: e, Marker: Read(e)))
            .Where(x => x.Marker?.Kind == kind)
            .Select(x => (x.Element, x.Marker!.Value.SpaceUid))
            .ToList();

    private static Schema Schema() =>
        Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(SchemaGuid) ?? Build();

    private static Schema Build()
    {
        var builder = new SchemaBuilder(SchemaGuid);
        builder.SetSchemaName("QuickDaylightElement");
        builder.SetVendorId("INGENIOERNE");
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.AddSimpleField("Kind", typeof(string));
        builder.AddSimpleField("SpaceUid", typeof(string));
        return builder.Finish();
    }
}
