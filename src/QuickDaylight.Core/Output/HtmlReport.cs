using QuickDaylight.Core.Materials;
using System.Globalization;
using System.Net;
using System.Text;

namespace QuickDaylight.Core.Output;

/// <summary>A plan image in the report.</summary>
public sealed record ReportImage(string Title, string File);

/// <summary>One Space row in the report.</summary>
public sealed record ReportRow(
    string Level,
    string Number,
    string Name,
    string Usage,
    double? Area,
    double? GlassArea,
    int? Sda,
    string Category,
    string Status,
    string Preset,
    string LastRun)
{
    public double? GlassRatio => Area is > 0 && GlassArea is > 0 ? 100 * GlassArea / Area : null;
    public bool IsDocumentation { get; init; }
    public string Use => Sda is null ? "" : IsDocumentation ? "Dokumentation" : "Indledende";
}

/// <summary>Everything the study report shows.</summary>
public sealed record ReportData(
    string Project,
    string LinkedModel,
    DateTimeOffset Created,
    string RunInfo,
    double NorthAngleDegrees,
    IReadOnlyList<ReportImage> Images,
    IReadOnlyList<ReportRow> Rows)
{
    public string ZoneName { get; init; } = "Space";
    public HeatmapPalette HeatmapPalette { get; init; } = HeatmapPalette.Magma;
    public IReadOnlyList<GlassUse> CurrentGlassSchedule { get; init; } = [];
    public IReadOnlyList<GlazingPanelUse> CurrentGlazingPanelOverrides { get; init; } = [];
    public string OutputLabel => Disclaimer.ForResults(Rows.Where(row => row.Sda.HasValue).Select(row => row.IsDocumentation));
}

/// <summary>
/// The study report (brief section 8.3, export): a self-contained HTML page with the disclaimer, run data, plan
/// images with the heatmap, the colour bands and a results table. Printed to PDF from the browser.
/// </summary>
public static class HtmlReport
{
    public static string Build(ReportData d)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        static string N(double? v, string format) => v is { } x ? x.ToString(format, CultureInfo.InvariantCulture) : "";
        var counts = d.Rows.GroupBy(r => r.Category).ToDictionary(g => g.Key, g => g.Count());
        var outputLabel = d.OutputLabel;

        var sb = new StringBuilder();
        sb.Append("<!doctype html><html lang=\"da\"><head><meta charset=\"utf-8\">");
        sb.Append(CultureInfo.InvariantCulture, $"<title>Dagslys – {E(d.Project)}</title>");
        sb.Append("""
            <style>
            body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#222}
            h1{font-size:22px;margin:0 0 4px} h2{font-size:17px;margin:28px 0 8px;page-break-after:avoid}
            .disclaimer{background:#fff4d6;border:1px solid #e0b84a;padding:8px 12px;font-weight:600;margin:12px 0}
            .meta{color:#555;font-size:13px} .meta td{padding:1px 12px 1px 0}
            table.results{border-collapse:collapse;font-size:12px;width:100%}
            table.results th{background:#eee;text-align:left;padding:4px 6px;border-bottom:1px solid #999}
            table.results td{padding:3px 6px;border-bottom:1px solid #ddd} td.num{text-align:right}
            .Passed{background:#d9f2d0} .Uncertain{background:#fff3b0} .Underperforming{background:#f8cfcb}
            .plan{page-break-inside:avoid;margin-bottom:18px} .plan img{max-width:100%;border:1px solid #ccc}
            .bands span{display:inline-block;padding:2px 6px;font-size:11px;margin-right:2px}
            .summary span{display:inline-block;padding:3px 10px;margin-right:6px;border-radius:3px}
            @media print{body{margin:10mm} h2{page-break-before:auto}}
            </style></head><body>
            """);
        sb.Append(CultureInfo.InvariantCulture, $"<h1>Dagslysanalyse – {E(d.Project)}</h1>");
        sb.Append(CultureInfo.InvariantCulture, $"<div class=\"disclaimer\">{E(outputLabel)}</div>");
        sb.Append("<table class=\"meta\">");
        sb.Append(CultureInfo.InvariantCulture, $"<tr><td>Date</td><td>{d.Created:yyyy-MM-dd HH:mm}</td></tr>");
        sb.Append(CultureInfo.InvariantCulture, $"<tr><td>{(d.ZoneName == "Room" ? "Open model" : "Linked model")}</td><td>{E(d.LinkedModel)}</td></tr>");
        sb.Append(CultureInfo.InvariantCulture, $"<tr><td>Analysis</td><td>{E(d.RunInfo)}</td></tr>");
        sb.Append(CultureInfo.InvariantCulture, $"<tr><td>True north</td><td>{E(ModelCheckReportNorth(d.NorthAngleDegrees))}</td></tr>");
        sb.Append("<tr><td>Metric</td><td>sDA: share of points with daylight ≥ 300 lux in at least 50 % of the 4380 brightest hours. Categories: Passed ≥ 60 %, Uncertain 40–59 %, Underperforming &lt; 40 %.</td></tr>");
        sb.Append("</table>");

        sb.Append("<p class=\"summary\">");
        foreach (var c in new[] { "Passed", "Uncertain", "Underperforming" })
        {
            sb.Append(CultureInfo.InvariantCulture, $"<span class=\"{c}\">{c}: {counts.GetValueOrDefault(c)}</span>");
        }

        sb.Append(CultureInfo.InvariantCulture, $"<span>Not analysed: {d.Rows.Count(r => string.IsNullOrEmpty(r.Category))}</span></p>");

        if (d.CurrentGlassSchedule.Count > 0)
        {
            sb.Append("<h2>Glass in the current analysis model</h2><table class=\"results\"><tr><th>Glass type</th><th>LT</th><th>Elements</th></tr>");
            foreach (var glass in d.CurrentGlassSchedule)
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"<tr><td>{E(glass.Name)}</td><td class=\"num\">{glass.Lt:0.00}</td><td class=\"num\">{glass.Elements}</td></tr>");
            }

            sb.Append("</table>");
        }

        if (d.CurrentGlazingPanelOverrides.Count > 0)
        {
            sb.Append("<h2>Glazing panel overrides in the current analysis model</h2><table class=\"results\"><tr><th>Family type</th><th>Panel</th><th>Scope</th><th>Glass type</th><th>LT</th><th>Windows applied</th></tr>");
            foreach (var panel in d.CurrentGlazingPanelOverrides)
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"<tr><td>{E(panel.FamilyType)}</td><td>{E(panel.Panel)}</td><td>{E(panel.Scope)}</td><td>{E(panel.GlassType)}</td><td class=\"num\">{N(panel.Lt, "0.00")}</td><td class=\"num\">{panel.Windows}</td></tr>");
            }

            sb.Append("</table>");
        }

        if (d.Images.Count > 0)
        {
            sb.Append("<h2>Plans – point DA</h2><p class=\"bands\">");
            foreach (var b in HeatmapBands.ForPalette(d.HeatmapPalette))
            {
                var light = (0.299 * b.Color.R) + (0.587 * b.Color.G) + (0.114 * b.Color.B) > 150;
                sb.Append(CultureInfo.InvariantCulture, $"<span style=\"background:rgb({b.Color.R},{b.Color.G},{b.Color.B});color:{(light ? "#000" : "#fff")}\">{b.FromPercent}–{b.ToPercent} %</span>");
            }

            sb.Append("</p>");
            foreach (var img in d.Images)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<div class=\"plan\"><h2>{E(img.Title)}</h2><img src=\"{E(img.File)}\" alt=\"{E(img.Title)}\"></div>");
            }
        }

        sb.Append(CultureInfo.InvariantCulture, $"<h2>Results per {E(d.ZoneName)}</h2><table class=\"results\"><tr>");
        foreach (var h in new[] { "Level", "Number", "Name", "Usage", "Area m²", "Glass m²", "Glass/floor %", "sDA %", "Category", "Status", "Preset", "Anvendelse", "Last run" })
        {
            sb.Append(CultureInfo.InvariantCulture, $"<th>{E(h)}</th>");
        }

        sb.Append("</tr>");
        foreach (var r in d.Rows)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<tr class=\"{E(r.Category)}\"><td>{E(r.Level)}</td><td>{E(r.Number)}</td><td>{E(r.Name)}</td><td>{E(r.Usage)}</td>");
            sb.Append(CultureInfo.InvariantCulture, $"<td class=\"num\">{N(r.Area, "0.0")}</td><td class=\"num\">{N(r.GlassArea, "0.00")}</td><td class=\"num\">{N(r.GlassRatio, "0.0")}</td>");
            sb.Append(CultureInfo.InvariantCulture, $"<td class=\"num\">{(r.Sda is { } s ? s.ToString(CultureInfo.InvariantCulture) : "")}</td><td>{E(r.Category)}</td><td>{E(r.Status)}</td><td>{E(r.Preset)}</td><td>{E(r.Use)}</td><td>{E(r.LastRun)}</td></tr>");
        }

        sb.Append("</table>");
        sb.Append(CultureInfo.InvariantCulture, $"<p class=\"meta\">Early Stage Daylight · INGENIØR'NE · {E(outputLabel)}</p>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static string ModelCheckReportNorth(double degrees) => Model.ModelCheckReport.NorthText(degrees);
}
