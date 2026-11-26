using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Jobs;

namespace QuickDaylight.Core.Tests;

public class GridAndGeometryTests
{
    private static Polygon2 Rect(double w, double d) => new([new(0, 0), new(w, 0), new(w, d), new(0, d)]);

    [Fact]
    public void Shoebox_grid_live_has_60_points_inside_edge_zone()
    {
        // 4 × 6 m, 0.5 m cells → centres at 0.25, 0.75, …; 0.5 m edge zone removes the outer ring.
        var grid = SensorGrid.Create(Rect(4, 6), 0, 0.5, 0.5);
        Assert.Equal(6 * 10, grid.Points.Count);
        Assert.All(grid.Points, p =>
        {
            Assert.InRange(p.X, 0.5, 3.5);
            Assert.InRange(p.Y, 0.5, 5.5);
            Assert.Equal(0.5, p.Z);
        });
    }

    [Fact]
    public void Shoebox_grid_verify_has_points_on_quarter_metre_grid()
    {
        var grid = SensorGrid.Create(Rect(4, 6), 0, 0.85, 0.25);
        // Centres at 0.125 + k·0.25; kept from 0.625 to 3.375 (12) and 0.625 to 5.375 (20).
        Assert.Equal(12 * 20, grid.Points.Count);
        Assert.Equal(0.85, grid.Points[0].Z);
    }

    [Fact]
    public void L_shaped_room_keeps_only_points_inside()
    {
        var l = new Polygon2([new(0, 0), new(6, 0), new(6, 3), new(3, 3), new(3, 6), new(0, 6)]);
        Assert.Equal(27, l.Area);
        var grid = SensorGrid.Create(l, 0, 0.5, 0.5, 0);
        Assert.Equal(108, grid.Points.Count); // 27 m² / 0.25 m²
        Assert.DoesNotContain(grid.Points, p => p.X > 3 && p.Y > 3);
    }

    [Fact]
    public void Edge_offset_zero_keeps_all_cells()
    {
        Assert.Equal(96, SensorGrid.Create(Rect(4, 6), 0, 0.5, 0.5, 0).Points.Count);
    }

    [Fact]
    public void Subtracting_opening_preserves_area()
    {
        var wall = new Rect(0, 0, 4, 2.6);
        var opening = new Rect(0.8, 0.9, 3.2, 2.4);
        var parts = RectOps.Subtract(wall, [opening]);
        Assert.Equal(wall.Area - opening.Area, parts.Sum(r => r.Area), 9);
        Assert.Equal(4, parts.Count);
    }

    [Fact]
    public void Frame_border_gives_requested_glass_fraction()
    {
        var b = ShoeboxBuilder.FrameBorder(2.4, 1.5, 0.8);
        Assert.Equal(0.8 * 2.4 * 1.5, (2.4 - (2 * b)) * (1.5 - (2 * b)), 9);
    }

    [Fact]
    public void Shoebox_has_glass_of_expected_area()
    {
        var (surfaces, space, materials) = ShoeboxBuilder.Build(new ShoeboxDefinition());
        var glass = surfaces.Single(s => s.Name == "glass");
        var xs = glass.Vertices.Select(v => v[0]).ToList();
        var zs = glass.Vertices.Select(v => v[2]).ToList();
        Assert.Equal(2.88, (xs.Max() - xs.Min()) * (zs.Max() - zs.Min()), 4);
        Assert.Equal(24, space.FloorPolygon().Area, 9);
        Assert.Single(materials);
    }

    [Fact]
    public void Shoebox_without_window_has_no_glass()
    {
        var (surfaces, _, _) = ShoeboxBuilder.Build(new ShoeboxDefinition { WindowWidth = 0 });
        Assert.DoesNotContain(surfaces, s => s.Name == "glass");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Inset_moves_l_shape_inward_for_either_orientation(bool clockwise)
    {
        // L-shape with a collinear point and a repeated closing vertex.
        List<Point2> pts = [new(0, 0), new(2, 0), new(4, 0), new(4, 2), new(2, 2), new(2, 4), new(0, 4), new(0, 0)];
        if (clockwise)
        {
            pts.Reverse();
        }

        var inset = new Polygon2(pts).Inset(0.1);
        Assert.Equal(7, inset.Count);
        var poly = new Polygon2(inset);
        Assert.Equal((4 * 2) + (2 * 2) - (2 * 0.1 * 4) - (2 * 0.1 * 4) + (4 * 0.01) + 0.0, poly.Area, 1);
        Assert.Contains(inset, p => Math.Abs(p.X - 0.1) < 1e-9 && Math.Abs(p.Y - 0.1) < 1e-9);
        Assert.Contains(inset, p => Math.Abs(p.X - 1.9) < 1e-9 && Math.Abs(p.Y - 1.9) < 1e-9); // reflex corner moves away from the notch
        Assert.All(inset, p => Assert.True(new Polygon2(pts).Contains(p)));
    }
}
