using QuickDaylight.Core.Materials;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Core.Store;

/// <summary>One room's result as kept in the local store: what the plan, table and comparison need.</summary>
public sealed record StoredRoom
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Level { get; init; } = "";
    public SpaceUsage Usage { get; init; }
    public double FloorArea { get; init; }
    public int SdaPercent { get; init; }
    public string Category { get; init; } = "";
    public string? Group { get; init; }
    public int OwnSdaPercent { get; init; }

    /// <summary>Run that produced this result (date, preset and settings are on the run and repeated here).</summary>
    public string RunId { get; init; } = "";

    /// <summary>Point results (grid frame and DA per cell), enough to redraw the heatmap.</summary>
    public required StoredResult Result { get; init; }

    public static StoredRoom From(SpaceResult s, RunResult run, string level) => new()
    {
        Id = s.Id,
        Name = s.Name,
        Level = level,
        Usage = s.Usage,
        FloorArea = s.FloorArea,
        SdaPercent = s.SdaPercent,
        Category = s.Category.ToString(),
        Group = s.Group,
        OwnSdaPercent = s.OwnSdaPercent,
        RunId = run.RunId,
        Result = StoredResult.From(s, run),
        Template = run.Preset,
    };

    /// <summary>Template the result was made with ("Early stage", "Documentation", or the old preset name).</summary>
    public string Template { get; init; } = "";

    [JsonIgnore]
    public bool IsDocumentation => Result.IsDocumentation || Disclaimer.IsDocumentationTemplate(Template);

    /// <summary><see cref="ModelFingerprint.Building"/> of the model the result was computed on ("" for older results).</summary>
    public string BuildingFingerprint { get; init; } = "";

    /// <summary><see cref="ModelFingerprint.Room"/> of the room when the result was computed ("" for older results).</summary>
    public string RoomFingerprint { get; init; } = "";

    /// <summary>
    /// True when the result was computed on the model as it is now. Results without fingerprints (made before
    /// fingerprints were kept) count as outdated: showing an old heatmap for a changed model is the bigger risk.
    /// </summary>
    public bool IsCurrent(string building, string? room) =>
        BuildingFingerprint.Length > 0 && BuildingFingerprint == building && room is not null && RoomFingerprint == room;

    /// <summary>The result as a Worker result again (points rebuilt from the stored cells), e.g. to write it to the model.</summary>
    public SpaceResult ToSpaceResult()
    {
        var r = Result;
        return new SpaceResult
        {
            Id = Id,
            Name = Name,
            Usage = Usage,
            FloorArea = FloorArea,
            SdaPercent = SdaPercent,
            SdaFraction = SdaPercent / 100.0,
            Category = Enum.TryParse<DaylightCategory>(Category, out var c) ? c : DaylightCategory.Underperforming,
            Group = Group,
            OwnSdaPercent = OwnSdaPercent,
            GridSpacing = r.Spacing,
            GridOriginX = r.OriginX,
            GridOriginY = r.OriginY,
            GridAngleDegrees = r.Angle,
            Points = r.CellValues().Select(v =>
            {
                var p = r.Centre(v.Column, v.Row);
                return new PointResult(p.X, p.Y, r.Z, v.Column, v.Row, v.Da);
            }).ToList(),
        };
    }
}

/// <summary>A run as kept in the local store.</summary>
public sealed record StoredRun
{
    public int Version { get; init; } = 1;
    public required string RunId { get; init; }
    public required DateTimeOffset Started { get; init; }

    /// <summary>Optional user name for a design option; named runs are never pruned automatically.</summary>
    public string? Name { get; init; }
    public required string Preset { get; init; }
    public required string Engine { get; init; }
    public bool? IncludeBorrowedDaylight { get; init; }
    public required string RadianceParameters { get; init; }
    public required double GridSpacing { get; init; }
    public required string WeatherFile { get; init; }

    /// <summary>Level(s) whose rooms were analysed ("" when the scope was not one level).</summary>
    public string Level { get; init; } = "";

    /// <summary>Template label, e.g. "Early stage (modified: -ab)"; empty for runs from the classic Run command.</summary>
    public string Template { get; init; } = "";
    public List<GlassUse> GlassSchedule { get; init; } = [];
    public List<GlazingPanelUse> GlazingPanelOverrides { get; init; } = [];
    public required List<StoredRoom> Rooms { get; init; }

    /// <summary>A Worker-style result holding the given rooms, with this run's settings (for writing to the model).</summary>
    public RunResult ToRunResult(IEnumerable<StoredRoom> rooms) => new()
    {
        Disclaimer = Core.Disclaimer.ForResults(rooms.Select(room => room.IsDocumentation)),
        JobName = Name ?? RunId,
        RunId = RunId,
        Started = Started,
        Engine = Engine,
        IncludeBorrowedDaylight = IncludeBorrowedDaylight,
        Preset = Template.Length > 0 ? Template : Preset,
        RadianceParameters = RadianceParameters,
        GlassSchedule = GlassSchedule,
        GlazingPanelOverrides = GlazingPanelOverrides,
        GridSpacing = GridSpacing,
        WeatherFile = WeatherFile,
        NorthAngleDegrees = 0,
        HourRankingKey = "",
        HourCount = 0,
        IlluminanceThreshold = 0,
        TimingsSeconds = [],
        Spaces = rooms.Select(r => r.ToSpaceResult()).ToList(),
    };

    /// <summary>A stand-in for a run that was pruned: what its rooms' stored results still say about it.</summary>
    public static StoredRun Placeholder(StoredRoom room) => new()
    {
        RunId = room.RunId,
        Started = room.Result.Started,
        Preset = room.Result.Preset,
        Engine = room.Result.Engine,
        RadianceParameters = "",
        GridSpacing = room.Result.Spacing,
        WeatherFile = room.Result.WeatherFile,
        Template = room.Template,
        Rooms = [],
    };
}

/// <summary>Latest result per room of a model (kept even when the run it came from is pruned).</summary>
public sealed record LatestResults
{
    public int Version { get; init; } = 1;
    public Dictionary<string, StoredRoom> Rooms { get; init; } = [];
}

/// <summary>Who the store folder belongs to (for "Manage results"; not used to find the folder).</summary>
public sealed record StoredModel
{
    public string Title { get; init; } = "";
    public string Path { get; init; } = "";
    public DateTimeOffset LastUsed { get; init; }
}

/// <summary>A room's change since its previous result.</summary>
public sealed record RoomChange(string Id, int? PreviousSda, string? PreviousCategory, DateTimeOffset? PreviousStarted, int Sda)
{
    /// <summary>
    /// Changes this small are treated as unchanged: run-to-run noise of the Live settings is about this size, and
    /// Grasshopper/Honeybee results carry a similar tolerance (±3 points).
    /// </summary>
    public const int NoiseTolerance = 3;

    public int? Delta => PreviousSda is { } p ? Sda - p : null;

    /// <summary>True when there is a previous result and the change is within <see cref="NoiseTolerance"/>.</summary>
    public bool WithinNoise => Delta is { } d && Math.Abs(d) <= NoiseTolerance;

    /// <summary>"47 % → 58 % (+11)", "47 % → 49 % (+2, ≈ unchanged)", or "new" without a previous result.</summary>
    public string Text => PreviousSda is { } p
        ? $"{p} % → {Sda} % ({Sda - p:+0;-0;±0}{(WithinNoise ? ", ≈ unchanged" : "")})"
        : "new";

    public static RoomChange Between(StoredRoom? previous, StoredRoom current) =>
        new(current.Id, previous?.SdaPercent, previous?.Category, previous?.Result.Started, current.SdaPercent);
}

/// <summary>
/// Local result store, one folder per model: <c>%LOCALAPPDATA%\QuickDaylight\projects\&lt;model key&gt;\</c> with
/// <c>model.json</c>, <c>latest.json</c> (latest result per room) and <c>runs\&lt;run id&gt;.json</c>.
/// Nothing is written to the Revit model (docs/PLAN-UI.md). The model key comes from the document's creation GUID,
/// which a copy or "Save As" keeps, so earlier results are found again.
/// </summary>
public sealed class ResultStore
{
    /// <summary>Unnamed runs kept per model.</summary>
    public const int DefaultKeep = 20;

    private static readonly JsonSerializerOptions Compact = new(Json.Options) { WriteIndented = false };

    public ResultStore(string projectsRoot, string modelKey)
    {
        Folder = System.IO.Path.Combine(projectsRoot, modelKey);
    }

    public string Folder { get; }

    private string RunsFolder => System.IO.Path.Combine(Folder, "runs");

    private string LatestFile => System.IO.Path.Combine(Folder, "latest.json");

    /// <summary>A file-name-safe key: the creation GUID if there is one, otherwise a hash of the path.</summary>
    public static string ModelKey(string? creationGuid, string? path)
    {
        if (!string.IsNullOrWhiteSpace(creationGuid) && Guid.TryParse(creationGuid, out var g) && g != Guid.Empty)
        {
            return g.ToString("N");
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes((path ?? "").Trim().ToUpperInvariant()));
        return "path-" + Convert.ToHexString(bytes, 0, 8).ToLowerInvariant();
    }

    public LatestResults LoadLatest() => Read<LatestResults>(LatestFile) ?? new LatestResults();

    public StoredRun? LoadRun(string runId) => Read<StoredRun>(System.IO.Path.Combine(RunsFolder, runId + ".json"));

    /// <summary>All stored runs, newest first (header data only is not split out: run files are small).</summary>
    public List<StoredRun> Runs() =>
        Directory.Exists(RunsFolder)
            ? Directory.EnumerateFiles(RunsFolder, "*.json").Select(Read<StoredRun>).OfType<StoredRun>().OrderByDescending(r => r.Started).ToList()
            : [];

    /// <summary>
    /// Saves a run, updates the latest result per room and prunes old unnamed runs.
    /// Returns each room's change against its previous latest result.
    /// </summary>
    public List<RoomChange> Save(StoredRun run, StoredModel model, int keep = DefaultKeep)
    {
        Directory.CreateDirectory(RunsFolder);
        Write(System.IO.Path.Combine(Folder, "model.json"), model);
        Write(System.IO.Path.Combine(RunsFolder, run.RunId + ".json"), run);

        var latest = LoadLatest();
        var changes = new List<RoomChange>();
        foreach (var room in run.Rooms)
        {
            if (latest.Rooms.TryGetValue(room.Id, out var before))
            {
                changes.Add(new RoomChange(room.Id, before.SdaPercent, before.Category, before.Result.Started, room.SdaPercent));
            }
            else
            {
                changes.Add(new RoomChange(room.Id, null, null, null, room.SdaPercent));
            }

            latest.Rooms[room.Id] = room;
        }

        Write(LatestFile, latest);
        Prune(keep);
        return changes;
    }

    /// <summary>
    /// The room's result before <paramref name="current"/>: from the newest earlier stored run that has the room.
    /// Null if there is none (first run, or the earlier runs were pruned).
    /// </summary>
    public static StoredRoom? PreviousOf(StoredRoom current, IReadOnlyList<StoredRun> runsNewestFirst) =>
        runsNewestFirst
            .Where(r => r.RunId != current.RunId && r.Started < current.Result.Started)
            .Select(r => r.Rooms.FirstOrDefault(x => x.Id == current.Id))
            .FirstOrDefault(x => x is not null);

    /// <summary>Names (or un-names, with null/empty) a run. Named runs are kept until deleted.</summary>
    public void RenameRun(string runId, string? name)
    {
        if (LoadRun(runId) is { } run)
        {
            Write(System.IO.Path.Combine(RunsFolder, runId + ".json"), run with { Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim() });
        }
    }

    /// <summary>Per-model settings kept with the results (e.g. the analysis settings), never in the Revit model.</summary>
    public T LoadSettings<T>(string name)
        where T : class, new() => Read<T>(System.IO.Path.Combine(Folder, name + ".json")) ?? new T();

    public void SaveSettings<T>(string name, T value)
    {
        Directory.CreateDirectory(Folder);
        Write(System.IO.Path.Combine(Folder, name + ".json"), value);
    }

    /// <summary>Keeps the newest <paramref name="keep"/> unnamed runs; named runs are kept until deleted.</summary>
    public void Prune(int keep = DefaultKeep)
    {
        foreach (var old in Runs().Where(r => string.IsNullOrWhiteSpace(r.Name)).Skip(keep))
        {
            DeleteRun(old.RunId);
        }
    }

    public void DeleteRun(string runId)
    {
        try
        {
            File.Delete(System.IO.Path.Combine(RunsFolder, runId + ".json"));
        }
        catch (IOException)
        {
            // In use; it goes next time.
        }
    }

    private static T? Read<T>(string path)
        where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Compact) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Writes via a temporary file, so a crash never leaves a half-written file.</summary>
    private static void Write<T>(string path, T value)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Compact));
        File.Move(tmp, path, overwrite: true);
    }
}
