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
        TaskDialog.Show("Quick Daylight", $"{Feature} is not implemented yet ({Planned}).");
        return Result.Cancelled;
    }
}

[Transaction(TransactionMode.Manual)]
public sealed class SetupCommand : PlannedCommand
{
    protected override string Feature => "Setup";
    protected override string Planned => "phase 2, step 2b";
}

[Transaction(TransactionMode.Manual)]
public sealed class SyncSpacesCommand : PlannedCommand
{
    protected override string Feature => "Create/Sync Spaces";
    protected override string Planned => "phase 2, step 2c";
}

[Transaction(TransactionMode.Manual)]
public sealed class ModelCheckCommand : PlannedCommand
{
    protected override string Feature => "Model check";
    protected override string Planned => "phase 2, step 2d";
}

[Transaction(TransactionMode.Manual)]
public sealed class PreviewCommand : PlannedCommand
{
    protected override string Feature => "Preview";
    protected override string Planned => "phase 4";
}

[Transaction(TransactionMode.Manual)]
public sealed class RunLiveCommand : PlannedCommand
{
    protected override string Feature => "Run (Live)";
    protected override string Planned => "phase 2, step 2e";
}

[Transaction(TransactionMode.Manual)]
public sealed class VerifyCommand : PlannedCommand
{
    protected override string Feature => "Verify uncertain";
    protected override string Planned => "phase 3";
}

[Transaction(TransactionMode.Manual)]
public sealed class ResultsOverviewCommand : PlannedCommand
{
    protected override string Feature => "Results overview";
    protected override string Planned => "phase 3";
}

[Transaction(TransactionMode.Manual)]
public sealed class ExportCommand : PlannedCommand
{
    protected override string Feature => "Excel export";
    protected override string Planned => "phase 3";
}

[Transaction(TransactionMode.Manual)]
public sealed class SettingsCommand : PlannedCommand
{
    protected override string Feature => "Settings";
    protected override string Planned => "phase 2, step 2e";
}

[Transaction(TransactionMode.Manual)]
public sealed class DiagnosticsCommand : PlannedCommand
{
    protected override string Feature => "Diagnostics export";
    protected override string Planned => "phase 2, step 2d";
}

/// <summary>Enables a button also when no document is open.</summary>
public sealed class AlwaysAvailable : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories) => true;
}
