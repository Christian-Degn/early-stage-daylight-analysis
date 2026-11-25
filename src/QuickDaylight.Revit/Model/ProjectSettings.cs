using System.Text.Json;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using QuickDaylight.Core.Jobs;

namespace QuickDaylight.Revit.Model;

/// <summary>Early Stage Daylight settings stored in the project (Extensible Storage on a DataStorage element), as JSON.</summary>
internal sealed record ProjectSettings
{
    private static readonly Guid SchemaGuid = new("9d2a7c41-6b3e-4f58-a1d0-3c7e5b8f2a64");
    private const string Field = "Json";

    /// <summary>UniqueIds of the plan views where tags (and later heatmaps) are placed.</summary>
    public List<string> PlanViews { get; init; } = [];

    public bool PlaceTags { get; init; } = true;

    public static ProjectSettings Load(Document doc)
    {
        var schema = Schema.Lookup(SchemaGuid);
        if (schema is null)
        {
            return new ProjectSettings();
        }

        foreach (var ds in new FilteredElementCollector(doc).OfClass(typeof(DataStorage)).Cast<DataStorage>())
        {
            var entity = ds.GetEntity(schema);
            if (entity.IsValid())
            {
                try
                {
                    return JsonSerializer.Deserialize<ProjectSettings>(entity.Get<string>(Field), Json.Options) ?? new ProjectSettings();
                }
                catch (JsonException)
                {
                    return new ProjectSettings();
                }
            }
        }

        return new ProjectSettings();
    }

    /// <summary>Saves the settings. Must run inside a transaction.</summary>
    public void Save(Document doc)
    {
        var schema = Schema.Lookup(SchemaGuid) ?? BuildSchema();
        var storage = new FilteredElementCollector(doc).OfClass(typeof(DataStorage)).Cast<DataStorage>()
            .FirstOrDefault(ds => ds.GetEntity(schema).IsValid())
            ?? DataStorage.Create(doc);
        var entity = new Entity(schema);
        entity.Set(Field, JsonSerializer.Serialize(this, Json.Options));
        storage.SetEntity(entity);
    }

    private static Schema BuildSchema()
    {
        var builder = new SchemaBuilder(SchemaGuid);
        builder.SetSchemaName("QuickDaylightSettings");
        builder.SetVendorId("INGENIOERNE");
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.AddSimpleField(Field, typeof(string));
        return builder.Finish();
    }
}
