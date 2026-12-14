using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Weather;

namespace QuickDaylight.Core.Jobs;

/// <summary>
/// An analysis job as sent to the worker. Coordinates are metres, Z up, +Y = project north.
/// Either give <see cref="Surfaces"/> and <see cref="Spaces"/>, or a <see cref="Shoebox"/> to generate them.
/// </summary>
public sealed record JobDefinition
{
    public List<GlassUse> GlassSchedule { get; init; } = [];
    public List<GlazingPanelUse> GlazingPanelOverrides { get; init; } = [];

    public string Name { get; init; } = "job";

    /// <summary>EPW path. Null or empty: the bundled DRY 2001–2010 file.</summary>
    public string? WeatherFile { get; init; }

    /// <summary>Angle from project north (+Y) to true north, degrees, counter-clockwise positive (seen from above).</summary>
    public double NorthAngleDegrees { get; init; }

    public RayEngineMode EngineMode { get; init; } = RayEngineMode.Auto;

    /// <summary>Allow daylight transmission through glazing between enclosed rooms.</summary>
    public bool IncludeBorrowedDaylight { get; init; }

    public string Preset { get; init; } = Jobs.Preset.Live.Name;

    /// <summary>Overrides the preset's Radiance parameters (e.g. "-ab 3 -ad 2048 -lw 5e-4").</summary>
    public string? RadianceParameters { get; init; }

    /// <summary>Overrides the preset's grid spacing (metres).</summary>
    public double? GridSpacing { get; init; }

    public double EdgeOffset { get; init; } = SensorGrid.DefaultEdgeOffset;

    public double IlluminanceThreshold { get; init; } = DaylightMetrics.DefaultIlluminanceThreshold;

    public HourRankingKey HourRankingKey { get; init; } = HourRankingKey.GlobalHorizontalIlluminance;

    /// <summary>Reflectance of the ground hemisphere of the sky (natural surroundings).</summary>
    public double GroundReflectance { get; init; } = Br18.GroundReflectance;

    public CategoryThresholds Categories { get; init; } = CategoryThresholds.Default;

    /// <summary>Materials referenced by surfaces. Missing BR18 defaults are added automatically.</summary>
    public List<MaterialDefinition> Materials { get; init; } = [];

    public List<SurfaceDefinition> Surfaces { get; init; } = [];

    public List<SpaceDefinition> Spaces { get; init; } = [];

    public ShoeboxDefinition? Shoebox { get; init; }

    /// <summary>Resolves the shoebox (if any) and default materials into explicit surfaces, spaces and materials.</summary>
    public JobDefinition Resolve()
    {
        var job = this;
        if (Shoebox is not null)
        {
            var (surfaces, space, materials) = ShoeboxBuilder.Build(Shoebox);
            job = job with
            {
                Surfaces = [.. Surfaces, .. surfaces],
                Spaces = [.. Spaces, space],
                Materials = [.. Materials, .. materials.Where(m => Materials.All(x => x.Id != m.Id))],
                Shoebox = null,
            };
        }

        var mats = job.Materials.ToList();
        foreach (var d in Br18.DefaultMaterials)
        {
            if (mats.All(m => m.Id != d.Id))
            {
                mats.Add(d);
            }
        }

        // Override values are encoded in the material id (r350 = reflectance 0.35, g610 = glass LT 0.61).
        foreach (var id in job.Surfaces.Select(s => s.Material).Distinct())
        {
            if (mats.All(m => m.Id != id) && MaterialIds.Definition(id) is { } def)
            {
                mats.Add(def);
            }
        }

        return job with { Materials = mats };
    }

    public Preset ResolvePreset()
    {
        var p = Jobs.Preset.Get(Preset);
        return p with
        {
            GridSpacing = GridSpacing ?? p.GridSpacing,
            RadianceParameters = RadianceParameters ?? p.RadianceParameters,
        };
    }

    public static JobDefinition Load(string path) =>
        JsonSerializer.Deserialize<JobDefinition>(File.ReadAllText(path), Json.Options)
        ?? throw new InvalidDataException($"Empty job file: {path}");
}

public sealed record SurfaceDefinition(string Name, string Material, double[][] Vertices)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsInteriorGlazing { get; init; }

    public string AnalysisMaterial(bool includeBorrowedDaylight) =>
        IsInteriorGlazing && !includeBorrowedDaylight ? Br18.InteriorWall : Material;

    public Surface ToSurface() =>
        new(Name, Material, Vertices.Select(v => new Vector3((float)v[0], (float)v[1], (float)v[2])).ToList());

    public static SurfaceDefinition From(Surface s) =>
        new(s.Name, s.MaterialId, s.Vertices.Select(v => new double[] { v.X, v.Y, v.Z }).ToArray());
}

/// <summary>An analysis zone: floor outline in plan plus floor level.</summary>
/// <param name="Group">Merge group: spaces with the same group are evaluated as one zone (sDA over all their points).</param>
public sealed record SpaceDefinition(string Id, string Name, double[][] Floor, double FloorZ, SpaceUsage Usage = SpaceUsage.Bolig, string? Group = null)
{
    public Polygon2 FloorPolygon() => new(Floor.Select(p => new Point2(p[0], p[1])).ToList());
}

/// <summary>Shared JSON settings: camelCase, enums as strings, indented.</summary>
public static class Json
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}
