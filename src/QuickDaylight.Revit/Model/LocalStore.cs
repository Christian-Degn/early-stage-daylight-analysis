using System.IO;
using Autodesk.Revit.DB;
using QuickDaylight.Core.Output;
using QuickDaylight.Core.Store;
using QuickDaylight.Radiance;

namespace QuickDaylight.Revit.Model;

/// <summary>The local result store of a Revit document (<c>%LOCALAPPDATA%\QuickDaylight\projects\&lt;key&gt;</c>).</summary>
internal static class LocalStore
{
    public static string ProjectsRoot => Path.Combine(RunOptions.DefaultRoot, "projects");

    /// <summary>Keyed by the document's creation GUID (kept by copies and Save As); nothing is written to the model.</summary>
    public static ResultStore For(Document doc) =>
        new(ProjectsRoot, ResultStore.ModelKey(doc.CreationGUID.ToString(), doc.PathName));

    private sealed record HeatmapSettings
    {
        public HeatmapPalette Palette { get; init; } = HeatmapPalette.Magma;
    }

    public static HeatmapPalette LoadHeatmapPalette(ResultStore store)
    {
        var saved = store.LoadSettings<HeatmapSettings>("heatmap").Palette;
        return Enum.IsDefined(saved) ? saved : HeatmapPalette.Magma;
    }

    public static void SaveHeatmapPalette(ResultStore store, HeatmapPalette palette) =>
        store.SaveSettings("heatmap", new HeatmapSettings { Palette = palette });

    public static StoredModel ModelInfo(Document doc) => new()
    {
        Title = doc.Title,
        Path = doc.PathName,
        LastUsed = DateTimeOffset.Now,
    };
}
