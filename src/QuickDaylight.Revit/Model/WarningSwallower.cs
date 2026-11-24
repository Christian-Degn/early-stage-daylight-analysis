using Autodesk.Revit.DB;

namespace QuickDaylight.Revit.Model;

/// <summary>Removes Revit warnings (e.g. "Space is not enclosed", duplicate numbers) so a batch does not stop on each one. The add-in reports them itself.</summary>
internal sealed class WarningSwallower : IFailuresPreprocessor
{
    public List<string> Warnings { get; } = [];

    public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
    {
        foreach (var f in accessor.GetFailureMessages())
        {
            if (f.GetSeverity() == FailureSeverity.Warning)
            {
                Warnings.Add(f.GetDescriptionText());
                accessor.DeleteWarning(f);
            }
        }

        return FailureProcessingResult.Continue;
    }

    public static Transaction Start(Document doc, string name, out WarningSwallower swallower)
    {
        var t = new Transaction(doc, name);
        swallower = new WarningSwallower();
        var options = t.GetFailureHandlingOptions();
        options.SetFailuresPreprocessor(swallower);
        t.SetFailureHandlingOptions(options);
        t.Start();
        return t;
    }
}
