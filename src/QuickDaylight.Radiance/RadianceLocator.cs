namespace QuickDaylight.Radiance;

/// <summary>
/// Finds the Radiance binaries. They are not committed to git; run tools/fetch-binaries.ps1 to download them.
/// Lookup order: the QUICKDAYLIGHT_RADIANCE environment variable, then bin/radiance in the repository
/// (searched upwards from the application base directory).
/// </summary>
public static class RadianceLocator
{
    public const string EnvironmentVariable = "QUICKDAYLIGHT_RADIANCE";

    /// <summary>Returns the Radiance install folder (the one holding bin/rcontrib.exe), or null if not found.</summary>
    public static string? Find()
    {
        var fromEnv = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv) && IsRadianceFolder(fromEnv))
        {
            return fromEnv;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "bin", "radiance");
            if (IsRadianceFolder(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool IsRadianceFolder(string folder) =>
        File.Exists(Path.Combine(folder, "bin", "rcontrib.exe"));
}
