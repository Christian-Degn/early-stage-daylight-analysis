using System.Text;

namespace QuickDaylight.Revit.Setup;

/// <summary>What Setup found and changed, shown to the user afterwards.</summary>
internal sealed class SetupReport
{
    private readonly List<(string Section, string Line)> _lines = [];

    public int Created { get; private set; }

    public int Warnings { get; private set; }

    public void Ok(string section, string text) => _lines.Add((section, "✓ " + text));

    public void Changed(string section, string text)
    {
        Created++;
        _lines.Add((section, "+ " + text));
    }

    public void Warn(string section, string text)
    {
        Warnings++;
        _lines.Add((section, "⚠ " + text));
    }

    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var group in _lines.GroupBy(l => l.Section))
        {
            sb.AppendLine(group.Key);
            foreach (var (_, line) in group)
            {
                sb.AppendLine("  " + line);
            }

            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }
}
