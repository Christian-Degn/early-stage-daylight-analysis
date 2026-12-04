using System.Text.Json;
using QuickDaylight.Core;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Radiance;

// Out-of-process worker.
//   QuickDaylight.Worker --job <job.json> [--preset Live|Verify] [--engine Auto|Cpu|Gpu] [--runs <folder>] [--no-cache] [--keep-scene]
// Progress is written to stdout as JSON lines ({"type":"progress",...}); the last line is {"type":"result",...}.
// Exit codes: 0 OK, 1 usage error, 2 job failed.

Console.OutputEncoding = System.Text.Encoding.UTF8;

string? jobPath = null;
string? preset = null;
string? runsRoot = null;
RayEngineMode? engine = null;
var useCache = true;
var keepScene = false;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--job" when i + 1 < args.Length:
            jobPath = args[++i];
            break;
        case "--preset" when i + 1 < args.Length:
            preset = args[++i];
            break;
        case "--engine" when i + 1 < args.Length:
            var value = args[++i];
            if (!Enum.TryParse<RayEngineMode>(value, ignoreCase: true, out var mode) ||
                !Enum.GetNames<RayEngineMode>().Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                return Usage($"Unknown engine: {value}");
            }

            engine = mode;
            break;
        case "--runs" when i + 1 < args.Length:
            runsRoot = args[++i];
            break;
        case "--no-cache":
            useCache = false;
            break;
        case "--keep-scene":
            keepScene = true;
            break;
        default:
            return Usage($"Unknown or incomplete argument: {args[i]}");
    }
}

if (jobPath is null)
{
    return Usage(null);
}

var jsonLine = new JsonSerializerOptions(Json.Options) { WriteIndented = false };
void Emit(object o) => Console.Out.WriteLine(JsonSerializer.Serialize(o, jsonLine));

try
{
    var job = JobDefinition.Load(jobPath);
    if (preset is not null)
    {
        job = job with { Preset = preset };
    }

    if (engine is { } engineMode)
    {
        job = job with { EngineMode = engineMode };
    }

    var options = RunOptions.CreateDefault();
    options = options with
    {
        RunsRoot = runsRoot ?? options.RunsRoot,
        CacheDir = useCache ? options.CacheDir : null,
        KeepScene = keepScene,
    };

    var runner = new AnalysisRunner(RadianceInstall.Find(), options);
    var progress = new SyncProgress<ProgressEvent>(e =>
        Emit(new { type = "progress", stage = e.Stage, fraction = Math.Round(e.Fraction, 3), message = e.Message }));

    var (result, folder) = await runner.RunAsync(job, progress);

    Emit(new
    {
        type = "result",
        runFolder = folder,
        preset = result.Preset,
        engine = result.Engine,
        engineDetail = result.EngineDetail,
        timings = result.TimingsSeconds,
        spaces = result.Spaces.Select(s => new { s.Id, s.Name, s.SdaPercent, category = s.Category.ToString(), s.Group, points = s.Points.Count }),
    });
    Console.Error.WriteLine(Disclaimer.GeneralText);
    return 0;
}
catch (Exception ex)
{
    Emit(new { type = "error", message = ex.Message });
    return 2;
}

static int Usage(string? error)
{
    if (error is not null)
    {
        Console.Error.WriteLine(error);
    }

    Console.Error.WriteLine("Usage: QuickDaylight.Worker --job <job.json> [--preset Live|Verify] [--engine Auto|Cpu|Gpu] [--runs <folder>] [--no-cache] [--keep-scene]");
    Console.Error.WriteLine(Disclaimer.GeneralText);
    return 1;
}

/// <summary>Reports synchronously on the calling thread (Progress&lt;T&gt; posts to the thread pool and can reorder lines).</summary>
internal sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
{
    private readonly object gate = new();

    public void Report(T value)
    {
        lock (gate)
        {
            handler(value);
        }
    }
}
