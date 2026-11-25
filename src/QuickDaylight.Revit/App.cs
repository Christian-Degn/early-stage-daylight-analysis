using Autodesk.Revit.UI;
using QuickDaylight.Revit.Commands;
using QuickDaylight.Revit.Ui;

namespace QuickDaylight.Revit;

/// <summary>Add-in entry point: builds the "Dagslys" ribbon tab.</summary>
public sealed class App : IExternalApplication
{
    public const string TabName = "Dagslys";

    public Result OnStartup(UIControlledApplication application)
    {
        try
        {
            application.CreateRibbonTab(TabName);
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            // Tab already exists (e.g. another INGENIØR'NE add-in created it).
        }

        var model = application.CreateRibbonPanel(TabName, "Model");
        Add<SetupCommand>(model, "Setup", "Setup", "Check or create shared parameters, filled region types and the Space tag.", "S", Icons.Blue);
        Add<SyncSpacesCommand>(model, "SyncSpaces", "Create/Sync\nSpaces", "Create or update MEP Spaces from the rooms in the linked ARK model.", "Sp", Icons.Blue);
        Add<ModelCheckCommand>(model, "ModelCheck", "Model\ncheck", "List model problems, rooms without windows and merge suggestions.", "MC", Icons.Blue);
        Add<PreviewCommand>(model, "Preview", "Preview", "3D preview of the analysis model with editable materials.", "3D", Icons.Blue);

        var analysis = application.CreateRibbonPanel(TabName, "Analysis");
        Add<RunLiveCommand>(analysis, "RunLive", "Run\n(Live)", "Quick sDA analysis of all or selected Spaces.", "▶", Icons.Green);
        Add<VerifyCommand>(analysis, "Verify", "Verify\nuncertain", "Re-run selected or Uncertain Spaces with the Verify preset.", "V", Icons.Green);

        var results = application.CreateRibbonPanel(TabName, "Results");
        Add<ResultsOverviewCommand>(results, "Results", "Results\noverview", "List of Spaces with sDA, category and status.", "R", Icons.Orange);
        Add<HeatmapToggleCommand>(results, "Heatmap", "Heatmap\non/off", "Show or hide the point-DA heatmap in the active plan view (drawn from the results stored in the model).", "H", Icons.Orange);
        Add<ExportCommand>(results, "Export", "Export\nreport", "Export a study report: plans with heatmap, results table (HTML for PDF) and Excel.", "R", Icons.Orange);

        var tools = application.CreateRibbonPanel(TabName, "Tools");
        Add<SettingsCommand>(tools, "Settings", "Settings", "Weather file, presets, categories and engine.", "⚙", Icons.Grey);
        Add<DiagnosticsCommand>(tools, "Diagnostics", "Diagnostics\nexport", "Export the extracted analysis model as JSON for debugging.", "{}", Icons.Grey);
        var about = Add<AboutCommand>(tools, "About", "About", "Version, Radiance and weather file status.", "i", Icons.Grey);
        about.AvailabilityClassName = typeof(AlwaysAvailable).FullName;

        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;

    private static PushButton Add<T>(RibbonPanel panel, string name, string text, string tooltip, string glyph, System.Windows.Media.Color color)
        where T : IExternalCommand
    {
        var data = new PushButtonData("QuickDaylight." + name, text, typeof(T).Assembly.Location, typeof(T).FullName)
        {
            ToolTip = tooltip,
            LargeImage = Icons.Create(glyph, color, 32),
            Image = Icons.Create(glyph, color, 16),
        };
        return (PushButton)panel.AddItem(data);
    }
}
