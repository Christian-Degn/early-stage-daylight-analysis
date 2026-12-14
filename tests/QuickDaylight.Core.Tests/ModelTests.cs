using System.Numerics;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Model;
using QuickDaylight.Core.Simplifier;
using QuickDaylight.Core.Spaces;

namespace QuickDaylight.Core.Tests;

public class SpaceSyncTests
{
    private static Polygon2 Square(double x, double y, double s) =>
        new([new(x, y), new(x + s, y), new(x + s, y + s), new(x, y + s)]);

    private static RoomInfo Room(string uid, string number, double x, double y = 0, double level = 0, string? name = null) =>
        new(uid, number, name ?? "Room " + number, level, new(x + 2, y + 2), 16, Square(x, y, 4));

    private static SpaceInfo Space(long id, string? uid, string number, double x, double y = 0, double level = 0, string? name = null, double area = 16) =>
        new(id, uid, number, name ?? "Room " + number, level, new(x + 2, y + 2), area);

    [Fact]
    public void New_rooms_are_created()
    {
        var plan = SpaceSyncPlanner.Plan([Room("a", "1.01", 0), Room("b", "1.02", 10)], []);
        Assert.All(plan, a => Assert.Equal(SyncActionKind.Create, a.Kind));
        Assert.Equal(2, plan.Count);
    }

    [Fact]
    public void UniqueId_match_wins_over_number_and_position()
    {
        // Room renumbered and moved; the Space still follows it by UniqueId.
        var plan = SpaceSyncPlanner.Plan([Room("a", "2.05", 20, name: "Stue")], [Space(1, "a", "1.01", 0)]);
        var action = Assert.Single(plan);
        Assert.Equal(SyncActionKind.Update, action.Kind);
        Assert.Contains("number", action.Changes);
        Assert.Contains("name", action.Changes);
        Assert.Contains("location", action.Changes);
    }

    [Fact]
    public void Unchanged_when_everything_matches()
    {
        var plan = SpaceSyncPlanner.Plan([Room("a", "1.01", 0)], [Space(1, "a", "1.01", 0)]);
        Assert.Equal(SyncActionKind.Unchanged, Assert.Single(plan).Kind);
    }

    [Fact]
    public void Space_inside_room_counts_as_same_location()
    {
        var space = Space(1, "a", "1.01", 0) with { Location = new(0.5, 3.5) };
        Assert.Equal(SyncActionKind.Unchanged, Assert.Single(SpaceSyncPlanner.Plan([Room("a", "1.01", 0)], [space])).Kind);
    }

    [Fact]
    public void Level_change_is_reported()
    {
        var plan = SpaceSyncPlanner.Plan([Room("a", "1.01", 0, level: 3)], [Space(1, "a", "1.01", 0, level: 0)]);
        Assert.Contains("level", Assert.Single(plan).Changes);
    }

    [Fact]
    public void Space_without_uid_is_adopted_by_position_and_area()
    {
        var plan = SpaceSyncPlanner.Plan([Room("a", "1.01", 0)], [Space(7, null, "", 0, name: "")]);
        var action = Assert.Single(plan);
        Assert.Equal(SyncActionKind.Adopt, action.Kind);
        Assert.Equal(7, action.Space!.Id);
    }

    [Fact]
    public void Space_with_stale_uid_is_adopted()
    {
        var plan = SpaceSyncPlanner.Plan([Room("new", "1.01", 0)], [Space(7, "deleted", "1.01", 0)]);
        Assert.Equal(SyncActionKind.Adopt, Assert.Single(plan).Kind);
    }

    [Fact]
    public void Fallback_ignores_area_when_the_space_lies_in_the_room()
    {
        // Spaces placed automatically by Revit may be bounded differently from the ARK room.
        var plan = SpaceSyncPlanner.Plan([Room("a", "1.01", 0)], [Space(7, null, "Space 9", 0, area: 30)]);
        Assert.Equal(SyncActionKind.Adopt, Assert.Single(plan).Kind);
    }

    [Fact]
    public void Fallback_needs_similar_area_without_room_outline()
    {
        var plan = SpaceSyncPlanner.Plan([Room("a", "1.01", 0) with { Floor = null }], [Space(7, null, "1.01", 0, area: 30)]);
        Assert.Contains(plan, a => a.Kind == SyncActionKind.Create);
        Assert.Contains(plan, a => a.Kind == SyncActionKind.Orphan);
    }

    [Fact]
    public void Fallback_needs_same_level()
    {
        var plan = SpaceSyncPlanner.Plan([Room("a", "1.01", 0, level: 3)], [Space(7, null, "1.01", 0, level: 0)]);
        Assert.Contains(plan, a => a.Kind == SyncActionKind.Create);
    }

    [Fact]
    public void Two_candidates_are_resolved_by_number()
    {
        var plan = SpaceSyncPlanner.Plan(
            [Room("a", "1.01", 0)],
            [Space(1, null, "1.99", 0), Space(2, null, "1.01", 0) with { Location = new(1, 1) }]);
        var adopt = Assert.Single(plan, a => a.Kind == SyncActionKind.Adopt);
        Assert.Equal(2, adopt.Space!.Id);
        Assert.Contains(plan, a => a.Kind == SyncActionKind.Orphan && a.Space!.Id == 1);
    }

    [Fact]
    public void Two_candidates_without_number_match_are_ambiguous()
    {
        var plan = SpaceSyncPlanner.Plan(
            [Room("a", "1.01", 0)],
            [Space(1, null, "x", 0), Space(2, null, "y", 0) with { Location = new(1, 1) }]);
        var action = Assert.Single(plan);
        Assert.Equal(SyncActionKind.Ambiguous, action.Kind);
        Assert.Equal(2, action.Candidates.Count);
    }

    [Fact]
    public void Space_of_deleted_room_is_orphan_and_kept()
    {
        var plan = SpaceSyncPlanner.Plan([], [Space(1, "gone", "1.01", 0)]);
        Assert.Equal(SyncActionKind.Orphan, Assert.Single(plan).Kind);
    }

    [Fact]
    public void Duplicate_uid_second_space_goes_to_fallback()
    {
        var plan = SpaceSyncPlanner.Plan([Room("a", "1.01", 0)], [Space(1, "a", "1.01", 0), Space(2, "a", "1.01", 0)]);
        Assert.Contains(plan, a => a.Kind == SyncActionKind.Unchanged && a.Space!.Id == 1);
        Assert.Contains(plan, a => a.Kind == SyncActionKind.Orphan && a.Space!.Id == 2);
    }

    [Theory]
    [InlineData(3.0, 1)]
    [InlineData(3.08, 1)]
    [InlineData(3.2, -1)]
    [InlineData(-0.05, 0)]
    public void Levels_match_by_elevation(double elevation, int expected) =>
        Assert.Equal(expected, LevelMatcher.Match(elevation, [0, 3, 6]));
}

public class ZoneLocatorTests
{
    private static Zone Box(string id, double x0, double y0, double x1, double y1, double z0 = 0, double z1 = 3) =>
        new(id, new Polygon2([new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)]), z0, z1);

    // Two rooms side by side (x 0–4 and 4–8), facade at y = 0 facing -Y, second storey above.
    private static readonly ZoneLocator Locator = new([Box("A", 0, 0, 4, 5), Box("B", 4, 0, 8, 5), Box("A2", 0, 0, 4, 5, 3, 6)]);

    [Fact]
    public void Finds_zone_by_plan_and_height()
    {
        Assert.Equal("A", Locator.Find(new(1, 1, 1.5f))!.Id);
        Assert.Equal("A2", Locator.Find(new(1, 1, 4.5f))!.Id);
        Assert.Null(Locator.Find(new(1, -1, 1.5f)));
    }

    [Fact]
    public void Facade_window_is_exterior_for_the_room_behind_it()
    {
        var (side, zone) = Locator.Classify(new(2, -0.15f, 1.5f), new(0, -1, 0));
        Assert.Equal(GlazingSide.Exterior, side);
        Assert.Equal("A", zone!.Id);
    }

    [Fact]
    public void Normal_direction_does_not_matter()
    {
        Assert.Equal("A", Locator.Classify(new(2, -0.15f, 1.5f), new(0, 1, 0)).Zone!.Id);
    }

    [Fact]
    public void Window_between_two_zones_is_interior()
    {
        Assert.Equal(GlazingSide.Interior, Locator.Classify(new(4, 2, 1.5f), new(1, 0, 0)).Side);
    }

    [Fact]
    public void Window_next_to_an_unzoned_room_is_interior()
    {
        // Room of the linked model without a Space on the outside of the glass.
        var (side, _) = Locator.Classify(new(2, -0.15f, 1.5f), new(0, -1, 0), p => p.Y < 0 ? 1L : null);
        Assert.Equal(GlazingSide.Interior, side);
    }

    [Fact]
    public void Skylight_assigns_the_zone_below()
    {
        var (side, zone) = Locator.Classify(new(2, 2, 6.1f), new(0, 0, 1));
        Assert.Equal(GlazingSide.Exterior, side);
        Assert.Equal("A2", zone!.Id);
    }

    [Fact]
    public void Window_away_from_zones_has_no_zone() =>
        Assert.Equal(GlazingSide.NoZone, Locator.Classify(new(20, 20, 1.5f), new(0, -1, 0)).Side);

    [Fact]
    public void Glazing_between_unzoned_linked_rooms_is_interior() =>
        Assert.Equal(GlazingSide.Interior, new ZoneLocator([]).Classify(new(20, 20, 1.5f), new(0, -1, 0), p => p.Y < 20 ? 1L : 2L).Side);

    [Fact]
    public void Glazing_within_one_zone_does_not_transfer_daylight_between_rooms() =>
        Assert.Equal(GlazingSide.WithinZone, Locator.Classify(new(2, 2, 1.5f), new(1, 0, 0)).Side);

    [Theory]
    [InlineData(0.0, 2.0, 3.2)]
    [InlineData(3.2, 2.0, 6.4)]
    [InlineData(6.4, 2.0, 10.4)]
    [InlineData(0.0, 5.0, 5.0)]
    public void Top_is_next_level_or_own_height(double floor, double own, double expected) =>
        Assert.Equal(expected, ZoneLocator.TopOf(floor, own, [0, 3.2, 6.4]), 6);
}

public class MergeSuggestionTests
{
    [Fact]
    public void Rooms_sharing_a_separation_line_are_suggested()
    {
        var result = MergeSuggestions.Find(
        [
            new("k", "1.02", ["L1"]),
            new("s", "1.01", ["L1", "L2"]),
            new("e", "1.03", ["L2"]),
            new("b", "1.04", []),
            new("x", "1.05", ["L9"]),
        ]);
        var group = Assert.Single(result);
        Assert.Equal("1.01+1.02+1.03", group.GroupName);
        Assert.Equal(3, group.RoomUids.Count);
    }

    [Fact]
    public void Separate_pairs_give_separate_groups()
    {
        var result = MergeSuggestions.Find(
        [
            new("a", "1", ["L1"]), new("b", "2", ["L1"]),
            new("c", "3", ["L2"]), new("d", "4", ["L2"]),
        ]);
        Assert.Equal(["1+2", "3+4"], result.Select(g => g.GroupName));
    }
}

public class WindowBuilderTests
{
    // Window in a wall along X (facing -Y), glass 1.0 × 1.2 m centred at x = 0.6, z = 1.5, glass plane at y = -0.1.
    private static GlassFace Pane(float y, float x0 = 0.1f, float x1 = 1.1f, float z0 = 0.9f, float z1 = 2.1f) =>
        new([new(x0, y, z0), new(x1, y, z0), new(x1, y, z1), new(x0, y, z1)], (x1 - x0) * (z1 - z0), new(0, -1, 0));

    private static readonly Vector3[] Opening = [new(0, -0.2f, 0.8f), new(1.2f, 0.1f, 2.2f)];

    private static readonly PlaneFrame Wall = PlaneFrame.FromNormal(Vector3.Zero, new(0, -1, 0));

    [Fact]
    public void Glass_and_frame_fill_the_opening()
    {
        var w = WindowBuilder.Build("w", [Pane(-0.1f)], Opening, Wall);
        Assert.Equal(1.2, w.GlassArea, 3);
        Assert.Equal(1.2 * 1.4, w.OpeningArea, 3);
        Assert.False(w.UsedFrameFactor);
        var glass = Assert.Single(w.Surfaces, s => s.MaterialId == Br18.DefaultGlass);
        Assert.All(glass.Vertices, v => Assert.Equal(-0.1f, v.Y, 3));
        var frameArea = w.Surfaces.Where(s => s.MaterialId == Br18.WindowFrame).Sum(s => Area(s));
        Assert.Equal((1.2 * 1.4) - 1.2, frameArea, 3);
    }

    [Fact]
    public void Both_sides_of_a_pane_count_once()
    {
        var w = WindowBuilder.Build("w", [Pane(-0.1f), Pane(-0.104f), Pane(-0.08f), Pane(-0.084f)], Opening, Wall);
        Assert.Single(w.Surfaces, s => s.MaterialId == Br18.DefaultGlass);
        Assert.Equal(1.2, w.GlassArea, 3);
    }

    [Fact]
    public void Two_sashes_give_two_panes()
    {
        var w = WindowBuilder.Build("w", [Pane(-0.1f, 0.1f, 0.55f), Pane(-0.1f, 0.65f, 1.1f)], Opening, Wall);
        Assert.Equal(2, w.Surfaces.Count(s => s.MaterialId == Br18.DefaultGlass));
        Assert.Equal(0.9 * 1.2, w.GlassArea, 3);
    }

    [Fact]
    public void Forced_panel_replaces_opaque_area_and_overlapping_automatic_glass()
    {
        var window = WindowBuilder.Build("w", [Pane(-0.1f, 0.1f, 0.6f)], Opening, Wall,
            forcedPanels: [Pane(-0.2f, 0.5f, 1.1f)]);

        var correction = Assert.Single(window.ForcedPanelOfSurface);
        var forced = Assert.Single(window.Surfaces, surface => surface.Name == correction.Key);
        var natural = Assert.Single(window.Surfaces, surface => surface.Name == "w_glass_0");
        Assert.Equal(0.72, Area(forced), 3);
        Assert.Equal(0.48, Area(natural), 3);
        Assert.Equal(1.20, window.GlassArea, 3);
        Assert.Equal(window.OpeningArea, window.Surfaces.Sum(Area), 3);
        Assert.All(forced.Vertices, point => Assert.Equal(-0.1f, point.Y, 3));
    }

    [Fact]
    public void An_explicit_panel_without_detected_glass_disables_the_generic_frame_factor()
    {
        var window = WindowBuilder.Build("w", [], Opening, Wall,
            forcedPanels: [Pane(-0.2f, 0.2f, 0.6f), Pane(-0.1f, 0.2f, 0.6f)]);

        Assert.False(window.UsedFrameFactor);
        Assert.Single(window.ForcedPanelOfSurface);
        Assert.Equal(0.48, window.GlassArea, 3);
        Assert.Equal(window.OpeningArea, window.Surfaces.Sum(Area), 3);
    }

    [Fact]
    public void No_glass_uses_frame_factor()
    {
        var w = WindowBuilder.Build("w", [], Opening, Wall);
        Assert.True(w.UsedFrameFactor);
        Assert.Equal(0.8 * w.OpeningArea, w.GlassArea, 3);
    }

    [Fact]
    public void Skylight_in_a_flat_roof_works()
    {
        var face = new GlassFace([new(0, 0, 3), new(1, 0, 3), new(1, 1, 3), new(0, 1, 3)], 1, new(0, 0, 1));
        var w = WindowBuilder.Build("s", [face], [new(-0.1f, -0.1f, 2.9f), new(1.1f, 1.1f, 3.1f)], Wall);
        var glass = Assert.Single(w.Surfaces, s => s.MaterialId == Br18.DefaultGlass);
        Assert.All(glass.Vertices, v => Assert.Equal(3f, v.Z, 3));
        Assert.Equal(1.0, w.GlassArea, 3);
    }

    [Fact]
    public void Triangular_glass_is_flagged()
    {
        var face = new GlassFace([new(0, -0.1f, 1), new(1, -0.1f, 1), new(0.5f, -0.1f, 2)], 0.5, new(0, -1, 0));
        Assert.True(WindowBuilder.Build("t", [face], Opening, Wall).NotRectangular);
    }

    [Fact]
    public void Overlapping_rects_are_merged()
    {
        var merged = WindowBuilder.Normalize([new Rect(0, 0, 1, 1), new Rect(0.5, 0, 1.5, 1), new Rect(3, 0, 4, 1)]);
        Assert.Equal(2, merged.Count);
        Assert.Contains(new Rect(0, 0, 1.5, 1), merged);
    }

    private static double Area(Surface s)
    {
        var a = s.Vertices[1] - s.Vertices[0];
        var b = s.Vertices[3] - s.Vertices[0];
        return Vector3.Cross(a, b).Length();
    }
}

public class SimplifierRuleTests
{
    [Theory]
    [InlineData("Betonaltan: Type 01", true)]
    [InlineData("Prefabricated balconies: Type 02", true)]
    [InlineData("Altandør: Type 03", false)]
    [InlineData("Glazed balcony door: Type 04", false)]
    [InlineData("Altanværn glas: Type 05", false)]
    [InlineData("Generic furniture: Type 06", false)]
    public void Balcony_detection_distinguishes_opaque_shading_from_glazing(string name, bool expected) =>
        Assert.Equal(expected, SimplifierRules.IsBalcony(name));

    [Theory]
    [InlineData("OST_Floors", 0, 0, 1, Br18.Floor)]
    [InlineData("OST_Floors", 0, 0, -1, Br18.Ceiling)]
    [InlineData("OST_Floors", 1, 0, 0, Br18.InteriorWall)]
    [InlineData("OST_Roofs", 0, 0.2, -0.9, Br18.Ceiling)]
    [InlineData("OST_Ceilings", 0, 0, 1, Br18.Ceiling)]
    [InlineData("OST_Walls", 1, 0, 0, Br18.InteriorWall)]
    [InlineData("OST_StructuralColumns", 1, 0, 0, Br18.InteriorWall)]
    public void Face_materials_follow_br18(string category, float x, float y, float z, string expected) =>
        Assert.Equal(expected, SimplifierRules.MaterialFor(category, new(x, y, z)));

    [Fact]
    public void Furniture_is_excluded_and_windows_are_glazing()
    {
        Assert.Equal(SimplifyRule.Exclude, SimplifierRules.Default.For("OST_Furniture"));
        Assert.Equal(SimplifyRule.Glazing, SimplifierRules.Default.For("OST_Windows"));
        Assert.Equal(SimplifyRule.Faces, SimplifierRules.Default.For("OST_Walls"));
    }

    [Fact]
    public void Small_objects_are_dropped()
    {
        Assert.True(SimplifierRules.Default.IsTooSmall(Vector3.Zero, new(0.2f, 0.2f, 0.29f)));
        Assert.False(SimplifierRules.Default.IsTooSmall(Vector3.Zero, new(0.2f, 0.2f, 2.5f)));
    }

    [Theory]
    [InlineData("Glass", "Anything", 0, true)]
    [InlineData("Generic", "Glas - klar", 0, true)]
    [InlineData("Generic", "Rude", 80, true)]
    [InlineData("Wood", "Træ eg", 0, false)]
    public void Glass_detection(string cls, string name, int transparency, bool expected) =>
        Assert.Equal(expected, SimplifierRules.IsGlass(cls, name, transparency));

    [Fact]
    public void Box_has_six_faces() => Assert.Equal(6, SimplifierRules.Box("c", Br18.InteriorWall, Vector3.Zero, Vector3.One).Count);
}

public class ReportTests
{
    [Theory]
    [InlineData(0.0, "same as project north (0.0°)")]
    [InlineData(12.0, "12.0° west of project north (counter-clockwise)")]
    [InlineData(-30.5, "30.5° east of project north (clockwise)")]
    public void North_is_described_in_words(double degrees, string expected) =>
        Assert.Equal(expected, ModelCheckReport.NorthText(degrees).Replace(',', '.'));
}

public class ZoneSdaTests
{
    [Fact]
    public void Spaces_without_group_keep_their_own_sda()
    {
        var sda = Core.Analysis.DaylightMetrics.ZoneSda([(null, [1.0, 0.0]), (null, [1.0, 1.0])]);
        Assert.Equal([0.5, 1.0], sda);
    }

    [Fact]
    public void Merged_spaces_share_the_pooled_sda()
    {
        // Kitchen 2 of 2 points pass, living room 1 of 6: zone = 3 of 8.
        var sda = Core.Analysis.DaylightMetrics.ZoneSda(
        [
            ("1.01+1.02", [0.9, 0.8]),
            ("1.01+1.02", [0.6, 0.1, 0.1, 0.1, 0.2, 0.3]),
            (null, [0.7]),
        ]);
        Assert.Equal(3.0 / 8, sda[0], 9);
        Assert.Equal(3.0 / 8, sda[1], 9);
        Assert.Equal(1.0, sda[2]);
    }

    [Fact]
    public void Result_parameters_for_an_analysed_space()
    {
        var run = new Core.Jobs.RunResult
        {
            JobName = "j", RunId = "r", Started = new DateTimeOffset(2026, 11, 25, 14, 3, 0, TimeSpan.FromHours(1)),
            Engine = "CPU", Preset = "Live", RadianceParameters = "", GridSpacing = 0.5, WeatherFile = "w",
            NorthAngleDegrees = 0, HourRankingKey = "", HourCount = 4380, IlluminanceThreshold = 300, Spaces = [], TimingsSeconds = [],
        };
        var space = new Core.Jobs.SpaceResult
        {
            Id = "s", Name = "n", Usage = Core.Analysis.SpaceUsage.Bolig, FloorArea = 10, SdaPercent = 55, SdaFraction = 0.55,
            Category = Core.Analysis.DaylightCategory.Uncertain, GridSpacing = 0.5, GridOriginX = 0, GridOriginY = 0, Points = [],
        };
        var p = Core.Output.ResultParameters.Analysed(space, run);
        Assert.Equal(55, p.Sda);
        Assert.Equal("55%", p.TagText);
        Assert.Equal("Uncertain", p.Category);
        Assert.Equal("OK", p.Status);
        Assert.Equal("2026-11-25T14:03+01:00", p.LastRun);
        Assert.Equal("Live", p.Preset);
        Assert.Equal("CPU", p.Engine);
    }

    [Fact]
    public void Not_analysed_clears_results()
    {
        var p = Core.Output.ResultParameters.NotAnalysed("Excluded", "no windows", DateTimeOffset.Now, "Live", "CPU");
        Assert.Null(p.Sda);
        Assert.Equal("", p.TagText);
        Assert.Equal("", p.Category);
        Assert.Equal("Excluded", p.Status);
    }
}
