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

        // One button opens the Dagslys window (docs/PLAN-UI.md). The earlier buttons stay under "Classic tools"
        // until the window has been tested on real projects.
        var main = application.CreateRibbonPanel(TabName, "Dagslys");
        Add<DaylightCommand>(main, "Dagslys", "Dagslys", "Open the Dagslys window: 3D model, plan with heatmap, runs per level, results and documentation.", "☀", Theme.LightTaupe);

        var classic = (PulldownButton)main.AddItem(new PulldownButtonData("QuickDaylight.Classic", "Classic\ntools")
        {
            ToolTip = "The separate commands from before the Dagslys window.",
            LargeImage = Icons.Create("…", Icons.Grey, 32),
            Image = Icons.Create("…", Icons.Grey, 16),
        });
        AddTo<SetupCommand>(classic, "Setup", "Setup", "Check or create shared parameters, filled region types and the Space tag.", "S", Icons.Blue);
        AddTo<SyncSpacesCommand>(classic, "SyncSpaces", "Create/Sync Spaces", "Create or update MEP Spaces from the rooms in the linked ARK model.", "Sp", Icons.Blue);
        AddTo<ModelCheckCommand>(classic, "ModelCheck", "Model check", "List model problems, rooms without windows and merge suggestions.", "MC", Icons.Blue);
        AddTo<PreviewCommand>(classic, "Preview", "Preview", "3D preview of the analysis model with editable materials.", "3D", Icons.Blue);
        AddTo<RunLiveCommand>(classic, "RunLive", "Run (Live)", "Quick sDA analysis of all, one level's or selected Spaces; writes to the Spaces.", "▶", Icons.Green);
        AddTo<VerifyCommand>(classic, "Verify", "Verify uncertain", "Re-run selected or Uncertain Spaces with the Verify preset.", "V", Icons.Green);
        AddTo<ResultsOverviewCommand>(classic, "Results", "Results overview", "List of Spaces with sDA, category and status.", "R", Icons.Orange);
        AddTo<HeatmapToggleCommand>(classic, "Heatmap", "Heatmap on/off", "Show or hide the point-DA heatmap in the active plan view (drawn from the results stored in the model).", "H", Icons.Orange);
        AddTo<ExportCommand>(classic, "Export", "Export report", "Export a study report: plans with heatmap, results table (HTML for PDF) and Excel.", "R", Icons.Orange);
        AddTo<DiagnosticsCommand>(classic, "Diagnostics", "Diagnostics export", "Export the extracted analysis model as JSON for debugging.", "{}", Icons.Grey);

        var about = Add<AboutCommand>(main, "About", "About", "Version, Radiance and weather file status.", "i", Icons.Grey);
        about.AvailabilityClassName = typeof(AlwaysAvailable).FullName;

        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;

    private static void AddTo<T>(PulldownButton pulldown, string name, string text, string tooltip, string glyph, System.Windows.Media.Color color)
        where T : IExternalCommand =>
        pulldown.AddPushButton(new PushButtonData("QuickDaylight." + name, text, typeof(T).Assembly.Location, typeof(T).FullName)
        {
            ToolTip = tooltip,
            LargeImage = Icons.Create(glyph, color, 32),
            Image = Icons.Create(glyph, color, 16),
        });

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
