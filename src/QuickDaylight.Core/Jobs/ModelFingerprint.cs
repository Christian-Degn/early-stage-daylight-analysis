using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace QuickDaylight.Core.Jobs;

/// <summary>
/// Fingerprints of what a result was computed on, so a result can be recognised as outdated when the model has
/// changed since (docs/DECISIONS.md 2026-11-26). Coordinates are rounded to 1 mm so the same model gives the
/// same fingerprint in every session.
/// </summary>
public static class ModelFingerprint
{
    // Results traced with the previous total-solar sky must be recalculated.
    private const string IlluminanceModel = "illuminance:visible-sky";

    /// <summary>
    /// The building as Radiance sees it: every surface with its material (reflectance / glass LT) and the north
    /// angle, with the illuminance model used to calculate results.
    /// </summary>
    public static string Building(JobDefinition job)
    {
        IEnumerable<string> lines = job.Surfaces
            .Select(s => s.AnalysisMaterial(job.IncludeBorrowedDaylight) + ":" + string.Join(";", s.Vertices.Select(Point)))
            .OrderBy(l => l, StringComparer.Ordinal);
        if (job.IncludeBorrowedDaylight)
        {
            lines = lines.Prepend("borrowed-daylight:on");
        }
        return Hash(lines.Prepend("north:" + Mm(job.NorthAngleDegrees * 1000)).Prepend(IlluminanceModel));
    }

    /// <summary>The room itself: floor outline and level, usage and merge group.</summary>
    public static string Room(SpaceDefinition space) =>
        Hash([
            string.Join(";", space.Floor.Select(p => Mm(p[0]) + "," + Mm(p[1]))),
            "z:" + Mm(space.FloorZ),
            "usage:" + space.Usage,
            "group:" + (space.Group ?? ""),
        ]);

    private static string Point(double[] v) => Mm(v[0]) + "," + Mm(v[1]) + "," + Mm(v[2]);

    private static string Mm(double metres) => Math.Round(metres * 1000).ToString("0", CultureInfo.InvariantCulture);

    private static string Hash(IEnumerable<string> lines)
    {
        using var sha = SHA256.Create();
        foreach (var line in lines)
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }

        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash!, 0, 12).ToLowerInvariant();
    }
}
