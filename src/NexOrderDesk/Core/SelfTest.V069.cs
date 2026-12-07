using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>Holder for the Order Progress page in the test (the page binds to "Progress").</summary>
    private sealed class ProgressHost { public ProgressViewModel Progress { get; } = new(); }

    /// <summary>
    /// v0.6.9: payment terms (pay after the job, sample, "Rs 1 looks like a sample", overdue), ageing of what customers owe,
    /// the customer statement (Excel), and Order Progress as picture cards with a tracker and the designer.
    /// </summary>
    private static void PromoV069()
    {
        // ---- payment terms on the Payment Management cards
        var credit = new PayOrderRow { Id = "c1", Terms = "credit", TermsSet = true, CreditDays = 30, Total = 50000m, Paid = 0m,
                                       DueDateText = DateTime.Today.AddDays(-3).ToString("yyyy-MM-dd") };
        var sample = new PayOrderRow { Id = "s1", Terms = "sample", Total = 0m };
        var token = new PayOrderRow { Id = "t1", Terms = "advance", Total = 1m, Paid = 1m };
        var normal = new PayOrderRow { Id = "n1", Terms = "advance", Total = 25000m, Paid = 10000m };
        Check("v0.6.9 terms: pay after the job past its due date is overdue", credit.IsCredit && credit.IsOverdue && !normal.IsOverdue, "");
        Check("v0.6.9 terms: a Rs 1.00 order looks like a sample (suggested, not changed)", token.LooksLikeSample && !token.IsSampleOrder && !normal.LooksLikeSample, "");
        Check("v0.6.9 terms: a sample order is not \"looks like a sample\" again", sample.IsSampleOrder && !sample.LooksLikeSample, "");
        var ci = new PayOrderItem(credit);
        Check("v0.6.9 terms: overdue chip on the card", ci.HasTerms && ci.TermsText.StartsWith("OVERDUE"), ci.TermsText);
        Check("v0.6.9 terms: Rs 1 chip asks \"sample?\"", new PayOrderItem(token).TermsText.Contains("sample?"), new PayOrderItem(token).TermsText);
        Check("v0.6.9 terms: no chip on a normal advance order", !new PayOrderItem(normal).HasTerms, "");

        // ---- ageing (Customer History / Total Outstanding)
        CustomerInvoiceRow I(string no, int daysOld, decimal outstanding) => new()
        {
            InvoiceNo = no, Customer = "Age Test " + no, Amount = 10000m, FinalAmount = 10000m, Paid = 10000m - outstanding, Outstanding = outstanding,
            InvoiceDate = daysOld < 0 ? null : DateTime.Today.AddDays(-daysOld).ToString("yyyy-MM-dd"),
        };
        var bvm = new BillingReportViewModel();
        bvm.SetRows(new List<CustomerInvoiceRow> { I("000000101", 5, 1000m), I("000000102", 45, 2000m), I("000000103", 75, 3000m), I("000000104", 200, 4000m),
                                                   I("000000105", 10, 0m), I("000000106", -1, 500m) });
        string Bucket(string key) => bvm.Ageing.FirstOrDefault(a => a.Choice.Key == key) is { } a ? $"{a.Count}:{a.AmountText}" : "-";
        Check("v0.6.9 ageing: owed amounts by age (paid invoices not counted)",
              bvm.Ageing.Count == 5 && bvm.Ageing.First(a => a.Choice.Key == "0-30").Count == 1 && bvm.Ageing.First(a => a.Choice.Key == "90+").Count == 1
              && bvm.Ageing.First(a => a.Choice.Key == "nodate").Count == 1,
              string.Join(" ", new[] { "0-30", "31-60", "61-90", "90+", "nodate" }.Select(k => k + "=" + Bucket(k))));
        Check("v0.6.9 ageing: 61-90 and 90+ are marked old", bvm.Ageing.Where(a => a.Old).Select(a => a.Choice.Key).OrderBy(k => k).SequenceEqual(new[] { "61-90", "90+" }), "");
        bvm.AgeCommand.Execute(bvm.Ageing.First(a => a.Choice.Key == "90+"));
        Check("v0.6.9 ageing: clicking a box shows only those invoices", bvm.Lines.Count == 1 && bvm.Lines[0].InvoiceNo == "000000104",
              string.Join(",", bvm.Lines.Select(l => l.InvoiceNo)));

        // ---- customer statement (Excel)
        try
        {
            var path = Path.Combine(Path.GetTempPath(), "promosys_statement_test.xlsx");
            if (File.Exists(path)) File.Delete(path);
            Services.InvoiceTools.WriteStatement(path, "Age Test", "0711234567", "Pay after the job - 30 days",
                new[] { I("000000101", 5, 1000m), I("000000104", 200, 4000m) });
            using var zip = ZipFile.OpenRead(path);
            var sheet = zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/"));
            string xml = "";
            if (sheet != null) { using var r = new StreamReader(sheet.Open()); xml = r.ReadToEnd(); }
            var shared = zip.GetEntry("xl/sharedStrings.xml") is { } ss ? new StreamReader(ss.Open()).ReadToEnd() : "";
            var all = xml + shared;
            Check("v0.6.9 statement: Excel file with the invoices and the total owed",
                  sheet != null && all.Contains("000000104") && all.Contains("Age Test") && (all.Contains("5000") || all.Contains("5,000")), $"{xml.Length} / {shared.Length}");
        }
        catch (Exception ex) { Fail("v0.6.9 statement: " + ex.GetType().Name + ": " + ex.Message); }

        // ---- Order Progress: picture cards, tracker, designer
        bool gridBefore = Services.UiPrefs.Instance.ProgressGrid;
        AppSession.SignedIn(new Profile { Id = "v069-clerk", DisplayName = "Clerk Test", Department = "order_clerk", CanViewSheets = true, SheetRole = "clerk",
                                          CanViewProgress = true, Active = true });
        Window? w = null;
        try
        {
            var keys = Workflow.AllKeys;
            var rows = Enumerable.Range(0, 6).Select(i => new OrderRow
            {
                Id = "v069-" + i, OrderNumber = (1290 + i).ToString(), OrderName = "Tracker order " + i, Customer = "Customer " + i, CustomerNumber = "07112345" + i,
                Status = "approved", ProductionStatus = i == 5 ? "completed" : "in_production", CurrentStage = i == 5 ? null : keys[Math.Min(keys.Count - 1, 1 + i)],
                ApprovedAt = DateTimeOffset.Now.AddHours(-i), UpdatedAt = DateTimeOffset.Now.AddMinutes(-i), Designer = i == 0 ? "Isuru" : i == 1 ? "From the customer" : "",
                DeliveryDateText = DateTime.Today.AddDays(i - 2).ToString("yyyy-MM-dd"),
            }).ToList();
            var host = new ProgressHost();
            host.Progress.Update(rows);
            var p0 = host.Progress.Items.FirstOrDefault(i => i.Id == "v069-0");
            Check("v0.6.9 progress: percent and \"now at\" text", p0 != null && p0.Percent > 0 && p0.Percent < 100 && p0.TrackerText.StartsWith("Now at"), $"{p0?.Percent} {p0?.TrackerText}");
            Check("v0.6.9 progress: the Order Clerk may choose the designer", DesignerMenu.CanSet && p0 != null && p0.ShowDesigner && p0.DesignerText == "Isuru", "");
            var p2 = host.Progress.Items.FirstOrDefault(i => i.Id == "v069-2");
            Check("v0.6.9 progress: no designer yet asks to choose one", p2 != null && !p2.HasDesigner && p2.DesignerText == "Choose designer" && p2.ShowDesigner == p2.HasDesignStage, p2?.DesignerText ?? "");
            host.Progress.IsGrid = true;
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var view = new ProgressView { DataContext = host };
                w = new Window { Content = view, Width = 1180, Height = 820, Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual,
                                 ShowActivated = false, ShowInTaskbar = false };
                w.Show(); Pump();
                var tag = dark ? "night" : "day";
                var trackers = FindAll<SegmentBar>(view).Where(IsShown).ToList();
                Check($"v0.6.9 progress grid ({tag}): a card with a tracker for every ongoing order", trackers.Count == host.Progress.Items.Count && trackers.Count >= 5, $"{trackers.Count} / {host.Progress.Items.Count}");
                // v0.6.10 ONE bar per card (no second percent bar), no section names under it
                Check($"v0.6.10 progress grid ({tag}): one bar per card, no percent bar", !FindAll<ProgressBar>(view).Any(IsShown), $"{FindAll<ProgressBar>(view).Count(IsShown)} progress bars");
                var bar0 = trackers.FirstOrDefault(t => (t.DataContext as ProgressItem)?.Id == "v069-0");
                Check($"v0.6.10 progress grid ({tag}): the bar fills the sections done and half of the current one",
                      bar0 != null && bar0.Counts.Done == 1 && bar0.Counts.Current == 1 && bar0.Counts.Total >= 3, bar0 == null ? "-" : bar0.Counts.ToString());
                var done5 = trackers.FirstOrDefault(t => (t.DataContext as ProgressItem)?.Id == "v069-5");
                Check($"v0.6.10 progress grid ({tag}): a completed order is one full bar", done5 == null || done5.Counts.Done == done5.Counts.Total, done5?.Counts.ToString() ?? "(not shown)");
                var chips = FindAll<Button>(view).Where(b => IsShown(b) && b.DataContext is ProgressItem && FindAll<TextBlock>(b).Any(t => t.Text is "Isuru" or "From the customer")).ToList();
                Check($"v0.6.9 progress grid ({tag}): designer shown on the cards", chips.Count >= 2, $"{chips.Count}");
                var bad = ContrastIssues(view);
                Check($"v0.6.9 progress grid readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(view, "progress_grid_" + tag);
                host.Progress.IsList = true; Pump();
                Check($"v0.6.9 progress list ({tag}): lines again, cards hidden", !FindAll<SegmentBar>(view).Any(IsShown) && FindAll<ListBox>(view).Any(IsShown), "");
                UiShot(view, "progress_list_" + tag);
                host.Progress.IsGrid = true; Pump();
                w.Close(); w = null;
            }
        }
        catch (Exception ex) { Fail("v0.6.9 progress grid: " + ex.GetType().Name + ": " + ex.Message); }
        finally
        {
            w?.Close();
            try { Services.UiPrefs.Instance.ProgressGrid = gridBefore; Services.UiPrefs.Instance.Save(); } catch { }
            try { AppSession.SignOut(); } catch { }
            ShellTheme.Apply(true); Pump();
        }
    }
}
