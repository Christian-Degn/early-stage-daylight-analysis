using System.Text.Json;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Revit.Model;

/// <summary>Early Stage Daylight settings stored in the project (Extensible Storage on a DataStorage element), as JSON.</summary>
internal sealed record ProjectSettings
{
    private static readonly Guid SchemaGuid = new("9d2a7c41-6b3e-4f58-a1d0-3c7e5b8f2a64");
    private const string Field = "Json";

    /// <summary>UniqueIds of the plan views where tags (and later heatmaps) are placed.</summary>
    public List<string> PlanViews { get; init; } = [];

    public bool PlaceTags { get; init; } = true;

    /// <summary>Heatmap shown with Revit's analysis display (fast; not saved in the file, redrawn from stored results).</summary>
    public bool AvfHeatmap { get; init; } = true;

    /// <summary>Heatmap as filled regions (saved, for sheets; slower).</summary>
    public bool FilledRegionHeatmap { get; init; }

    /// <summary>Create/update copies of the plan views coloured by DA_Category.</summary>
    public bool CategoryViews { get; init; }

    /// <summary>Material, glass, simplification and north overrides (preview, phase 4).</summary>
    public OverrideSet Overrides { get; init; } = new();

    /// <summary>Run folder of the latest run written to this project (holds results.json and report.txt).</summary>
    public string? LastRunFolder { get; init; }

    /// <summary>Each Space's result before the latest run that wrote it (for "change since last run").</summary>
    public Dictionary<string, PreviousResult> Previous { get; init; } = [];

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

/// <summary>A Space's category and sDA as they were before a run overwrote them.</summary>
internal sealed record PreviousResult(string? Category, int? Sda)
{
    public static PreviousResult Read(Element space)
    {
        var category = SpaceParameters.GetText(space, ParameterSchema.Category);
        var p = space.get_Parameter(ParameterSchema.Sda.Guid);
        return new PreviousResult(string.IsNullOrEmpty(category) ? null : category, p is { HasValue: true } ? p.AsInteger() : null);
    }
}
