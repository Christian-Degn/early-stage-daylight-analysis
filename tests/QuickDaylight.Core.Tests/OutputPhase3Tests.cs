using System.IO.Compression;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Core.Tests;

public class HeatmapRegionTests
{
    private static HashSet<(int C, int R)> Cells(params (int, int)[] cells) => cells.ToHashSet();

    [Fact]
    public void Single_cell_is_one_square()
    {
        var loop = Assert.Single(HeatmapRegions.Trace(Cells((0, 0))));
        Assert.Equal(4, loop.Count);
        Assert.Equal(1.0, BandRegion.SignedArea(loop.Select(v => new Core.Geometry.Point2(v.X, v.Y)).ToList()));
    }

    [Fact]
    public void Rectangle_of_cells_is_one_loop_with_four_corners()
    {
        var cells = Cells((0, 0), (1, 0), (2, 0), (0, 1), (1, 1), (2, 1));
        var loop = Assert.Single(HeatmapRegions.Trace(cells));
        Assert.Equal(4, loop.Count);
    }

    [Fact]
    public void L_shape_has_six_corners()
    {
        var loop = Assert.Single(HeatmapRegions.Trace(Cells((0, 0), (1, 0), (0, 1))));
        Assert.Equal(6, loop.Count);
    }

    [Fact]
    public void Ring_has_outer_loop_and_hole()
    {
        var cells = new HashSet<(int, int)>();
        for (var c = 0; c < 3; c++)
        {
            for (var r = 0; r < 3; r++)
            {
                if ((c, r) != (1, 1))
                {
                    cells.Add((c, r));
                }
            }
        }

        var loops = HeatmapRegions.Trace(cells).Select(l => l.Select(v => new Core.Geometry.Point2(v.X, v.Y)).ToList()).ToList();
        Assert.Equal(2, loops.Count);
        Assert.Contains(loops, l => BandRegion.SignedArea(l) == 9);
        Assert.Contains(loops, l => BandRegion.SignedArea(l) == -1);
    }

    [Fact]
    public void Cells_touching_at_a_corner_give_two_simple_loops()
    {
        var loops = HeatmapRegions.Trace(Cells((0, 0), (1, 1)));
        Assert.Equal(2, loops.Count);
        Assert.All(loops, l => Assert.Equal(4, l.Count));
    }

    [Fact]
    public void Bands_are_split_and_scaled_to_metres()
    {
        // Two cells at DA 0.95 (top band), one at 0.05 (bottom band), spacing 0.5 m from origin (10, 20).
        var regions = HeatmapRegions.Build([(0, 0, 0.95), (1, 0, 0.95), (2, 0, 0.05)], 10, 20, 0.5);
        Assert.Equal(2, regions.Count);
        var low = regions.Single(r => r.Band.Index == 0);
        var high = regions.Single(r => r.Band.Index == 9);
        Assert.Equal(0.25, low.Area, 9);
        Assert.Equal(0.5, high.Area, 9);
        Assert.Contains(high.Loops[0], p => p.X == 10 && p.Y == 20);
        Assert.Contains(low.Loops[0], p => p.X == 11.5 && p.Y == 20.5);
    }

    [Fact]
    public void Inset_separates_loops_that_touch_at_a_corner()
    {
        // Same band at (0,0) and (1,1): without inset both loops contain vertex (1,1).
        var region = Assert.Single(HeatmapRegions.Build([(0, 0, 0.9), (1, 1, 0.9)], 0, 0, 0.5, 0.001));
        Assert.Equal(2, region.Loops.Count);
        var a = region.Loops[0].ToHashSet();
        Assert.DoesNotContain(region.Loops[1], p => a.Contains(p));
        Assert.All(region.Loops, l => Assert.Equal(0.25 - (4 * 0.5 * 0.001) + (4 * 0.001 * 0.001), BandRegion.SignedArea(l), 9));
    }

    [Fact]
    public void Inset_pulls_outer_loop_in_and_pushes_hole_out()
    {
        var cells = new List<(int, int, double)>();
        for (var c = 0; c < 3; c++)
        {
            for (var r = 0; r < 3; r++)
            {
                if ((c, r) != (1, 1))
                {
                    cells.Add((c, r, 0.9));
                }
            }
        }

        var region = Assert.Single(HeatmapRegions.Build(cells, 0, 0, 1, 0.01));
        Assert.Contains(region.Loops, l => Math.Abs(BandRegion.SignedArea(l) - (2.98 * 2.98)) < 1e-9);
        Assert.Contains(region.Loops, l => Math.Abs(BandRegion.SignedArea(l) + (1.02 * 1.02)) < 1e-9);
    }

    [Fact]
    public void Area_is_preserved_for_a_random_grid()
    {
        var rnd = new Random(1);
        var cells = Enumerable.Range(0, 400).Select(i => (i % 20, i / 20, rnd.NextDouble())).ToList();
        var regions = HeatmapRegions.Build(cells, 0, 0, 0.5);
        Assert.Equal(400 * 0.25, regions.Sum(r => r.Area), 6);
        Assert.Equal(cells.Count, regions.Sum(r => (int)Math.Round(r.Area / 0.25)));
    }
}

public class ResultChangeTests
{
    [Theory]
    [InlineData(null, null, "Passed", 70, "new")]
    [InlineData("Uncertain", 55, "Passed", 62, "Uncertain → Passed")]
    [InlineData("Passed", 70, "Passed", 74, "+4 points")]
    [InlineData("Passed", 70, "Passed", 70, "")]
    [InlineData("Passed", 70, "", null, "Passed → –")]
    public void Describes_the_change(string? prevCat, int? prevSda, string? cat, int? sda, string expected) =>
        Assert.Equal(expected, ResultChange.Describe(prevCat, prevSda, cat, sda));
}

public class XlsxWriterTests
{
    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(27, "AB")]
    public void Column_letters(int index, string expected) => Assert.Equal(expected, XlsxWriter.Column(index));

    [Fact]
    public void Writes_a_valid_package_with_strings_and_numbers()
    {
        using var ms = new MemoryStream();
        XlsxWriter.Write(ms, "Dagslys", ["Rum", "sDA"], [["D.1.14 Kantine & køkken", 95], ["<tom>", null]]);
        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.NotNull(zip.GetEntry("xl/workbook.xml"));
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var xml = reader.ReadToEnd();
        System.Xml.Linq.XDocument.Parse(xml); // well-formed
        Assert.Contains("D.1.14 Kantine &amp; køkken", xml);
        Assert.Contains("<v>95</v>", xml);
        Assert.Contains("&lt;tom&gt;", xml);
    }
}

/// <summary>
/// Checks heatmap loops from a real results.json (set QD_RESULTS to its path; skipped otherwise): within each
/// region no two loops may touch or cross, and no edge may be shorter than Revit's 1/256 ft tolerance.
/// </summary>
public class HeatmapRealDataTests
{
    [Fact]
    public void Regions_from_real_results_are_valid_for_revit()
    {
        var path = Environment.GetEnvironmentVariable("QD_RESULTS");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return;
        }

        var run = Core.Jobs.RunResult.Load(path);
        var regions = 0;
        foreach (var space in run.Spaces)
        {
            foreach (var region in HeatmapRegions.Build(space))
            {
                regions++;
                var segments = region.Loops.SelectMany((l, li) => l.Select((p, i) => (Loop: li, A: p, B: l[(i + 1) % l.Count]))).ToList();
                Assert.All(segments, s => Assert.True(Math.Abs(s.A.X - s.B.X) + Math.Abs(s.A.Y - s.B.Y) > 0.3048 / 256, $"{space.Name}: short edge"));
                for (var i = 0; i < segments.Count; i++)
                {
                    for (var j = i + 1; j < segments.Count; j++)
                    {
                        if (segments[i].Loop != segments[j].Loop)
                        {
                            Assert.False(Touch(segments[i].A, segments[i].B, segments[j].A, segments[j].B), $"{space.Name} {region.Band.TypeName}: loops touch");
                        }
                    }
                }
            }
        }

        Assert.True(regions > 0);
    }

    [Fact]
    public void Real_results_without_inset_have_touching_loops()
    {
        // Documents the bug the inset fixes (first Revit test of the heatmap).
        var path = Environment.GetEnvironmentVariable("QD_RESULTS");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return;
        }

        var run = Core.Jobs.RunResult.Load(path);
        var touching = 0;
        foreach (var space in run.Spaces)
        {
            foreach (var region in HeatmapRegions.Build(space, inset: 0))
            {
                var points = region.Loops.SelectMany((l, li) => l.Select(p => (li, p))).ToList();
                touching += points.GroupBy(x => x.p).Count(g => g.Select(x => x.li).Distinct().Count() > 1);
            }
        }

        Assert.True(touching > 0, "expected corner-touching loops without inset");
    }

    // Axis-aligned segments: touch if their bounding boxes overlap (inclusive).
    private static bool Touch(Core.Geometry.Point2 a, Core.Geometry.Point2 b, Core.Geometry.Point2 c, Core.Geometry.Point2 d) =>
        Math.Max(Math.Min(a.X, b.X), Math.Min(c.X, d.X)) <= Math.Min(Math.Max(a.X, b.X), Math.Max(c.X, d.X)) + 1e-9
        && Math.Max(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)) <= Math.Min(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)) + 1e-9;
}
