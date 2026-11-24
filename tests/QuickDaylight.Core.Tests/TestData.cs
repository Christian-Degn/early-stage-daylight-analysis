namespace QuickDaylight.Core.Tests;

internal static class TestData
{
    /// <summary>The bundled DRY 2001–2010 weather file, copied next to the test assembly.</summary>
    public static string DryEpw => Path.Combine(AppContext.BaseDirectory, "weather", "DRY_2001-2010.epw");
}
