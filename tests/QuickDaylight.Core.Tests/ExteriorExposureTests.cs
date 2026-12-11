using System.Numerics;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Simplifier;

namespace QuickDaylight.Core.Tests;

public class ExteriorExposureTests
{
    [Fact]
    public void SeparatesExteriorShellFromInteriorFacesEvenWithGlazing()
    {
        var surfaces = SimplifierRules.Box("shell", Br18.InteriorWall, Vector3.Zero, new(8, 6, 3));
        surfaces[2] = surfaces[2] with { MaterialId = Br18.DefaultGlass };
        var interior = SimplifierRules.Box("partition", Br18.InteriorWall, new(3, 0, 0), new(3.2f, 6, 3));
        surfaces.Add(interior.Single(s => s.Name == "partition_west"));
        surfaces.Add(interior.Single(s => s.Name == "partition_east"));
        surfaces.Add(new Surface("ceiling_finish", Br18.Ceiling,
            [new(0.1f, 0.1f, 2.9f), new(0.1f, 5.9f, 2.9f), new(7.9f, 5.9f, 2.9f), new(7.9f, 0.1f, 2.9f)]));

        var exposure = new ExteriorExposure(surfaces);

        Assert.Equal(0.20, Br18.DefaultReflectance(Br18.ExteriorWall));
        Assert.True(exposure.IsExterior(surfaces.FindIndex(s => s.Name == "shell_top")));
        Assert.True(exposure.IsExterior(surfaces.FindIndex(s => s.Name == "shell_east")));
        Assert.False(exposure.IsExterior(surfaces.FindIndex(s => s.Name == "partition_west"), twoSided: true));
        Assert.False(exposure.IsExterior(surfaces.FindIndex(s => s.Name == "partition_east"), twoSided: true));
        Assert.False(exposure.IsExterior(surfaces.FindIndex(s => s.Name == "ceiling_finish")));
    }

    [Fact]
    public void IgnoresFacesThatLookIntoAnotherSolid()
    {
        var surfaces = SimplifierRules.Box("wall", Br18.InteriorWall, Vector3.Zero, new(0.3f, 10, 4));
        surfaces.AddRange(SimplifierRules.Box("building", Br18.InteriorWall, new(0.3f, 0, 0), new(6, 10, 4)));
        var exposure = new ExteriorExposure(surfaces);

        Assert.True(exposure.IsExterior(surfaces.FindIndex(s => s.Name == "wall_west")));
        Assert.False(exposure.IsExterior(surfaces.FindIndex(s => s.Name == "wall_east")));
    }
}
