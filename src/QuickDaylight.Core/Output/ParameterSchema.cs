namespace QuickDaylight.Core.Output;

/// <summary>Shared parameter data types used by the add-in (the DATATYPE column of a shared parameter file).</summary>
public enum SharedParameterType
{
    Text,
    Integer,
    Number,
    YesNo,
}

/// <summary>One shared parameter the add-in uses on MEP Spaces (brief section 8.1).</summary>
/// <param name="BindToSpaces">False for legacy parameters that stay in the file but are not added to projects.</param>
public sealed record SharedParameterSpec(
    string Name,
    Guid Guid,
    SharedParameterType Type,
    string Group,
    string Description,
    bool BindToSpaces = true);

/// <summary>The fixed list of shared parameters. GUIDs never change once released.</summary>
public static class ParameterSchema
{
    public const string LegacyGroup = "Room tag parameter";
    public const string Group = "Quick Daylight";

    // Existing parameters from Dagslysberegning_shared_parameters.txt (GUIDs must stay).
    public static readonly SharedParameterSpec DaTag = new(
        "DA tag", new("4ef01154-aa29-4dc0-9b81-89ed5498b49d"), SharedParameterType.Text, LegacyGroup,
        "");

    public static readonly SharedParameterSpec DaNumber = new(
        "DA number", new("d0f5de76-9517-4090-99e9-90507b6b4311"), SharedParameterType.Number, LegacyGroup,
        "", BindToSpaces: false);

    // New parameters (phase 2b).
    public static readonly SharedParameterSpec Sda = new(
        "DA_sDA", new("f0cb6fc2-276c-4052-845c-6461ac9f4512"), SharedParameterType.Integer, Group,
        "sDA in % (300 lux, 50% of hours). Written by Quick Daylight.");

    public static readonly SharedParameterSpec Category = new(
        "DA_Category", new("b0f458ef-61d6-4efa-af3a-85ad7f5e4857"), SharedParameterType.Text, Group,
        "Underperforming / Uncertain / Passed. Written by Quick Daylight.");

    public static readonly SharedParameterSpec Usage = new(
        "DA_Usage", new("2d4e63c2-7d6b-4290-b29d-85d081b5ac70"), SharedParameterType.Text, Group,
        "Bolig or Arbejdsrum. Sets the grid height (0.50 / 0.85 m).");

    public static readonly SharedParameterSpec Exclude = new(
        "DA_Exclude", new("146fc7a0-10bd-4567-9d38-c78e1c41d10c"), SharedParameterType.YesNo, Group,
        "Leave this Space out of the daylight analysis.");

    public static readonly SharedParameterSpec GlassOverride = new(
        "DA_GlassOverride", new("23d2de48-dfae-4b51-b843-2e064f928956"), SharedParameterType.Text, Group,
        "Glass type for this Space's windows, overriding the default.");

    public static readonly SharedParameterSpec MergeGroup = new(
        "DA_MergeGroup", new("b48ddda7-1cdd-4949-bcab-8438e7fd0bfb"), SharedParameterType.Text, Group,
        "Spaces with the same value are analysed as one room.");

    public static readonly SharedParameterSpec LinkedRoomUid = new(
        "DA_LinkedRoomUid", new("56c6ec0e-6d44-4ff1-a455-488c55bd494d"), SharedParameterType.Text, Group,
        "UniqueId of the room in the linked model. Written by Quick Daylight.");

    public static readonly SharedParameterSpec LastRun = new(
        "DA_LastRun", new("611830b8-e75b-442f-b683-b31572019b24"), SharedParameterType.Text, Group,
        "Time of the last analysis (ISO 8601). Written by Quick Daylight.");

    public static readonly SharedParameterSpec Preset = new(
        "DA_Preset", new("0576b80f-e00a-4dbb-8e51-4e2958b8ee3b"), SharedParameterType.Text, Group,
        "Live or Verify. Written by Quick Daylight.");

    public static readonly SharedParameterSpec Engine = new(
        "DA_Engine", new("a2888677-c75b-4873-990b-4c3f6d871ff8"), SharedParameterType.Text, Group,
        "GPU or CPU. Written by Quick Daylight.");

    public static readonly SharedParameterSpec Status = new(
        "DA_Status", new("04745e4b-2abb-4f99-b833-27ff96fae6f9"), SharedParameterType.Text, Group,
        "OK / Excluded / Warning. Written by Quick Daylight.");

    /// <summary>All parameters in file order.</summary>
    public static IReadOnlyList<SharedParameterSpec> All { get; } =
    [
        DaTag, DaNumber, Sda, Category, Usage, Exclude, GlassOverride, MergeGroup, LinkedRoomUid, LastRun, Preset, Engine, Status,
    ];

    /// <summary>Parameters that Setup adds to MEP Spaces.</summary>
    public static IEnumerable<SharedParameterSpec> SpaceParameters => All.Where(p => p.BindToSpaces);

    /// <summary>Text written to <c>DA tag</c>, e.g. "55%".</summary>
    public static string TagText(int sdaPercent) => $"{sdaPercent}%";
}
