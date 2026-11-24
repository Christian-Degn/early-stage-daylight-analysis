using System.Text;

namespace QuickDaylight.Core.Output;

/// <summary>Reads and writes Revit shared parameter files (tab-separated, UTF-16 as Revit writes them).</summary>
public static class SharedParameterFile
{
    public static string TypeName(SharedParameterType type) => type switch
    {
        SharedParameterType.Text => "TEXT",
        SharedParameterType.Integer => "INTEGER",
        SharedParameterType.Number => "NUMBER",
        SharedParameterType.YesNo => "YESNO",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public static SharedParameterType ParseType(string name) => name switch
    {
        "TEXT" => SharedParameterType.Text,
        "INTEGER" => SharedParameterType.Integer,
        "NUMBER" => SharedParameterType.Number,
        "YESNO" => SharedParameterType.YesNo,
        _ => throw new FormatException($"Unsupported shared parameter type '{name}'."),
    };

    /// <summary>Parses the PARAM lines; groups are resolved to their names.</summary>
    public static IReadOnlyList<SharedParameterSpec> Parse(string text)
    {
        var groups = new Dictionary<string, string>();
        var result = new List<SharedParameterSpec>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#' || line[0] == '*')
            {
                continue;
            }

            var f = line.Split('\t');
            switch (f[0])
            {
                case "GROUP" when f.Length >= 3:
                    groups[f[1]] = f[2];
                    break;
                case "PARAM" when f.Length >= 6:
                    result.Add(new SharedParameterSpec(
                        f[2],
                        Guid.Parse(f[1]),
                        ParseType(f[3]),
                        groups.TryGetValue(f[5], out var g) ? g : throw new FormatException($"Unknown group id {f[5]} for {f[2]}."),
                        f.Length > 7 ? f[7] : ""));
                    break;
            }
        }

        return result;
    }

    public static IReadOnlyList<SharedParameterSpec> Load(string path) => Parse(File.ReadAllText(path));

    /// <summary>Formats a complete file. Groups are numbered in order of first use.</summary>
    public static string Format(IEnumerable<SharedParameterSpec> parameters)
    {
        var list = parameters.ToList();
        var groups = list.Select(p => p.Group).Distinct().ToList();
        var sb = new StringBuilder();
        void Line(params string[] fields) => sb.Append(string.Join('\t', fields)).Append("\r\n");

        sb.Append("# This is a Revit shared parameter file.\r\n# Do not edit manually.\r\n");
        Line("*META", "VERSION", "MINVERSION");
        Line("META", "2", "1");
        Line("*GROUP", "ID", "NAME");
        for (var i = 0; i < groups.Count; i++)
        {
            Line("GROUP", (i + 1).ToString(), groups[i]);
        }

        Line("*PARAM", "GUID", "NAME", "DATATYPE", "DATACATEGORY", "GROUP", "VISIBLE", "DESCRIPTION", "USERMODIFIABLE", "HIDEWHENNOVALUE");
        foreach (var p in list)
        {
            Line("PARAM", p.Guid.ToString(), p.Name, TypeName(p.Type), "", (groups.IndexOf(p.Group) + 1).ToString(), "1", p.Description, "1", "0");
        }

        return sb.ToString();
    }

    /// <summary>Writes UTF-16 LE with BOM, like Revit.</summary>
    public static void Save(string path, IEnumerable<SharedParameterSpec> parameters) =>
        File.WriteAllText(path, Format(parameters), Encoding.Unicode);
}
