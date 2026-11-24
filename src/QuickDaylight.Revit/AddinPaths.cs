using System.IO;
using System.Reflection;
using QuickDaylight.Radiance;

namespace QuickDaylight.Revit;

/// <summary>Locations of the files shipped with the add-in (see the package layout in the .csproj).</summary>
internal static class AddinPaths
{
    public static string AddinFolder { get; } =
        Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory;

    public static string WorkerExe => Path.Combine(AddinFolder, "Worker", "QuickDaylight.Worker.exe");

    public static string DefaultWeatherFile => Path.Combine(AddinFolder, "Worker", "weather", "DRY_2001-2010.epw");

    public static string SharedParameterFile => Path.Combine(AddinFolder, "resources", "Dagslysberegning_shared_parameters.txt");

    public static string SpaceTagFamily => Path.Combine(AddinFolder, "resources", "ING_Tag_Space_2,0_Dagslys.rfa");

    /// <summary>Radiance shipped next to the add-in (bin\radiance), or the QUICKDAYLIGHT_RADIANCE override.</summary>
    public static string? RadianceRoot => RadianceLocator.Find(AddinFolder);

    public static string Version =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString()
        ?? "?";
}
