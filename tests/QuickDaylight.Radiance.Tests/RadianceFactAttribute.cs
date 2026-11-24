using QuickDaylight.Radiance;

namespace QuickDaylight.Radiance.Tests;

/// <summary>A fact that is skipped when the Radiance binaries are not installed (e.g. on CI).</summary>
public sealed class RadianceFactAttribute : FactAttribute
{
    public RadianceFactAttribute()
    {
        if (RadianceLocator.Find() is null)
        {
            Skip = "Radiance binaries not found. Run tools/fetch-binaries.ps1 or set QUICKDAYLIGHT_RADIANCE.";
        }
    }
}
