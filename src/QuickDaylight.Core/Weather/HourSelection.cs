namespace QuickDaylight.Core.Weather;

/// <summary>EPW field used to rank the hours of the year.</summary>
public enum HourRankingKey
{
    /// <summary>Global horizontal illuminance; falls back to irradiance if the file lacks illuminance data.</summary>
    GlobalHorizontalIlluminance,

    /// <summary>Global horizontal irradiance.</summary>
    GlobalHorizontalIrradiance,
}

/// <summary>
/// Selects the brightest half of the year's hours (BR18 / DS/EN 17037 as used by INGENIØR'NE).
/// </summary>
public static class HourSelection
{
    /// <summary>Half of 8760 hours.</summary>
    public const int DefaultHourCount = 4380;

    /// <summary>
    /// Returns the 0-based indices of the <paramref name="count"/> brightest hours, in chronological order.
    /// Ties are broken by hour index (earlier first), so the result is deterministic and always has exactly
    /// <paramref name="count"/> entries.
    /// </summary>
    public static int[] SelectBrightestHours(
        IReadOnlyList<EpwHour> hours,
        HourRankingKey key = HourRankingKey.GlobalHorizontalIlluminance,
        int count = DefaultHourCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > hours.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(count), $"Cannot select {count} of {hours.Count} hours.");
        }

        var effectiveKey = EffectiveKey(hours, key);
        Func<EpwHour, double> value = effectiveKey == HourRankingKey.GlobalHorizontalIlluminance
            ? h => h.GlobalHorizontalIlluminance
            : h => h.GlobalHorizontalIrradiance;

        return hours
            .OrderByDescending(value)
            .ThenBy(h => h.Index)
            .Take(count)
            .Select(h => h.Index)
            .Order()
            .ToArray();
    }

    /// <summary>The key actually used: illuminance falls back to irradiance if any hour lacks illuminance data.</summary>
    public static HourRankingKey EffectiveKey(IReadOnlyList<EpwHour> hours, HourRankingKey key) =>
        key == HourRankingKey.GlobalHorizontalIlluminance && hours.Any(h => !h.HasIlluminance)
            ? HourRankingKey.GlobalHorizontalIrradiance
            : key;
}
