using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace QuickDaylight.Revit.Commands;

/// <summary>Placeholder for a ribbon button whose feature comes in a later step.</summary>
public abstract class PlannedCommand : IExternalCommand
{
    protected abstract string Feature { get; }

    protected abstract string Planned { get; }

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        TaskDialog.Show("Early Stage Daylight", $"{Feature} is not implemented yet ({Planned}).");
        return Result.Cancelled;
    }
}

[Transaction(TransactionMode.Manual)]
public sealed class SettingsCommand : PlannedCommand
{
    protected override string Feature => "Settings";
    protected override string Planned => "phase 2, step 2e";
}

/// <summary>3D preview of the analysis model with click-to-edit (brief section 6.2).</summary>
[Transaction(TransactionMode.Manual)]
public sealed class PreviewCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        if (ExtractionCommand.Prepare(commandData.Application) is not var (doc, link))
        {
            return Result.Cancelled;
        }

        new QuickDaylight.Revit.Ui.PreviewWindow(commandData.Application, doc, link).ShowDialog();
        return Result.Succeeded;
    }
}

/// <summary>Enables a button also when no document is open.</summary>
public sealed class AlwaysAvailable : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories) => true;
}
