using System.Globalization;
using System.Numerics;
using QuickDaylight.Core.Simplifier;

namespace QuickDaylight.Core.Materials;

/// <summary>The layer a material value came from (brief section 3.4: global default → category → material → family type → element).</summary>
public enum OverrideLayer
{
    Default,
    SurfaceType,
    RevitMaterial,
    FamilyType,
    Element,
    Space,
    Panel,
}

/// <summary>Where a surface of the analysis model came from, for click-to-edit and override lookup.</summary>
/// <param name="SurfaceType">BR18 surface type (material id such as <c>ceiling</c>, <c>interior_wall</c>, <c>glass</c>).</param>
public sealed record SurfaceSource(
    string ElementUid,
    long ElementId,
    string Category,
    string FamilyType,
    string RevitMaterial,
    string SurfaceType,
    bool IsGlass)
{
    public string? ContextLinkId { get; init; }
    public string? PanelGlassType { get; init; }
}

/// <summary>
/// User overrides stored in the project: reflectance per surface type / Revit material / family type / element,
/// glass LT per family type / element, simplification per family type, and the north angle.
/// </summary>
public sealed record OverrideSet
{
    public Dictionary<string, double> SurfaceType { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, double> RevitMaterial { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, double> FamilyType { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, double> Element { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, double> GlassFamilyType { get; init; } = new(StringComparer.Ordinal);
    public List<GlazingPanelOverride> GlazingPanels { get; init; } = [];
    public List<ProjectGlassType> GlassTypes { get; init; } = [];
    public Dictionary<string, string> GlassTypeByFamily { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> GlassTypeByElement { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, double> GlassElement { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, SimplifyRule> SimplifyFamilyType { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Angle from project north to true north (degrees, counter-clockwise), replacing the linked model's.</summary>
    public double? NorthAngleDegrees { get; init; }

    public int Count =>
        SurfaceType.Count + RevitMaterial.Count + FamilyType.Count + Element.Count + GlassFamilyType.Count + GlassElement.Count + GlassTypes.Count + GlazingPanels.Count + GlassTypeByFamily.Count + GlassTypeByElement.Count + SimplifyFamilyType.Count +
        (NorthAngleDegrees is null ? 0 : 1);

    /// <summary>Reflectance of an opaque surface: element → family type → Revit material → surface type → BR18 default.</summary>
    public (double Reflectance, OverrideLayer Layer) Reflectance(SurfaceSource s)
    {
        if (Element.TryGetValue(s.ElementUid, out var v))
        {
            return (v, OverrideLayer.Element);
        }

        if (s.FamilyType.Length > 0 && FamilyType.TryGetValue(s.FamilyType, out v))
        {
            return (v, OverrideLayer.FamilyType);
        }

        if (s.RevitMaterial.Length > 0 && RevitMaterial.TryGetValue(s.RevitMaterial, out v))
        {
            return (v, OverrideLayer.RevitMaterial);
        }

        if (SurfaceType.TryGetValue(s.SurfaceType, out v))
        {
            return (v, OverrideLayer.SurfaceType);
        }

        return (Br18.DefaultReflectance(s.SurfaceType), OverrideLayer.Default);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ProjectGlassType> GlassCatalog => GlassTypes.Count == 0 ? ProjectGlassType.Defaults : GlassTypes;

    /// <summary>Looks up the stable key. The built-in keys also recognise existing Space assignments.</summary>
    public ProjectGlassType? FindGlassType(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : GlassCatalog.FirstOrDefault(type =>
            string.Equals(type.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));

    public (double Lt, OverrideLayer Layer) GlassLt(SurfaceSource s, string? spaceGlassType)
    {
        var resolved = ResolveGlass(s, spaceGlassType);
        return (resolved.Lt, resolved.Layer);
    }

    /// <summary>Element → family type → Space or Room → project default. Existing numeric overrides remain valid.</summary>
    public GlassAssignment ResolveGlass(SurfaceSource s, string? spaceGlassType)
    {
        static GlassAssignment Named(ProjectGlassType t, OverrideLayer layer) => new(t.Lt, layer, t.Id, t.Name);

        if (FindGlassType(s.PanelGlassType) is { } panel)
        {
            return Named(panel, OverrideLayer.Panel);
        }

        if (GlassTypeByElement.TryGetValue(s.ElementUid, out var elementType) && FindGlassType(elementType) is { } element)
        {
            return Named(element, OverrideLayer.Element);
        }

        if (GlassElement.TryGetValue(s.ElementUid, out var value))
        {
            return new(value, OverrideLayer.Element, null, "Custom LT (existing)");
        }

        if (s.FamilyType.Length > 0 && GlassTypeByFamily.TryGetValue(s.FamilyType, out var familyType) &&
            FindGlassType(familyType) is { } family)
        {
            return Named(family, OverrideLayer.FamilyType);
        }

        if (s.FamilyType.Length > 0 && GlassFamilyType.TryGetValue(s.FamilyType, out value))
        {
            return new(value, OverrideLayer.FamilyType, null, "Custom LT (existing)");
        }

        return FindGlassType(spaceGlassType) is { } zone
            ? Named(zone, OverrideLayer.Space)
            : Named(FindGlassType(Glass.Default.Name) ?? ProjectGlassType.Defaults[0], OverrideLayer.Default);
    }

    public GlazingPanelUse PanelUse(GlazingPanelOverride rule, int windows) =>
        RefreshPanelUse(new GlazingPanelUse(rule.FamilyType, rule.PanelLabel, rule.ScopeLabel, rule.GlassTypeId, "", null, windows));

    public GlazingPanelUse RefreshPanelUse(GlazingPanelUse use)
    {
        if (use.GlassTypeId is null)
        {
            return use with { GlassType = GlazingPanelOverride.FollowWindowLabel, Lt = null };
        }

        var glass = FindGlassType(use.GlassTypeId);
        return use with { GlassType = glass?.Name ?? "Missing glass type", Lt = glass?.Lt };
    }

    public List<GlassUse> GlassSchedule(IReadOnlyList<SurfaceSource> surfaces, IReadOnlyList<string?> spaceIds,
        IReadOnlyDictionary<string, string?> spaceGlass)
    {
        return surfaces.Select((surface, index) => (surface, index))
            .Where(item => item.surface.IsGlass)
            .Select(item =>
            {
                var glass = ResolveGlass(item.surface, spaceIds[item.index] is { } id ? spaceGlass.GetValueOrDefault(id) : null);
                return (item.surface.ElementUid, glass.Name, Lt: Math.Round(Math.Clamp(glass.Lt, 0.01, 1) * 1000) / 1000);
            })
            .Distinct()
            .GroupBy(item => (item.Name, item.Lt))
            .Select(group => new GlassUse(group.Key.Name, group.Key.Lt, group.Count()))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Lt)
            .ToList();
    }

    /// <summary>The simplification rule for an element: the family type override, else the category rule.</summary>
    public SimplifyRule Rule(SimplifierRules rules, string category, string familyType) =>
        familyType.Length > 0 && SimplifyFamilyType.TryGetValue(familyType, out var rule) ? rule : rules.For(category);
}

/// <summary>Material ids for resolved values, so surfaces with the same value share one Radiance material.</summary>
public static class MaterialIds
{
    public static string Opaque(double reflectance) => "r" + Math.Round(Math.Clamp(reflectance, 0, 1) * 1000).ToString("000", CultureInfo.InvariantCulture);

    public static string GlassLt(double lt) => "g" + Math.Round(Math.Clamp(lt, 0.01, 1) * 1000).ToString("000", CultureInfo.InvariantCulture);

    /// <summary>The material definition for an id made by <see cref="Opaque"/> or <see cref="GlassLt"/>; null for other ids.</summary>
    public static MaterialDefinition? Definition(string id)
    {
        if (id.Length >= 2 && int.TryParse(id.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var milli))
        {
            return id[0] switch
            {
                'r' => new OpaqueMaterial(id, milli / 1000.0),
                'g' => new GlassMaterial(id, milli / 1000.0),
                _ => null,
            };
        }

        return null;
    }
}

/// <summary>Ear-clipping triangulation of a planar polygon in 3D (for the preview).</summary>
public static class Triangulator
{
    /// <returns>Index triples into <paramref name="polygon"/>.</returns>
    public static List<int> Triangulate(IReadOnlyList<Vector3> polygon)
    {
        var n = polygon.Count;
        var result = new List<int>();
        if (n < 3)
        {
            return result;
        }

        if (n == 3)
        {
            return [0, 1, 2];
        }

        // Project onto the plane most perpendicular to the normal (Newell's method).
        var normal = Vector3.Zero;
        for (var i = 0; i < n; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % n];
            normal += new Vector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
        }

        var ax = Math.Abs(normal.X);
        var ay = Math.Abs(normal.Y);
        var az = Math.Abs(normal.Z);
        Func<Vector3, (double X, double Y)> project = az >= ax && az >= ay ? v => (v.X, v.Y) : ax >= ay ? v => (v.Y, v.Z) : v => (v.Z, v.X);
        var pts = polygon.Select(project).ToList();

        var indices = Enumerable.Range(0, n).ToList();
        if (SignedArea(pts, indices) < 0)
        {
            indices.Reverse();
        }

        var guard = 0;
        while (indices.Count > 3 && guard++ < n * n)
        {
            var clipped = false;
            for (var i = 0; i < indices.Count; i++)
            {
                var prev = indices[(i - 1 + indices.Count) % indices.Count];
                var cur = indices[i];
                var next = indices[(i + 1) % indices.Count];
                if (Cross(pts[prev], pts[cur], pts[next]) <= 1e-12)
                {
                    continue; // reflex or degenerate
                }

                var inside = false;
                foreach (var k in indices)
                {
                    if (k != prev && k != cur && k != next && InTriangle(pts[k], pts[prev], pts[cur], pts[next]))
                    {
                        inside = true;
                        break;
                    }
                }

                if (inside)
                {
                    continue;
                }

                result.AddRange([prev, cur, next]);
                indices.RemoveAt(i);
                clipped = true;
                break;
            }

            if (!clipped)
            {
                break; // self-intersecting input: fan the rest
            }
        }

        for (var i = 1; i + 1 < indices.Count; i++)
        {
            result.AddRange([indices[0], indices[i], indices[i + 1]]);
        }

        return result;
    }

    private static double SignedArea(List<(double X, double Y)> p, List<int> idx)
    {
        double a = 0;
        for (var i = 0; i < idx.Count; i++)
        {
            var u = p[idx[i]];
            var v = p[idx[(i + 1) % idx.Count]];
            a += (u.X * v.Y) - (v.X * u.Y);
        }

        return a / 2;
    }

    private static double Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) =>
        ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));

    private static bool InTriangle((double X, double Y) p, (double X, double Y) a, (double X, double Y) b, (double X, double Y) c) =>
        Cross(a, b, p) >= -1e-12 && Cross(b, c, p) >= -1e-12 && Cross(c, a, p) >= -1e-12;
}
