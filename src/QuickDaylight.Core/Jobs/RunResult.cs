using System.Text.Json;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Materials;

namespace QuickDaylight.Core.Jobs;

/// <summary>Result of one worker run (written as results.json in the run folder).</summary>
public sealed record RunResult
{
    public string Disclaimer { get; init; } = Core.Disclaimer.Text;
    public required string JobName { get; init; }
    public required string RunId { get; init; }
    public required DateTimeOffset Started { get; init; }
    public required string Engine { get; init; }
    public bool? IncludeBorrowedDaylight { get; init; }
    public List<GlassUse> GlassSchedule { get; init; } = [];
    public List<GlazingPanelUse> GlazingPanelOverrides { get; init; } = [];
    public string? EngineDetail { get; init; }
    public required string Preset { get; init; }
    public required string RadianceParameters { get; init; }
    public required double GridSpacing { get; init; }
    public required string WeatherFile { get; init; }
    public required double NorthAngleDegrees { get; init; }
    public required string HourRankingKey { get; init; }
    public required int HourCount { get; init; }
    public required double IlluminanceThreshold { get; init; }
    public required List<SpaceResult> Spaces { get; init; }

    /// <summary>Wall-clock seconds per stage.</summary>
    public required Dictionary<string, double> TimingsSeconds { get; init; }

    private static readonly JsonSerializerOptions Compact = new(Json.Options) { WriteIndented = false };

    /// <summary>Saves compact JSON (no indentation) to keep run folders small.</summary>
    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Compact));

    public static RunResult Load(string path) =>
        JsonSerializer.Deserialize<RunResult>(File.ReadAllText(path), Json.Options)
        ?? throw new InvalidDataException($"Empty result file: {path}");
}

public sealed record SpaceResult
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required SpaceUsage Usage { get; init; }
    public required double FloorArea { get; init; }
    /// <summary>sDA of the zone: the merge group if the space has one, otherwise the space itself.</summary>
    public required int SdaPercent { get; init; }
    public required double SdaFraction { get; init; }
    public required DaylightCategory Category { get; init; }

    /// <summary>Merge group, if any.</summary>
    public string? Group { get; init; }

    /// <summary>sDA of this space's own points (equals <see cref="SdaPercent"/> without a group).</summary>
    public int OwnSdaPercent { get; init; }
    public required double GridSpacing { get; init; }
    public required double GridOriginX { get; init; }

    /// <summary>Rotation of the grid frame (degrees, counter-clockwise from world X). Origin is in that frame.</summary>
    public double GridAngleDegrees { get; init; }
    public required double GridOriginY { get; init; }
    public required List<PointResult> Points { get; init; }
}

/// <summary>A sensor point with its DA (0..1).</summary>
public sealed record PointResult(double X, double Y, double Z, int Column, int Row, double Da);
