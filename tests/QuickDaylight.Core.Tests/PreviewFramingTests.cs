using System.Numerics;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Materials;

namespace QuickDaylight.Core.Tests;

public sealed class PreviewFramingTests
{
    [Fact]
    public void Distant_context_does_not_move_the_building_orbit_target()
    {
        SurfaceDefinition[] surfaces =
        [
            new("building", "r500", [[0, 0, 0], [20, 0, 0], [20, 20, 10]]),
            new("distant", "r200", [[1000, 0, 0], [1020, 0, 0], [1020, 20, 10]]),
        ];
        SurfaceSource[] sources =
        [
            new("main", 1, "OST_Walls", "", "", "r500", false),
            new("context", 2, "OST_Walls", "", "", "r200", false) { ContextLinkId = "link" },
        ];

        var (building, scene) = PreviewFraming.GetBounds(surfaces, sources);

        Assert.Equal(new Vector3(10, 10, 5), building.Center);
        Assert.Equal(new Vector3(510, 10, 5), scene.Center);
        Assert.True(PreviewFraming.DistanceToFit(scene, 45, 1200, 800) >
                    20 * PreviewFraming.DistanceToFit(building, 45, 1200, 800));
        Assert.True(PreviewFraming.DistanceToFit(building, 45, 1200, 400) >
                    PreviewFraming.DistanceToFit(building, 45, 1200, 800));
    }
}
