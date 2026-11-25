using Autodesk.Revit.DB;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Revit.Model;

/// <summary>Reads and writes the Early Stage Daylight shared parameters on a Space, by GUID.</summary>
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

    /// <summary>Sets an integer parameter, or clears it when <paramref name="value"/> is null.</summary>
    public static bool SetInteger(Element e, SharedParameterSpec spec, int? value)
    {
        var p = e.get_Parameter(spec.Guid);
        if (p is null || p.IsReadOnly)
        {
            return false;
        }

        if (value is { } v)
        {
            return (p.HasValue && p.AsInteger() == v) || p.Set(v);
        }

        if (p.HasValue)
        {
            try
            {
                p.ClearValue();
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                // Some parameters cannot be empty; leave the old value (DA_Status tells it is not current).
            }
        }

        return true;
    }

    /// <summary>Writes the result parameters of a run to a Space.</summary>
    public static void WriteResults(Element e, ResultParameters r)
    {
        SetInteger(e, ParameterSchema.Sda, r.Sda);
        SetText(e, ParameterSchema.TagParameter, r.TagText);
        SetText(e, ParameterSchema.Category, r.Category);
        SetText(e, ParameterSchema.Status, r.Status);
        SetText(e, ParameterSchema.LastRun, r.LastRun);
        SetText(e, ParameterSchema.Preset, r.Preset);
        SetText(e, ParameterSchema.Engine, r.Engine);
    }

    public static SpaceUsage GetUsage(Element e) =>
        string.Equals(GetText(e, ParameterSchema.Usage)?.Trim(), nameof(SpaceUsage.Arbejdsrum), StringComparison.OrdinalIgnoreCase)
            ? SpaceUsage.Arbejdsrum
            : SpaceUsage.Bolig;

    /// <summary>True when the Spaces category has the Early Stage Daylight parameters (Setup has run).</summary>
    public static bool IsSetUp(Document doc) =>
        SharedParameterElement.Lookup(doc, ParameterSchema.LinkedRoomUid.Guid) is not null;

    public static string Name(Element e) => e.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "";

    public static string Number(Element e) => e.get_Parameter(BuiltInParameter.ROOM_NUMBER)?.AsString() ?? "";
}
