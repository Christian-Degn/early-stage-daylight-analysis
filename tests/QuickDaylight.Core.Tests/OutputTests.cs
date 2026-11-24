using QuickDaylight.Core.Output;

namespace QuickDaylight.Core.Tests;

public class OutputTests
{
    private static string ResourceFile =>
        Path.Combine(AppContext.BaseDirectory, "resources", "Dagslysberegning_shared_parameters.txt");

    [Fact]
    public void Schema_names_and_guids_are_unique()
    {
        Assert.Equal(ParameterSchema.All.Count, ParameterSchema.All.Select(p => p.Name).Distinct().Count());
        Assert.Equal(ParameterSchema.All.Count, ParameterSchema.All.Select(p => p.Guid).Distinct().Count());
    }

    [Fact]
    public void Existing_guids_are_kept()
    {
        Assert.Equal(new Guid("4ef01154-aa29-4dc0-9b81-89ed5498b49d"), ParameterSchema.DaTag.Guid);
        Assert.Equal(new Guid("d0f5de76-9517-4090-99e9-90507b6b4311"), ParameterSchema.DaNumber.Guid);
        Assert.False(ParameterSchema.DaNumber.BindToSpaces);
        Assert.False(ParameterSchema.DaTag.BindToSpaces);
    }

    [Fact]
    public void Tag_parameter_matches_company_shared_parameter()
    {
        // From K:\CAD\Revit\Revit 2024\05_Development\CLD\ING_SharedParameters.txt
        Assert.Equal("ING_DA_sDA", ParameterSchema.TagParameter.Name);
        Assert.Equal(new Guid("166bc3ef-96e4-49d0-8290-6f65fcf4fb23"), ParameterSchema.TagParameter.Guid);
        Assert.Equal(SharedParameterType.Text, ParameterSchema.TagParameter.Type);
        Assert.Equal(new Guid("34e5c0d6-caba-497c-b971-2cf24da11ff2"), ParameterSchema.IngDa10Pct.Guid);
        Assert.Contains(ParameterSchema.IngDaSda, ParameterSchema.SpaceParameters);
        Assert.Contains(ParameterSchema.IngDa10Pct, ParameterSchema.SpaceParameters);
    }

    [Fact]
    public void Bundled_shared_parameter_file_matches_schema()
    {
        var fromFile = SharedParameterFile.Load(ResourceFile);
        Assert.Equal(ParameterSchema.All.Count, fromFile.Count);
        foreach (var expected in ParameterSchema.All)
        {
            var actual = Assert.Single(fromFile, p => p.Guid == expected.Guid);
            Assert.Equal(expected.Name, actual.Name);
            Assert.Equal(expected.Type, actual.Type);
            Assert.Equal(expected.Group, actual.Group);
            Assert.Equal(expected.Description, actual.Description);
        }
    }

    [Fact]
    public void Bundled_shared_parameter_file_is_utf16()
    {
        var bytes = File.ReadAllBytes(ResourceFile);
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xFE, bytes[1]);
    }

    [Fact]
    public void Format_and_parse_round_trip()
    {
        var parsed = SharedParameterFile.Parse(SharedParameterFile.Format(ParameterSchema.All));
        Assert.Equal(ParameterSchema.All.Select(p => (p.Name, p.Guid, p.Type, p.Group, p.Description)),
            parsed.Select(p => (p.Name, p.Guid, p.Type, p.Group, p.Description)));
    }

    [Fact]
    public void Tag_text_is_integer_percent()
    {
        Assert.Equal("55%", ParameterSchema.TagText(55));
        Assert.Equal("0%", ParameterSchema.TagText(0));
    }

    [Fact]
    public void Heatmap_has_ten_bands_named_like_the_brief()
    {
        Assert.Equal(10, HeatmapBands.All.Count);
        Assert.Equal("DA_00-10", HeatmapBands.All[0].TypeName);
        Assert.Equal("DA_50-60", HeatmapBands.All[5].TypeName);
        Assert.Equal("DA_90-100", HeatmapBands.All[9].TypeName);
        Assert.Equal(10, HeatmapBands.All.Select(b => b.Color).Distinct().Count());
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.0999, 0)]
    [InlineData(0.1, 1)]
    [InlineData(0.5, 5)]
    [InlineData(0.3, 3)]
    [InlineData(0.99, 9)]
    [InlineData(1.0, 9)]
    [InlineData(-0.1, 0)]
    public void Band_lower_bound_is_inclusive(double da, int band) =>
        Assert.Equal(band, HeatmapBands.ForDaylightAutonomy(da).Index);
}
