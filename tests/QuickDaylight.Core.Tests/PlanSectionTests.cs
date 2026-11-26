using System.Numerics;
using QuickDaylight.Core.Geometry;

namespace QuickDaylight.Core.Tests;

public class PlanSectionTests
{
    [Fact]
    public void Wall_face_is_cut_into_one_segment()
    {
        // A 4 m long, 3 m high wall face along X at y = 2.
        List<Vector3> wall = [new(0, 2, 0), new(4, 2, 0), new(4, 2, 3), new(0, 2, 3)];
        var s = Assert.Single(PlanSection.Cut(wall, 1.0));
        Assert.Equal(4, Math.Abs(s.A.X - s.B.X), 6);
        Assert.All(new[] { s.A, s.B }, p => Assert.Equal(2, p.Y, 6));
    }

    [Fact]
    public void Surfaces_above_below_or_horizontal_give_nothing()
    {
        Assert.Empty(PlanSection.Cut([new(0, 0, 2), new(4, 0, 2), new(4, 0, 3), new(0, 0, 3)], 1.0));
        Assert.Empty(PlanSection.Cut([new(0, 0, 0), new(4, 0, 0), new(4, 4, 0), new(0, 4, 0)], 1.0));
        Assert.Empty(PlanSection.Cut([new(0, 0, 1), new(4, 0, 1), new(4, 4, 1)], 1.0));
    }

    [Fact]
    public void Concave_face_gives_two_segments_and_a_vertex_on_the_plane_counts_once()
    {
        // A U-shaped wall face (opening between x = 1 and 3 up to z = 2), cut at 1 m: two pieces.
        List<Vector3> u = [new(0, 0, 0), new(1, 0, 0), new(1, 0, 2), new(3, 0, 2), new(3, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)];
        var cut = PlanSection.Cut(u, 1.0).OrderBy(s => Math.Min(s.A.X, s.B.X)).ToList();
        Assert.Equal(2, cut.Count);
        Assert.Equal(1, Math.Abs(cut[0].A.X - cut[0].B.X), 6);
        Assert.Equal(1, Math.Abs(cut[1].A.X - cut[1].B.X), 6);

        // A dart whose reflex vertex lies exactly at the cut height: the cut runs 0.67 → 3.33 (touching at x = 2).
        var dart = PlanSection.Cut([new(0, 0, 0), new(2, 0, 1), new(4, 0, 0), new(2, 0, 3)], 1.0);
        Assert.Equal(8.0 / 3, dart.Sum(s => Math.Abs(s.A.X - s.B.X)), 6);
    }
}
