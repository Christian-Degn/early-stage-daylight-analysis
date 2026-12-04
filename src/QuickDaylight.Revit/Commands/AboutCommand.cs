using System.IO;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using QuickDaylight.Core;
using QuickDaylight.Radiance;

namespace QuickDaylight.Revit.Commands;

/// <summary>Shows version and checks that the Worker, Radiance and the weather file are in place.</summary>
[Transaction(TransactionMode.ReadOnly)]
public sealed class AboutCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var app = commandData.Application.Application;
        var sb = new StringBuilder();
        var ok = true;

        sb.AppendLine($"Early Stage Daylight {AddinPaths.Version}");
        sb.AppendLine($"Revit {app.VersionNumber} ({app.SubVersionNumber}, build {app.VersionBuild})");
        sb.AppendLine($"Add-in folder: {AddinPaths.AddinFolder}");
        sb.AppendLine();

        ok &= Check(sb, "Worker", AddinPaths.WorkerExe);
        ok &= Check(sb, "Weather file", AddinPaths.DefaultWeatherFile);
        ok &= Check(sb, "Shared parameter file", AddinPaths.SharedParameterFile);
        ok &= Check(sb, "Space tag family", AddinPaths.SpaceTagFamily);

        var radianceRoot = AddinPaths.RadianceRoot;
        if (radianceRoot is null)
        {
            ok = false;
            sb.AppendLine("✗ Radiance: not found (expected bin\\radiance next to the add-in)");
        }
        else
        {
            try
            {
                var version = new RadianceInstall(radianceRoot).VersionAsync().GetAwaiter().GetResult();
                sb.AppendLine($"✓ Radiance: {version}");
                sb.AppendLine($"    {radianceRoot}");
            }
            catch (Exception ex)
            {
                ok = false;
                sb.AppendLine($"✗ Radiance: found in {radianceRoot} but failed to run: {ex.Message}");
            }
        }

        var dialog = new TaskDialog("Early Stage Daylight")
        {
            MainInstruction = ok ? "Early Stage Daylight is installed correctly." : "Early Stage Daylight is missing files.",
            MainContent = sb.ToString(),
            FooterText = Disclaimer.GeneralText,
        };
        dialog.Show();
        return Result.Succeeded;
    }

    private static bool Check(StringBuilder sb, string label, string path)
    {
        var exists = File.Exists(path);
        sb.AppendLine($"{(exists ? "✓" : "✗")} {label}: {(exists ? Path.GetFileName(path) : "missing – " + path)}");
        return exists;
    }
}
