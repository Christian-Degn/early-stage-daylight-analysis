using Autodesk.Revit.DB;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Revit.Model;

/// <summary>Reads and writes the Quick Daylight shared parameters on a Space, by GUID.</summary>
internal static class SpaceParameters
{
    public static string? GetText(Element e, SharedParameterSpec spec) =>
        e.get_Parameter(spec.Guid) is { HasValue: true } p ? p.AsString() : null;

    public static bool GetYesNo(Element e, SharedParameterSpec spec) =>
        e.get_Parameter(spec.Guid) is { HasValue: true } p && p.AsInteger() == 1;

    /// <summary>Sets a text parameter. Returns false if the parameter is missing (Setup not run) or read-only.</summary>
    public static bool SetText(Element e, SharedParameterSpec spec, string value)
    {
        var p = e.get_Parameter(spec.Guid);
        if (p is null || p.IsReadOnly)
        {
            return false;
        }

        if (p.AsString() != value)
        {
            p.Set(value);
        }

        return true;
    }

    public static SpaceUsage GetUsage(Element e) =>
        string.Equals(GetText(e, ParameterSchema.Usage)?.Trim(), nameof(SpaceUsage.Arbejdsrum), StringComparison.OrdinalIgnoreCase)
            ? SpaceUsage.Arbejdsrum
            : SpaceUsage.Bolig;

    /// <summary>True when the Spaces category has the Quick Daylight parameters (Setup has run).</summary>
    public static bool IsSetUp(Document doc) =>
        SharedParameterElement.Lookup(doc, ParameterSchema.LinkedRoomUid.Guid) is not null;

    public static string Name(Element e) => e.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "";

    public static string Number(Element e) => e.get_Parameter(BuiltInParameter.ROOM_NUMBER)?.AsString() ?? "";
}
