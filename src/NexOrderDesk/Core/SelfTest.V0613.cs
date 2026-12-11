using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core.BuildBrain;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    private static readonly string[] BbFull = { "order_received", "design", "printing", "fabric_cutting", "sublimation_pressing", "sewing_bundling", "qc_packing", "final_approval" };

    private static BbOrder BbO(string number, string layout, string sizes, string stage, DateTime delivery, string[]? stages = null, string extra = "",
                               Dictionary<string, DateTimeOffset>? done = null, string terms = "", string status = "in_production") => new()
    {
        Id = "bb-" + number, OrderNumber = number, OrderName = "Order " + number, Customer = "Customer " + number, Layout = layout,
        ProductionStatus = status, CurrentStage = stage, DeliveryDate = delivery, WorkflowStages = (stages ?? BbFull).ToList(),
        ApprovedAt = DateTimeOffset.Now, Terms = terms, StageDone = done,
        Sheet = JsonDocument.Parse("{\"sizes\":" + sizes + extra + "}").RootElement.Clone(),
    };
    private static string Pcs(int q, string group = "adultShort") => $"{{\"{group}\":[{{\"l\":\"M\",\"q\":{q / 2}}},{{\"l\":\"L\",\"q\":{q - q / 2}}}]}}";

    /// <summary>
    /// v0.6.13 Build Brain: workload per product type, capacity, backward plan, shared capacity, rush, design schedule, the
    /// Home calendar heatmap (no order counts, no old legend), the day breakdown, settings, and the sheet edit rule.
    /// </summary>
    private static void PromoV0613()
    {
        var svc = BuildBrainService.Instance;
        Window? w = null;
        try
        {
            var cfg = BbConfig.Defaults();
            // a Monday a little ahead, so the test does not depend on today
            var mon = DateTime.Today.AddDays(7);
            while (mon.DayOfWeek != DayOfWeek.Monday) mon = mon.AddDays(1);
            var cal = new BbCalendar(cfg);
            DateTime Wd(int n) { var d = mon; for (int i = 0; i < n; i++) d = cal.NextWorkingDay(d); return d; }

            // ---- workload per product type: 50 T-shirts, 50 jackets, 50 bottoms, 50 flags are different work
            double Total(BbOrder o) => BbConfig.DeptOrder.Sum(d => BbEngine.Minutes(cfg, o, d.Key).Minutes);
            var ts50 = BbO("t50", "Tops", Pcs(50), "design", Wd(10));
            var ts10 = BbO("t10", "Tops", Pcs(10), "design", Wd(10));
            var ls50 = BbO("l50", "Tops", Pcs(50, "adultLong"), "design", Wd(10));
            var jk50 = BbO("j50", "Jacket", Pcs(50, "adult"), "design", Wd(10));
            var jk50c = BbO("j50c", "Jacket", Pcs(50, "adult"), "design", Wd(10), extra: ",\"jacketPockets\":[\"a\",\"b\"],\"jacketExtras\":[\"Hood\",\"Rib\",\"Piping\"],\"jacketClosure\":\"Zip\"");
            var bt50 = BbO("b50", "Bottoms", Pcs(50, "bottom"), "design", Wd(10), extra: ",\"pockets\":[\"side\"],\"waist\":\"Elastic with drawstring\"");
            var fl50 = BbO("f50", "Flags", "{}", "design", Wd(10), extra: ",\"flagUnit\":\"ft\",\"flagSizes\":[{\"w\":\"3\",\"h\":\"5\",\"q\":50,\"d\":false}]");
            Check("v0.6.13 brain: pieces and categories read from the sheet", ts50.Work.Pieces["tshirt_ss"] == 50 && ls50.Work.Pieces["tshirt_ls"] == 50 && jk50.Work.Pieces["jacket"] == 50
                  && bt50.Work.Pieces["bottoms"] == 50 && fl50.Work.Flags == 50 && Math.Abs(fl50.Work.FlagSqFt - 750) < 0.01 && jk50c.Work.Features == 6,
                  $"{ts50.Work.Summary} | {jk50c.Work.Features} features | {fl50.Work.Summary}");
            var totals = new[] { Total(ts50), Total(ls50), Total(jk50), Total(bt50), Total(fl50) };
            Check("v0.6.13 brain: 50 T-shirts, 50 long sleeve, 50 jackets, 50 bottoms, 50 flags = different workloads", totals.Distinct().Count() == 5
                  && Total(jk50) > Total(ls50) && Total(ls50) > Total(ts50), string.Join(" / ", totals.Select(t => $"{t / 60:0.#} h")));
            Check("v0.6.13 brain: a complicated jacket takes longer than a simple one (sewing)", BbEngine.Minutes(cfg, jk50c, "sewing").Minutes > BbEngine.Minutes(cfg, jk50, "sewing").Minutes * 1.3,
                  $"{BbEngine.Minutes(cfg, jk50, "sewing").Minutes:0} → {BbEngine.Minutes(cfg, jk50c, "sewing").Minutes:0} min");
            var (d50, b50, _) = BbEngine.Minutes(cfg, ts50, "design");
            var (d10, _, _) = BbEngine.Minutes(cfg, ts10, "design");
            Check("v0.6.13 brain: set-up is separate from per-piece time (10 pcs is not 1/5 of 50 pcs)", d10 > d50 / 5 && d10 < d50 && b50.Contains("set-up"), $"{d10:0} / {d50:0} min · {b50}");
            var sample = BbO("s2", "Tops", Pcs(2), "design", Wd(10), terms: "sample");
            Check("v0.6.13 brain: a 2-piece sample has extra set-up whatever the quantity", BbEngine.Minutes(cfg, sample, "design").Minutes > BbEngine.Minutes(cfg, BbO("n2", "Tops", Pcs(2), "design", Wd(10)), "design").Minutes + 60, "");
            Check("v0.6.13 brain: flags print by area (paper ÷ machine speed)", BbEngine.Minutes(cfg, fl50, "printing").Basis.Contains("750 sq ft"), BbEngine.Minutes(cfg, fl50, "printing").Basis);

            // ---- embroidery: never guessed; with machines it counts runs on the heads
            var emb = BbO("e24", "Tops", Pcs(24), "in_embroidery", Wd(10), new[] { "order_received", "design", "in_embroidery", "qc_packing", "final_approval" });
            Check("v0.6.13 brain: embroidery without machine details is 'not set up' (no invented time)", BbEngine.Minutes(cfg, emb, "embroidery") is { NotConfigured: true, Minutes: 0 }, "");
            var ecfg = BbConfig.Defaults();
            ecfg.Dept("embroidery")!.Machines = 1; ecfg.Dept("embroidery")!.Workers = 1;
            ecfg.Embroidery.Heads = 12; ecfg.Embroidery.StitchesPerMinute = 800; ecfg.Embroidery.DefaultStitches = 8000;
            var (em, eb, eu) = BbEngine.Minutes(ecfg, emb, "embroidery");
            Check("v0.6.13 brain: 24 pieces on a 12-head machine = 2 runs", !eu && eb.Contains("2 runs") && em > 20, eb);

            // ---- holidays and machines out of order
            var hcfg = BbConfig.Defaults();
            hcfg.Holidays.Add(new BbHoliday { Date = Wd(2), Name = "Poya day" });
            hcfg.Downtime.Add(new BbDowntime { Dept = "printing", From = Wd(3), To = Wd(3), Units = 1, Note = "Maintenance" });
            var hcal = new BbCalendar(hcfg);
            Check("v0.6.13 brain: no capacity on a holiday or Sunday; a printer in maintenance halves printing", hcal.Capacity("sewing", Wd(2)) == 0 && hcal.Capacity("sewing", mon.AddDays(6)) == 0
                  && Math.Abs(hcal.Capacity("printing", Wd(3)) * 2 - hcal.Capacity("printing", Wd(4))) < 0.01, "");
            Check("v0.6.13 brain: capacity = people × minutes × efficiency (sewing 8 × 480 × 70 %)", Math.Abs(cal.Capacity("sewing", mon) - 8 * 480 * 0.7) < 0.01, $"{cal.Capacity("sewing", mon)}");

            // ---- the plan: one big order over capacity, several small ones within it
            var big = BbO("900", "Tops", Pcs(600), "printing", Wd(3), done: new() { ["design"] = DateTimeOffset.Now });
            var small = Enumerable.Range(0, 4).Select(i => BbO("80" + i, "Tops", Pcs(12), "fabric_cutting", Wd(12),
                done: new() { ["design"] = DateTimeOffset.Now, ["printing"] = DateTimeOffset.Now })).ToList();
            var completed = BbO("700", "Tops", Pcs(40), "qc_packing", Wd(1), status: "completed");
            var all = new List<BbOrder> { big, completed };
            all.AddRange(small);
            svc.SetForTest(cfg, all, mon);
            var plan = svc.Plan!;
            var bigPlan = plan.Orders.First(o => o.Order.OrderNumber == "900");
            Check("v0.6.13 brain: completed orders are not planned; their work does not count", plan.Orders.All(o => o.Order.OrderNumber != "700"), "");
            Check("v0.6.13 brain: done stages add no work (design done → none; printing waiting → printing)",
                  bigPlan.Stages.First(s => s.Dept == "design").Done && bigPlan.Current?.Dept == "printing" && plan.Day("design", mon).Load == 0, bigPlan.Current?.Dept ?? "-");
            var overDays = plan.Calendar.WorkingDays(mon, Wd(3)).Where(d => plan.Heat(d).Util > 100).ToList();
            Check("v0.6.13 brain: one large order exceeding capacity makes its days red", overDays.Count > 0 && cfg.Thresholds.Level(plan.Heat(overDays[0]).Util) == "over",
                  string.Join(", ", plan.Calendar.WorkingDays(mon, Wd(3)).Select(d => $"{d:ddd} {plan.Heat(d).Util:0}% {plan.Heat(d).Dept}")));
            Check("v0.6.13 brain: it is Critical and says why (printing time)", bigPlan.Risk == "critical" && bigPlan.Reasons.Any(r => r.Contains("Printing") || r.Contains("printing")),
                  string.Join(" | ", bigPlan.Reasons));
            var smallDays = small.SelectMany(o => plan.Orders.First(p => p.Order == o).Remaining.SelectMany(s => s.Daily.Keys)).Distinct().Where(d => d > Wd(4)).ToList();
            Check("v0.6.13 brain: several small orders stay within capacity", smallDays.Count > 0 && smallDays.All(d => plan.Heat(d, "sewing").Util <= 100)
                  && plan.Orders.Where(o => o.Order.OrderNumber.StartsWith("80")).All(o => o.Risk is "normal" or "busy"),
                  string.Join(", ", smallDays.Select(d => $"{d:ddd dd} {plan.Heat(d, "sewing").Util:0}%")) + " " + string.Join(",", plan.Orders.Select(o => o.Order.OrderNumber + ":" + o.Risk)));

            // ---- competing for printing: the later delivery waits for the earlier one
            var p1 = BbO("601", "Tops", Pcs(300), "printing", Wd(6), done: new() { ["design"] = DateTimeOffset.Now });
            var p2 = BbO("602", "Tops", Pcs(300), "printing", Wd(8), done: new() { ["design"] = DateTimeOffset.Now });
            var pp = BbEngine.Build(cfg, new[] { p1, p2 }, mon);
            var s1 = pp.Orders.First(o => o.Order == p1).Stages.First(s => s.Dept == "printing");
            var s2 = pp.Orders.First(o => o.Order == p2).Stages.First(s => s.Dept == "printing");
            Check("v0.6.13 brain: orders competing for printing share it by delivery date", s1.SimEnd <= s2.SimEnd && s2.SimStart >= s1.SimStart && s2.FreeBeforeDeadline < pp.Calendar.WorkingDays(mon, Wd(7)).Sum(d => pp.Calendar.Capacity("printing", d)),
                  $"601 {s1.SimStart:dd}-{s1.SimEnd:dd} · 602 {s2.SimStart:dd}-{s2.SimEnd:dd}");
            var q1 = BbO("611", "Tops", Pcs(200), "sewing_bundling", Wd(4), done: new() { ["design"] = DateTimeOffset.Now, ["printing"] = DateTimeOffset.Now, ["fabric_cutting"] = DateTimeOffset.Now, ["sublimation_pressing"] = DateTimeOffset.Now });
            var q2 = BbO("612", "Tops", Pcs(200), "sewing_bundling", Wd(4), done: q1.StageDone);
            var qq = BbEngine.Build(cfg, new[] { q1, q2 }, mon);
            Check("v0.6.13 brain: two orders competing for sewing - the second is predicted later", qq.Orders.Max(o => o.Predicted) > qq.Orders.Min(o => o.Predicted)
                  || qq.Orders.Any(o => o.Risk is "rush" or "critical"), string.Join(", ", qq.Orders.Select(o => $"{o.Order.OrderNumber} {o.Predicted:dd} {o.Risk}")));

            // ---- skipped stages: a workflow without cutting / sewing adds no cutting or sewing work
            var pap = BbO("620", "Tops", Pcs(60), "printing", Wd(6), new[] { "order_received", "design", "printing", "sublimation_pressing", "final_approval" }, done: new() { ["design"] = DateTimeOffset.Now });
            var papPlan = BbEngine.Estimate(cfg, pap);
            Check("v0.6.13 brain: Print & Press orders have no cutting, sewing or QC work", papPlan.Stages.Select(s => s.Dept).SequenceEqual(new[] { "design", "printing", "pressing" }), string.Join(",", papPlan.Stages.Select(s => s.Dept)));

            // ---- completing work: printing done → its work moves to pressing, nothing is counted twice
            var before = svc.Plan!.Orders.First(o => o.Order.OrderNumber == "900");
            double printBefore = before.Remaining.Where(s => s.Dept == "printing").Sum(s => s.Minutes);
            big.StageDone!["printing"] = DateTimeOffset.Now; big.CurrentStage = "fabric_cutting";
            svc.Recalculate();
            var after = svc.Plan!.Orders.First(o => o.Order.OrderNumber == "900");
            Check("v0.6.13 brain: printing done → no printing work left, pressing / cutting still to do", printBefore > 0 && after.Remaining.All(s => s.Dept != "printing")
                  && after.Remaining.Any(s => s.Dept == "pressing") && svc.Plan.Days.Values.Where(d => d.Dept == "printing").Sum(d => d.Load) < 0.01, "");
            // everything done → the days return to grey
            foreach (var k in BbFull) big.StageDone[k] = DateTimeOffset.Now;
            big.ProductionStatus = "completed";
            foreach (var o in small) { foreach (var k in BbFull) o.StageDone![k] = DateTimeOffset.Now; o.ProductionStatus = "completed"; }
            svc.Recalculate();
            Check("v0.6.13 brain: when all scheduled work is done, every day is grey again", plan.Calendar.WorkingDays(mon, Wd(15)).All(d => svc.Plan!.Heat(d).Util == 0) && svc.Plan!.Orders.Count == 0, "");

            // ---- design schedule: from Order Progress, shared between 2 designers; done in Order Progress = gone here
            var dsg = new List<BbOrder>
            {
                BbO("1305", "Tops", Pcs(60), "design", Wd(9)), BbO("1318", "Jacket", Pcs(35, "adult"), "design", Wd(11)),
                BbO("1320", "Tops", Pcs(20), "design", Wd(7)), BbO("1321", "Tops", Pcs(80), "printing", Wd(8), done: new() { ["design"] = DateTimeOffset.Now }),
            };
            svc.SetForTest(cfg, dsg, mon);
            var jobs = svc.Plan!.Design;
            Check("v0.6.13 design: one job per order that still needs design, none for designed orders", jobs.Count == 3 && jobs.All(j => j.Plan.Order.OrderNumber != "1321")
                  && jobs.Select(j => j.Plan.Order.Id).Distinct().Count() == 3, string.Join(",", jobs.Select(j => j.Plan.Order.OrderNumber)));
            Check("v0.6.13 design: shared between both designers", jobs.Select(j => j.Designer).Distinct().Count() == 2, string.Join(",", jobs.Select(j => j.Designer)));
            var jacket = jobs.First(j => j.Plan.Order.OrderNumber == "1318");
            var jPrint = jacket.Plan.Stages.First(s => s.Dept == "printing");
            Check("v0.6.13 design: a jacket is print-ready at least 3 working days before printing", svc.Plan.Calendar.WorkingDaysBetween(jacket.Deadline, jPrint.LatestStart) >= 3,
                  $"{jacket.Deadline:dd MMM} → printing {jPrint.LatestStart:dd MMM}");
            var tsJob = jobs.First(j => j.Plan.Order.OrderNumber == "1305");
            Check("v0.6.13 design: a 60-piece T-shirt order is print-ready at least 2 working days before printing",
                  svc.Plan.Calendar.WorkingDaysBetween(tsJob.Deadline, tsJob.Plan.Stages.First(s => s.Dept == "printing").LatestStart) >= 2, "");
            double minutesBefore = tsJob.Minutes;
            dsg[0].Sheet = JsonDocument.Parse("{\"sizes\":" + Pcs(120) + "}").RootElement.Clone();     // quantity changed after scheduling
            svc.Recalculate();
            Check("v0.6.13 design: a quantity change updates the same job (no duplicate)", svc.Plan!.Design.Count(j => j.Plan.Order.OrderNumber == "1305") == 1
                  && svc.Plan.Design.First(j => j.Plan.Order.OrderNumber == "1305").Minutes > minutesBefore, "");
            dsg[0].StageDone = new() { ["design"] = DateTimeOffset.Now }; dsg[0].CurrentStage = "printing";    // Design done in Order Progress
            svc.Recalculate();
            Check("v0.6.13 design: Design done in Order Progress removes the job and adds printing work", svc.Plan!.Design.All(j => j.Plan.Order.OrderNumber != "1305")
                  && svc.Plan.Orders.First(o => o.Order.OrderNumber == "1305").Current?.Dept == "printing", "");

            // ---- settings: saved and read back, new parts get their starting values
            var round = BbConfig.FromJson(JsonDocument.Parse(cfg.ToJson()).RootElement);
            var partial = BbConfig.FromJson(JsonDocument.Parse("{\"departments\":[{\"key\":\"sewing\",\"workers\":10,\"efficiency\":0.6}]}").RootElement);
            Check("v0.6.13 settings: saved and read back; missing parts keep their starting values", round.Dept("sewing")!.Workers == 8 && partial.Dept("sewing")!.Workers == 10
                  && partial.Dept("design")!.Workers == 2 && partial.Standards.ContainsKey("jacket") && round.Std("jacket", "sewing").Source == "initial", "");

            // ---- the Home calendar: Build Brain's heatmap, no order counts, no old legend
            var heavy = new List<BbOrder> { BbO("950", "Tops", Pcs(500), "printing", Wd(2), done: new() { ["design"] = DateTimeOffset.Now }),
                                            BbO("951", "Tops", Pcs(15), "fabric_cutting", Wd(12), done: new() { ["design"] = DateTimeOffset.Now, ["printing"] = DateTimeOffset.Now }) };
            svc.SetForTest(cfg, heavy, mon);
            string? opened = null;
            var calVm = new CalendarViewModel { Plan = () => svc.Plan, OpenOrder = id => opened = id };
            calVm.Month = mon; calVm.Rebuild();
            var cell = calVm.Days.First(d => d.Date == mon);
            Check("v0.6.14 calendar: colour from the busiest department, the number is the orders scheduled (no %)", cell.HasWork && cell.Level == cfg.Thresholds.Level(svc.Plan!.Heat(mon).Util)
                  && cell.Count == svc.Plan.OrdersOn(mon).Count && cell.Count >= 1 && !cell.Tip.Contains('%'), $"{cell.Level} {cell.CountText} | {cell.Tip}");
            Check("v0.6.14 calendar: simple legend without numbers", calVm.Legend.Select(l => l.Text).SequenceEqual(new[] { "No work", "Light", "Normal", "Busy", "Very busy", "Over capacity" }),
                  string.Join(" | ", calVm.Legend.Select(l => l.Text)));
            Check("v0.6.13 calendar: Sundays and past days are grey", calVm.Days.Where(d => d.Date.DayOfWeek == DayOfWeek.Sunday || d.Date < mon).All(d => d.Level == "none"), "");
            calVm.DeptFilter = "sewing";
            Check("v0.6.13 calendar: department filter shows that department only", calVm.Days.First(d => d.Date == mon).Utilization == svc.Plan.Heat(mon, "sewing").Util, "");
            calVm.DeptFilter = "";
            var dayVm = new BbDayViewModel(svc.Plan, mon, "", id => opened = id);
            var printRow = dayVm.Departments.First(r => r.Key == "printing");
            Check("v0.6.13 day breakdown: 7 departments with scheduled, remaining, available hours", dayVm.Departments.Count == 7 && printRow.ScheduledHours > 0 && printRow.AvailableHours > 0
                  && printRow.RemainingHours >= printRow.ScheduledHours && dayVm.Departments.First(r => r.Key == "embroidery").NotConfigured, $"{printRow.ScheduledText} {printRow.AvailableText} {printRow.UtilText}");
            Check("v0.6.13 day breakdown: the orders behind the work; click opens Order Progress", dayVm.Orders.Any(o => o.Plan.Order.OrderNumber == "950") && Run(() => dayVm.OpenOrderCommand.Execute(dayVm.Orders[0])) && opened == "bb-950", opened ?? "-");

            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                var mc = new MonthCalendar { DataContext = calVm, Compact = true, Width = 420 };
                w = TestWindow(new Border { Child = mc, Padding = new Thickness(16) }, 460, 520);
                var texts = Texts(mc);
                Check($"v0.6.14 Home calendar ({tag}): order counts, no percentages", !texts.Any(t => t is "All done" or "1-3 open" or "Over 3 open / late") && !texts.Any(t => t.Contains('%'))
                      && texts.Contains("All departments") && texts.Contains(cell.CountText), string.Join(" | ", texts.Take(60)));
                var bad = ContrastIssues(mc);
                Check($"v0.6.13 Home calendar readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                Check($"v0.6.13 Home calendar ({tag}): no blank icon boxes", BlankIcons(mc).Count == 0, string.Join(" | ", BlankIcons(mc)));
                UiShot(mc, "home_calendar_heatmap_" + tag);
                w.Close(); w = null;

                var win = BuildBrainDayWindow.ForTest(dayVm);
                win.Left = -4000; win.Top = -4000; win.ShowActivated = false; win.WindowStartupLocation = WindowStartupLocation.Manual;
                win.Show(); Pump(); Pump();
                var panel = (FrameworkElement)win.Content;
                var dt = Texts(panel);
                Check($"v0.6.14 day popup ({tag}): orders scheduled, orders per department, the order list, no percentages", dt.Contains(dayVm.CountText) && dt.Contains("Sublimation printing")
                      && dt.Any(t => t.Contains("950") && t.Contains("T-Shirt") && t.Contains("pcs")) && !dt.Any(t => t.Contains('%')), string.Join(" | ", dt.Take(40)));
                bad = ContrastIssues(panel);
                Check($"v0.6.13 day breakdown readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(panel, "build_brain_day_" + tag);
                win.Close();

                AppSession.SignedIn(new Profile { Id = "v0613-admin", DisplayName = "Admin", Department = "admin", IsAdmin = true, Active = true });
                var bbVm = new BuildBrainViewModel();
                bbVm.Refresh();
                var view = new BuildBrainView { DataContext = bbVm };
                w = TestWindow(view, 1300, 900);
                Check($"v0.6.14 Build Brain ({tag}): 3 summaries, department status, schedule, attention with reason and next action", bbVm.AttentionCount >= 1 && bbVm.DeptStatuses.Count == 7
                      && bbVm.Schedule.Count == 6 && bbVm.Attention.Any(r => r.Plan.Order.OrderNumber == "950" && r.Reason.Length > 0 && r.Action.Length > 0)
                      && !Texts(view).Any(t => t.Contains('%')), $"{bbVm.AttentionCount} attention · {bbVm.ProductionStatusText}");
                bad = ContrastIssues(view);
                Check($"v0.6.13 Build Brain overview readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(view, "build_brain_overview_" + tag);
                svc.SetForTest(cfg, dsg.Concat(heavy).ToList(), mon);
                bbVm.Refresh(); bbVm.ShowDesign = true; Pump(); Pump();
                Check($"v0.6.13 design schedule ({tag}): designers with today's jobs", bbVm.Designers.Count == 2 && bbVm.Designers.Sum(d => d.Jobs.Count) + bbVm.Upcoming.Count >= 2, bbVm.DesignSummary);
                bad = ContrastIssues(view);
                Check($"v0.6.13 design schedule readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(view, "build_brain_design_" + tag);
                w.Close(); w = null;
                bbVm.OpenSettings();
                var setView = new BuildBrainSettingsView { DataContext = bbVm };
                w = TestWindow(setView, 1200, 900);
                Check($"v0.6.14 Admin → Build Brain settings ({tag}): departments, standards, pressing capacity", bbVm.DeptEdits.Count == 7 && bbVm.StdEdits.Count > 30 && bbVm.InitialCount > 0
                      && bbVm.PressFactors.Count == 5 && Texts(setView).Contains("Pressing capacity"), $"{bbVm.StdEdits.Count} standards");
                bad = ContrastIssues(setView);
                Check($"v0.6.14 Build Brain settings readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(setView, "build_brain_settings_" + tag);
                bbVm.StdEdits.First(s => s.Category == "jacket" && s.Dept == "sewing").PerUnit = 35;
                Check("v0.6.13 settings: an edited standard is marked 'Set by Admin'", bbVm.StdEdits.First(s => s.Category == "jacket" && s.Dept == "sewing").SourceText == "Set by Admin", "");
                w.Close(); w = null;
                AppSession.SignOut();
                svc.SetForTest(cfg, heavy, mon);
            }

            // ---- sheet edit rule
            var design = new Profile { Id = "u-design", Department = "design", CanViewSheets = true, SheetRole = "none", Active = true };
            var clerk = new Profile { Id = "u-clerk", Department = "order_clerk", CanViewSheets = true, SheetRole = "clerk", Active = true };
            var mkt = new Profile { Id = "u-mkt", Department = "marketing", CanViewSheets = true, SheetRole = "marketing", Active = true };
            var admin = new Profile { Id = "u-admin", IsAdmin = true, Active = true };
            var fin = new Profile { Id = "u-fin", Department = "finance", CanFinanceCheck = true, Active = true };
            Check("v0.6.13 sheets: other sections only view (Design, Printing...)", !EditRules.CanEdit(true, "o1", "u-mkt", SheetMode.ClerkReview, design), "");
            Check("v0.6.13 sheets: Admin and Order Clerk edit", EditRules.CanEdit(true, "o1", "u-mkt", SheetMode.ClerkReview, admin) && EditRules.CanEdit(true, "o1", "u-mkt", SheetMode.ClerkReview, clerk), "");
            Check("v0.6.13 sheets: Marketing edits only the orders they submitted", EditRules.CanEdit(true, "o1", "u-mkt", SheetMode.Marketing, mkt) && !EditRules.CanEdit(true, "o1", "u-other", SheetMode.Marketing, mkt), "");
            Check("v0.6.13 sheets: Finance uses its own pencil (no sheet Edit button); new sheets stay editable", !EditRules.CanEdit(true, "o1", "u-mkt", SheetMode.FinanceReview, fin)
                  && EditRules.CanEdit(true, null, null, SheetMode.Local, design) && EditRules.CanEdit(false, "o1", null, SheetMode.Local, null), "");
        }
        catch (Exception ex) { Fail("v0.6.13 build brain: " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault()); }
        finally
        {
            w?.Close();
            svc.EndTest();
            try { AppSession.SignOut(); } catch { }
            ShellTheme.Apply(true); Pump();
        }
    }

    private static bool Run(Action a) { a(); return true; }
}
