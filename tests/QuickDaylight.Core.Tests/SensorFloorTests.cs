using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Geometry;

namespace QuickDaylight.Core.Tests;

public class SensorFloorTests
{
    private static Polygon2 Rectangle(double x0, double y0, double x1, double y1) =>
        new([new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)]);

    private static readonly Polygon2 Room = Rectangle(0, 0, 4, 6);
    private static HorizontalFloorFace Full(double z) => new(z, Room);

    [Fact]
    public void Dominant_floor_verified_over_structure_and_a_small_edge_sliver()
    {
        var result = SensorFloorResolver.Resolve(Room, 22.10,
            [Full(22.50), new(22.28, Rectangle(0, 0, 0.05, 0.10))],
            [Full(22.50), Full(22.28), Full(25.50)]);

        Assert.Equal(SensorFloorSource.VerifiedBoundedFloor, result.Source);
        Assert.Equal(22.50, result.Elevation, 3);
        Assert.All(SensorGrid.Create(Room, result.Elevation, 0.50, 0.25).Points,
            point => Assert.Equal(23.00, point.Z, 3));
    }

    [Fact]
    public void Missing_floor_finish_does_not_replace_the_bounded_floor_with_the_slab()
    {
        var result = SensorFloorResolver.Resolve(Room, 26.90, [Full(26.90)], [Full(26.68)]);

        Assert.Equal(SensorFloorSource.BoundedFloorMismatch, result.Source);
        Assert.Equal(26.90, result.BoundedElevation);
        Assert.Equal(26.68, result.PhysicalElevation);
        Assert.All(SensorGrid.Create(Room, result.Elevation, 0.50, 0.25).Points,
            point => Assert.Equal(27.40, point.Z, 3));
    }

    [Fact]
    public void Overlapping_bounded_faces_choose_the_bottom()
    {
        var result = SensorFloorResolver.Resolve(Room, 26.90, [Full(27.10), Full(26.90)], [Full(26.90)]);

        Assert.Equal(SensorFloorSource.VerifiedBoundedFloor, result.Source);
        Assert.Equal(26.90, result.Elevation);
    }

    [Fact]
    public void Missing_bounded_geometry_uses_room_specific_physical_face()
    {
        var result = SensorFloorResolver.Resolve(Room, 22.10, [],
            [new(22.55, Rectangle(4, 0, 8, 6)), Full(22.50), Full(25.50)]);

        Assert.Equal(SensorFloorSource.PhysicalFloorFallback, result.Source);
        Assert.Equal(22.50, result.Elevation);
    }

    [Fact]
    public void Unverified_bounded_geometry_preserves_the_bounded_elevation()
    {
        var result = SensorFloorResolver.Resolve(Room, 22.10, [Full(22.50)], [Full(25.50)]);

        Assert.Equal(SensorFloorSource.UnverifiedBoundedFloor, result.Source);
        Assert.Null(result.PhysicalElevation);
        Assert.Equal(22.50, result.Elevation);
    }

    [Fact]
    public void Substantially_split_floors_do_not_yield_a_verified_single_height()
    {
        HorizontalFloorFace[] floors = [new(22.10, Rectangle(0, 0, 2, 6)), new(22.50, Rectangle(2, 0, 4, 6))];
        var result = SensorFloorResolver.Resolve(Room, 22.10, floors, floors);

        Assert.Equal(SensorFloorSource.SpaceBaseFallback, result.Source);
        Assert.Null(result.PhysicalElevation);
        Assert.Null(result.BoundedElevation);
        Assert.Equal(22.10, result.Elevation);
    }
}
