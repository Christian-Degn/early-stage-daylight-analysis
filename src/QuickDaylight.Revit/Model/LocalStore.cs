using System.IO;
using Autodesk.Revit.DB;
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

    public static StoredModel ModelInfo(Document doc) => new()
    {
        Title = doc.Title,
        Path = doc.PathName,
        LastUsed = DateTimeOffset.Now,
    };
}
