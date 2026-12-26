using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// 1.0.1 measurements on the Windows test machine (offline, synthetic orders): how long the main window takes to be ready,
    /// switching sections, the Order progress list with many orders, opening an order sheet, and memory after repeated use.
    /// Printed as "PERF name = value" lines so a build can be compared with the one before it. Not pass / fail, except leaks.
    /// </summary>
    private static void PromoPerf(SettingsService s)
    {
        var results = new List<(string Name, double Value, string Unit)>();
        void P(string name, double v, string unit = "ms") { results.Add((name, v, unit)); Log.AppendLine($"      PERF {name} = {v:0.0} {unit}"); Flush(); }
        static double Ms(Stopwatch w) => w.Elapsed.TotalMilliseconds;
        static void Settle()
        {
            var d = Dispatcher.CurrentDispatcher;
            d.Invoke(() => { }, DispatcherPriority.Render);
            d.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }
        try
        {
            AppSession.SignedIn(new Profile { Id = "perf-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
            ShellTheme.Apply(true);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long mem0 = GC.GetTotalMemory(true);

            var sw = Stopwatch.StartNew();
            var main = new Views.MainWindow { Left = -4000, Top = -4000, Width = 1366, Height = 768, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            double built = Ms(sw);
            main.Show(); Settle();
            P("startup.main_window_built", built);
            P("startup.main_window_ready", Ms(sw));
            var mvm = (MainViewModel)main.DataContext;
            try
            {
                // switching sections (each one: set, then wait until drawn)
                var sections = new[] { AppSection.Progress, AppSection.Sheets, AppSection.Quotes, AppSection.Payments, AppSection.Finance, AppSection.Reports, AppSection.Tasks, AppSection.Home };
                foreach (var sec in sections)
                {
                    sw.Restart(); mvm.Section = sec; Settle();
                    P("nav.first." + sec.ToString().ToLowerInvariant(), Ms(sw));
                }
                var again = new List<double>();
                for (int round = 0; round < 3; round++)
                    foreach (var sec in sections) { sw.Restart(); mvm.Section = sec; Settle(); again.Add(Ms(sw)); }
                P("nav.repeat.average", again.Average());
                P("nav.repeat.slowest", again.Max());

                // Order progress with many orders
                var stages = new List<string> { "design", "paper_printing", "sublimation_pressing", "fabric_cutting", "sewing", "packing" };
                var now = DateTimeOffset.Now;
                var rows = Enumerable.Range(0, 1500).Select(i => new OrderRow
                {
                    Id = "perf-" + i, OrderNumber = (2000 + i).ToString(), OrderName = "perf order " + i, Customer = "customer " + (i % 90), Status = "approved",
                    ProductionStatus = i % 9 == 0 ? "completed" : "in_production", WorkflowStages = stages, CurrentStage = i % 9 == 0 ? null : stages[i % stages.Count],
                    ApprovedAt = now.AddMinutes(-i * 7), UpdatedAt = now.AddMinutes(-i), DeliveryDateText = DateTime.Today.AddDays(i % 20 - 5).ToString("yyyy-MM-dd"),
                    PrintMethods = i % 3 == 0 ? "sublimation" : "embroidery", OrderTypeName = "T-Shirt Order", Layout = "Tops",
                }).ToList();
                mvm.Section = AppSection.Progress; Settle();
                mvm.Progress.ViewMode = "medium"; Settle();              // picture cards (the heaviest view)
                sw.Restart(); mvm.Progress.Update(rows); Settle();
                P("list.progress_1500_first", Ms(sw));
                rows[3].UpdatedAt = now.AddSeconds(5);
                sw.Restart(); mvm.Progress.Update(rows.ToList()); Settle();
                P("list.progress_1500_one_changed", Ms(sw));
                sw.Restart(); mvm.Progress.Update(rows.ToList()); Settle();
                P("list.progress_1500_unchanged", Ms(sw));
                mvm.Progress.ViewMode = "list"; Settle();
                rows[5].UpdatedAt = now.AddSeconds(9);
                sw.Restart(); mvm.Progress.Update(rows.ToList()); Settle();
                P("list.progress_1500_list_view_one_changed", Ms(sw));

                // a new order sheet
                sw.Restart();
                mvm.Section = AppSection.Sheets; Settle();
                var type = s.OrderTypes.First();
                mvm.NewOrderCommand.Execute(type); Settle();
                P("sheet.new_order_open", Ms(sw));

                // memory: after start, after 40 more section switches, after the big list
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                long mem1 = GC.GetTotalMemory(true);
                for (int round = 0; round < 5; round++) foreach (var sec in sections) { mvm.Section = sec; Settle(); }
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                long mem2 = GC.GetTotalMemory(true);
                P("memory.managed_after_start", (mem1 - mem0) / 1048576.0, "MB");
                P("memory.growth_40_switches", (mem2 - mem1) / 1048576.0, "MB");
                P("memory.process_working_set", Process.GetCurrentProcess().WorkingSet64 / 1048576.0, "MB");
                Check("1.0.1 memory: switching sections 40 times does not keep growing (under 25 MB)", (mem2 - mem1) < 25L * 1048576, $"{(mem2 - mem1) / 1048576.0:0.0} MB");
            }
            finally { mvm.Stop(); main.Close(); }
        }
        catch (Exception ex) { Fail("perf: " + ex.GetType().Name + ": " + ex.Message); }
        finally { ShellTheme.Apply(false); AppSession.SignOut(); }
        Log.AppendLine("      PERF-SUMMARY " + string.Join("; ", results.Select(r => $"{r.Name}={r.Value:0.0}{r.Unit}")));
        Flush();
    }
}
