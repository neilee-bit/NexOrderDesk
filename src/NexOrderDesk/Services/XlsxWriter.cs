using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;
namespace NexOrderDesk.Services;

/// <summary>A column of an Excel sheet: heading, width (characters; 0 = automatic) and kind of value.</summary>
public sealed record XlsxColumn(string Heading, double Width, XlsxKind Kind = XlsxKind.Text);
public enum XlsxKind { Text, Money, Date, Number }

/// <summary>One sheet of a workbook: title, a line under it (period, filters, when it was made), columns, rows and totals.</summary>
public sealed class XlsxSheet
{
    public string Name { get; init; } = "Sheet1";
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public IReadOnlyList<XlsxColumn> Columns { get; init; } = Array.Empty<XlsxColumn>();
    public IEnumerable<object?[]> Rows { get; init; } = Array.Empty<object?[]>();
    /// <summary>The total line under the rows (money / number cells become SUBTOTAL formulas, so a filter updates them).</summary>
    public object?[]? Totals { get; init; }
}

/// <summary>
/// v0.6.14 professional Excel reports without any extra library: the company name and report title on top, the period
/// and when it was made, dark column headings (with filter buttons) that stay at the top while scrolling, alternating
/// row shading, light borders, LKR money with two decimals ("Rs 1,250.00"), real dates (dd-Mmm-yyyy), automatic column
/// widths (long text wraps instead of being cut off), a bold total line, and a print layout (fits the page width,
/// landscape when wide, headings repeated on every page, page numbers). Opens in Excel, LibreOffice and Google Sheets.
/// </summary>
public static class XlsxWriter
{
    public const string Company = "PROMOTEES";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>One sheet (the same call as before v0.6.14).</summary>
    public static void Write(string path, string sheetName, string title, string subtitle, IReadOnlyList<XlsxColumn> cols,
                             IEnumerable<object?[]> rows, object?[]? totals = null) =>
        WriteBook(path, title, new[] { new XlsxSheet { Name = sheetName, Title = title, Subtitle = subtitle, Columns = cols, Rows = rows, Totals = totals } });

    /// <summary>A workbook with one or more sheets.</summary>
    public static void WriteBook(string path, string title, IReadOnlyList<XlsxSheet> sheets)
    {
        if (sheets.Count == 0) throw new ArgumentException("No sheets", nameof(sheets));
        var names = new List<string>();
        foreach (var s in sheets)
        {
            var n = Safe(s.Name); var b = n; int k = 2;
            while (names.Contains(n, StringComparer.OrdinalIgnoreCase)) n = (b.Length > 27 ? b[..27] : b) + " " + k++;
            names.Add(n);
        }
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var ct = new StringBuilder("""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                <Default Extension="xml" ContentType="application/xml"/>
                <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                <Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/>

                """);
            for (int i = 0; i < sheets.Count; i++)
                ct.Append($"""<Override PartName="/xl/worksheets/sheet{i + 1}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""").Append('\n');
            ct.Append("</Types>");
            Put(zip, "[Content_Types].xml", ct.ToString());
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

            var wb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" + "\n" +
                """<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>""");
            for (int i = 0; i < sheets.Count; i++) wb.Append($"""<sheet name="{X(names[i])}" sheetId="{i + 1}" r:id="rId{i + 1}"/>""");
            wb.Append("</sheets><definedNames>");
            for (int i = 0; i < sheets.Count; i++)
            {
                var q = "'" + X(names[i].Replace("'", "''")) + "'";
                var last = ColName(Math.Max(0, sheets[i].Columns.Count - 1));
                wb.Append($"""<definedName name="_xlnm._FilterDatabase" localSheetId="{i}" hidden="1">{q}!$A${HeadRow}:${last}${HeadRow}</definedName>""");
                wb.Append($"""<definedName name="_xlnm.Print_Titles" localSheetId="{i}">{q}!${HeadRow}:${HeadRow}</definedName>""");
            }
            wb.Append("</definedNames></workbook>");
            Put(zip, "xl/workbook.xml", wb.ToString());

            var rels = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" + "\n" +
                """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
            for (int i = 0; i < sheets.Count; i++)
                rels.Append($"""<Relationship Id="rId{i + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i + 1}.xml"/>""");
            rels.Append($"""<Relationship Id="rId{sheets.Count + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
            Put(zip, "xl/_rels/workbook.xml.rels", rels.ToString());
            Put(zip, "xl/styles.xml", Styles);
            for (int i = 0; i < sheets.Count; i++) Put(zip, $"xl/worksheets/sheet{i + 1}.xml", Sheet(sheets[i], i == 0));
        }
        File.Move(tmp, path, true);
    }

    // ------------------------------------------------------------------ styles
    // 0 normal · 1 company · 2 title · 3 subtitle · 4 heading · 5 heading (right)
    // 6/7 text (odd/even) · 8/9 text wrapped · 10/11 money · 12/13 date · 14/15 number
    // 16 total label · 17 total money · 18 total number · 19 total blank
    private const int HeadRow = 5;
    private const string Navy = "FF1F2A44", Band = "FFF3F6FA", Grid = "FFD9DEE6", TotalFill = "FFE6EBF3";
    private static readonly string Styles = $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
        <numFmts count="3">
          <numFmt numFmtId="164" formatCode="&quot;Rs &quot;#,##0.00;[Red]&quot;-Rs &quot;#,##0.00;&quot;Rs &quot;0.00"/>
          <numFmt numFmtId="165" formatCode="dd\-mmm\-yyyy"/>
          <numFmt numFmtId="166" formatCode="#,##0"/>
        </numFmts>
        <fonts count="6">
          <font><sz val="10"/><color rgb="FF1E2530"/><name val="Calibri"/><family val="2"/></font>
          <font><b/><sz val="16"/><color rgb="{Navy}"/><name val="Calibri"/><family val="2"/></font>
          <font><b/><sz val="13"/><color rgb="FF1E2530"/><name val="Calibri"/><family val="2"/></font>
          <font><i/><sz val="9"/><color rgb="FF6B7280"/><name val="Calibri"/><family val="2"/></font>
          <font><b/><sz val="10"/><color rgb="FFFFFFFF"/><name val="Calibri"/><family val="2"/></font>
          <font><b/><sz val="10"/><color rgb="FF1E2530"/><name val="Calibri"/><family val="2"/></font>
        </fonts>
        <fills count="5">
          <fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill>
          <fill><patternFill patternType="solid"><fgColor rgb="{Navy}"/><bgColor indexed="64"/></patternFill></fill>
          <fill><patternFill patternType="solid"><fgColor rgb="{Band}"/><bgColor indexed="64"/></patternFill></fill>
          <fill><patternFill patternType="solid"><fgColor rgb="{TotalFill}"/><bgColor indexed="64"/></patternFill></fill>
        </fills>
        <borders count="4">
          <border><left/><right/><top/><bottom/><diagonal/></border>
          <border><left style="thin"><color rgb="{Grid}"/></left><right style="thin"><color rgb="{Grid}"/></right><top style="thin"><color rgb="{Grid}"/></top><bottom style="thin"><color rgb="{Grid}"/></bottom><diagonal/></border>
          <border><left style="thin"><color rgb="{Navy}"/></left><right style="thin"><color rgb="{Navy}"/></right><top style="thin"><color rgb="{Navy}"/></top><bottom style="thin"><color rgb="{Navy}"/></bottom><diagonal/></border>
          <border><left style="thin"><color rgb="{Grid}"/></left><right style="thin"><color rgb="{Grid}"/></right><top style="medium"><color rgb="{Navy}"/></top><bottom style="double"><color rgb="{Navy}"/></bottom><diagonal/></border>
        </borders>
        <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
        <cellXfs count="20">
          <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
          <xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"><alignment vertical="center"/></xf>
          <xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1"><alignment vertical="center"/></xf>
          <xf numFmtId="0" fontId="3" fillId="0" borderId="0" xfId="0" applyFont="1"><alignment vertical="center"/></xf>
          <xf numFmtId="0" fontId="4" fillId="2" borderId="2" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="left" vertical="center" wrapText="1" indent="1"/></xf>
          <xf numFmtId="0" fontId="4" fillId="2" borderId="2" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center" wrapText="1" indent="1"/></xf>
          <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment vertical="center" indent="1"/></xf>
          <xf numFmtId="0" fontId="0" fillId="3" borderId="1" xfId="0" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="center" indent="1"/></xf>
          <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment vertical="center" wrapText="1" indent="1"/></xf>
          <xf numFmtId="0" fontId="0" fillId="3" borderId="1" xfId="0" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="center" wrapText="1" indent="1"/></xf>
          <xf numFmtId="164" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center" indent="1"/></xf>
          <xf numFmtId="164" fontId="0" fillId="3" borderId="1" xfId="0" applyNumberFormat="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center" indent="1"/></xf>
          <xf numFmtId="165" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
          <xf numFmtId="165" fontId="0" fillId="3" borderId="1" xfId="0" applyNumberFormat="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
          <xf numFmtId="166" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center" indent="1"/></xf>
          <xf numFmtId="166" fontId="0" fillId="3" borderId="1" xfId="0" applyNumberFormat="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center" indent="1"/></xf>
          <xf numFmtId="0" fontId="5" fillId="4" borderId="3" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="center" indent="1"/></xf>
          <xf numFmtId="164" fontId="5" fillId="4" borderId="3" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center" indent="1"/></xf>
          <xf numFmtId="166" fontId="5" fillId="4" borderId="3" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center" indent="1"/></xf>
          <xf numFmtId="0" fontId="5" fillId="4" borderId="3" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>
        </cellXfs>
        <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;

    // ------------------------------------------------------------------ one sheet
    private static string Sheet(XlsxSheet s, bool selected)
    {
        var cols = s.Columns;
        var rows = s.Rows.ToList();
        int n = Math.Max(1, cols.Count);

        // automatic widths: the heading (in up to two lines) and the longest value, within sensible limits
        var widths = new double[n];
        var wrap = new bool[n];
        for (int i = 0; i < cols.Count; i++)
        {
            var c = cols[i];
            double head = c.Heading.Split(' ').Select(w => w.Length).DefaultIfEmpty(4).Max() + 3;
            head = Math.Max(head, Math.Min(c.Heading.Length + 3, 18));
            double content = rows.Select(r => i < r.Length ? Shown(r[i], c.Kind).Length : 0).DefaultIfEmpty(0).Max() + 2;
            if (s.Totals is { } t && i < t.Length && t[i] != null) content = Math.Max(content, Shown(t[i], c.Kind).Length + 3);
            double max = c.Kind == XlsxKind.Text ? 46 : 22;
            double w = Math.Clamp(Math.Max(head, content), c.Kind == XlsxKind.Date ? 12.5 : 8, max);
            if (c.Width > 0) w = Math.Max(w, Math.Min(c.Width, max));
            widths[i] = Math.Round(w, 1);
            wrap[i] = c.Kind == XlsxKind.Text && content > max;
        }
        bool landscape = widths.Sum() > 92;
        int lastCol = n - 1;

        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""").Append('\n');
        sb.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");
        sb.Append("""<sheetPr><pageSetUpPr fitToPage="1"/></sheetPr>""");
        sb.Append($"""<sheetViews><sheetView workbookViewId="0" showGridLines="0"{(selected ? " tabSelected=\"1\"" : "")}><pane ySplit="{HeadRow}" topLeftCell="A{HeadRow + 1}" activePane="bottomLeft" state="frozen"/><selection pane="bottomLeft" activeCell="A{HeadRow + 1}" sqref="A{HeadRow + 1}"/></sheetView></sheetViews>""");
        sb.Append("""<sheetFormatPr defaultRowHeight="18" customHeight="1"/>""");
        sb.Append("<cols>");
        for (int i = 0; i < n; i++) sb.Append($"""<col min="{i + 1}" max="{i + 1}" width="{widths[i].ToString(Inv)}" customWidth="1"/>""");
        sb.Append("</cols><sheetData>");
        sb.Append($"""<row r="1" ht="24" customHeight="1">{TextCell(0, 1, Company, 1)}</row>""");
        sb.Append($"""<row r="2" ht="20" customHeight="1">{TextCell(0, 2, s.Title, 2)}</row>""");
        sb.Append($"""<row r="3" ht="16" customHeight="1">{TextCell(0, 3, s.Subtitle, 3)}</row>""");
        sb.Append("""<row r="4" ht="8" customHeight="1"/>""");
        sb.Append($"""<row r="{HeadRow}" ht="32" customHeight="1">""");
        for (int i = 0; i < cols.Count; i++) sb.Append(TextCell(i, HeadRow, cols[i].Heading, cols[i].Kind is XlsxKind.Money or XlsxKind.Number ? 5 : 4));
        sb.Append("</row>");
        int r = HeadRow + 1, first = r;
        foreach (var row in rows)
        {
            bool even = (r - first) % 2 == 1;
            sb.Append($"""<row r="{r}">""");
            for (int i = 0; i < cols.Count; i++) sb.Append(Cell(i, r, i < row.Length ? row[i] : null, cols[i].Kind, even, wrap[i]));
            sb.Append("</row>"); r++;
        }
        int lastData = r - 1;
        if (s.Totals != null)
        {
            sb.Append($"""<row r="{r}" ht="22" customHeight="1">""");
            for (int i = 0; i < cols.Count; i++)
            {
                var v = i < s.Totals.Length ? s.Totals[i] : null;
                var at = ColName(i) + r;
                bool sum = v is decimal or double or int or long && cols[i].Kind is XlsxKind.Money or XlsxKind.Number;
                if (sum && lastData >= first)
                    sb.Append($"""<c r="{at}" s="{(cols[i].Kind == XlsxKind.Money ? 17 : 18)}"><f>SUBTOTAL(9,{ColName(i)}{first}:{ColName(i)}{lastData})</f><v>{Num(v!)}</v></c>""");
                else if (v is decimal or double or int or long)
                    sb.Append($"""<c r="{at}" s="{(cols[i].Kind == XlsxKind.Money ? 17 : 18)}"><v>{Num(v)}</v></c>""");
                else if (v != null) sb.Append(TextCell(i, r, v.ToString() ?? "", 16));
                else sb.Append($"""<c r="{at}" s="19"/>""");
            }
            sb.Append("</row>");
        }
        sb.Append("</sheetData>");
        sb.Append($"""<autoFilter ref="A{HeadRow}:{ColName(lastCol)}{Math.Max(HeadRow, lastData)}"/>""");
        sb.Append("""<printOptions horizontalCentered="1"/>""");
        sb.Append("""<pageMargins left="0.4" right="0.4" top="0.55" bottom="0.6" header="0.25" footer="0.3"/>""");
        sb.Append($"""<pageSetup paperSize="9" orientation="{(landscape ? "landscape" : "portrait")}" fitToWidth="1" fitToHeight="0"/>""");
        sb.Append($"""<headerFooter><oddHeader>&amp;L&amp;8{X(Company)}&amp;R&amp;8{X(s.Title.Replace("&", "&&"))}</oddHeader><oddFooter>&amp;L&amp;8PromoSys · printed &amp;D&amp;R&amp;8Page &amp;P of &amp;N</oddFooter></headerFooter>""");
        sb.Append("</worksheet>");
        return sb.ToString();
    }

    private static string Cell(int c, int r, object? v, XlsxKind kind, bool even, bool wrap)
    {
        var at = ColName(c) + r;
        int e = even ? 1 : 0;
        switch (v)
        {
            case null: return $"""<c r="{at}" s="{(kind switch { XlsxKind.Money => 10, XlsxKind.Date => 12, XlsxKind.Number => 14, _ => wrap ? 8 : 6 }) + e}"/>""";
            case DateTime d: return $"""<c r="{at}" s="{12 + e}"><v>{d.Date.ToOADate().ToString(Inv)}</v></c>""";
            case DateTimeOffset dto: return $"""<c r="{at}" s="{12 + e}"><v>{dto.LocalDateTime.Date.ToOADate().ToString(Inv)}</v></c>""";
            case decimal or double or int or long:
                return $"""<c r="{at}" s="{(kind == XlsxKind.Money ? 10 : 14) + e}"><v>{Num(v)}</v></c>""";
            default:
                return TextCell(c, r, v.ToString() ?? "", (wrap ? 8 : 6) + e);
        }
    }

    /// <summary>How a value looks in its column (for the automatic widths).</summary>
    private static string Shown(object? v, XlsxKind kind) => v switch
    {
        null => "",
        DateTime or DateTimeOffset => "00-Mmm-0000",
        decimal or double or int or long when kind == XlsxKind.Money => "Rs " + Convert.ToDecimal(v, Inv).ToString("#,##0.00", Inv),
        decimal or double or int or long => Convert.ToDecimal(v, Inv).ToString("#,##0", Inv),
        _ => v.ToString() ?? "",
    };

    private static string TextCell(int c, int r, string text, int style) =>
        text.Length == 0 ? $"""<c r="{ColName(c)}{r}" s="{style}"/>"""
                         : $"""<c r="{ColName(c)}{r}" s="{style}" t="inlineStr"><is><t xml:space="preserve">{X(text)}</t></is></c>""";

    private static string Num(object v) => Convert.ToDecimal(v, Inv).ToString(Inv);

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
