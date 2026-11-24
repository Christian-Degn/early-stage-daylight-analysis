namespace QuickDaylight.Core.Jobs;

/// <summary>Calculation preset: grid spacing and Radiance ambient parameters (brief section 3.3).</summary>
public sealed record Preset(string Name, double GridSpacing, string RadianceParameters)
{
    /// <summary>
    /// Tuned in phase 1 (see docs/DECISIONS.md): the brief's starting point "-ab 2 -ad 1024 -lw 1e-3" was about
    /// 20 percentage points below Verify on the shoebox; this setting is about 3 points below at ~1.7× the cost.
    /// </summary>
    public static Preset Live { get; } = new("Live", 0.5, "-ab 4 -ad 1024 -lw 2e-4");

    /// <summary>Matches the current Honeybee setup (ab 5, ad 5000, 250 mm grid).</summary>
    public static Preset Verify { get; } = new("Verify", 0.25, "-ab 5 -ad 5000 -lw 2e-4");

    public static IReadOnlyList<Preset> All { get; } = [Live, Verify];

    public static Preset Get(string name) =>
        All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Unknown preset '{name}'. Known: {string.Join(", ", All.Select(p => p.Name))}.");
}
