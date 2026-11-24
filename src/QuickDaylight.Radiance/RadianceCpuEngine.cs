using System.Globalization;
using System.Text;

namespace QuickDaylight.Radiance;

/// <summary>
/// Radiance CPU backend: <c>oconv</c> once, then several <c>rcontrib</c> processes over batches of sensor points
/// (rcontrib -n does not work on Windows).
/// </summary>
public sealed class RadianceCpuEngine(RadianceInstall radiance, int? maxProcesses = null, int minPointsPerBatch = 8) : IRayEngine
{
    public const string OctreeFile = "scene.oct";

    public string Name => "CPU";

    public int MaxProcesses { get; } = Math.Max(1, maxProcesses ?? Environment.ProcessorCount);

    /// <summary>Compiles the scene folder into an octree (<c>oconv</c>). Returns the octree path.</summary>
    public async Task<string> CompileSceneAsync(string sceneFolder, CancellationToken cancellationToken = default)
    {
        var octree = Path.Combine(sceneFolder, OctreeFile);
        await radiance.RunToFileAsync(
            "oconv",
            [SceneWriter.SkyFile, SceneWriter.MaterialsFile, SceneWriter.GeometryFile],
            sceneFolder,
            octree,
            cancellationToken).ConfigureAwait(false);
        return octree;
    }

    public async Task<float[]> ComputeDaylightCoefficientsAsync(
        DaylightCoefficientRequest request,
        IProgress<int>? pointsDone = null,
        CancellationToken cancellationToken = default)
    {
        var octree = Path.Combine(request.SceneFolder, OctreeFile);
        if (!File.Exists(octree))
        {
            await CompileSceneAsync(request.SceneFolder, cancellationToken).ConfigureAwait(false);
        }

        var n = request.Points.Count;
        const int patches = SkyMatrix.Mf1Patches;
        var result = new float[n * patches];
        if (n == 0)
        {
            return result;
        }

        var batches = Math.Clamp((n + minPointsPerBatch - 1) / minPointsPerBatch, 1, MaxProcesses);
        var batchSize = (n + batches - 1) / batches;
        var done = 0;

        var args = new List<string> { "-h", "-I+", "-faf" };
        args.AddRange(RadianceInstall.SplitArgs(request.Parameters));
        args.AddRange(["-e", "MF:1", "-f", "reinhart.cal", "-b", "rbin", "-bn", "Nrbins", "-m", SceneWriter.SkyModifier, OctreeFile]);

        var tasks = Enumerable.Range(0, batches).Select(async b =>
        {
            var start = b * batchSize;
            var count = Math.Min(batchSize, n - start);
            if (count <= 0)
            {
                return;
            }

            var input = new StringBuilder();
            for (var i = start; i < start + count; i++)
            {
                var p = request.Points[i];
                input.AppendLine(CultureInfo.InvariantCulture, $"{p.X:0.####} {p.Y:0.####} {p.Z:0.####} 0 0 1");
            }

            var bytes = await radiance.RunAsync("rcontrib", args, request.SceneFolder, Encoding.ASCII.GetBytes(input.ToString()), cancellationToken)
                .ConfigureAwait(false);

            var expected = count * patches * 3 * sizeof(float);
            if (bytes.Length != expected)
            {
                throw new InvalidDataException($"rcontrib returned {bytes.Length} bytes for {count} points; expected {expected}.");
            }

            var floats = new float[count * patches * 3];
            Buffer.BlockCopy(bytes, 0, floats, 0, bytes.Length);
            for (var i = 0; i < count; i++)
            {
                for (var p = 0; p < patches; p++)
                {
                    var o = ((i * patches) + p) * 3;
                    result[((start + i) * patches) + p] = (floats[o] + floats[o + 1] + floats[o + 2]) / 3f;
                }
            }

            pointsDone?.Report(Interlocked.Add(ref done, count));
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return result;
    }
}
