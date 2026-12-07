using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
namespace NexOrderDesk.Services;

/// <summary>One letter of a PDF page with its box (points or pixels, y grows downwards).</summary>
public readonly record struct PdfChar(char C, double Left, double Top, double Right, double Bottom);

public enum BillingReportKind { Unknown, CustomerHistory, TotalOutstanding }

/// <summary>An invoice line of a billing-system report (Customer History Report or Total Outstanding Report).</summary>
public sealed class BillingInvoice
{
    public string InvoiceNo { get; set; } = "";
    public string Customer { get; set; } = "";
    public string Phone { get; set; } = "";
    public string ProductLine { get; set; } = "";
    public DateTime? InvoiceDate { get; set; }
    public DateTime? DueDate { get; set; }
    public decimal Amount { get; set; }
    public decimal Paid { get; set; }
    public decimal Adjustments { get; set; }
    public decimal? FinalAmount { get; set; }
    public decimal Outstanding { get; set; }
}

/// <summary>What was read from a report PDF.</summary>
public sealed class BillingReport
{
    public BillingReportKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string GeneratedOn { get; set; } = "";
    public int Pages { get; set; }
    public List<BillingInvoice> Rows { get; } = new();
    public List<string> Warnings { get; } = new();
    public string KindKey => Kind == BillingReportKind.TotalOutstanding ? "outstanding" : "history";
    public string KindName => Kind == BillingReportKind.TotalOutstanding ? "Total Outstanding Report" : "Customer History Report";
    public int Customers => Rows.Select(r => r.Customer.ToLowerInvariant()).Distinct().Count();
}

/// <summary>
/// Reads the reports of the billing system ("Customer History Report", "Total Outstanding Report", printed with
/// Microsoft Print to PDF) back into invoice lines: the text of each page is put into lines, each line into cells, and each
/// cell under the column heading it lines up with. A customer name that wraps onto a second line is joined again.
/// </summary>
public static class BillingReportReader
{
    private enum Col { None, Customer, Phone, Invoice, ProductLine, InvoiceDate, Amount, Paid, Adjustments, Final, Outstanding, DueDate }

    private sealed record Cell(string Text, double Left, double Right);
    private sealed record Line(double Top, double Bottom, List<Cell> Cells) { public string Text => string.Join("  ", Cells.Select(c => c.Text)); }
    private sealed record Heading(Col Col, double Left, double Right);

    /// <summary>Reads a report PDF (pdfium through Docnet).</summary>
    public static BillingReport ReadPdf(string path)
    {
        var pages = new List<IReadOnlyList<PdfChar>>();
        var bytes = File.ReadAllBytes(path);
        using (var doc = Docnet.Core.DocLib.Instance.GetDocReader(bytes, new Docnet.Core.Models.PageDimensions(2.0)))
        {
            for (int i = 0; i < doc.GetPageCount(); i++)
            {
                using var page = doc.GetPageReader(i);
                var chars = new List<PdfChar>();
                foreach (var ch in page.GetCharacters())
                {
                    var b = ch.Box;
                    chars.Add(new PdfChar(ch.Char, Math.Min(b.Left, b.Right), Math.Min(b.Top, b.Bottom), Math.Max(b.Left, b.Right), Math.Max(b.Top, b.Bottom)));
                }
                pages.Add(chars);
            }
        }
        return Parse(pages);
    }

    public static BillingReport Parse(IReadOnlyList<IReadOnlyList<PdfChar>> pages)
    {
        var report = new BillingReport { Pages = pages.Count };
        List<Heading>? heads = null;
        var seen = new Dictionary<string, int>();
        foreach (var page in pages)
        {
            BillingInvoice? last = null;
            bool inTable = false;
            foreach (var line in Lines(page))
            {
                var text = line.Text.Trim();
                if (text.Length == 0) continue;
                if (text.StartsWith("Generated on", StringComparison.OrdinalIgnoreCase))
                {
                    var g = Regex.Match(text, @"Generated on:?\s*(.+?)(\s{2,}|\s+Page\s+\d+|$)", RegexOptions.IgnoreCase);
                    if (g.Success && report.GeneratedOn.Length == 0) report.GeneratedOn = g.Groups[1].Value.Trim();
                    last = null; continue;
                }
                if (Regex.IsMatch(text, @"^Page\s+\d+$", RegexOptions.IgnoreCase)) { last = null; continue; }
                if (report.Title.Length == 0 && text.Contains("Report", StringComparison.OrdinalIgnoreCase) && !text.Contains("Customer Name", StringComparison.OrdinalIgnoreCase))
                {
                    report.Title = text;
                    if (text.Contains("Outstanding", StringComparison.OrdinalIgnoreCase)) report.Kind = BillingReportKind.TotalOutstanding;
                    else if (text.Contains("History", StringComparison.OrdinalIgnoreCase)) report.Kind = BillingReportKind.CustomerHistory;
                    continue;
                }
                if (line.Cells.Any(c => c.Text.StartsWith("Customer Name", StringComparison.OrdinalIgnoreCase)))
                {
                    heads = Headings(line);
                    if (report.Kind == BillingReportKind.Unknown)
                        report.Kind = heads.Any(h => h.Col == Col.DueDate || h.Col == Col.ProductLine) ? BillingReportKind.TotalOutstanding
                                    : heads.Any(h => h.Col == Col.Phone || h.Col == Col.Final) ? BillingReportKind.CustomerHistory : BillingReportKind.Unknown;
                    inTable = true; last = null;
                    continue;
                }
                if (!inTable || heads == null) continue;

                var cells = new Dictionary<Col, string>();
                foreach (var c in line.Cells)
                {
                    var col = Nearest(heads, c);
                    cells[col] = cells.TryGetValue(col, out var have) ? have + " " + c.Text : c.Text;
                }
                if (cells.TryGetValue(Col.Invoice, out var inv) && Regex.IsMatch(inv = inv.Replace(" ", ""), @"^[0-9][0-9A-Za-z\-/]{0,19}$"))
                {
                    var row = new BillingInvoice { InvoiceNo = inv };
                    row.Customer = Clean(cells.GetValueOrDefault(Col.Customer));
                    row.Phone = Phone(cells.GetValueOrDefault(Col.Phone));
                    row.ProductLine = Clean(cells.GetValueOrDefault(Col.ProductLine));
                    row.InvoiceDate = Date(cells.GetValueOrDefault(Col.InvoiceDate));
                    row.DueDate = Date(cells.GetValueOrDefault(Col.DueDate));
                    row.Amount = Num(cells.GetValueOrDefault(Col.Amount)) ?? 0;
                    row.Paid = Num(cells.GetValueOrDefault(Col.Paid)) ?? 0;
                    row.Adjustments = Num(cells.GetValueOrDefault(Col.Adjustments)) ?? 0;
                    row.FinalAmount = Num(cells.GetValueOrDefault(Col.Final));
                    row.Outstanding = Num(cells.GetValueOrDefault(Col.Outstanding)) ?? (row.FinalAmount ?? row.Amount) - row.Paid;
                    if (seen.TryGetValue(row.InvoiceNo, out var at)) { report.Rows[at] = row; report.Warnings.Add($"Invoice {row.InvoiceNo} is in the report twice - the last line is used."); }
                    else { seen[row.InvoiceNo] = report.Rows.Count; report.Rows.Add(row); }
                    last = row;
                }
                else if (last != null)
                {
                    // the rest of a wrapped customer name (or product line) under the line above
                    if (cells.TryGetValue(Col.Customer, out var more)) last.Customer = Clean(last.Customer + " " + more);
                    if (cells.TryGetValue(Col.ProductLine, out var pl)) last.ProductLine = Clean(last.ProductLine + " " + pl);
                    if (cells.TryGetValue(Col.Phone, out var ph) && last.Phone.Length == 0) last.Phone = Phone(ph);
                }
            }
        }
        foreach (var r in report.Rows.Where(r => r.Customer.Length == 0)) report.Warnings.Add($"Invoice {r.InvoiceNo} has no customer name.");
        report.Rows.RemoveAll(r => r.Customer.Length == 0);
        if (report.Kind == BillingReportKind.Unknown && report.Rows.Count > 0) report.Kind = BillingReportKind.CustomerHistory;
        return report;
    }

    // ---------------------------------------------------------------- page text → lines → cells
    private static List<Line> Lines(IReadOnlyList<PdfChar> chars)
    {
        // pdfium gives tight letter boxes ('.' sits low, '1' is narrow): a letter belongs to the line whose height range holds
        // its middle; word spaces come from the space characters of the PDF (or, if it has none, from wider gaps)
        var visible = chars.Where(c => !char.IsWhiteSpace(c.C) && c.Bottom > c.Top && c.Right >= c.Left).ToList();
        if (visible.Count == 0) return new();
        var spaces = chars.Where(c => char.IsWhiteSpace(c.C)).ToList();
        bool explicitSpaces = spaces.Count > 0;
        double h = Pct(visible.Select(c => c.Bottom - c.Top), 0.8);
        var rows = new List<(double Top, double Bottom, List<PdfChar> Chars, List<PdfChar> Spaces)>();
        foreach (var c in visible.OrderBy(c => (c.Top + c.Bottom) / 2))
        {
            double cy = (c.Top + c.Bottom) / 2;
            int at = -1;
            for (int i = rows.Count - 1; i >= 0 && i >= rows.Count - 3; i--)
                if (cy >= rows[i].Top - h * 0.15 && cy <= rows[i].Bottom + h * 0.15) { at = i; break; }
            if (at < 0) rows.Add((c.Top, c.Bottom, new List<PdfChar> { c }, new List<PdfChar>()));
            else
            {
                var r = rows[at];
                r.Chars.Add(c);
                // the line's height comes from its letters, not from one tall bracket or a low dot
                rows[at] = (Math.Min(r.Top, c.Top), Math.Max(r.Bottom, c.Bottom), r.Chars, r.Spaces);
            }
        }
        foreach (var sp in spaces)
        {
            double cy = sp.Bottom > sp.Top ? (sp.Top + sp.Bottom) / 2 : sp.Top;
            foreach (var r in rows) if (cy >= r.Top - h * 0.1 && cy <= r.Bottom + h * 0.1) { r.Spaces.Add(sp); break; }
        }
        var lines = new List<Line>();
        foreach (var row in rows)
        {
            var sorted = row.Chars.OrderBy(c => c.Left).ToList();
            double lh = Pct(sorted.Select(c => c.Bottom - c.Top), 0.8);
            var cells = new List<Cell>();
            var sb = new StringBuilder();
            double left = sorted[0].Left, right = sorted[0].Right;
            sb.Append(sorted[0].C);
            for (int i = 1; i < sorted.Count; i++)
            {
                var c = sorted[i];
                double gap = c.Left - right;
                bool spaceBetween = explicitSpaces
                    ? row.Spaces.Any(sp => (sp.Left + sp.Right) / 2 >= right - 0.5 && (sp.Left + sp.Right) / 2 <= c.Left + 0.5)
                    : gap > lh * 0.5;
                if (gap > lh * 0.9)                                                         // a new column
                {
                    cells.Add(new Cell(sb.ToString(), left, right));
                    sb.Clear(); left = c.Left;
                }
                else if (spaceBetween) sb.Append(' ');                                      // a space between words
                sb.Append(c.C);
                right = Math.Max(right, c.Right);
            }
            cells.Add(new Cell(sb.ToString(), left, right));
            lines.Add(new Line(row.Top, row.Bottom, cells));
        }
        return lines;
    }

    private static List<Heading> Headings(Line line)
    {
        var list = new List<Heading>();
        foreach (var c in line.Cells)
        {
            var t = c.Text.ToLowerInvariant();
            var col = t.StartsWith("customer") ? Col.Customer
                : t.Contains("contact") || t.Contains("phone") || t.Contains("mobile") ? Col.Phone
                : t.StartsWith("invoice no") || t.StartsWith("invoice number") || t == "invoice" ? Col.Invoice
                : t.StartsWith("product") ? Col.ProductLine
                : t.StartsWith("invoice date") || t == "date" ? Col.InvoiceDate
                : t.StartsWith("invoice amount") || t == "amount" ? Col.Amount
                : t.StartsWith("paid") || t.StartsWith("advance") ? Col.Paid
                : t.StartsWith("deduction") || t.StartsWith("addition") ? Col.Adjustments
                : t.StartsWith("final") ? Col.Final
                : t.StartsWith("outstanding") || t.StartsWith("balance") ? Col.Outstanding
                : t.StartsWith("due") ? Col.DueDate : Col.None;
            list.Add(new Heading(col, c.Left, c.Right));
        }
        return list;
    }

    /// <summary>The heading a cell lines up with: left edges (text) or right edges (numbers), else the closest middle.</summary>
    private static Col Nearest(List<Heading> heads, Cell c)
    {
        Heading? best = null; double bestCost = double.MaxValue;
        foreach (var h in heads)
        {
            double cost = Math.Min(Math.Abs(c.Left - h.Left), Math.Abs(c.Right - h.Right));
            cost = Math.Min(cost, Math.Abs((c.Left + c.Right) / 2 - (h.Left + h.Right) / 2) + 4);
            if (c.Left >= h.Left - 2 && c.Right <= h.Right + 2) cost = Math.Min(cost, 1);   // inside the heading
            if (cost < bestCost) { bestCost = cost; best = h; }
        }
        return best?.Col ?? Col.None;
    }

    private static double Pct(IEnumerable<double> v, double p)
    {
        var a = v.OrderBy(x => x).ToArray();
        return a.Length == 0 ? 8 : a[Math.Min(a.Length - 1, (int)(a.Length * p))];
    }

    private static string Clean(string? s) => Regex.Replace(s ?? "", @"\s+", " ").Trim();
    /// <summary>A phone number without the spaces a narrow digit can leave.</summary>
    private static string Phone(string? s) { var t = Clean(s); return Regex.IsMatch(t, @"^[0-9+ ]+$") ? t.Replace(" ", "") : t; }

    public static decimal? Num(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Replace(",", "").Replace(" ", "").Replace("Rs.", "").Replace("Rs", "");
        bool neg = t.StartsWith('(') && t.EndsWith(')');
        t = t.Trim('(', ')');
        return decimal.TryParse(t, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d) ? (neg ? -d : d) : null;
    }

    private static readonly string[] DateFormats = { "M/d/yyyy", "M/d/yy", "MM/dd/yyyy", "yyyy-MM-dd", "d-MMM-yyyy", "dd-MMM-yy", "dd MMM yyyy", "d/M/yyyy" };
    public static DateTime? Date(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return DateTime.TryParseExact(s.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }
}
