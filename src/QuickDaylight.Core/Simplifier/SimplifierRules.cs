using System.Numerics;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Materials;

namespace QuickDaylight.Core.Simplifier;

/// <summary>How a category is turned into analysis geometry (brief section 5).</summary>
public enum SimplifyRule
{
    Exclude,

    /// <summary>Planar faces of the element's solids.</summary>
    Faces,

    /// <summary>Axis-aligned bounding box.</summary>
    Box,

    /// <summary>Glass pane(s) + frame (windows, doors, curtain panels).</summary>
    Glazing,
}

/// <summary>
/// The rule table per Revit category, keyed by <c>BuiltInCategory</c> name so it does not depend on the Revit language.
/// Unlisted categories are excluded. Overrides per family type come with the preview (phase 4).
/// </summary>
public sealed record SimplifierRules
{
    public Dictionary<string, SimplifyRule> Categories { get; init; } = new(StringComparer.Ordinal)
    {
        ["OST_Walls"] = SimplifyRule.Faces,
        ["OST_Floors"] = SimplifyRule.Faces,
        ["OST_Roofs"] = SimplifyRule.Faces,
        ["OST_Ceilings"] = SimplifyRule.Faces,
        ["OST_StructuralFraming"] = SimplifyRule.Box,
        ["OST_StructuralColumns"] = SimplifyRule.Box,
        ["OST_Columns"] = SimplifyRule.Box,
        ["OST_Windows"] = SimplifyRule.Glazing,
        ["OST_Doors"] = SimplifyRule.Glazing,
        ["OST_CurtainWallPanels"] = SimplifyRule.Glazing,
    };

    /// <summary>Objects whose largest dimension is below this are dropped (metres).</summary>
    public double SizeThreshold { get; init; } = 0.3;

    public static SimplifierRules Default { get; } = new();

    public SimplifyRule For(string builtInCategory) =>
        Categories.TryGetValue(builtInCategory, out var rule) ? rule : SimplifyRule.Exclude;

    public bool IsTooSmall(Vector3 min, Vector3 max)
    {
        var size = max - min;
        return Math.Max(size.X, Math.Max(size.Y, size.Z)) < SizeThreshold;
    }

    /// <summary>
    /// BR18 material for a face of an opaque element: slabs and roofs get floor (up) / ceiling (down) / exterior wall (edges);
    /// walls are interior or exterior; everything else interior wall.
    /// </summary>
    public static string MaterialFor(string builtInCategory, Vector3 normal, bool exteriorWall = false)
    {
        var nz = normal.LengthSquared() > 0 ? Vector3.Normalize(normal).Z : 0;
        return builtInCategory switch
        {
            "OST_Floors" or "OST_Roofs" => nz > 0.5f ? Br18.Floor : nz < -0.5f ? Br18.Ceiling : Br18.ExteriorWall,
            "OST_Ceilings" => Br18.Ceiling,
            "OST_Walls" => exteriorWall ? Br18.ExteriorWall : Br18.InteriorWall,
            _ => Br18.InteriorWall,
        };
    }

    /// <summary>The six faces of an axis-aligned box, normals pointing outwards.</summary>
    public static List<Surface> Box(string name, string material, Vector3 a, Vector3 b)
    {
        Vector3 P(float x, float y, float z) => new(x, y, z);
        float x0 = a.X, y0 = a.Y, z0 = a.Z, x1 = b.X, y1 = b.Y, z1 = b.Z;
        return
        [
            new($"{name}_bottom", material, [P(x0, y0, z0), P(x0, y1, z0), P(x1, y1, z0), P(x1, y0, z0)]),
            new($"{name}_top", material, [P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y1, z1)]),
            new($"{name}_south", material, [P(x0, y0, z0), P(x1, y0, z0), P(x1, y0, z1), P(x0, y0, z1)]),
            new($"{name}_north", material, [P(x0, y1, z0), P(x0, y1, z1), P(x1, y1, z1), P(x1, y1, z0)]),
            new($"{name}_west", material, [P(x0, y0, z0), P(x0, y0, z1), P(x0, y1, z1), P(x0, y1, z0)]),
            new($"{name}_east", material, [P(x1, y0, z0), P(x1, y1, z0), P(x1, y1, z1), P(x1, y0, z1)]),
        ];
    }

    /// <summary>Glass detection on a Revit material: class "Glass", a name containing "glas", or ≥ 50 % transparency.</summary>
    public static bool IsGlass(string? materialClass, string? materialName, int transparency) =>
        string.Equals(materialClass, "Glass", StringComparison.OrdinalIgnoreCase)
        || (materialName?.Contains("glas", StringComparison.OrdinalIgnoreCase) ?? false)
        || transparency >= 50;

    private static readonly string[] GlazedBalconyTerms = ["dør", "door", "dörr", "dorr", "doer", "tür", "glazing", "glas"];

    /// <summary>Generic models named like an opaque balcony are included by default.</summary>
    public static bool IsBalcony(string name) =>
        (name.Contains("altan", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("balcon", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("balkon", StringComparison.OrdinalIgnoreCase)) &&
        !LooksLikeWindow(name) &&
        !GlazedBalconyTerms.Any(token => name.Contains(token, StringComparison.OrdinalIgnoreCase));

    /// <summary>A generic model whose family or type name suggests a window (reported, not used).</summary>
    public static bool LooksLikeWindow(string name) =>
        name.Contains("vindue", StringComparison.OrdinalIgnoreCase)
        || name.Contains("window", StringComparison.OrdinalIgnoreCase)
        || name.Contains("ovenlys", StringComparison.OrdinalIgnoreCase)
        || name.Contains("skylight", StringComparison.OrdinalIgnoreCase)
        || name.Contains("glasparti", StringComparison.OrdinalIgnoreCase);
}
