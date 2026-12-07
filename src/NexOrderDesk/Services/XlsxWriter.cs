using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;
namespace NexOrderDesk.Services;

/// <summary>A column of an Excel sheet: heading, width (characters) and kind of value.</summary>
public sealed record XlsxColumn(string Heading, double Width, XlsxKind Kind = XlsxKind.Text);
public enum XlsxKind { Text, Money, Date, Number }

/// <summary>
/// Writes a simple .xlsx workbook (one sheet: title, a "Generated on" line, bold headings with a filter, the rows and a
/// bold total line) without any extra library. Money has two decimals, dates are real Excel dates, the headings stay at
/// the top while scrolling. Opens in Excel, LibreOffice and Google Sheets.
/// </summary>
public static class XlsxWriter
{
    public static void Write(string path, string sheetName, string title, string subtitle, IReadOnlyList<XlsxColumn> cols,
                             IEnumerable<object?[]> rows, object?[]? totals = null)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            Put(zip, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                <Default Extension="xml" ContentType="application/xml"/>
                <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                <Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/>
                </Types>
                """);
            Put(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/>
                </Relationships>
                """);
            Put(zip, "docProps/core.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
                <dc:title>{X(title)}</dc:title><dc:creator>PromoSys</dc:creator>
                <dcterms:created xsi:type="dcterms:W3CDTF">{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}</dcterms:created>
                </cp:coreProperties>
                """);
            var sheet = Safe(sheetName);
            Put(zip, "xl/workbook.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                <sheets><sheet name="{X(sheet)}" sheetId="1" r:id="rId1"/></sheets>
                <definedNames><definedName name="_xlnm._FilterDatabase" localSheetId="0" hidden="1">'{X(sheet.Replace("'", "''"))}'!$A$4:${ColName(cols.Count - 1)}$4</definedName></definedNames>
                </workbook>
                """);
            Put(zip, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
                </Relationships>
                """);
            // styles: 0 normal, 1 title, 2 grey note, 3 heading, 4 money, 5 date, 6 total text, 7 total money, 8 number, 9 heading right
            Put(zip, "xl/styles.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                <numFmts count="2"><numFmt numFmtId="164" formatCode="#,##0.00"/><numFmt numFmtId="165" formatCode="m/d/yyyy"/></numFmts>
                <fonts count="4">
                  <font><sz val="10"/><name val="Arial"/></font>
                  <font><b/><sz val="15"/><name val="Arial"/></font>
                  <font><i/><sz val="9"/><color rgb="FF808080"/><name val="Arial"/></font>
                  <font><b/><sz val="10"/><name val="Arial"/></font>
                </fonts>
                <fills count="3">
                  <fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill>
                  <fill><patternFill patternType="solid"><fgColor rgb="FFE9ECF2"/><bgColor indexed="64"/></patternFill></fill>
                </fills>
                <borders count="3">
                  <border><left/><right/><top/><bottom/><diagonal/></border>
                  <border><left/><right/><top/><bottom style="thin"><color rgb="FFD0D4DC"/></bottom><diagonal/></border>
                  <border><left/><right/><top style="medium"><color rgb="FF505866"/></top><bottom style="medium"><color rgb="FF505866"/></bottom><diagonal/></border>
                </borders>
                <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                <cellXfs count="10">
                  <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1"><alignment vertical="top" wrapText="1"/></xf>
                  <xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>
                  <xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1"/>
                  <xf numFmtId="0" fontId="3" fillId="2" borderId="2" xfId="0" applyFont="1" applyFill="1" applyBorder="1"><alignment vertical="center" wrapText="1"/></xf>
                  <xf numFmtId="164" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1"><alignment vertical="top"/></xf>
                  <xf numFmtId="165" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1"><alignment horizontal="left" vertical="top"/></xf>
                  <xf numFmtId="0" fontId="3" fillId="2" borderId="2" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>
                  <xf numFmtId="164" fontId="3" fillId="2" borderId="2" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1"/>
                  <xf numFmtId="1" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1"><alignment vertical="top"/></xf>
                  <xf numFmtId="0" fontId="3" fillId="2" borderId="2" xfId="0" applyFont="1" applyFill="1" applyBorder="1"><alignment horizontal="right" vertical="center" wrapText="1"/></xf>
                </cellXfs>
                <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
                </styleSheet>
                """);

            var sb = new StringBuilder();
            sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""").Append('\n');
            sb.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");
            sb.Append("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="4" topLeftCell="A5" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
            sb.Append("<cols>");
            for (int i = 0; i < cols.Count; i++)
                sb.Append($"""<col min="{i + 1}" max="{i + 1}" width="{cols[i].Width.ToString(CultureInfo.InvariantCulture)}" customWidth="1"/>""");
            sb.Append("</cols><sheetData>");
            int r = 1;
            sb.Append($"""<row r="{r}" ht="22" customHeight="1">""").Append(TextCell(0, r, title, 1)).Append("</row>"); r++;
            sb.Append($"""<row r="{r}">""").Append(TextCell(0, r, subtitle, 2)).Append("</row>"); r++;
            r++;                                                         // an empty line, then the headings on row 4
            sb.Append($"""<row r="{r}" ht="28" customHeight="1">""");
            for (int i = 0; i < cols.Count; i++) sb.Append(TextCell(i, r, cols[i].Heading, cols[i].Kind is XlsxKind.Money or XlsxKind.Number ? 9 : 3));
            sb.Append("</row>"); r++;
            int first = r;
            foreach (var row in rows)
            {
                sb.Append($"""<row r="{r}">""");
                for (int i = 0; i < cols.Count && i < row.Length; i++) sb.Append(Cell(i, r, row[i], cols[i].Kind, false));
                sb.Append("</row>"); r++;
            }
            int lastData = r - 1;
            if (totals != null)
            {
                sb.Append($"""<row r="{r}">""");
                for (int i = 0; i < cols.Count; i++)
                {
                    var v = i < totals.Length ? totals[i] : null;
                    if (v is decimal or double or int && cols[i].Kind == XlsxKind.Money && lastData >= first)
                        sb.Append($"""<c r="{ColName(i)}{r}" s="7"><f>SUBTOTAL(9,{ColName(i)}{first}:{ColName(i)}{lastData})</f><v>{Num(v)}</v></c>""");
                    else sb.Append(Cell(i, r, v, cols[i].Kind, true));
                }
                sb.Append("</row>");
            }
            sb.Append("</sheetData>");
            sb.Append($"""<autoFilter ref="A4:{ColName(cols.Count - 1)}{Math.Max(4, lastData)}"/>""");
            sb.Append("""<pageMargins left="0.4" right="0.4" top="0.5" bottom="0.5" header="0.3" footer="0.3"/>""");
            sb.Append("""<pageSetup orientation="landscape" fitToHeight="0"/>""");
            sb.Append("</worksheet>");
            Put(zip, "xl/worksheets/sheet1.xml", sb.ToString());
        }
        File.Move(tmp, path, true);
    }

    private static string Cell(int c, int r, object? v, XlsxKind kind, bool total)
    {
        var at = ColName(c) + r;
        switch (v)
        {
            case null: return total ? $"""<c r="{at}" s="6"/>""" : "";
            case DateTime d:
                return $"""<c r="{at}" s="{(total ? 6 : 5)}"><v>{d.Date.ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>""";
            case decimal or double or int or long:
                return $"""<c r="{at}" s="{(total ? 7 : kind == XlsxKind.Money ? 4 : 8)}"><v>{Num(v)}</v></c>""";
            default:
                return TextCell(c, r, v.ToString() ?? "", total ? 6 : 0);
        }
    }

    private static string TextCell(int c, int r, string text, int style) =>
        text.Length == 0 ? $"""<c r="{ColName(c)}{r}" s="{style}"/>"""
                         : $"""<c r="{ColName(c)}{r}" s="{style}" t="inlineStr"><is><t xml:space="preserve">{X(text)}</t></is></c>""";

    private static string Num(object v) => Convert.ToDecimal(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);

    public static string ColName(int i)
    {
        var s = "";
        for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s;
        return s;
    }

    /// <summary>Text for XML, without characters XML does not allow.</summary>
    private static string X(string s)
    {
        var clean = new StringBuilder(s.Length);
        foreach (var ch in s) if (ch == '\t' || ch == '\n' || ch == '\r' || ch >= ' ' && ch != '￾' && ch != '￿') clean.Append(ch);
        return SecurityElement.Escape(clean.ToString()) ?? "";
    }

    private static string Safe(string name)
    {
        var s = new string(name.Where(c => "[]:*?/\\".IndexOf(c) < 0).ToArray()).Trim();
        return s.Length == 0 ? "Sheet1" : s.Length > 31 ? s[..31] : s;
    }

    private static void Put(ZipArchive zip, string name, string content)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
        w.Write(content.Replace("\r\n", "\n"));
    }
}
