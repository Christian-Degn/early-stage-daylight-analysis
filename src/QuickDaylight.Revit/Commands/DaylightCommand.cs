using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using QuickDaylight.Revit.Model;
using QuickDaylight.Revit.Ui;

namespace QuickDaylight.Revit.Commands;

/// <summary>
/// The one Dagslys button: sets the project up if needed (shared parameters, tag, region types), offers to create
/// Spaces when there are none, then opens the Dagslys window (docs/PLAN-UI.md).
/// </summary>
[Transaction(TransactionMode.Manual)]
public sealed class DaylightCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uiapp = commandData.Application;
        var doc = uiapp.ActiveUIDocument?.Document;
        if (doc is null || doc.IsFamilyDocument)
        {
            TaskDialog.Show("Dagslys", "Open a project (not a family).");
            return Result.Cancelled;
        }

        var hasRooms = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms)
            .WhereElementIsNotElementType().GetElementCount() > 0;
        if (hasRooms && !LinkedModel.HasRooms(doc))
        {
            var source = new AnalysisSource(doc, null);
            new DaylightWindow(uiapp, source, Extractor.Run(source), null).ShowDialog();
            return Result.Succeeded;
        }

        string? note = null;
        if (!SpaceParameters.IsSetUp(doc))
        {
            if (SetupRunner.Run(doc) is not { } report)
            {
                TaskDialog.Show("Dagslys", "The project could not be set up: Revit did not accept the shared parameters.");
                return Result.Failed;
            }

            note = $"The project was set up for Dagslys (shared parameters on Spaces, Space tag, heatmap region types){(report.Warnings > 0 ? $" with {report.Warnings} warning(s)" : "")}.";
        }

        var link = LinkedModel.Select(uiapp, doc, requireRooms: hasRooms);
        if (link is null)
        {
            return Result.Cancelled;
        }

        var extraction = Extractor.Run(doc, link);
        if (extraction.Spaces.Count == 0)
        {
            var answer = TaskDialog.Show(
                "Dagslys",
                $"This model has no Spaces yet. Create them from the rooms in {link.Name} now?",
                TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);
            if (answer == TaskDialogResult.Yes && SyncSpacesCommand.Run(uiapp) == Result.Succeeded)
            {
                extraction = Extractor.Run(doc, link);
            }
        }

        new DaylightWindow(uiapp, new AnalysisSource(doc, link), extraction, note).ShowDialog();
        return Result.Succeeded;
    }
}
