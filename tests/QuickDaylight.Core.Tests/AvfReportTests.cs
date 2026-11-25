using QuickDaylight.Core.Output;

namespace QuickDaylight.Core.Tests;

public class StoredResultTests
{
    [Fact]
    public void Round_trips_through_json()
    {
        var r = new StoredResult { RunId = "r1", Preset = "Live", Spacing = 0.5, OriginX = 10, OriginY = 20, Z = 0.85, SdaPercent = 55, Category = "Uncertain", Cells = [0, 0, 950, 3, 2, 12] };
        var back = StoredResult.FromJson(r.ToJson())!;
        Assert.Equal(r.RunId, back.RunId);
        Assert.Equal(r.Cells, back.Cells);
        Assert.Equal([(0, 0, 0.95), (3, 2, 0.012)], back.CellValues().ToList());
        Assert.Equal(new Core.Geometry.Point2(11.75, 21.25), back.Centre(3, 2));
    }

    [Fact]
    public void Bad_json_gives_null()
    {
        Assert.Null(StoredResult.FromJson(""));
        Assert.Null(StoredResult.FromJson("{not json"));
    }

    [Fact]
    public void Json_is_compact()
    {
        var cells = Enumerable.Range(0, 200).SelectMany(i => new[] { i % 20, i / 20, 500 }).ToArray();
        var json = new StoredResult { Cells = cells }.ToJson();
        Assert.DoesNotContain("\n", json);
        Assert.True(json.Length < 3000, $"{json.Length} chars");
    }
}

public class CellOutlineTests
{
    [Fact]
    public void Ring_gives_one_patch_with_a_hole()
    {
        var cells = new List<(int, int)>();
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

        var patch = Assert.Single(CellOutlines.Build(cells, 0, 0, 1));
        Assert.Single(patch.Holes);
    }

    [Fact]
    public void Separate_groups_give_separate_patches()
    {
        var patches = CellOutlines.Build([(0, 0), (1, 0), (5, 5)], 0, 0, 0.5);
        Assert.Equal(2, patches.Count);
        Assert.All(patches, p => Assert.Empty(p.Holes));
    }

    [Fact]
    public void Island_inside_a_hole_is_its_own_patch()
    {
        // 5x5 ring of width 1 with a single cell in the middle.
        var cells = new List<(int, int)>();
        for (var c = 0; c < 5; c++)
        {
            for (var r = 0; r < 5; r++)
            {
                if (c == 0 || r == 0 || c == 4 || r == 4 || (c, r) == (2, 2))
                {
                    cells.Add((c, r));
                }
            }
        }

        var patches = CellOutlines.Build(cells, 0, 0, 1);
        Assert.Equal(2, patches.Count);
        Assert.Single(patches.Single(p => p.Holes.Count == 1).Holes);
    }
}

public class HtmlReportTests
{
    [Fact]
    public void Report_has_disclaimer_images_and_escaped_rows()
    {
        var html = HtmlReport.Build(new ReportData(
            "VEJ & Co",
            "ARK.rvt",
            new DateTimeOffset(2026, 11, 25, 15, 0, 0, TimeSpan.FromHours(1)),
            "Live, CPU, DRY_2001-2010.epw",
            0,
            [new ReportImage("Stue <plan>", "plan_01.png")],
            [
                new ReportRow("Stue", "D.1.14", "Kantine", "Arbejdsrum", 40, 6, 95, "Passed", "OK", "Live", "2026-11-25"),
                new ReportRow("Stue", "D.1.08", "WC", "Bolig", 3, null, null, "", "Excluded", "Live", ""),
            ]));
        Assert.Contains(Disclaimer.Text, html);
        Assert.Contains("VEJ &amp; Co", html);
        Assert.Contains("Stue &lt;plan&gt;", html);
        Assert.Contains("src=\"plan_01.png\"", html);
        Assert.Contains("<tr class=\"Passed\">", html);
        Assert.Contains("15.0", html); // glass/floor % = 6/40
        Assert.Contains("Passed: 1", html);
        Assert.Contains("Not analysed: 1", html);
    }
}
