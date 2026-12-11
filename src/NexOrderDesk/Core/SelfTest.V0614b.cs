using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core.BuildBrain;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views;
using NexOrderDesk.Views.Sections;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// v0.6.14 simple production screens and finance: calendar order counts (no %), pressing in garment units per day,
    /// simple Build Brain, department views and permissions, Financial Reports with Matching, Excel, invoices on the
    /// letterhead, and the PAYS payment section that recalculates the balance. Test data only lives in the test.
    /// </summary>
    private static void PromoV0614Features(SettingsService s)
    {
        var svc = BuildBrainService.Instance;
        Window? w = null;
        try
        {
            var cfg = BbConfig.Defaults();
            var mon = DateTime.Today.AddDays(7);
            while (mon.DayOfWeek != DayOfWeek.Monday) mon = mon.AddDays(1);
            var cal = new BbCalendar(cfg);
            DateTime Wd(int n) { var d = mon; for (int i = 0; i < n; i++) d = cal.NextWorkingDay(d); return d; }
            var done1 = new Dictionary<string, DateTimeOffset> { ["design"] = DateTimeOffset.Now, ["printing"] = DateTimeOffset.Now, ["fabric_cutting"] = DateTimeOffset.Now };

            // ---- pressing: garment-equivalent units per day for the whole department (8 AM - 5 PM)
            Check("v0.6.14 pressing: working day 8 AM - 5 PM (8 working hours after the break)", cfg.Workday.Start == "08:00" && cfg.Workday.End == "17:00" && cfg.Workday.Minutes(DayOfWeek.Monday) == 480, "");
            Check("v0.6.14 pressing: 300 / 400 / 500 units a day, planning at 400", cfg.Pressing.ConservativeUnits == 300 && cfg.Pressing.PlanUnits == 400 && cfg.Pressing.UpperUnits == 500 && cfg.Pressing.Effective == 400, "");
            double capUnits = cal.Capacity("pressing", mon) / BbEngine.PressMinutesPerUnit(cfg);
            Check("v0.6.14 pressing: the department's day = 400 units (not x 3 operators)", Math.Abs(capUnits - 400) < 0.01, $"{capUnits:0} units");
            var p400 = BbO("p400", "Tops", Pcs(395), "sublimation_pressing", Wd(10), done: done1);
            double u400 = BbEngine.PressUnits(cfg, p400, out var basis400);
            double util400 = BbEngine.Minutes(cfg, p400, "pressing").Minutes / cal.Capacity("pressing", mon) * 100;
            Check("v0.6.14 pressing: 400 units on a 400-unit day is full, not overloaded", Math.Abs(u400 - 400) < 0.01 && cfg.Thresholds.Level(util400) == "full", $"{util400:0.#}% · {basis400}");
            var p450 = BbO("p450", "Tops", Pcs(445), "sublimation_pressing", Wd(10), done: done1);
            double util450 = BbEngine.Minutes(cfg, p450, "pressing").Minutes / cal.Capacity("pressing", mon) * 100;
            Check("v0.6.14 pressing: 450 units is over capacity", cfg.Thresholds.Level(util450) == "over", $"{util450:0.#}%");
            double ls = BbEngine.PressUnits(cfg, BbO("pl", "Tops", Pcs(100, "adultLong"), "sublimation_pressing", Wd(10)), out _);
            double jk = BbEngine.PressUnits(cfg, BbO("pj", "Jacket", Pcs(100, "adult"), "sublimation_pressing", Wd(10)), out _);
            double fl = BbEngine.PressUnits(cfg, BbO("pf", "Flags", "{}", "sublimation_pressing", Wd(10), extra: ",\"flagUnit\":\"ft\",\"flagSizes\":[{\"w\":\"3\",\"h\":\"5\",\"q\":50,\"d\":false}]"), out _);
            Check("v0.6.14 pressing: complexity (long sleeve, jacket) and flags by area", ls > 100 + cfg.Pressing.SetupUnits && jk > ls && Math.Abs(fl - (750 * cfg.Pressing.UnitsPerSqFt + cfg.Pressing.SetupUnits)) < 0.01, $"{ls} {jk} {fl}");
            var sat = mon.AddDays(5);
            Check("v0.6.14 pressing: a short Saturday gets its share of the day", Math.Abs(cal.Capacity("pressing", sat) / BbEngine.PressMinutesPerUnit(cfg) - 250) < 0.01, "");

            // ---- calendar: unique active orders; completed and not-started (cancelled) orders are not counted
            var orders = new List<BbOrder>
            {
                BbO("1305", "Tops", Pcs(60), "printing", Wd(3), done: new() { ["design"] = DateTimeOffset.Now }),
                BbO("1318", "Jacket", Pcs(35, "adult"), "fabric_cutting", Wd(6), done: new() { ["design"] = DateTimeOffset.Now, ["printing"] = DateTimeOffset.Now }),
                BbO("1320", "Tops", Pcs(50), "design", Wd(8)),
                BbO("1399", "Tops", Pcs(40), "sewing_bundling", Wd(1), status: "completed"),
                BbO("1398", "Tops", Pcs(40), "design", Wd(2), status: "none"),
            };
            svc.SetForTest(cfg, orders, mon);
            var plan = svc.Plan!;
            var counted = Enumerable.Range(0, 12).Select(i => mon.AddDays(i)).SelectMany(d => plan.OrdersOn(d)).Select(o => o.Order.OrderNumber).Distinct().ToList();
            Check("v0.6.14 calendar: completed and cancelled orders are not counted", !counted.Contains("1399") && !counted.Contains("1398") && counted.Contains("1305"), string.Join(",", counted));
            var day = Enumerable.Range(0, 10).Select(i => mon.AddDays(i)).First(d => plan.OrdersOn(d).Count >= 2);
            int depts = BbConfig.DeptOrder.Count(x => plan.Day(x.Key, day).Work.Any());
            Check("v0.6.14 calendar: an order in several departments counts once", plan.OrdersOn(day).Count <= plan.Orders.Count && depts >= 1
                  && plan.OrdersOn(day).Count == plan.OrdersOn(day).Distinct().Count(), $"{plan.OrdersOn(day).Count} orders, {depts} departments on {day:ddd}");
            var dayVm = new BbDayViewModel(plan, day, "", _ => { });
            Check("v0.6.14 day popup: 'N orders scheduled', orders per department, simple statuses", dayVm.CountText.EndsWith("scheduled") && dayVm.Overview.Count >= 1
                  && dayVm.Orders.All(o => o.Status is "On schedule" or "Busy" or "Needs attention" or "Delayed") && !dayVm.CanSeeDetails, dayVm.CountText);

            // ---- simple Build Brain words (no percentages, short reason + next action)
            foreach (var op in plan.Orders)
            {
                var (reason, action) = BbSimple.Explain(op, plan);
                if (reason.Contains('%') || action.Contains('%') || reason.Length > 120) { Check("v0.6.14 Build Brain: short plain reasons", false, reason); break; }
            }
            Check("v0.6.14 Build Brain: department status in words", BbConfig.DeptOrder.All(d => BbSimple.DeptStatus(plan, d.Key, mon) is "No active jobs" or "Light" or "Normal" or "Busy" or "Very busy" or "Over capacity" or "Not set up"), "");

            // ---- permissions: department employees, Admin settings
            var printer = new Profile { Id = "v0614-print", DisplayName = "Kasun", Department = "printing", CanViewProgress = true, StagePermissions = new() { "printing" }, Active = true };
            var sewer = new Profile { Id = "v0614-sew", DisplayName = "Nimali", Department = "sewing", CanViewProgress = true, StagePermissions = new() { "sewing_bundling" }, Active = true };
            var designer = new Profile { Id = "v0614-des", DisplayName = "Designer 01", Department = "design", CanViewProgress = true, StagePermissions = new() { "design" }, Active = true };
            var clerk = new Profile { Id = "v0614-clerk", Department = "order_clerk", CanViewSheets = true, SheetRole = "clerk", CanViewProgress = true, StagePermissions = new() { "printing" }, Active = true };
            OrderRow Row(string no, string stage, string status = "in_production") => new() { Id = "r" + no, OrderNumber = no, Status = "approved", ProductionStatus = status, CurrentStage = stage, PrintMethods = "Sublimation",
                WorkflowStages = new() { "order_received", "design", "printing", "fabric_cutting", "sublimation_pressing", "sewing_bundling", "qc_packing", "final_approval" } };
            var atPrint = Row("1", "printing"); var atSew = Row("2", "sewing_bundling"); var atDesign = Row("3", "design");
            Check("v0.6.14 departments: a printing employee sees orders before / at printing, not after it", printer.IsDeptWorker && printer.IsRelevant(atPrint) && printer.IsRelevant(atDesign) && !printer.IsRelevant(atSew), "");
            Check("v0.6.14 departments: office roles (Order Clerk) still see every order", !clerk.IsDeptWorker && clerk.IsRelevant(atSew), "");
            AppSession.SignedIn(printer);
            var prog = new ProgressViewModel();
            prog.Update(new List<OrderRow> { atPrint, atSew, atDesign });
            Check("v0.6.14 departments: Active orders of a printing employee = their orders only", prog.Items.Count == 2 && prog.Items.All(i => i.Row.OrderNumber != "2"), $"{prog.Items.Count}");
            var bbPrint = new BuildBrainViewModel(); bbPrint.Refresh();
            Check("v0.6.14 departments: 'My work' for employees, no settings", bbPrint.IsWorkerView && bbPrint.PageTitle == "My work" && !bbPrint.SaveCommand.CanExecute(null)
                  && bbPrint.WorkDepts.Count == 1 && bbPrint.WorkDepts[0].Key == "printing", $"{bbPrint.WorkDepts.Count}");
            AppSession.SignOut();
            AppSession.SignedIn(new Profile { Id = "v0614-admin", DisplayName = "Admin", Department = "admin", IsAdmin = true, Active = true });
            var bbAdmin = new BuildBrainViewModel(); bbAdmin.Refresh(); bbAdmin.OpenSettings();
            Check("v0.6.14 Admin: Build Brain settings open (production configuration)", !bbAdmin.IsWorkerView && bbAdmin.DeptEdits.Count == 7 && bbAdmin.PressFactors.Count == 5, "");
            bbAdmin.Draft!.Pressing.PlanUnits = 600;
            bbAdmin.SaveCommand.Execute(null); Pump();
            Check("v0.6.14 Admin: the planning target must stay between conservative and upper", bbAdmin.SettingsStatus.Contains("between"), bbAdmin.SettingsStatus);
            bbAdmin.Draft!.Pressing.PlanUnits = 400;
            AppSession.SignOut();

            // ---- screens: department views and the Admin's pressing settings
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                foreach (var (who, name) in new[] { (designer, "design"), (printer, "printing"), (sewer, "sewing") })
                {
                    AppSession.SignedIn(who);
                    var vm = new BuildBrainViewModel(); vm.Refresh();
                    var view = new BuildBrainView { DataContext = vm };
                    w = TestWindow(view, 1180, 820);
                    var texts = Texts(view);
                    Check($"v0.6.14 {name} employee view ({tag}): their section only, plain words", texts.Contains("My work") && !texts.Any(t => t.Contains('%'))
                          && !texts.Contains("Departments today") && !texts.Contains("Pressing capacity"), string.Join(" | ", texts.Take(24)));
                    var bad = ContrastIssues(view);
                    Check($"v0.6.14 {name} employee view readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                    UiShot(view, $"dept_{name}_{tag}");
                    w.Close(); w = null;
                    AppSession.SignOut();
                }
                AppSession.SignedIn(new Profile { Id = "v0614-admin", DisplayName = "Admin", Department = "admin", IsAdmin = true, Active = true });
                var bb = new BuildBrainViewModel(); bb.OpenSettings();
                var set = new BuildBrainSettingsView { DataContext = bb };
                w = TestWindow(set, 1200, 2600);
                UiShot(set, "build_brain_pressing_settings_" + tag);
                w.Close(); w = null;
                AppSession.SignOut();
            }

            // ---- Financial reports, Matching, Excel
            FinPayment P(long no, decimal amount, string status, int files, DateTime on, string kind = "advance", string reference = "") =>
                new() { Id = "fp" + no, PaymentNo = no, Amount = amount, Status = status, Files = files, PaidOn = on, Kind = kind, ReferenceRaw = reference };
            var t = DateTime.Today;
            var fin = new List<FinRow>
            {
                new() { Id = "f1", OrderNumberRaw = "1281", OrderNameRaw = "Emergency medical", CustomerRaw = "Emergency medical", CustomerNumberRaw = "0771234567", ProductLineRaw = "T-SHIRT ORDER",
                        FinanceStatus = "approved", ProductionStatus = "in_production", OrderDate = t.AddDays(-4), Subtotal = 24600, Total = 24600, Paid = 13000,
                        Payments = { P(1020, 13000, "approved", 1, t.AddDays(-3), reference: "000001278") } },
                new() { Id = "f2", OrderNumberRaw = "1114", OrderNameRaw = "NCC Madawachchiya", CustomerRaw = "NCC Madawachchiya", ProductLineRaw = "T-SHIRT ORDER", FinanceStatus = "approved",
                        ProductionStatus = "completed", OrderDate = t.AddDays(-9), CompletedOn = t.AddDays(-1), Subtotal = 80460, Discount = 1490, Total = 78970, Paid = 78970,
                        Payments = { P(1001, 40000, "approved", 1, t.AddDays(-8), reference: "000001114"), P(1002, 38970, "approved", 1, t.AddDays(-1), "full") } },
                new() { Id = "f3", OrderNumberRaw = "1290", OrderNameRaw = "Bodiraja college", CustomerRaw = "Ramanayake", ProductLineRaw = "Print and Press", FinanceStatus = "pending",
                        ProductionStatus = "completed", OrderDate = t.AddDays(-6), CompletedOn = t, Subtotal = 18000, Extra = 500, Total = 18500, Paid = 8700, Terms = "credit",
                        IssuedInvoiceNo = "000001290", InvoiceDate = t.AddDays(-2), InvoiceTotal = 18000,
                        Payments = { P(1010, 8700, "approved", 0, t.AddDays(-5)), P(1011, 2000, "pending", 0, t.AddDays(-5)), P(1012, 2000, "pending", 0, t.AddDays(-5)) } },
            };
            AppSession.SignedIn(new Profile { Id = "v0614-fin", DisplayName = "Iresha", Department = "finance", CanFinanceCheck = true, Active = true });
            var fr = new FinancialReportsViewModel { From = t.AddDays(-30), To = t };
            fr.SetRows(fin);
            Check("v0.6.14 sales report: every invoice with total, advance and balance", fr.Lines.Count == 3 && fr.TotalsText.Contains("122,070.00") && fr.TotalsText.Contains("Advance: Rs 61,700.00") && fr.TotalsText.Contains("Balance: Rs 21,400.00"), fr.TotalsText);
            fr.StatusFilter = "balance";
            Check("v0.6.14 sales report: status filter (with a balance)", fr.Lines.Count == 2, $"{fr.Lines.Count}");
            fr.StatusFilter = ""; fr.Search = "ramanayake";
            Check("v0.6.14 sales report: customer search", fr.Lines.Count == 1 && ((FinLine)fr.Lines[0]).InvoiceNo == "000001290", "");
            fr.Search = "";
            fr.Report = "discounts";
            Check("v0.6.14 discounts & additional payments", fr.Lines.Count == 2 && fr.TotalsText.Contains("Total discount: Rs 1,490.00") && fr.TotalsText.Contains("additional payment: Rs 500.00"), fr.TotalsText);
            fr.Report = "history"; fr.Invoice = fin[1];
            Check("v0.6.14 invoice payment history: the invoice's payments with receipts", fr.Lines.Count == 2 && fr.Lines.Cast<FinPayLine>().All(l => l.Receipt == "Yes") && fr.TotalsText.Contains("78,970.00"), fr.TotalsText);
            fr.Report = "completed";
            Check("v0.6.14 completed orders: paid and outstanding", fr.Lines.Count == 2 && fr.TotalsText.Contains("With outstanding balance: 1") && fr.TotalsText.Contains("9,800.00"), fr.TotalsText);
            fr.Report = "matching";
            var kinds = fr.Lines.Cast<MatchLine>().Select(m => m.Check).Distinct().ToList();
            Check("v0.6.14 matching: invoice total differs, duplicate payment, no receipt, completed with balance", kinds.Contains("Invoice total differs") && kinds.Contains("Possible duplicate payment")
                  && kinds.Contains("Payment without receipt") && kinds.Contains("Completed with balance") && kinds.Contains("Waiting for verification"), string.Join(", ", kinds));
            Check("v0.6.14 matching: nothing is changed (the rows keep their amounts)", fin[2].Paid == 8700 && fin[2].Payments.Count == 3, "");
            var xl = Path.Combine(Path.GetTempPath(), "promosys-v0614-test.xlsx");
            fr.Report = "sales"; fr.WriteExcel(xl);
            using (var z = ZipFile.OpenRead(xl))
            {
                var sheet = new StreamReader(z.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ReadToEnd();
                var styles = new StreamReader(z.GetEntry("xl/styles.xml")!.Open()).ReadToEnd();
                Check("v0.6.14 Excel: title, frozen headings, filter, totals, Rs format, dates, print layout", sheet.Contains("PROMOTEES") && sheet.Contains("state=\"frozen\"") && sheet.Contains("<autoFilter")
                      && sheet.Contains("SUBTOTAL(9,") && styles.Contains("&quot;Rs &quot;#,##0.00") && styles.Contains("dd\\-mmm\\-yyyy") && sheet.Contains("fitToWidth=\"1\""), "");
            }
            try { File.Delete(xl); } catch { }
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                foreach (var rep in new[] { "sales", "matching" })
                {
                    fr.Report = rep;
                    var view = new FinancialReportsView { DataContext = fr };
                    w = TestWindow(new Border { Child = view, Padding = new Thickness(20) }, 1320, 760);
                    var bad = ContrastIssues(view);
                    Check($"v0.6.14 financial reports {rep} readable ({tag})", bad.Count == 0 && FindAll<DataGrid>(view).First().Columns.Count == fr.Columns.Count, string.Join(" | ", bad.Take(6)));
                    UiShot(view, $"financial_{rep}_{tag}");
                    w.Close(); w = null;
                }
            }

            // ---- invoice from Payments (letterhead pages; no payment is added)
            var inv = new InvoiceEditorViewModel("test-order");
            var row = new OrderRow { Id = "test-order", OrderNumber = "1281", OrderName = "Emergency medical", Customer = "Emergency medical", CustomerNumber = "0771234567",
                                     OrderTypeName = "T-SHIRT ORDER", DeliveryDateText = t.AddDays(3).ToString("yyyy-MM-dd") };
            var pricing = new PricingDto { Discount = 600, Extra = 1200, Lines = { new PriceLineDto { Key = "adultLong", Label = "Adults (L/S)", Unit = 1640, Qty = 15 } } };
            var of = new OrderFinance { OrderId = "test-order", Pricing = pricing.ToJson(), Total = 15 * 1640 - 600 + 1200, Paid = 13000 };
            var pays = new List<PaymentRow> { new() { Id = "x1", PaymentNo = 1020, OrderId = "test-order", Kind = "advance", Amount = 13000, Status = "approved", Reference = "000001278", PaidOnText = t.ToString("yyyy-MM-dd") } };
            inv.Fill(row, of, null, pays, new CustomerRow { Name = "Emergency medical", Phone = "0771234567", Address = "No 12, Main Street\nNittambuwa" }, "000001295");
            Check("v0.6.14 invoice: filled from the order (customer, address, items, discount, extra, total)", inv.Customer == "Emergency medical" && inv.Address.Contains("Nittambuwa")
                  && inv.Items.Count == 1 && inv.Total == of.Total && inv.InvoiceNo == "000001278" && !inv.DiffersFromOrder, $"{inv.InvoiceNo} {inv.TotalText}");
            Check("v0.6.14 invoice: generating does not change what was paid", inv.PaidSoFar == 13000 && of.Paid == 13000 && pays.Count == 1, "");
            var inv2 = new InvoiceEditorViewModel("o2");
            inv2.Fill(row, of, null, new List<PaymentRow>(), null, "000001295");
            Check("v0.6.14 invoice: an order without an invoice gets the next number", inv2.InvoiceNo == "000001295" && inv2.InvoiceHint == "next number", inv2.InvoiceHint);
            inv.Items[0].UnitText = "1,700";
            Check("v0.6.14 invoice: editable before saving (total follows)", inv.Total == 15 * 1700 - 600 + 1200 && inv.DiffersFromOrder, inv.TotalText);
            var pages = QuoteRenderer.BuildInvoicePages(inv.Snapshot(), inv.Context, new LetterheadDef(), null);
            Check("v0.6.14 invoice: an A4 page on the letterhead layout", pages.Count == 1 && Math.Abs(pages[0].Width - QuoteRenderer.A4W) < 0.1, $"{pages.Count}");
            ShellTheme.Apply(false); Pump();
            var iw = InvoiceWindow.ForTest(inv);
            iw.Left = -4000; iw.Top = -4000; iw.WindowStartupLocation = WindowStartupLocation.Manual; iw.ShowActivated = false;
            iw.Show(); Pump();
            iw.RedrawAsync().GetAwaiter().GetResult(); Pump(); Pump();
            Check("v0.6.14 invoice window: preview drawn", iw.PagesForTest.Count == 1, "");
            UiShot((FrameworkElement)iw.Content, "invoice_window_day");
            UiShot(pages[0], "invoice_page");
            iw.Close();

            // ---- PAYS: the Payment section on the order sheet, the balance recalculates
            var o = NewOrder(s, SheetLayout.Tops);
            o.OrderNumber = "1281"; o.OrderName = "emegency medical"; o.Customer = "emergency medical"; o.Coordinator = "Mahindi";
            o.AdultLong[0].Quantity = 3; o.AdultLong[1].Quantity = 5; o.AdultLong[2].Quantity = 3; o.AdultLong[3].Quantity = 2;
            o.Cloud = new CloudActions(() => Task.CompletedTask, _ => { });
            o.CloudId = "test-order";
            o.Mode = SheetMode.FinanceReview;
            o.AdvanceCommand.Execute(null); Pump();
            o.PriceLines.First().UnitText = "1,640";
            var live = Host(o); Pump();
            var panel = FindAll<PaysPaymentPanel>(live).First();
            panel.ShowForTest(new[] { new PaymentRow { Id = "x1", PaymentNo = 1020, OrderId = "test-order", Kind = "advance", Amount = 13000, Status = "approved", Reference = "000001278",
                                                       PaidOnText = t.AddDays(-6).ToString("yyyy-MM-dd"), Note = "Payment rcvd", ReviewedByName = "Iresha", ReviewedAt = DateTimeOffset.Now,
                                                       CreatedByName = "Mahindi", CreatedAt = DateTimeOffset.Now } });
            Pump();
            Check("v0.6.14 PAYS: total, paid and balance calculate from the prices and payments", o.OrderTotal == 13 * 1640 && o.Paid == 13000 && o.Balance == 13 * 1640 - 13000
                  && o.BalanceLabel == "Balance" && o.PayStatusText.Contains("balance due"), $"{o.TotalText} {o.PaidText} {o.BalanceText}");
            var texts2 = Texts(live);
            Check("v0.6.14 PAYS: the Payment section with the payment list", texts2.Contains("Payment") && texts2.Contains("Add Slip") && texts2.Contains("Payment / Invoice") && texts2.Any(x => x.Contains("13,000.00")),
                  string.Join(" | ", texts2.Take(40)));
            UiShot(live, "pays_payment_section_day");
            o.PriceLines.First().UnitText = "1,000";
            Check("v0.6.14 PAYS: changing a price recalculates the balance at once", o.Balance == 0 && o.BalanceLabel == "Fully paid", o.BalanceLabel);
            o.PriceLines.First().UnitText = "";
            Check("v0.6.14 PAYS: paid with no price says so (not a silent 0.00)", o.BalanceLabel.StartsWith("Paid") && o.BalanceText == "13,000.00", o.BalanceLabel);
            AppSession.SignOut();
        }
        catch (Exception ex) { Check("v0.6.14 features", false, ex.ToString()); }
        finally
        {
            w?.Close();
            ShellTheme.Apply(false);
            AppSession.SignOut();
            svc.EndTest();
        }
    }
}
