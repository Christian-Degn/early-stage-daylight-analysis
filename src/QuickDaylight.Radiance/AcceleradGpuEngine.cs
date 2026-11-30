using System.ComponentModel;
using System.Globalization;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Jobs;

namespace QuickDaylight.Radiance;

/// <summary>Runs the separately installed Accelerad rcontrib through its OptiX path.</summary>
internal sealed class AcceleradGpuEngine(string executable, RadianceInstall radiance) : IRayEngine
{
    private const string Program = "accelerad_rcontrib";
    private const int BatchSize = 4096;
    private static readonly TimeSpan SelfTestTimeout = TimeSpan.FromSeconds(45);

    public const string EnvironmentVariable = "QUICKDAYLIGHT_ACCELERAD";

    public string Name => "GPU";

    public static string DefaultRoot => Path.Combine(RunOptions.DefaultRoot, "accelerad");

    public static string? FindExecutable()
    {
        var configured = Environment.GetEnvironmentVariable(EnvironmentVariable);
        var root = string.IsNullOrWhiteSpace(configured) ? DefaultRoot : configured;
        var executable = Path.Combine(root, "bin", Program + ".exe");
        return File.Exists(executable) ? Path.GetFullPath(executable) : null;
    }

    /// <summary>Verifies the runtime and the daylight coefficients against a pinned CPU shoebox reference.</summary>
    public async Task<string> SelfTestAsync(string runFolder, RadianceCpuEngine cpu, CancellationToken cancellationToken)
    {
        var box = new JobDefinition { Shoebox = new ShoeboxDefinition() }.Resolve();
        var folder = Path.Combine(runFolder, "gpu-self-test");
        SceneWriter.Write(folder, box.Materials, box.Surfaces.Select(s => s.ToSurface()));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SelfTestTimeout);

        // Integrated coefficients (sum of the 146 daylight coefficients per sensor), measured with
        // Radiance 6.0.3, the default shoebox and Live parameters. These checks allow stochastic noise.
        SensorPoint[] points = [new(1, 1, 0.5, 0, 0), new(2, 2, 0.5, 1, 0)];
        double[] reference = [0.279, 0.195];
        var request = new DaylightCoefficientRequest(folder, points, "-ab 4 -ad 1024 -lw 2e-4");
        var result = new float[points.Length * SkyMatrix.Mf1Patches];
        try
        {
            await cpu.CompileSceneAsync(folder, timeout.Token).ConfigureAwait(false);
            var device = await TraceBatchAsync(request, 0, points.Length, result, timeout.Token).ConfigureAwait(false);
            for (var point = 0; point < reference.Length; point++)
            {
                var sum = 0d;
                for (var patch = 0; patch < SkyMatrix.Mf1Patches; patch++)
                {
                    sum += result[(point * SkyMatrix.Mf1Patches) + patch];
                }

                if (Math.Abs(sum - reference[point]) > reference[point] * 0.15)
                {
                    throw new InvalidDataException($"GPU self-test sensor {point + 1} differed from the CPU reference " +
                        FormattableString.Invariant($"({sum:0.000} versus {reference[point]:0.000}; 15% tolerance)."));
                }
            }

            return device;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Accelerad self-test exceeded {SelfTestTimeout.TotalSeconds:0} seconds.");
        }
    }

    public async Task<float[]> ComputeDaylightCoefficientsAsync(
        DaylightCoefficientRequest request,
        IProgress<int>? pointsDone = null,
        CancellationToken cancellationToken = default)
    {
        var count = request.Points.Count;
        var result = new float[checked(count * SkyMatrix.Mf1Patches)];
        if (count > 0)
        {
            await TraceBatchAsync(request, 0, count, result, cancellationToken).ConfigureAwait(false);
            pointsDone?.Report(count);
        }

        return result;
    }

    public async Task<(float[] Coefficients, int GpuPoints, string? Fallback)> TraceAsync(
        DaylightCoefficientRequest request,
        RadianceCpuEngine cpu,
        bool allowFallback,
        IProgress<int> progress,
        CancellationToken cancellationToken)
    {
        var count = request.Points.Count;
        var result = new float[checked(count * SkyMatrix.Mf1Patches)];
        for (var start = 0; start < count; start += BatchSize)
        {
            var size = Math.Min(BatchSize, count - start);
            try
            {
                var batch = request with { Points = request.Points.Skip(start).Take(size).ToArray() };
                var gpu = await ComputeDaylightCoefficientsAsync(batch, cancellationToken: cancellationToken).ConfigureAwait(false);
                gpu.CopyTo(result, start * SkyMatrix.Mf1Patches);
                progress.Report(start + size);
            }
            catch (Exception ex) when (allowFallback && IsBackendFailure(ex))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var remaining = request with { Points = request.Points.Skip(start).ToArray() };
                var fallback = await cpu.ComputeDaylightCoefficientsAsync(remaining,
                    new TraceProgress(n => progress.Report(start + n)), cancellationToken).ConfigureAwait(false);
                fallback.CopyTo(result, start * SkyMatrix.Mf1Patches);
                return (result, start, FailureReason(ex));
            }
        }

        return (result, count, null);
    }

    internal static bool IsBackendFailure(Exception error) =>
        error is RadianceException or InvalidDataException or IOException or Win32Exception or UnauthorizedAccessException or TimeoutException;

    internal static string FailureReason(Exception error)
    {
        // Accelerad writes informational device and timing messages to stderr too.
        var lines = error.Message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.LastOrDefault(line => line.Contains("error", StringComparison.OrdinalIgnoreCase)
            || line.Contains("fatal", StringComparison.OrdinalIgnoreCase)) ?? lines.LastOrDefault() ?? error.GetType().Name;
    }

    private async Task<string> TraceBatchAsync(
        DaylightCoefficientRequest request,
        int start,
        int count,
        float[] result,
        CancellationToken cancellationToken)
    {
        var args = CoefficientBatch.Arguments(request.Parameters);
        args.InsertRange(0, ["-x", count.ToString(CultureInfo.InvariantCulture), "-y", "1"]);
        var acceleratorLib = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(executable)!, "..", "lib"));
        var libraries = acceleratorLib + Path.PathSeparator + radiance.LibDir;
        var (stdout, stderr) = await RadianceInstall.RunExecutableAsync(executable, libraries, args,
            request.SceneFolder, CoefficientBatch.Input(request.Points, start, count), cancellationToken).ConfigureAwait(false);
        var device = stderr.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(line => line.Contains("Device ", StringComparison.Ordinal) && line.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase));
        if (device is null)
        {
            throw new InvalidDataException("Accelerad did not report an NVIDIA OptiX device.");
        }

        CoefficientBatch.Decode(stdout, count, result.AsSpan(start * SkyMatrix.Mf1Patches, count * SkyMatrix.Mf1Patches), Program);
        var label = device[(device.IndexOf("Device ", StringComparison.Ordinal) + "Device ".Length)..];
        var separator = label.IndexOf(": ", StringComparison.Ordinal);
        var description = separator >= 0 ? label[(separator + 2)..] : label;
        return description.Split(" with ", 2, StringSplitOptions.TrimEntries)[0];
    }
}

internal sealed class TraceProgress(Action<int> report) : IProgress<int>
{
    public void Report(int value) => report(value);
}
