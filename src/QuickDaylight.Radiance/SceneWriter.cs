using System.Globalization;
using System.Text;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Materials;

namespace QuickDaylight.Radiance;

/// <summary>Writes the analysis model as Radiance scene files.</summary>
public static class SceneWriter
{
    public const string MaterialsFile = "materials.rad";
    public const string GeometryFile = "geometry.rad";
    public const string SkyFile = "sky.rad";

    /// <summary>Modifier of the sky glow used for daylight coefficients (rcontrib -m).</summary>
    public const string SkyModifier = "sky_glow";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Writes materials, geometry and the daylight-coefficient sky into <paramref name="folder"/>.</summary>
    public static void Write(string folder, IEnumerable<MaterialDefinition> materials, IEnumerable<Surface> surfaces)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, MaterialsFile), Materials(materials));
        File.WriteAllText(Path.Combine(folder, GeometryFile), Geometry(surfaces));
        File.WriteAllText(Path.Combine(folder, SkyFile), Sky());
    }

    public static string Materials(IEnumerable<MaterialDefinition> materials)
    {
        var sb = new StringBuilder();
        foreach (var m in materials)
        {
            switch (m)
            {
                case OpaqueMaterial o:
                    sb.AppendLine(Inv, $"# reflectance {o.Reflectance:0.###}");
                    sb.AppendLine(Inv, $"void plastic {Id(o.Id)}\n0\n0\n5 {o.Reflectance:0.####} {o.Reflectance:0.####} {o.Reflectance:0.####} 0 0\n");
                    break;
                case GlassMaterial g:
                    var tn = g.Transmissivity;
                    sb.AppendLine(Inv, $"# LT {g.Lt:0.###}");
                    sb.AppendLine(Inv, $"void glass {Id(g.Id)}\n0\n0\n3 {tn:0.######} {tn:0.######} {tn:0.######}\n");
                    break;
                default:
                    throw new NotSupportedException($"Material type {m.GetType().Name} is not supported.");
            }
        }

        return sb.ToString();
    }

    public static string Geometry(IEnumerable<Surface> surfaces)
    {
        var sb = new StringBuilder();
        var names = new HashSet<string>();
        foreach (var s in surfaces)
        {
            var name = Id(s.Name);
            for (var i = 2; !names.Add(name); i++)
            {
                name = $"{Id(s.Name)}_{i}";
            }

            sb.AppendLine(Inv, $"{Id(s.MaterialId)} polygon {name}\n0\n0\n{s.Vertices.Count * 3}");
            foreach (var v in s.Vertices)
            {
                sb.AppendLine(Inv, $"  {v.X:0.####} {v.Y:0.####} {v.Z:0.####}");
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    /// <summary>
    /// Uniform glow over the full sphere; rcontrib bins it into Reinhart patches (reinhart.cal, bin 0 = ground).
    /// </summary>
    public static string Sky() =>
        $"void glow {SkyModifier}\n0\n0\n4 1 1 1 0\n\n{SkyModifier} source sky\n0\n0\n4 0 0 1 360\n";

    /// <summary>Radiance identifiers cannot contain whitespace.</summary>
    private static string Id(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            sb.Append(char.IsWhiteSpace(c) ? '_' : c);
        }

        return sb.ToString();
    }
}
