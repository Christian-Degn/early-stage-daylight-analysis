using System.Diagnostics;
using System.Text.Json;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Weather;

namespace QuickDaylight.Radiance;

/// <summary>Progress from a run. <paramref name="Fraction"/> is 0..1 within the stage.</summary>
public sealed record ProgressEvent(string Stage, double Fraction, string? Message = null);

public sealed record RunOptions
{
    /// <summary>Folder that holds one sub-folder per run.</summary>
    public required string RunsRoot { get; init; }

    /// <summary>Sky matrix cache folder; null disables caching.</summary>
    public string? CacheDir { get; init; }

    /// <summary>Weather file used when the job does not name one (the bundled DRY file).</summary>
    public required string DefaultWeatherFile { get; init; }

    /// <summary>Keep the scene, sky files and job copy in the run folder after the run (for debugging).</summary>
    public bool KeepScene { get; init; }

    /// <summary>Maximum parallel rcontrib processes; null = one per core.</summary>
    public int? MaxProcesses { get; init; }

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuickDaylight");

    /// <summary>Defaults: %LOCALAPPDATA%\QuickDaylight\runs and \cache, weather file next to the executable.</summary>
    public static RunOptions CreateDefault() => new()
    {
        RunsRoot = Path.Combine(DefaultRoot, "runs"),
        CacheDir = Path.Combine(DefaultRoot, "cache"),
        DefaultWeatherFile = Path.Combine(AppContext.BaseDirectory, "weather", "DRY_2001-2010.epw"),
    };
}

/// <summary>Runs an analysis job end to end, with the selected coefficient engine.</summary>
public sealed class AnalysisRunner(RadianceInstall radiance, RunOptions options)
{
    public async Task<(RunResult Result, string RunFolder)> RunAsync(
        JobDefinition job,
        IProgress<ProgressEvent>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var started = DateTimeOffset.Now;
        var timings = new Dictionary<string, double>();
        var total = Stopwatch.StartNew();

        var resolved = job.Resolve();
        var preset = resolved.ResolvePreset();
        if (resolved.Spaces.Count == 0)
        {
            throw new InvalidDataException("The job has no spaces to analyse.");
        }

        var runId = $"{started:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        // Absolute: Radiance programs run with the scene/sky folder as working directory.
        var runFolder = Path.GetFullPath(Path.Combine(options.RunsRoot, runId));
        var sceneFolder = Path.Combine(runFolder, "scene");
        Directory.CreateDirectory(sceneFolder);
        await File.WriteAllTextAsync(Path.Combine(runFolder, "job.json"), JsonSerializer.Serialize(resolved, Json.Options), cancellationToken)
            .ConfigureAwait(false);

        // Weather and hour selection.
        var sw = Stopwatch.StartNew();
        progress?.Report(new("weather", 0));
        var weatherFile = string.IsNullOrWhiteSpace(resolved.WeatherFile) ? options.DefaultWeatherFile : resolved.WeatherFile;
        var epw = EpwFile.Load(weatherFile);
        var rankingKey = HourSelection.EffectiveKey(epw.Hours, resolved.HourRankingKey);
        var hours = HourSelection.SelectBrightestHours(epw.Hours, rankingKey);
        timings["weather"] = sw.Elapsed.TotalSeconds;

        // Sky matrix (cached per weather file, north angle and ground reflectance).
        sw.Restart();
        progress?.Report(new("sky", 0));
        var sky = await SkyMatrix.BuildAsync(
            radiance,
            weatherFile,
            epw,
            hours,
            resolved.NorthAngleDegrees,
            resolved.GroundReflectance,
            Path.Combine(runFolder, "sky"),
            options.CacheDir is null ? null : Path.Combine(options.CacheDir, "sky"),
            cancellationToken).ConfigureAwait(false);
        timings["skyMatrix"] = sw.Elapsed.TotalSeconds;

        // Scene and octree.
        sw.Restart();
        progress?.Report(new("scene", 0));
        SceneWriter.Write(sceneFolder, resolved.Materials, resolved.Surfaces.Select(s =>
            s.ToSurface() with { MaterialId = s.AnalysisMaterial(resolved.IncludeBorrowedDaylight) }));
        var cpu = new RadianceCpuEngine(radiance, options.MaxProcesses);
        await cpu.CompileSceneAsync(sceneFolder, cancellationToken).ConfigureAwait(false);
        timings["oconv"] = sw.Elapsed.TotalSeconds;

        // Sensor grids for all spaces, traced together.
        var grids = resolved.Spaces
            .Select(s => SensorGrid.Create(s.FloorPolygon(), s.FloorZ, s.Usage.GridHeight(), preset.GridSpacing, resolved.EdgeOffset))
            .ToList();
        var allPoints = grids.SelectMany(g => g.Points).ToList();

        var (gpu, engineDetail, selectionSeconds) = await SelectGpuAsync(
            resolved.EngineMode, sceneFolder, cpu, progress, cancellationToken).ConfigureAwait(false);
        timings["engineSelection"] = selectionSeconds;

        sw.Restart();
        progress?.Report(new("rcontrib", 0, $"{allPoints.Count} points · {(gpu is null ? "CPU" : "GPU")}"));
        var request = new DaylightCoefficientRequest(sceneFolder, allPoints, preset.RadianceParameters);
        var traceProgress = new TraceProgress(n => progress?.Report(new("rcontrib", (double)n / allPoints.Count)));
        float[] dc;
        var engineName = cpu.Name;
        if (gpu is null || allPoints.Count == 0)
        {
            dc = await cpu.ComputeDaylightCoefficientsAsync(request, traceProgress, cancellationToken).ConfigureAwait(false);
            if (allPoints.Count == 0)
            {
                engineDetail = "No sensor points to trace.";
            }
        }
        else
        {
            var trace = await gpu.TraceAsync(request, cpu, resolved.EngineMode == RayEngineMode.Auto, traceProgress,
                cancellationToken).ConfigureAwait(false);
            dc = trace.Coefficients;
            engineName = trace.GpuPoints == allPoints.Count ? gpu.Name : trace.GpuPoints > 0 ? "GPU + CPU" : cpu.Name;
            if (trace.Fallback is not null)
            {
                engineDetail = $"Auto used CPU for {allPoints.Count - trace.GpuPoints} of {allPoints.Count} points: {trace.Fallback}";
            }
        }

        timings["rcontrib"] = sw.Elapsed.TotalSeconds;

        // Annual illuminance and metrics.
        sw.Restart();
        progress?.Report(new("metrics", 0));
        var counts = AnnualIlluminance.CountHoursAbove(dc, sky.Values, sky.Patches, (float)resolved.IlluminanceThreshold);
        var spaces = new List<SpaceResult>();
        var das = new List<double[]>();
        var offset = 0;
        foreach (var grid in grids)
        {
            das.Add(DaylightMetrics.DaylightAutonomy(counts.AsSpan(offset, grid.Points.Count).ToArray(), sky.HourCount));
            offset += grid.Points.Count;
        }

        // Merged spaces (same group) share the sDA of the whole zone.
        var zoneSda = DaylightMetrics.ZoneSda(resolved.Spaces.Select((s, i) => (s.Group, (IReadOnlyList<double>)das[i])).ToList());
        for (var i = 0; i < resolved.Spaces.Count; i++)
        {
            var space = resolved.Spaces[i];
            var grid = grids[i];
            var da = das[i];
            var fraction = zoneSda[i];
            var percent = DaylightMetrics.ToPercent(fraction);
            spaces.Add(new SpaceResult
            {
                Id = space.Id,
                Name = space.Name,
                Usage = space.Usage,
                FloorArea = Math.Round(space.FloorPolygon().Area, 3),
                SdaPercent = percent,
                SdaFraction = fraction,
                Category = resolved.Categories.Categorize(percent),
                Group = string.IsNullOrWhiteSpace(space.Group) ? null : space.Group,
                OwnSdaPercent = DaylightMetrics.ToPercent(DaylightMetrics.SpatialDaylightAutonomy(da)),
                GridSpacing = grid.Spacing,
                GridOriginX = grid.OriginX,
                GridAngleDegrees = grid.AngleDegrees,
                GridOriginY = grid.OriginY,
                Points = grid.Points.Select((p, k) => new PointResult(p.X, p.Y, p.Z, p.Column, p.Row, Math.Round(da[k], 4))).ToList(),
            });
        }

        timings["metrics"] = sw.Elapsed.TotalSeconds;
        timings["total"] = total.Elapsed.TotalSeconds;

        var result = new RunResult
        {
            Disclaimer = Core.Disclaimer.ForJob(resolved, preset),
            JobName = resolved.Name,
            RunId = runId,
            Started = started,
            Engine = engineName,
            EngineDetail = engineDetail,
            IncludeBorrowedDaylight = resolved.IncludeBorrowedDaylight,
            GlassSchedule = resolved.GlassSchedule,
            GlazingPanelOverrides = resolved.GlazingPanelOverrides,
            Preset = preset.Name,
            RadianceParameters = preset.RadianceParameters,
            GridSpacing = preset.GridSpacing,
            WeatherFile = Path.GetFileName(weatherFile),
            NorthAngleDegrees = resolved.NorthAngleDegrees,
            HourRankingKey = rankingKey.ToString(),
            HourCount = sky.HourCount,
            IlluminanceThreshold = resolved.IlluminanceThreshold,
            Spaces = spaces,
            TimingsSeconds = timings.ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value, 3)),
        };
        result.Save(Path.Combine(runFolder, "results.json"));
        if (!options.KeepScene)
        {
            RunStore.RemoveWorkingFiles(runFolder);
        }

        progress?.Report(new("done", 1));
        return (result, runFolder);
    }

    private async Task<(AcceleradGpuEngine? Engine, string Detail, double Seconds)> SelectGpuAsync(
        RayEngineMode mode,
        string sceneFolder,
        RadianceCpuEngine cpu,
        IProgress<ProgressEvent>? progress,
        CancellationToken cancellationToken)
    {
        if (mode == RayEngineMode.Cpu)
        {
            return (null, "CPU selected.", 0);
        }

        var executable = AcceleradGpuEngine.FindExecutable();
        if (executable is null)
        {
            var reason = $"Accelerad was not found. Install the upstream release or set {AcceleradGpuEngine.EnvironmentVariable}.";
            if (mode == RayEngineMode.Gpu)
            {
                throw new InvalidOperationException(reason);
            }

            return (null, reason, 0);
        }

        var sw = Stopwatch.StartNew();
        progress?.Report(new("engine", 0, "Checking Accelerad against the CPU reference"));
        var gpu = new AcceleradGpuEngine(executable, radiance);
        try
        {
            var device = await gpu.SelfTestAsync(sceneFolder, cpu, cancellationToken).ConfigureAwait(false);
            return (gpu, $"Accelerad/OptiX on {device}.", sw.Elapsed.TotalSeconds);
        }
        catch (Exception ex) when (AcceleradGpuEngine.IsBackendFailure(ex))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var reason = $"Accelerad self-test failed: {AcceleradGpuEngine.FailureReason(ex)}";
            if (mode == RayEngineMode.Gpu)
            {
                throw new InvalidOperationException(reason, ex);
            }

            return (null, reason, sw.Elapsed.TotalSeconds);
        }
    }
}
