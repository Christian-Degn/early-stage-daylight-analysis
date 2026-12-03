using System.Text.Json.Serialization;

namespace QuickDaylight.Core.Materials;

/// <summary>A project glass type with a stable key that survives renaming.</summary>
public sealed record ProjectGlassType(string Id, string Name, double Lt)
{
    public static IReadOnlyList<ProjectGlassType> Defaults { get; } =
        Glass.Types.Select(type => new ProjectGlassType(type.Name, type.Name, type.Lt)).ToArray();

    [JsonIgnore]
    public string Label => $"{Name} (LT {Lt:0.00#})";
}

public readonly record struct GlassAssignment(double Lt, OverrideLayer Layer, string? TypeId, string Name);

/// <summary>Glass values used in the full model traced for one run.</summary>
public sealed record GlassUse(string Name, double Lt, int Elements);
