using System.Text;
using QuickDaylight.Core.Analysis;

namespace QuickDaylight.Core.Model;

public enum IssueSeverity
{
    Info,
    Warning,
    Error,
}

/// <summary>Kinds of model problems. Reported, not fixed (brief section 4).</summary>
public enum IssueCode
{
    LinkNotRoomBounding,
    NoMatchingLevel,
    RoomNotPlaced,
    RoomNotEnclosed,
    RoomWithoutSpace,
    SpaceWithoutRoom,
    SpaceNotEnclosed,
    SpaceNotPlaced,
    InteriorGlazing,
    NoWindows,
    WindowWithoutRoom,
    WindowWithoutGlass,
    WindowNotRectangular,
    GenericModelLooksLikeWindow,
    OddRoomHeight,
    MergeSuggestion,
    Other,
    GlazingPanelOverrideUnmatched,
    SensorFloorFallback,
    SensorFloorGeometryCheck,
}

/// <summary>One problem found by Model check. <see cref="ElementId"/> refers to the linked model unless <see cref="InHost"/>.</summary>
public sealed record ModelIssue(
    IssueSeverity Severity,
    IssueCode Code,
    string Message,
    long? ElementId = null,
    string? Room = null,
    bool InHost = false);

/// <summary>Triangle count per category and the heaviest families (brief section 5).</summary>
public sealed class TriangleStats
{
    public Dictionary<string, int> ByCategory { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, int> ByFamily { get; } = new(StringComparer.Ordinal);

    public int Total => ByCategory.Values.Sum();

    public void Add(string category, string? family, int triangles)
    {
        ByCategory[category] = ByCategory.GetValueOrDefault(category) + triangles;
        if (family is not null)
        {
            ByFamily[family] = ByFamily.GetValueOrDefault(family) + triangles;
        }
    }

    public IEnumerable<KeyValuePair<string, int>> Heaviest(int count) =>
        ByFamily.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(count);
}

public sealed record SensorFloorReport(string Space, long ElementId, double SpaceBaseZ, double? BoundedFloorZ,
    double? PhysicalFloorZ, double SensorFloorZ, SensorFloorSource Source)
{
    public string? GeometrySource { get; init; }
}

public sealed record ContextLinkReport(string LinkId, string Name, int SurfaceCount);

/// <summary>Result of Model check, also written to <c>modelcheck.json</c> by Diagnostics export.</summary>
public sealed class ModelCheckReport
{
    public string LinkName { get; set; } = "";

    public List<ContextLinkReport> ContextLinks { get; } = [];

    public Dictionary<string, int> GenericShadingSurfaces { get; } = new(StringComparer.Ordinal);

    public string ZoneName { get; set; } = "Space";

    public double NorthAngleDegrees { get; set; }

    public int SpaceCount { get; set; }

    /// <summary>Spaces that would be analysed (enclosed, with exterior glazing, not excluded by the user).</summary>
    public int AnalysableCount { get; set; }

    public int WindowCount { get; set; }

    public List<ModelIssue> Issues { get; } = [];
    public List<SensorFloorReport> SensorFloors { get; } = [];

    public List<MergeSuggestion> MergeSuggestions { get; } = [];

    public TriangleStats Triangles { get; } = new();

    public double ExtractionSeconds { get; set; }

    public void Add(IssueSeverity severity, IssueCode code, string message, long? elementId = null, string? room = null, bool inHost = false) =>
        Issues.Add(new ModelIssue(severity, code, message, elementId, room, inHost));

    public int Count(IssueSeverity severity) => Issues.Count(i => i.Severity == severity);

    /// <summary>Plain-text summary for the Model check window.</summary>
    public string ToText(int maxPerCode = 25)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{(ZoneName == "Room" ? "Open model" : "Linked model")} (geometry): {LinkName}");
        foreach (var link in ContextLinks)
        {
            sb.AppendLine($"Shading context: {link.Name} ({link.SurfaceCount:N0} surfaces)");
        }

        foreach (var (family, count) in GenericShadingSurfaces.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine($"Generic model shading: {family} ({count:N0} surfaces)");
        }

        sb.AppendLine($"{ZoneName}s: {SpaceCount}   Analysable: {AnalysableCount}   Windows/glazing: {WindowCount}");
        sb.AppendLine($"True north: {NorthText(NorthAngleDegrees)}");
        if (SensorFloors.Count > 0)
        {
            var verified = SensorFloors.Count(floor => floor.Source == SensorFloorSource.VerifiedBoundedFloor);
            var fallback = SensorFloors.Count(floor => floor.Source is SensorFloorSource.PhysicalFloorFallback or SensorFloorSource.SpaceBaseFallback);
            sb.AppendLine($"Daylight sensor floors: {verified} verified, {SensorFloors.Count - verified - fallback} bounded floors to review, {fallback} fallback");
        }
        sb.AppendLine($"Analysis model: {Triangles.Total:N0} triangles, extracted in {ExtractionSeconds:0.0} s");
        sb.AppendLine();

        foreach (var group in Issues.GroupBy(i => i.Code).OrderByDescending(g => g.Max(i => i.Severity)).ThenBy(g => g.Key))
        {
            var list = group.ToList();
            sb.AppendLine($"{Symbol(list.Max(i => i.Severity))} {Title(group.Key)} ({list.Count})");
            foreach (var issue in list.Take(maxPerCode))
            {
                sb.AppendLine("    " + issue.Message + (issue.ElementId is { } id ? $"  [id {id}{(issue.InHost || ZoneName == "Room" ? "" : ", link")}]" : ""));
            }

            if (list.Count > maxPerCode)
            {
                sb.AppendLine($"    … and {list.Count - maxPerCode} more (see Diagnostics export)");
            }

            sb.AppendLine();
        }

        if (MergeSuggestions.Count > 0)
        {
            sb.AppendLine($"Merge suggestions ({MergeSuggestions.Count}) – rooms that share a room separation line:");
            foreach (var m in MergeSuggestions)
            {
                sb.AppendLine("    " + m.GroupName);
            }

            sb.AppendLine();
        }

        sb.AppendLine("Triangles per category:");
        foreach (var kv in Triangles.ByCategory.OrderByDescending(kv => kv.Value))
        {
            sb.AppendLine($"    {kv.Key}: {kv.Value:N0}");
        }

        sb.AppendLine("Heaviest families:");
        foreach (var kv in Triangles.Heaviest(10))
        {
            sb.AppendLine($"    {kv.Key}: {kv.Value:N0}");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>"12.0° west of project north (counter-clockwise)" etc.</summary>
    public static string NorthText(double degrees) =>
        Math.Abs(degrees) < 0.05
            ? "same as project north (0.0°)"
            : degrees > 0
                ? $"{degrees:0.0}° west of project north (counter-clockwise)"
                : $"{-degrees:0.0}° east of project north (clockwise)";

    private static string Symbol(IssueSeverity s) => s switch
    {
        IssueSeverity.Error => "✗",
        IssueSeverity.Warning => "⚠",
        _ => "ℹ",
    };

    public static string Title(IssueCode code) => code switch
    {
        IssueCode.LinkNotRoomBounding => "Link is not room bounding",
        IssueCode.NoMatchingLevel => "No host level at the room's elevation",
        IssueCode.RoomNotPlaced => "Rooms not placed",
        IssueCode.RoomNotEnclosed => "Rooms not enclosed",
        IssueCode.RoomWithoutSpace => "Rooms without a Space (run Create/Sync Spaces)",
        IssueCode.SpaceWithoutRoom => "Spaces whose room is gone from the link",
        IssueCode.SpaceNotEnclosed => "Spaces not enclosed (not analysed)",
        IssueCode.SpaceNotPlaced => "Spaces not placed",
        IssueCode.InteriorGlazing => "Interior glazing",
        IssueCode.NoWindows => "Excluded – no windows",
        IssueCode.WindowWithoutRoom => "Windows with no Space on either side",
        IssueCode.WindowWithoutGlass => "Windows without glass material (frame factor 0.8 used)",
        IssueCode.WindowNotRectangular => "Windows with non-rectangular glass (simplified to a rectangle)",
        IssueCode.SensorFloorFallback => "Daylight sensor floor fallbacks",
        IssueCode.SensorFloorGeometryCheck => "Daylight sensor floor elevations to review",
        IssueCode.GlazingPanelOverrideUnmatched => "Glazing panel overrides to review",
        IssueCode.GenericModelLooksLikeWindow => "Generic models that look like windows (not used as windows)",
        IssueCode.OddRoomHeight => "Unusual room heights",
        IssueCode.MergeSuggestion => "Merge suggestions",
        _ => "Other",
    };
}
