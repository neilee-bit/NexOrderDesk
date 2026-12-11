using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using NexOrderDesk.Cloud;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// v0.6.6 billing-system reports: a Customer History Report and a Total Outstanding Report laid out like the printed ones
    /// (made-up customers, written as a real PDF here) are read back through pdfium; the report page sorts, filters and
    /// groups; Export to Excel writes a workbook Excel can open; the page fits a small screen in day and night mode.
    /// </summary>
    private static void PromoBillingReports()
    {
        var dir = Path.Combine(Path.GetTempPath(), "promosys_billing_test");
        Directory.CreateDirectory(dir);

        // ---- Customer History Report: 2 pages, wrapped names, a deduction, a page footer
        var hist = Path.Combine(dir, "Customer_History_Report.pdf");
        var h1 = new List<(string Name, string? Name2, string Phone, string Inv, decimal A, decimal P, decimal D, decimal F, decimal O)>
        {
            ("Kokila", null, "0717045932", "000000005", 4500m, 4500m, 0m, 4500m, 0m),
            ("Dinesh ( Urapola )", null, "0713580037", "000000013", 1100m, 1100m, 0m, 1100m, 0m),
            ("Sirisena Daham", "pasala", "", "000001246", 92000m, 40500m, 0m, 92000m, 51500m),
            ("Rashmi Cap", null, "0773501674", "000000015", 4119.21m, 0m, 0m, 4119.21m, 4119.21m),
        };
        var h2 = new List<(string Name, string? Name2, string Phone, string Inv, decimal A, decimal P, decimal D, decimal F, decimal O)>
        {
            ("British Way", "International School", "0715500900", "000000018", 12650m, 12650m, 0m, 12650m, 0m),
            ("Test Minus", null, "", "000000099", 1000m, 0m, -150m, 850m, 850m),
        };
        var pages = new List<List<PdfText>>();
        int pageNo = 0;
        foreach (var part in new[] { h1, h2 })
        {
            pageNo++;
            var t = new List<PdfText>();
            if (pageNo == 1) t.Add(new(22, 580, 14, "Customer History Report", Bold: true));
            double hy = pageNo == 1 ? 556 : 580;
            t.Add(new(22, hy, 8, "Customer Name", Bold: true));
            t.Add(new(185, hy, 8, "Contact Number", Right: true, Bold: true));
            t.Add(new(265, hy, 8, "Invoice No", Right: true, Bold: true));
            t.Add(new(345, hy, 8, "Invoice Amount", Right: true, Bold: true));
            t.Add(new(425, hy, 8, "Paid Amount", Right: true, Bold: true));
            t.Add(new(505, hy, 8, "Deductions /", Right: true, Bold: true));
            t.Add(new(505, hy - 9, 8, "Additions", Right: true, Bold: true));
            t.Add(new(585, hy, 8, "Final Amount", Right: true, Bold: true));
            t.Add(new(665, hy, 8, "Outstanding", Right: true, Bold: true));
            double y = hy - 26;
            foreach (var r in part)
            {
                t.Add(new(22, y, 8, r.Name));
                if (r.Phone.Length > 0) t.Add(new(185, y, 8, r.Phone, Right: true));
                t.Add(new(265, y, 8, r.Inv, Right: true));
                t.Add(new(345, y, 8, Money2(r.A), Right: true));
                t.Add(new(425, y, 8, Money2(r.P), Right: true));
                t.Add(new(505, y, 8, Money2(r.D), Right: true));
                t.Add(new(585, y, 8, Money2(r.F), Right: true));
                t.Add(new(665, y, 8, Money2(r.O), Right: true));
                if (r.Name2 != null) { t.Add(new(22, y - 9.5, 8, r.Name2)); y -= 9.5; }
                y -= 14;
            }
            t.Add(new(22, 22, 7, "Generated on: 07 Dec 2026, 08:49 AM"));
            t.Add(new(770, 22, 7, "Page " + pageNo, Right: true));
            pages.Add(t);
        }
        WriteTextPdf(hist, pages);
        try
        {
            var r = BillingReportReader.ReadPdf(hist);
            Check("v0.6.6 billing: Customer History Report recognised (kind, generated on, 2 pages)",
                  r.Kind == BillingReportKind.CustomerHistory && r.GeneratedOn == "07 Dec 2026, 08:49 AM" && r.Pages == 2, $"{r.Kind} '{r.GeneratedOn}' {r.Pages}");
            Check("v0.6.6 billing: every invoice line read (6)", r.Rows.Count == 6 && r.Warnings.Count == 0,
                  string.Join(" | ", r.Rows.Select(x => $"{x.InvoiceNo} {x.Customer}")) + " " + string.Join(";", r.Warnings));
            var by = r.Rows.ToDictionary(x => x.InvoiceNo);
            Check("v0.6.6 billing: wrapped names joined", by.GetValueOrDefault("000001246")?.Customer == "Sirisena Daham pasala"
                  && by.GetValueOrDefault("000000018")?.Customer == "British Way International School", string.Join(" | ", r.Rows.Select(x => x.Customer)));
            Check("v0.6.6 billing: names with brackets and spaces", by.GetValueOrDefault("000000013")?.Customer == "Dinesh ( Urapola )", by.GetValueOrDefault("000000013")?.Customer ?? "-");
            Check("v0.6.6 billing: phone numbers (and none where the report has none)", by.GetValueOrDefault("000000005")?.Phone == "0717045932" && by.GetValueOrDefault("000001246")?.Phone == "",
                  by.GetValueOrDefault("000000005")?.Phone ?? "-");
            var a = by.GetValueOrDefault("000001246");
            Check("v0.6.6 billing: amounts (invoice, paid, final, outstanding)", a is { Amount: 92000m, Paid: 40500m, FinalAmount: 92000m, Outstanding: 51500m }
                  && by.GetValueOrDefault("000000015") is { Amount: 4119.21m, Outstanding: 4119.21m },
                  a == null ? "-" : $"{a.Amount} {a.Paid} {a.FinalAmount} {a.Outstanding}");
            Check("v0.6.6 billing: deductions (negative)", by.GetValueOrDefault("000000099") is { Adjustments: -150m, FinalAmount: 850m }, $"{by.GetValueOrDefault("000000099")?.Adjustments}");
        }
        catch (Exception ex) { Fail("v0.6.6 billing: history PDF: " + ex.GetType().Name + ": " + ex.Message); }

        // ---- Total Outstanding Report: product line, dates, two-line headings
        var outs = Path.Combine(dir, "customers_231.pdf");
        var o = new List<PdfText>
        {
            new(22, 580, 14, "Total Outstanding Report", Bold: true),
            new(22, 556, 8, "Customer Name", Bold: true), new(118, 556, 8, "Product Line", Bold: true),
            new(262, 556, 8, "Invoice Number", Right: true, Bold: true), new(272, 556, 8, "Invoice Date", Bold: true),
            new(420, 556, 8, "Invoice Amount", Right: true, Bold: true), new(510, 556, 8, "Advanced Amount", Right: true, Bold: true),
            new(590, 556, 8, "Outstanding", Right: true, Bold: true), new(590, 547, 8, "Amount", Right: true, Bold: true),
            new(600, 556, 8, "Due Date", Bold: true),
        };
        double oy = 530;
        foreach (var (name, name2, line, inv, date, amt, adv, rest, due) in new[]
        {
            ("Samoshi Methnima", (string?)null, "GMT", "000001238", "12/1/2026", 33750m, 16800m, 16950m, "12/31/2026"),
            ("Benat ( MA", "Fashion )", "Subli", "000001253", "12/2/2026", 18m, 0m, 18m, "1/1/2027"),
            ("Sumedha College", null, "EMB", "000001236", "12/1/2026", 5500m, 0m, 5500m, "12/31/2026"),
        })
        {
            o.Add(new(22, oy, 8, name)); o.Add(new(118, oy, 8, line)); o.Add(new(262, oy, 8, inv, Right: true)); o.Add(new(272, oy, 8, date));
            o.Add(new(420, oy, 8, Money2(amt), Right: true)); o.Add(new(510, oy, 8, Money2(adv), Right: true)); o.Add(new(590, oy, 8, Money2(rest), Right: true));
            o.Add(new(600, oy, 8, due));
            if (name2 != null) { o.Add(new(22, oy - 9.5, 8, name2)); oy -= 9.5; }
            oy -= 14;
        }
        o.Add(new(22, 22, 7, "Generated on: 07 Dec 2026, 08:48 AM")); o.Add(new(770, 22, 7, "Page 1", Right: true));
        WriteTextPdf(outs, new List<List<PdfText>> { o });
        try
        {
            var r = BillingReportReader.ReadPdf(outs);
            var by = r.Rows.ToDictionary(x => x.InvoiceNo);
            Check("v0.6.6 billing: Total Outstanding Report recognised (3 invoices)", r.Kind == BillingReportKind.TotalOutstanding && r.Rows.Count == 3,
                  $"{r.Kind} {r.Rows.Count}: " + string.Join(" | ", r.Rows.Select(x => $"{x.InvoiceNo} {x.Customer}")));
            var b = by.GetValueOrDefault("000001253");
            Check("v0.6.6 billing: product line, invoice date, due date", b is { ProductLine: "Subli" } && b.InvoiceDate == new DateTime(2026, 12, 2) && b.DueDate == new DateTime(2027, 1, 1)
                  && by.GetValueOrDefault("000001236")?.ProductLine == "EMB",
                  b == null ? "-" : $"{b.ProductLine} {b.InvoiceDate:d} {b.DueDate:d}");
            Check("v0.6.6 billing: wrapped name and advanced / outstanding amounts", b?.Customer == "Benat ( MA Fashion )"
                  && by.GetValueOrDefault("000001238") is { Paid: 16800m, Outstanding: 16950m, Amount: 33750m }, b?.Customer ?? "-");
        }
        catch (Exception ex) { Fail("v0.6.6 billing: outstanding PDF: " + ex.GetType().Name + ": " + ex.Message); }

        // ---- the report page: sort, filter, one line per customer, totals
        var rows = new List<CustomerInvoiceRow>
        {
            Inv("000000005", "Kokila", "0717045932", 4500, 4500, 0),
            Inv("000001231", "Kokila", "0717045932", 1, 0, 1, "Subli", "2026-12-01", "2026-12-31"),
            Inv("000001238", "Samoshi Methnima", "", 33750, 16800, 16950, "GMT", "2026-12-01", "2026-12-31"),
            Inv("000000029", "Anupama-Marvel SriLanka", "0781279216", 160000, 60000, 100000),
            Inv("000001236", "Sumedha College", "", 5500, 0, 5500, "EMB", "2026-12-01", "2026-12-31"),
            Inv("000000036", "Sumedha College", "", 86900, 86900, 0),
        };
        var vm = new BillingReportViewModel();
        vm.SetRows(rows);
        Check("v0.6.6 report: all invoices, by invoice number", vm.Lines.Count == 6 && vm.Lines[0].InvoiceNo == "000000005" && vm.Lines[^1].InvoiceNo == "000001238",
              string.Join(",", vm.Lines.Select(l => l.InvoiceNo)));
        vm.Sort = vm.Sorts.First(s => s.Key == "outstanding");
        Check("v0.6.6 report: sort by outstanding - biggest first", vm.Descending && vm.Lines[0].InvoiceNo == "000000029", vm.Lines[0].InvoiceNo);
        vm.SortByColumn("outstanding");
        Check("v0.6.6 report: second click on the heading turns the order round", !vm.Descending && vm.Lines[^1].InvoiceNo == "000000029", vm.Lines[^1].InvoiceNo);
        vm.SortByColumn("customer");
        Check("v0.6.6 report: sort by customer name A-Z", vm.Lines[0].Customer == "Anupama-Marvel SriLanka" && vm.Lines[^1].Customer == "Sumedha College", vm.Lines[0].Customer);
        vm.Search = "kokila";
        Check("v0.6.6 report: search", vm.Lines.Count == 2 && vm.Lines.All(l => l.Customer == "Kokila"), vm.Lines.Count.ToString());
        vm.Search = "1238";
        Check("v0.6.6 report: search an invoice number without the zeros", vm.Lines.Count == 1, vm.Lines.Count.ToString());
        vm.Search = "";
        vm.Show = vm.Shows.First(s => s.Key == "unpaid");
        Check("v0.6.6 report: not fully paid only", vm.Lines.Count == 4 && vm.Lines.All(l => l.Outstanding > 0), vm.Lines.Count.ToString());
        Check("v0.6.6 report: totals", vm.TotalOutstandingText == Money.Rs(122451m), vm.TotalOutstandingText);
        vm.ByCustomer = true;
        var sumedha = vm.Lines.FirstOrDefault(l => l.Customer == "Sumedha College");
        Check("v0.6.6 report: one line per customer", vm.Lines.Count == 4 && sumedha is { Invoices: 1, Outstanding: 5500m }, vm.CountText);
        vm.Show = vm.Shows.First(s => s.Key == "all");
        sumedha = vm.Lines.FirstOrDefault(l => l.Customer == "Sumedha College");
        Check("v0.6.6 report: a customer's invoices added up", vm.Lines.Count == 4 && sumedha is { Invoices: 2, Amount: 92400m, Outstanding: 5500m } && sumedha.InvoiceNo == "2 invoices",
              $"{sumedha?.InvoiceNo} {sumedha?.Amount}");
        vm.ByCustomer = false;
        vm.Mode = BillingReportViewModel.ReportMode.Outstanding;
        Check("v0.6.6 report: Total Outstanding - not fully paid first", vm.Title == "Total Outstanding Report" && vm.Lines.Count == 4, vm.Lines.Count.ToString());
        vm.ProductLine = vm.ProductLines.First(p => p.Key == "GMT");
        Check("v0.6.6 report: product line filter", vm.Lines.Count == 1 && vm.Lines[0].InvoiceNo == "000001238", vm.Lines.Count.ToString());
        vm.ProductLine = vm.ProductLines[0];
        vm.Show = vm.Shows.First(s => s.Key == "dated");
        vm.Sort = vm.Sorts.First(s => s.Key == "due");
        Check("v0.6.6 report: latest Outstanding Report (with dates), by due date", vm.Lines.Count == 3 && vm.Lines.All(l => l.DueDate != null), vm.Lines.Count.ToString());
        Check("v0.6.6 report: numbers and dates as in the printed report", vm.Lines.First(l => l.InvoiceNo == "000001238") is { AmountText: "33750.00", InvoiceDateText: "12/1/2026", DueDateText: "12/31/2026" },
              vm.Lines.First(l => l.InvoiceNo == "000001238").InvoiceDateText);

        // ---- Export to Excel: a workbook with headings, the lines and a total row
        try
        {
            var xlsx = Path.Combine(dir, "report.xlsx");
            vm.Show = vm.Shows.First(s => s.Key == "all"); vm.Mode = BillingReportViewModel.ReportMode.History;
            vm.WriteExcel(xlsx);
            using var zip = ZipFile.OpenRead(xlsx);
            var parts = zip.Entries.Select(e => e.FullName).ToHashSet();
            Check("v0.6.6 excel: workbook parts", new[] { "[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/styles.xml", "xl/worksheets/sheet1.xml", "xl/_rels/workbook.xml.rels" }.All(parts.Contains),
                  string.Join(",", parts));
            foreach (var e in zip.Entries) using (var s = e.Open()) XDocument.Load(s);          // every part is valid XML
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XDocument sheet; using (var s = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()) sheet = XDocument.Load(s);
            var sheetRows = sheet.Descendants(ns + "row").ToList();
            // v0.6.14 layout: company, title, period / note, a spacer, the headings (row 5), the invoices, the total
            Check("v0.6.6 excel: company, title, note, headings, 6 invoices, total", sheetRows.Count == 5 + 6 + 1, sheetRows.Count.ToString());
            var heads = sheetRows[4].Descendants(ns + "t").Select(t => t.Value).ToList();
            Check("v0.6.6 excel: headings of the Customer History Report", heads.SequenceEqual(new[] { "Customer Name", "Contact Number", "Invoice No", "Invoice Amount", "Paid Amount", "Deductions / Additions", "Final Amount", "Outstanding" }),
                  string.Join(",", heads));
            var anupama = sheetRows.Skip(5).FirstOrDefault(r => r.Descendants(ns + "t").Any(t => t.Value.StartsWith("Anupama")));
            var nums = anupama?.Elements(ns + "c").Where(c => c.Attribute("t") == null).Select(c => (string?)c.Element(ns + "v")).ToList();
            Check("v0.6.6 excel: money as numbers", nums != null && nums.Contains("160000") && nums.Contains("100000"), nums == null ? "-" : string.Join(",", nums));
            Check("v0.6.6 excel: total row adds up (SUBTOTAL)", sheetRows[^1].Descendants(ns + "f").Count() == 5, sheetRows[^1].ToString().Length.ToString());
            Check("v0.6.6 excel: headings stay at the top, filter on the headings", sheet.Descendants(ns + "pane").Any(p => (string?)p.Attribute("state") == "frozen")
                  && sheet.Descendants(ns + "autoFilter").Any(), "");
        }
        catch (Exception ex) { Fail("v0.6.6 excel: " + ex.GetType().Name + ": " + ex.Message); }

        // ---- the page on a small screen, day and night
        foreach (var dark in new[] { false, true })
        {
            Window? w = null;
            try
            {
                ShellTheme.Apply(dark); Pump();
                var page = new Views.BillingReportView { DataContext = vm };
                w = new Window { Width = 900, Height = 520, Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
                                 Content = new Border { Child = page }, Title = "v0.6.6 report test" };
                ((Border)w.Content).SetResourceReference(Border.BackgroundProperty, "ShellBg");
                vm.Mode = BillingReportViewModel.ReportMode.History; vm.Show = vm.Shows[0]; vm.ByCustomer = false;
                w.Show(); Pump();
                var grid = FindAll<DataGrid>(page).First();
                var visibleHeads = grid.Columns.Where(c => c.Visibility == Visibility.Visible).Select(c => c.Header as string).ToList();
                Check($"v0.6.6 report page ({(dark ? "night" : "day")}): Customer History columns", visibleHeads.SequenceEqual(new[] { "Customer Name", "Contact Number", "Invoice No", "Invoice Amount", "Paid Amount", "Deductions / Additions", "Final Amount", "Outstanding" }),
                      string.Join(",", visibleHeads));
                var cut = CutOff((FrameworkElement)w.Content);
                Check($"v0.6.6 report page ({(dark ? "night" : "day")}): nothing cut off at 900 px", cut.Count == 0, string.Join(" | ", cut.Take(5)));
                var bad = ContrastIssues((FrameworkElement)w.Content);
                Check($"v0.6.6 report page readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot((FrameworkElement)w.Content, "billing_history_" + (dark ? "night" : "day"));
                vm.Mode = BillingReportViewModel.ReportMode.Outstanding; Pump();
                visibleHeads = grid.Columns.Where(c => c.Visibility == Visibility.Visible).Select(c => c.Header as string).ToList();
                Check($"v0.6.6 report page ({(dark ? "night" : "day")}): Total Outstanding columns", visibleHeads.SequenceEqual(new[] { "Customer Name", "Product Line", "Invoice Number", "Invoice Date", "Invoice Amount", "Advanced Amount", "Outstanding Amount", "Due Date" }),
                      string.Join(",", visibleHeads));
                var arrowCol = grid.Columns.FirstOrDefault(c => c.SortDirection != null);
                Check("v0.6.6 report page: the sorted column shows its arrow", arrowCol?.SortMemberPath == vm.Sort.Key, arrowCol?.SortMemberPath ?? "none");
                UiShot((FrameworkElement)w.Content, "billing_outstanding_" + (dark ? "night" : "day"));
            }
            catch (Exception ex) { Fail("v0.6.6 report page: " + ex.GetType().Name + ": " + ex.Message); }
            finally { w?.Close(); }
        }
        ShellTheme.Apply(true); Pump();
        try { Directory.Delete(dir, true); } catch { /* temp */ }
    }

    private static CustomerInvoiceRow Inv(string no, string name, string phone, decimal amount, decimal paid, decimal outstanding,
                                          string line = "", string? date = null, string? due = null) => new()
    {
        InvoiceNo = no, Customer = name, Phone = phone, Amount = amount, Paid = paid, FinalAmount = amount, Outstanding = outstanding,
        ProductLine = line, InvoiceDate = date, DueDate = due,
    };

    private static string Money2(decimal d) => d.ToString("0.00", CultureInfo.InvariantCulture);

    private sealed record PdfText(double X, double Y, double Size, string Text, bool Right = false, bool Bold = false);

    /// <summary>A plain text PDF (Helvetica, US Letter landscape) like the billing system prints - for the self-test.</summary>
    private static void WriteTextPdf(string path, List<List<PdfText>> pages)
    {
        static double Width(string s, double size) => s.Sum(c => c switch
        {
            >= '0' and <= '9' => 556, '.' or ',' or '/' or ' ' => 278, '-' => 333, '(' or ')' => 333, _ => c >= 'A' && c <= 'Z' ? 667 : 556,
        }) * size / 1000.0;
        static string Esc(string s) => s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        var objs = new List<string>();
        int n = pages.Count;
        // 1 catalog, 2 pages, 3 font, 4 bold font, then page + content for each page
        objs.Add("<< /Type /Catalog /Pages 2 0 R >>");
        objs.Add($"<< /Type /Pages /Kids [{string.Join(" ", Enumerable.Range(0, n).Select(i => $"{5 + i * 2} 0 R"))}] /Count {n} >>");
        objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
        foreach (var page in pages)
        {
            int me = objs.Count + 1;
            objs.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 792 612] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {me + 1} 0 R >>");
            var sb = new StringBuilder();
            foreach (var t in page)
            {
                double x = t.Right ? t.X - Width(t.Text, t.Size) * (t.Bold ? 1.05 : 1.0) : t.X;
                sb.Append(CultureInfo.InvariantCulture, $"BT /{(t.Bold ? "F2" : "F1")} {t.Size} Tf {x:0.##} {t.Y:0.##} Td ({Esc(t.Text)}) Tj ET\n");
            }
            var body = sb.ToString();
            objs.Add($"<< /Length {Encoding.ASCII.GetByteCount(body)} >>\nstream\n{body}endstream");
        }
        using var fs = new FileStream(path, FileMode.Create);
        var offsets = new List<long>();
        void W(string s) { var b = Encoding.ASCII.GetBytes(s); fs.Write(b, 0, b.Length); }
        W("%PDF-1.4\n");
        for (int i = 0; i < objs.Count; i++) { offsets.Add(fs.Position); W($"{i + 1} 0 obj\n{objs[i]}\nendobj\n"); }
        long xref = fs.Position;
        W($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        foreach (var off in offsets) W($"{off:D10} 00000 n \n");
        W($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }
}

public static partial class SelfTest
{
    /// <summary>
    /// v0.6.7 Payments window: ✅ / ❎ on a waiting payment fully on screen, no "Invoice no." button on the rows, the
    /// headings do not overlap, Finance gets the New payment card with "verified now", readable day and night.
    /// </summary>
    private static void PromoPaymentsV067()
    {
        AppSession.SignedIn(new Profile { Id = "v067-fin", DisplayName = "Fin Check", Department = "finance", CanFinanceCheck = true, Active = true });
        try
        {
            var now = DateTimeOffset.Now;
            var rows = new List<PaymentRow>
            {
                new() { Id = "p1", PaymentNo = 1018, OrderId = "test-order", Kind = "advance", Amount = 13000m, PaidOnText = DateTime.Today.ToString("yyyy-MM-dd"),
                        Reference = "000001278", Status = "pending", CreatedBy = "someone", CreatedByName = "Neilee (Admin)", CreatedAt = now },
                new() { Id = "p2", PaymentNo = 1019, OrderId = "test-order", Kind = "full", Amount = 5000m, PaidOnText = DateTime.Today.ToString("yyyy-MM-dd"),
                        Reference = "000001279", Status = "approved", CreatedBy = "v067-fin", CreatedByName = "Fin Check", CreatedAt = now, ReviewedByName = "Fin Check", ReviewedAt = now },
            };
            foreach (var dark in new[] { false, true })
            {
                Views.PaymentsWindow? w = null;
                try
                {
                    ShellTheme.Apply(dark); Pump();
                    w = Views.PaymentsWindow.ForTest("#1281  ·  emergency medical  ·  emergency medical", rows);
                    w.Left = -4000; w.Top = -4000; w.WindowStartupLocation = WindowStartupLocation.Manual; w.ShowActivated = false; w.ShowInTaskbar = false;
                    w.Width = 980; w.Height = 680;
                    w.Show(); Pump();
                    var root = (FrameworkElement)w.Content;
                    var tag = dark ? "night" : "day";
                    Check($"v0.6.7 payments ({tag}): Finance can add a payment with slips", ((FrameworkElement)w.FindName("EntryCard")).IsVisible
                          && ((FrameworkElement)w.FindName("VerifyNowRow")).IsVisible && (((Button)w.FindName("SubmitButton")).Content as string) == "Add verified payment", "");
                    var verify = FindAll<Button>(root).Where(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Verify payment" && IsShown(b)).ToList();
                    var reject = FindAll<Button>(root).Where(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Reject payment" && IsShown(b)).ToList();
                    Check($"v0.6.7 payments ({tag}): ✅ and ❎ only on the waiting payment", verify.Count == 1 && reject.Count == 1, $"{verify.Count} / {reject.Count}");
                    bool Inside(FrameworkElement e)
                    {
                        var r = e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
                        return r.Left >= 0 && r.Right <= root.ActualWidth - 4 && r.Width >= e.ActualWidth - 0.5;
                    }
                    Check($"v0.6.7 payments ({tag}): ✅ / ❎ fully on screen", verify.Concat(reject).All(Inside) && verify.Concat(reject).All(b => b.ActualWidth >= 28),
                          string.Join(", ", verify.Concat(reject).Select(b => $"{b.TransformToAncestor(root).TransformBounds(new Rect(b.RenderSize))}")));
                    var del = FindAll<Button>(root).Where(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Delete payment" && IsShown(b)).ToList();
                    Check($"v0.6.8 payments ({tag}): Finance can delete every payment (also the verified one)", del.Count == 2 && del.All(Inside), $"{del.Count}");
                    Check($"v0.6.8 payments ({tag}): deleting a verified payment warns about the paid amount",
                          Views.PaymentsWindow.DeleteQuestion(rows[1]).Contains("paid amount") && !Views.PaymentsWindow.DeleteQuestion(rows[0]).Contains("paid amount"), "");
                    var edit = FindAll<Button>(root).Where(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Edit payment" && IsShown(b)).ToList();
                    Check($"v0.6.9 payments ({tag}): Finance can edit every payment", edit.Count == 2 && edit.All(Inside), $"{edit.Count}");
                    Check($"v0.6.9 payments ({tag}): SAMPLE payment type", ((FrameworkElement)w.FindName("KindSample")).IsVisible, "");
                    Check($"v0.6.7 payments ({tag}): no Invoice no. button on the rows", !FindAll<Button>(root).Any(b => b.Content as string == "Invoice no." && IsShown(b)), "");
                    var heads = FindAll<TextBlock>(root).Where(t => t.Text is "Payment / Invoice" or "Date" && IsShown(t)).ToList();
                    var ph = heads.FirstOrDefault(t => t.Text == "Payment / Invoice"); var dh = heads.FirstOrDefault(t => t.Text == "Date" && t != ph);
                    Check($"v0.6.7 payments ({tag}): column headings do not overlap", ph != null && dh != null
                          && ph.TransformToAncestor(root).TransformBounds(new Rect(ph.RenderSize)).Right <= dh.TransformToAncestor(root).TransformBounds(new Rect(dh.RenderSize)).Left + 0.5, "");
                    Check($"v0.6.7 payments ({tag}): invoice number shown on the row", FindAll<TextBlock>(root).Any(t => t.Text == "INV 000001278" && IsShown(t)), "");
                    var bad = ContrastIssues(root);
                    Check($"v0.6.7 payments readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                    UiShot(root, "payments_window_" + tag);
                }
                catch (Exception ex) { Fail("v0.6.7 payments window: " + ex.GetType().Name + ": " + ex.Message); }
                finally { w?.Close(); }
            }
        }
        finally { try { AppSession.SignOut(); } catch { } ShellTheme.Apply(true); Pump(); }
    }
}
