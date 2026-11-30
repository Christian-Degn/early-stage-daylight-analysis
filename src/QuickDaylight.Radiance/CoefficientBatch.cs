using System.Globalization;
using System.Text;
using QuickDaylight.Core.Analysis;

namespace QuickDaylight.Radiance;

internal static class CoefficientBatch
{
    public static List<string> Arguments(string parameters)
    {
        var args = new List<string> { "-h", "-I+", "-faf" };
        args.AddRange(RadianceInstall.SplitArgs(parameters));
        args.AddRange(["-e", "MF:1", "-f", "reinhart.cal", "-b", "rbin", "-bn", "Nrbins", "-m",
            SceneWriter.SkyModifier, RadianceCpuEngine.OctreeFile]);
        return args;
    }

    public static byte[] Input(IReadOnlyList<SensorPoint> points, int start, int count)
    {
        var input = new StringBuilder();
        for (var i = start; i < start + count; i++)
        {
            var p = points[i];
            input.AppendLine(CultureInfo.InvariantCulture, $"{p.X:0.####} {p.Y:0.####} {p.Z:0.####} 0 0 1");
        }

        return Encoding.ASCII.GetBytes(input.ToString());
    }

    public static void Decode(byte[] bytes, int pointCount, Span<float> coefficients, string program)
    {
        var expected = checked(pointCount * SkyMatrix.Mf1Patches * 3 * sizeof(float));
        if (bytes.Length != expected)
        {
            throw new InvalidDataException($"{program} returned {bytes.Length} bytes for {pointCount} points; expected {expected}.");
        }

        var floats = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes);
        for (var i = 0; i < coefficients.Length; i++)
        {
            var offset = i * 3;
            var value = (floats[offset] + floats[offset + 1] + floats[offset + 2]) / 3f;
            if (!float.IsFinite(value))
            {
                throw new InvalidDataException($"{program} returned a non-finite daylight coefficient.");
            }

            coefficients[i] = value;
        }
    }
}
