using System.Numerics;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Weather;

namespace QuickDaylight.Radiance.Tests;

/// <summary>Tests that do not need the Radiance binaries.</summary>
public class RadianceSceneTests
{
    private static string DryEpw => Path.Combine(AppContext.BaseDirectory, "weather", "DRY_2001-2010.epw");

    [Fact]
    public void Wea_has_west_positive_longitude_and_timezone_in_degrees()
    {
        var wea = WeaWriter.ToWea(EpwFile.Load(DryEpw)).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("longitude -12.4121", wea);
        Assert.Contains("time_zone -15", wea);
        Assert.Equal(6 + 8760, wea.Length);
        Assert.Equal("1 1 0.5 0 0", wea[6]);
    }

    [Fact]
    public void Materials_use_plastic_and_glass_transmissivity()
    {
        var text = SceneWriter.Materials([new OpaqueMaterial("ceiling", 0.7), new GlassMaterial("glass", 0.73)]);
        Assert.Contains("void plastic ceiling\n0\n0\n5 0.7 0.7 0.7 0 0", text);
        var tn = Glass.LtToTransmissivity(0.73).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"void glass glass\n0\n0\n3 {tn} {tn} {tn}", text);
    }

    [Fact]
    public void Geometry_writes_polygons_with_unique_names()
    {
        var quad = new List<Vector3> { new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0) };
        var text = SceneWriter.Geometry([new Surface("a b", "floor", quad), new Surface("a b", "floor", quad)]);
        Assert.Contains("floor polygon a_b\n0\n0\n12", text);
        Assert.Contains("floor polygon a_b_2\n", text);
    }

    [Fact]
    public void Sky_matrix_parses_patch_major_layout()
    {
        // 2 patches × 3 hours, RGB: value = 10·patch + hour (all channels equal).
        const int patches = 2, hours = 3;
        var floats = new float[patches * hours * 3];
        for (var p = 0; p < patches; p++)
        {
            for (var h = 0; h < hours; h++)
            {
                for (var c = 0; c < 3; c++)
                {
                    floats[(((p * hours) + h) * 3) + c] = (10 * p) + h;
                }
            }
        }

        var bytes = new byte[floats.Length * 4];
        Buffer.BlockCopy(floats, 0, bytes, 0, bytes.Length);

        var sky = SkyMatrix.FromGendaymtx(bytes, hours, [0, 2]);

        // Hour-major output, weighted by 179 lm/W (RGB weights sum to 1).
        Assert.Equal(2, sky.Patches);
        float[] expected = [0f, 179f * 10, 179f * 2, 179f * 12];
        Assert.Equal(expected.Length, sky.Values.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], sky.Values[i], 0.01f);
        }
    }
}
