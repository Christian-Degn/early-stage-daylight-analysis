using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace QuickDaylight.Core.Output;

/// <summary>
/// Writes a single-sheet .xlsx file (Office Open XML) without external libraries, so the Revit add-in has no
/// dependency that could clash with assemblies Revit loads. Cells are strings, numbers or empty; the first row is bold.
/// </summary>
public static class XlsxWriter
{
    public static void Write(string path, string sheetName, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<object?>> rows, IReadOnlyList<double>? columnWidths = null)
    {
        using var stream = File.Create(path);
        Write(stream, sheetName, header, rows, columnWidths);
    }

    public static void Write(Stream stream, string sheetName, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<object?>> rows, IReadOnlyList<double>? columnWidths = null)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        Add(zip, "[Content_Types].xml",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
        Add(zip, "_rels/.rels",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        Add(zip, "xl/workbook.xml",
            $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{Escape(SheetName(sheetName))}" sheetId="1" r:id="rId1"/></sheets></workbook>""");
        Add(zip, "xl/_rels/workbook.xml.rels",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
        Add(zip, "xl/styles.xml",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="2"><xf fontId="0"/><xf fontId="1" applyFont="1"/></cellXfs></styleSheet>""");

        var sheet = new StringBuilder();
        sheet.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        sheet.Append("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        if (columnWidths is { Count: > 0 })
        {
            sheet.Append("<cols>");
            for (var i = 0; i < columnWidths.Count; i++)
            {
                sheet.Append(CultureInfo.InvariantCulture, $"""<col min="{i + 1}" max="{i + 1}" width="{columnWidths[i]}" customWidth="1"/>""");
            }

            sheet.Append("</cols>");
        }

        sheet.Append("<sheetData>");
        var rowIndex = 1;
        AppendRow(sheet, rowIndex++, header.Cast<object?>().ToList(), bold: true);
        foreach (var row in rows)
        {
            AppendRow(sheet, rowIndex++, row, bold: false);
        }

        sheet.Append("</sheetData>");
        sheet.Append(CultureInfo.InvariantCulture, $"""<autoFilter ref="A1:{Column(header.Count - 1)}{Math.Max(rowIndex - 1, 1)}"/>""");
        sheet.Append("</worksheet>");
        Add(zip, "xl/worksheets/sheet1.xml", sheet.ToString());
    }

    private static void AppendRow(StringBuilder sb, int row, IReadOnlyList<object?> values, bool bold)
    {
        sb.Append(CultureInfo.InvariantCulture, $"""<row r="{row}">""");
        for (var c = 0; c < values.Count; c++)
        {
            var reference = $"{Column(c)}{row}";
            var style = bold ? """ s="1" """ : " ";
            switch (values[c])
            {
                case null:
                    break;
                case int or long or double or float or decimal:
                    sb.Append(CultureInfo.InvariantCulture, $"""<c r="{reference}"{style}><v>{Convert.ToDouble(values[c], CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture)}</v></c>""");
                    break;
                default:
                    sb.Append(CultureInfo.InvariantCulture, $"""<c r="{reference}"{style}t="inlineStr"><is><t xml:space="preserve">{Escape(Convert.ToString(values[c], CultureInfo.InvariantCulture) ?? "")}</t></is></c>""");
                    break;
            }
        }

        sb.Append("</row>");
    }

    /// <summary>Column letters: 0 → A, 25 → Z, 26 → AA.</summary>
    public static string Column(int index)
    {
        var s = "";
        for (var i = index + 1; i > 0; i = (i - 1) / 26)
        {
            s = (char)('A' + ((i - 1) % 26)) + s;
        }

        return s;
    }

    /// <summary>Excel sheet names: max 31 characters, no []:*?/\.</summary>
    private static string SheetName(string name)
    {
        var clean = new string(name.Where(ch => "[]:*?/\\".IndexOf(ch) < 0).ToArray());
        return clean.Length == 0 ? "Sheet1" : clean[..Math.Min(31, clean.Length)];
    }

    private static string Escape(string s) => SecurityElement.Escape(s) ?? "";

    private static void Add(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
