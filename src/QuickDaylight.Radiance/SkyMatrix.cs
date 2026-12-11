using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using QuickDaylight.Core.Weather;

namespace QuickDaylight.Radiance;

/// <summary>
/// Sky matrix for the selected hours, already weighted to illuminance: multiplying a daylight coefficient row
/// (per patch) with an hour row gives lux. Layout: row-major [hours × patches], patch 0 = ground.
/// </summary>
public sealed class SkyMatrix
{
    /// <summary>Reinhart MF:1 → 145 sky patches + 1 ground.</summary>
    public const int Mf1Patches = 146;

    /// <summary>Luminous efficacy Radiance uses for visible radiation (lm/W).</summary>
    public const float LuminousEfficacy = 179f;

    private const int CacheVersion = 2;

    public SkyMatrix(float[] values, int[] hourIndices, int patches)
    {
        if (values.Length != hourIndices.Length * patches)
        {
            throw new ArgumentException("Sky matrix size does not match hours × patches.");
        }

        Values = values;
        HourIndices = hourIndices;
        Patches = patches;
    }

    public float[] Values { get; }

    /// <summary>0-based hours of the year in the matrix, in order.</summary>
    public int[] HourIndices { get; }

    public int Patches { get; }

    public int HourCount => HourIndices.Length;

    /// <summary>Photopic weighting of Radiance RGB, times 179 lm/W.</summary>
    public static float ToIlluminanceWeight(float r, float g, float b) =>
        LuminousEfficacy * ((0.265f * r) + (0.670f * g) + (0.065f * b));

    /// <summary>
    /// Builds (or loads from <paramref name="cacheDir"/>) the sky matrix for an EPW, using <c>gendaymtx</c>
    /// with Reinhart MF:1. The sky is rotated so that true north lies at <paramref name="northAngleDegrees"/>
    /// counter-clockwise from +Y.
    /// </summary>
    public static async Task<SkyMatrix> BuildAsync(
        RadianceInstall radiance,
        string epwPath,
        EpwFile epw,
        int[] hourIndices,
        double northAngleDegrees,
        double groundReflectance,
        string workDir,
        string? cacheDir,
        CancellationToken cancellationToken = default)
    {
        string? cachePath = null;
        if (cacheDir is not null)
        {
            var key = CacheKey(epwPath, hourIndices, northAngleDegrees, groundReflectance);
            cachePath = Path.Combine(cacheDir, $"sky-{key}.bin");
            var cached = TryLoad(cachePath, hourIndices);
            if (cached is not null)
            {
                return cached;
            }
        }

        workDir = Path.GetFullPath(workDir);
        Directory.CreateDirectory(workDir);
        var weaPath = Path.Combine(workDir, "weather.wea");
        File.WriteAllText(weaPath, WeaWriter.ToWea(epw));

        var inv = CultureInfo.InvariantCulture;
        string[] args =
        [
            "-m", "1",
            "-O0", // Visible radiance for conversion to lux.
            "-of",
            "-h",
            "-r", northAngleDegrees.ToString("0.###", inv),
            "-g", groundReflectance.ToString("0.###", inv), groundReflectance.ToString("0.###", inv), groundReflectance.ToString("0.###", inv),
            weaPath,
        ];
        var bytes = await radiance.RunAsync("gendaymtx", args, workDir, null, cancellationToken).ConfigureAwait(false);

        var allHours = epw.Hours.Count;
        var expected = Mf1Patches * allHours * 3 * sizeof(float);
        if (bytes.Length != expected)
        {
            throw new InvalidDataException($"gendaymtx returned {bytes.Length} bytes; expected {expected}.");
        }

        var sky = FromGendaymtx(bytes, allHours, hourIndices);
        if (cachePath is not null)
        {
            Save(cachePath, sky);
        }

        return sky;
    }

    /// <summary>
    /// Parses binary float gendaymtx output (patch-major: for each patch, for each hour, RGB) and keeps the
    /// selected hours, weighted to illuminance.
    /// </summary>
    public static SkyMatrix FromGendaymtx(byte[] bytes, int allHours, int[] hourIndices)
    {
        var floats = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, floats, 0, floats.Length * sizeof(float));
        var patches = floats.Length / (allHours * 3);
        var values = new float[hourIndices.Length * patches];
        for (var p = 0; p < patches; p++)
        {
            for (var k = 0; k < hourIndices.Length; k++)
            {
                var o = ((p * allHours) + hourIndices[k]) * 3;
                values[(k * patches) + p] = ToIlluminanceWeight(floats[o], floats[o + 1], floats[o + 2]);
            }
        }

        return new SkyMatrix(values, hourIndices, patches);
    }

    private static string CacheKey(string epwPath, int[] hours, double north, double ground)
    {
        using var sha = SHA256.Create();
        var inv = CultureInfo.InvariantCulture;
        var header = Encoding.UTF8.GetBytes($"v{CacheVersion}|mf1|north={north.ToString("R", inv)}|ground={ground.ToString("R", inv)}|");
        sha.TransformBlock(header, 0, header.Length, null, 0);
        var epwBytes = File.ReadAllBytes(epwPath);
        sha.TransformBlock(epwBytes, 0, epwBytes.Length, null, 0);
        var hourBytes = new byte[hours.Length * sizeof(int)];
        Buffer.BlockCopy(hours, 0, hourBytes, 0, hourBytes.Length);
        sha.TransformFinalBlock(hourBytes, 0, hourBytes.Length);
        return Convert.ToHexString(sha.Hash!)[..24].ToLowerInvariant();
    }

    private static void Save(string path, SkyMatrix sky)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var w = new BinaryWriter(File.Create(tmp)))
        {
            w.Write(sky.Patches);
            w.Write(sky.HourCount);
            var bytes = new byte[sky.Values.Length * sizeof(float)];
            Buffer.BlockCopy(sky.Values, 0, bytes, 0, bytes.Length);
            w.Write(bytes);
        }

        File.Move(tmp, path, overwrite: true);
    }

    private static SkyMatrix? TryLoad(string path, int[] hourIndices)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        using var r = new BinaryReader(File.OpenRead(path));
        var patches = r.ReadInt32();
        var hours = r.ReadInt32();
        if (hours != hourIndices.Length)
        {
            return null;
        }

        var bytes = r.ReadBytes(patches * hours * sizeof(float));
        var values = new float[patches * hours];
        Buffer.BlockCopy(bytes, 0, values, 0, bytes.Length);
        return new SkyMatrix(values, hourIndices, patches);
    }
}

/// <summary>Converts EPW data to the Radiance .wea format read by gendaymtx.</summary>
public static class WeaWriter
{
    public static string ToWea(EpwFile epw)
    {
        var inv = CultureInfo.InvariantCulture;
        var loc = epw.Location;
        var sb = new StringBuilder();

        // .wea uses degrees west as positive for longitude and time zone (time zone in degrees: 15 per hour).
        sb.AppendLine(inv, $"place {loc.City.Replace(' ', '_')}");
        sb.AppendLine(inv, $"latitude {loc.Latitude:0.####}");
        sb.AppendLine(inv, $"longitude {-loc.Longitude:0.####}");
        sb.AppendLine(inv, $"time_zone {-loc.TimeZone * 15:0.##}");
        sb.AppendLine(inv, $"site_elevation {loc.Elevation:0.#}");
        sb.AppendLine("weather_data_file_units 1");

        foreach (var h in epw.Hours)
        {
            // EPW hour n covers (n-1):00 to n:00; use the middle of the hour.
            sb.AppendLine(inv, $"{h.Month} {h.Day} {h.Hour - 0.5:0.0} {h.DirectNormalIrradiance:0.#} {h.DiffuseHorizontalIrradiance:0.#}");
        }

        return sb.ToString();
    }
}
