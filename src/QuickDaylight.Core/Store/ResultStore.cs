using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
    };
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
    public required string RadianceParameters { get; init; }
    public required double GridSpacing { get; init; }
    public required string WeatherFile { get; init; }

    /// <summary>Level(s) whose rooms were analysed ("" when the scope was not one level).</summary>
    public string Level { get; init; } = "";
    public required List<StoredRoom> Rooms { get; init; }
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
    public int? Delta => PreviousSda is { } p ? Sda - p : null;

    /// <summary>"47 % → 58 % (+11)", or "new" without a previous result.</summary>
    public string Text => PreviousSda is { } p ? $"{p} % → {Sda} % ({Sda - p:+0;-0;±0})" : "new";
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
