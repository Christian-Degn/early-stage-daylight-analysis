namespace QuickDaylight.Radiance.Tests;

public class RadianceLocatorTests
{
    [RadianceFact]
    public void Find_returns_folder_with_rcontrib()
    {
        var folder = RadianceLocator.Find();
        Assert.NotNull(folder);
        Assert.True(File.Exists(Path.Combine(folder, "bin", "rcontrib.exe")));
    }
}
