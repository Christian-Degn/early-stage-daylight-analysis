using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using QuickDaylight.Core;
using QuickDaylight.Revit.Setup;

namespace QuickDaylight.Revit.Commands;

/// <summary>
/// Checks the project and adds what is missing: shared parameters on Spaces, heatmap filled region types and the Space tag.
/// Safe to run again; existing items are left unchanged.
/// </summary>
[Transaction(TransactionMode.Manual)]
public sealed class SetupCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var doc = commandData.Application.ActiveUIDocument?.Document;
        if (doc is null || doc.IsFamilyDocument)
        {
            TaskDialog.Show("Early Stage Daylight", "Open a project (not a family) and run Setup again.");
            return Result.Cancelled;
        }

        if (SetupRunner.Run(doc) is not { } report)
        {
            TaskDialog.Show("Early Stage Daylight", "Setup failed: Revit did not accept the changes.");
            return Result.Failed;
        }

        new TaskDialog("Early Stage Daylight")
        {
            MainInstruction = report.Warnings > 0
                ? $"Setup finished with {report.Warnings} warning(s)."
                : report.Created > 0 ? "Setup finished. The project is ready." : "Nothing to do. The project is already set up.",
            MainContent = report.ToString(),
            FooterText = Disclaimer.GeneralText,
        }.Show();
        return Result.Succeeded;
    }
}

/// <summary>The Setup steps without UI, so the Dagslys window can run them automatically.</summary>
internal static class SetupRunner
{
    /// <returns>The report, or null if Revit rejected the changes.</returns>
    public static SetupReport? Run(Document doc)
    {
        var report = new SetupReport();
        Family? tag;
        using (var group = new TransactionGroup(doc, "Early Stage Daylight: Setup"))
        {
            group.Start();
            using (var t = new Transaction(doc, "Early Stage Daylight: Setup"))
            {
                t.Start();
                SharedParameterSetup.Run(doc, AddinPaths.SharedParameterFile, report);
                FilledRegionSetup.Run(doc, report);
                tag = SpaceTagSetup.Load(doc, AddinPaths.SpaceTagFamily, report);
                if (t.Commit() != TransactionStatus.Committed)
                {
                    group.RollBack();
                    return null;
                }
            }

            group.Assimilate();
        }

        // EditFamily cannot run inside a transaction.
        if (tag is not null)
        {
            SpaceTagSetup.CheckReadsTagParameter(doc, tag, report);
        }

        return report;
    }
}
