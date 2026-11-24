using System.Globalization;

namespace QuickDaylight.Core.Weather;

/// <summary>Site data from the EPW LOCATION line.</summary>
public sealed record EpwLocation(
    string City,
    string Country,
    double Latitude,
    double Longitude,
    double TimeZone,
    double Elevation);

/// <summary>One hourly EPW record (only the fields this tool uses).</summary>
/// <param name="Index">0-based hour of the year (0..8759).</param>
/// <param name="Hour">EPW hour 1..24; hour 1 covers 00:00–01:00.</param>
public sealed record EpwHour(
    int Index,
    int Month,
    int Day,
    int Hour,
    double GlobalHorizontalIrradiance,
    double DirectNormalIrradiance,
    double DiffuseHorizontalIrradiance,
    double GlobalHorizontalIlluminance)
{
    /// <summary>EPW "missing" value for illuminance fields.</summary>
    public const double MissingIlluminance = 999900;

    public bool HasIlluminance => GlobalHorizontalIlluminance < MissingIlluminance;
}

/// <summary>Minimal EnergyPlus weather (EPW) file reader.</summary>
public sealed class EpwFile
{
    public const int HoursPerYear = 8760;
    private const int HeaderLines = 8;

    private EpwFile(EpwLocation location, IReadOnlyList<EpwHour> hours)
    {
        Location = location;
        Hours = hours;
    }

    public EpwLocation Location { get; }

    public IReadOnlyList<EpwHour> Hours { get; }

    public static EpwFile Load(string path)
    {
        using var reader = new StreamReader(path);
        return Parse(reader);
    }

    public static EpwFile Parse(TextReader reader)
    {
        var header = new List<string>();
        for (var i = 0; i < HeaderLines; i++)
        {
            header.Add(reader.ReadLine() ?? throw new FormatException("EPW file ends inside the header."));
        }

        if (!header[0].StartsWith("LOCATION", StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException("EPW file does not start with a LOCATION line.");
        }

        var loc = header[0].Split(',');
        var location = new EpwLocation(
            City: loc[1],
            Country: loc[3],
            Latitude: ParseDouble(loc[6]),
            Longitude: ParseDouble(loc[7]),
            TimeZone: ParseDouble(loc[8]),
            Elevation: ParseDouble(loc[9]));

        var hours = new List<EpwHour>(HoursPerYear);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length == 0)
            {
                continue;
            }

            var f = line.Split(',');
            if (f.Length < 19)
            {
                throw new FormatException($"EPW data line {hours.Count + 1} has only {f.Length} fields.");
            }

            hours.Add(new EpwHour(
                Index: hours.Count,
                Month: int.Parse(f[1], CultureInfo.InvariantCulture),
                Day: int.Parse(f[2], CultureInfo.InvariantCulture),
                Hour: int.Parse(f[3], CultureInfo.InvariantCulture),
                GlobalHorizontalIrradiance: ParseDouble(f[13]),
                DirectNormalIrradiance: ParseDouble(f[14]),
                DiffuseHorizontalIrradiance: ParseDouble(f[15]),
                GlobalHorizontalIlluminance: ParseDouble(f[16])));
        }

        if (hours.Count != HoursPerYear)
        {
            throw new FormatException($"EPW file has {hours.Count} hourly records; expected {HoursPerYear}.");
        }

        return new EpwFile(location, hours);
    }

    private static double ParseDouble(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
}
