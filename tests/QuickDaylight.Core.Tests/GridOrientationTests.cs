using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Core.Tests;

public class GridOrientationTests
{
    private static Polygon2 RotatedRect(double w, double h, double degrees, double cx = 100, double cy = 50)
    {
        var f = new GridFrame(degrees);
        return new Polygon2(new[] { (0.0, 0.0), (w, 0.0), (w, h), (0.0, h) }
            .Select(p => f.ToWorld(p.Item1, p.Item2)).Select(p => new Point2(p.X + cx, p.Y + cy)).ToList());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(-30)]
    [InlineData(120)]
    public void Dominant_direction_of_a_rotated_rectangle(double degrees)
    {
        var expected = ((degrees % 90) + 90) % 90;
        Assert.Equal(expected, GridOrientation.Dominant(RotatedRect(6, 4, degrees)), 3);
    }

    [Fact]
    public void Axis_aligned_room_keeps_angle_zero() => Assert.Equal(0, GridOrientation.Dominant(RotatedRect(6, 4, 0.2)));

    [Fact]
    public void Long_walls_win_over_a_short_chamfer()
    {
        // 8 x 4 room with one 45 degree corner cut of 0.5 m.
        var floor = new Polygon2([new(0, 0), new(8, 0), new(8, 3.5), new(7.5, 4), new(0, 4)]);
        Assert.Equal(0, GridOrientation.Dominant(floor));
    }

    [Fact]
    public void Rotated_room_gets_the_same_points_as_an_axis_aligned_one()
    {
        var straight = SensorGrid.Create(RotatedRect(4, 6, 0), 0, 0.5, 0.5);
        var rotated = SensorGrid.Create(RotatedRect(4, 6, 33), 0, 0.5, 0.5);
        Assert.Equal(33, rotated.AngleDegrees, 3);
        Assert.Equal(straight.Points.Count, rotated.Points.Count);
        Assert.Equal(6 * 10, rotated.Points.Count);
    }

    [Fact]
    public void Heatmap_of_a_rotated_room_is_one_clean_rectangle()
    {
        var grid = SensorGrid.Create(RotatedRect(4, 6, 33), 0, 0.5, 0.5, 0);
        var regions = HeatmapRegions.Build(grid.Points.Select(p => (p.Column, p.Row, 0.9)), grid.OriginX, grid.OriginY, grid.Spacing, 0, grid.AngleDegrees);
        var loop = Assert.Single(Assert.Single(regions).Loops);
        Assert.Equal(4, loop.Count);
        Assert.Equal(24, BandRegion.SignedArea(loop), 6);
    }

    [Fact]
    public void Stored_cell_centre_matches_the_sensor_point()
    {
        var grid = SensorGrid.Create(RotatedRect(4, 6, 33), 0, 0.5, 0.5);
        var p = grid.Points[7];
        var stored = new StoredResult { Spacing = grid.Spacing, OriginX = grid.OriginX, OriginY = grid.OriginY, Angle = grid.AngleDegrees };
        var c = stored.Centre(p.Column, p.Row);
        Assert.Equal(p.X, c.X, 6);
        Assert.Equal(p.Y, c.Y, 6);
    }
}
