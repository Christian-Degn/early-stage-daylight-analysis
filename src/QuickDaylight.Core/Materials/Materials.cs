using System.Text.Json.Serialization;

namespace QuickDaylight.Core.Materials;

/// <summary>A material in the analysis model.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(OpaqueMaterial), "plastic")]
[JsonDerivedType(typeof(GlassMaterial), "glass")]
public abstract record MaterialDefinition(string Id);

/// <summary>Grey Radiance <c>plastic</c>, specularity 0, roughness 0.</summary>
public sealed record OpaqueMaterial(string Id, double Reflectance) : MaterialDefinition(Id);

/// <summary>Radiance <c>glass</c> defined by its visible light transmittance (LT) at normal incidence.</summary>
public sealed record GlassMaterial(string Id, double Lt) : MaterialDefinition(Id)
{
    /// <summary>Radiance <c>glass</c> transmissivity for this LT.</summary>
    public double Transmissivity => Glass.LtToTransmissivity(Lt);
}

/// <summary>A named glass type (brief section 3.4).</summary>
public sealed record GlassType(string Name, double G, double Lt);

public static class Glass
{
    /// <summary>Glass types in the brief. The first one (Klar) is the default.</summary>
    public static IReadOnlyList<GlassType> Types { get; } =
    [
        new("Klar", 0.53, 0.73),
        new("SKN176", 0.35, 0.61),
        new("CL-EX61/29", 0.27, 0.54),
        new("SKN176 (LYD)", 0.34, 0.57),
        new("CL-EX61/29 (LYD)", 0.26, 0.49),
    ];

    public static GlassType Default => Types[0];

    /// <summary>A glass type by name (case-insensitive), or null.</summary>
    public static GlassType? Find(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Types.FirstOrDefault(t => string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Converts visible transmittance at normal incidence to Radiance <c>glass</c> transmissivity
    /// (accounts for the two Fresnel interfaces of a refractive index 1.52 pane).
    /// </summary>
    public static double LtToTransmissivity(double lt)
    {
        if (lt is <= 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(lt), lt, "LT must be in (0, 1].");
        }

        return (Math.Sqrt(0.8402528435 + 0.0072522239 * lt * lt) - 0.9166530661) / 0.0036261119 / lt;
    }
}

/// <summary>BR18 default reflectances (brief section 3.4).</summary>
public static class Br18
{
    public const string Ceiling = "ceiling";
    public const string InteriorWall = "interior_wall";
    public const string Floor = "floor";
    public const string WindowFrame = "window_frame";
    public const string ExteriorWall = "exterior_wall";
    public const string Terrain = "terrain";
    public const string SurroundingBuilding = "surrounding_building";
    public const string DefaultGlass = "glass";

    /// <summary>BR18 default reflectance of a surface type (material id); 0.5 for unknown ids.</summary>
    public static double DefaultReflectance(string surfaceType) =>
        DefaultMaterials.OfType<OpaqueMaterial>().FirstOrDefault(m => m.Id == surfaceType)?.Reflectance ?? 0.5;

    public static IReadOnlyList<MaterialDefinition> DefaultMaterials { get; } =
    [
        new OpaqueMaterial(Ceiling, 0.70),
        new OpaqueMaterial(InteriorWall, 0.50),
        new OpaqueMaterial(Floor, 0.20),
        new OpaqueMaterial(WindowFrame, 0.70),
        new OpaqueMaterial(ExteriorWall, 0.20),
        new OpaqueMaterial(Terrain, 0.10),
        new OpaqueMaterial(SurroundingBuilding, 0.20),
        new GlassMaterial(DefaultGlass, Glass.Default.Lt),
    ];

    /// <summary>
    /// Reflectance of the sky's ground hemisphere (the implicit ground plane below the horizon) when no terrain
    /// is modelled. 0.20 matches Honeybee's default sky matrix, which the verified calculations use with no
    /// terrain defined. Explicitly modelled terrain uses <see cref="Terrain"/> (0.10).
    /// </summary>
    public const double GroundReflectance = 0.20;
}
