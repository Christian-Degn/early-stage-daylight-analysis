using System.Numerics;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Simplifier;

namespace QuickDaylight.Core.Tests;

public class OverrideTests
{
    private static SurfaceSource Wall => new("uid-1", 1, "OST_Walls", "Basic Wall: A_Indervaeg-150mm", "Gips hvid", Br18.InteriorWall, false);

    [Fact]
    public void Panel_corrections_keep_their_scope_and_only_override_the_assigned_panel_lt()
    {
        var correction = new GlazingPanelOverride("link", "type", "Window", "a", 763, "panel", "Panel", "SKN176");
        var family = correction with { WindowId = null, GlassTypeId = "Klar" };
        var settings = new OverrideSet { GlazingPanels = [correction, family] };
        settings.GlassTypeByElement["a"] = "Klar";
        var saved = System.Text.Json.JsonSerializer.Serialize(settings, Json.Options);
        var reopened = System.Text.Json.JsonSerializer.Deserialize<OverrideSet>(saved, Json.Options)!;
        var (single, all) = (reopened.GlazingPanels[0], reopened.GlazingPanels[1]);
        var glass = new SurfaceSource("a", 763, "OST_Windows", "Window", "", Br18.DefaultGlass, true);

        Assert.True(single.MatchesWindow("a"));
        Assert.False(single.MatchesWindow("b"));
        Assert.True(all.MatchesWindow("b"));
        Assert.False(single.SameTarget(all));
        Assert.False(all.SameTarget(all with { LinkId = "another link" }));
        Assert.Equal((0.73, OverrideLayer.Element), reopened.GlassLt(glass, null));
        Assert.Equal((0.61, OverrideLayer.Panel), reopened.GlassLt(glass with { PanelGlassType = single.GlassTypeId }, null));
    }

    [Fact]
    public void Following_panels_inherit_each_window_assignment_and_later_edits()
    {
        var rule = new GlazingPanelOverride("link", "type", "Window", null, 763, "panel", "Panel", null);
        var settings = new OverrideSet { GlazingPanels = [rule] };
        settings.GlassTypeByElement["a"] = "CL-EX61/29";
        settings.GlassTypeByElement["b"] = "SKN176";
        var saved = System.Text.Json.JsonSerializer.Serialize(settings, Json.Options);
        var reopened = System.Text.Json.JsonSerializer.Deserialize<OverrideSet>(saved, Json.Options)!;
        var active = Assert.Single(reopened.GlazingPanels);
        var window = new SurfaceSource("a", 763, "OST_Windows", "Window", "", Br18.DefaultGlass, true);
        var first = window with { PanelGlassType = active.GlassTypeId };
        var second = first with { ElementUid = "b", ElementId = 764 };
        var third = first with { ElementUid = "c", ElementId = 765 };

        Assert.Null(active.GlassTypeId);
        Assert.Equal((0.54, OverrideLayer.Element), reopened.GlassLt(first, null));
        Assert.Equal((0.61, OverrideLayer.Element), reopened.GlassLt(second, null));
        Assert.Equal((0.61, OverrideLayer.Space), reopened.GlassLt(third, "SKN176"));

        reopened.GlassElement["b"] = 0.67;
        reopened.GlassTypeByElement.Remove("b");
        Assert.Equal((0.67, OverrideLayer.Element), reopened.GlassLt(second, null));
        Assert.Equal(GlazingPanelOverride.FollowWindowLabel, reopened.PanelUse(active, 3).GlassType);
        Assert.Null(reopened.PanelUse(active, 3).Lt);
    }

    [Fact]
    public void Named_assignments_survive_project_type_rename_and_json_roundtrip()
    {
        var glass = new SurfaceSource("window", 1, "OST_Windows", "Win:01", "", "glass", true);
        var settings = new OverrideSet();
        settings.GlassTypeByElement[glass.ElementUid] = "SKN176";
        var edited = settings with
        {
            GlassTypes = settings.GlassCatalog.Select(type => type.Id == "SKN176"
                ? type with { Name = "Project acoustic glazing", Lt = 0.592 }
                : type).ToList(),
        };
        var options = QuickDaylight.Core.Jobs.Json.Options;
        var saved = System.Text.Json.JsonSerializer.Serialize(edited, options);
        var reopened = System.Text.Json.JsonSerializer.Deserialize<OverrideSet>(saved, options)!;

        Assert.Equal(new GlassAssignment(0.592, OverrideLayer.Element, "SKN176", "Project acoustic glazing"),
            reopened.ResolveGlass(glass, null));
        Assert.Equal(new GlassUse("Project acoustic glazing", 0.592, 1),
            Assert.Single(reopened.GlassSchedule([glass, glass], [null, null], new Dictionary<string, string?>())));
        Assert.Equal((0.592, OverrideLayer.Space), reopened.GlassLt(glass with { ElementUid = "another" }, "skn176"));
    }

    [Fact]
    public void Legacy_element_lt_takes_priority_over_new_family_assignment()
    {
        var glass = new SurfaceSource("window", 1, "OST_Windows", "Win:01", "", "glass", true);
        var settings = new OverrideSet();
        settings.GlassElement[glass.ElementUid] = 0.52;
        settings.GlassTypeByFamily[glass.FamilyType] = "SKN176";

        Assert.Equal((0.52, OverrideLayer.Element), settings.GlassLt(glass, null));
        Assert.Equal((0.61, OverrideLayer.FamilyType), settings.GlassLt(glass with { ElementUid = "replacement" }, null));
    }

    [Fact]
    public void Default_is_br18()
    {
        var (r, layer) = new OverrideSet().Reflectance(Wall);
        Assert.Equal(0.5, r);
        Assert.Equal(OverrideLayer.Default, layer);
    }

    [Fact]
    public void Most_specific_layer_wins()
    {
        var o = new OverrideSet();
        o.SurfaceType[Br18.InteriorWall] = 0.6;
        Assert.Equal((0.6, OverrideLayer.SurfaceType), o.Reflectance(Wall));
        o.RevitMaterial["Gips hvid"] = 0.8;
        Assert.Equal((0.8, OverrideLayer.RevitMaterial), o.Reflectance(Wall));
        o.FamilyType["Basic Wall: A_Indervaeg-150mm"] = 0.4;
        Assert.Equal((0.4, OverrideLayer.FamilyType), o.Reflectance(Wall));
        o.Element["uid-1"] = 0.3;
        Assert.Equal((0.3, OverrideLayer.Element), o.Reflectance(Wall));
    }

    [Fact]
    public void Glass_lt_layers()
    {
        var glass = new SurfaceSource("w-1", 2, "OST_Windows", "Alu-vindue: 732 x 1200", "Glas", Br18.DefaultGlass, true);
        var o = new OverrideSet();
        Assert.Equal((0.73, OverrideLayer.Default), o.GlassLt(glass, null));
        Assert.Equal((0.61, OverrideLayer.Space), o.GlassLt(glass, "skn176"));
        o.GlassFamilyType["Alu-vindue: 732 x 1200"] = 0.54;
        Assert.Equal((0.54, OverrideLayer.FamilyType), o.GlassLt(glass, "SKN176"));
        o.GlassElement["w-1"] = 0.49;
        Assert.Equal((0.49, OverrideLayer.Element), o.GlassLt(glass, "SKN176"));
    }

    [Fact]
    public void Family_type_simplify_rule_overrides_the_category()
    {
        var o = new OverrideSet();
        Assert.Equal(SimplifyRule.Faces, o.Rule(SimplifierRules.Default, "OST_Walls", "Basic Wall: X"));
        o.SimplifyFamilyType["Basic Wall: X"] = SimplifyRule.Exclude;
        Assert.Equal(SimplifyRule.Exclude, o.Rule(SimplifierRules.Default, "OST_Walls", "Basic Wall: X"));
    }

    [Theory]
    [InlineData(0.35, "r350")]
    [InlineData(0.7, "r700")]
    [InlineData(1.2, "r1000")]
    public void Opaque_ids(double r, string id)
    {
        Assert.Equal(id, MaterialIds.Opaque(r));
        Assert.Equal(Math.Min(r, 1), Assert.IsType<OpaqueMaterial>(MaterialIds.Definition(id)).Reflectance, 3);
    }

    [Fact]
    public void Resolve_adds_materials_for_override_ids()
    {
        var job = new JobDefinition
        {
            Surfaces = [new SurfaceDefinition("a", "r350", [[0, 0, 0], [1, 0, 0], [0, 1, 0]]), new SurfaceDefinition("b", "g610", [[0, 0, 0], [1, 0, 0], [0, 1, 0]])],
        }.Resolve();
        Assert.Equal(0.35, Assert.IsType<OpaqueMaterial>(job.Materials.Single(m => m.Id == "r350")).Reflectance);
        Assert.Equal(0.61, Assert.IsType<GlassMaterial>(job.Materials.Single(m => m.Id == "g610")).Lt);
    }
}

public class TriangulatorTests
{
    private static double Area(IReadOnlyList<Vector3> p, List<int> t)
    {
        double a = 0;
        for (var i = 0; i < t.Count; i += 3)
        {
            a += Vector3.Cross(p[t[i + 1]] - p[t[i]], p[t[i + 2]] - p[t[i]]).Length() / 2;
        }

        return a;
    }

    [Fact]
    public void Concave_l_shape_area_is_kept()
    {
        Vector3[] l = [new(0, 0, 3), new(4, 0, 3), new(4, 1, 3), new(1, 1, 3), new(1, 4, 3), new(0, 4, 3)];
        var t = Triangulator.Triangulate(l);
        Assert.Equal(4 * 3, t.Count);
        Assert.Equal(7, Area(l, t), 4);
    }

    [Fact]
    public void Vertical_wall_with_clockwise_winding()
    {
        Vector3[] wall = [new(0, 0, 0), new(0, 0, 2.6f), new(5, 0, 2.6f), new(5, 0, 0)];
        var t = Triangulator.Triangulate(wall);
        Assert.Equal(6, t.Count);
        Assert.Equal(13, Area(wall, t), 3);
    }
}

public class PolygonCheckTests
{
    [Fact]
    public void Rectangle_is_valid() =>
        Assert.True(Core.Geometry.PolygonCheck.IsValid([new(0, 0, 0), new(4, 0, 0), new(4, 0, 2.6f), new(0, 0, 2.6f)]));

    [Fact]
    public void Collapsed_outline_from_reversed_edges_is_rejected()
    {
        // What the old edge reading produced for a rectangle with alternating edge directions: A, C, C, A.
        Assert.False(Core.Geometry.PolygonCheck.IsValid([new(0, 0, 0), new(4, 0, 2.6f), new(4, 0, 2.6f), new(0, 0, 0)]));
    }

    [Fact]
    public void Bow_tie_is_rejected() =>
        Assert.False(Core.Geometry.PolygonCheck.IsValid([new(0, 0, 0), new(4, 4, 0), new(4, 0, 0), new(0, 4, 0)]));

    [Fact]
    public void Concave_polygon_is_valid() =>
        Assert.True(Core.Geometry.PolygonCheck.IsValid([new(0, 0, 3), new(4, 0, 3), new(4, 1, 3), new(1, 1, 3), new(1, 4, 3), new(0, 4, 3)]));
}
