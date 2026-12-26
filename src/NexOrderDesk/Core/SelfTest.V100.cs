using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// 1.0 "PromoSys 2027": PAYS Manual mode (size ranges, single sizes), the daily production schedule, "done by my sections",
    /// press feedback, optimistic saves with undo, the offline queue, feature switches, Admin activity, the new Home (clock,
    /// cards), accent colours, the profile pages, the snapshot day / night fade, the update prompt, per-person daily lines and
    /// the New Year greeting.
    /// </summary>
    private static void PromoV100(SettingsService s)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "promosys-v100-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        DailySchedule.TestFile = Path.Combine(tmp, "schedule.json");
        OfflineQueue.TestFile = Path.Combine(tmp, "queue.json");
        try
        {
            V100Ranges(s);
            V100Schedule();
            V100Reliability();
            V100Admin();
            V100Look();
            V100Prompts();
            V100Quotes();
        }
        catch (Exception ex) { Fail("1.0: " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault()); }
        finally
        {
            DailySchedule.TestFile = null; OfflineQueue.TestFile = null;
            Features.SetForTest(new());
            UpdateNotice.SetForTest(null);
            ShellTheme.SetAccent(Accent.DefaultKey, "");
            ShellTheme.Apply(false); AppSession.SignOut();
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // ------------------------------------------------------------------ PAYS Manual mode
    private static void V100Ranges(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Tops);
        o.OrderNumber = "1501"; o.OrderName = "Range test"; o.Customer = "Sumedha College";
        foreach (var e in o.AdultShort.Concat(o.AdultLong)) e.Quantity = null;
        Size(o.AdultShort, "4XS", 1); Size(o.AdultShort, "XS", 2); Size(o.AdultShort, "S", 3); Size(o.AdultShort, "M", 2);
        Size(o.AdultLong, "L", 3); Size(o.AdultLong, "XL", 2);
        o.IncludeKids = true;
        Size(o.Kids, "K3XS", 2); Size(o.Kids, "KM", 4); Size(o.Kids, "KXL", 6); Size(o.Kids, "K2XL", 3); Size(o.Kids, "K3XL", 2);
        o.Cloud = new CloudActions(() => Task.CompletedTask, _ => { });
        o.IsAdvanceSide = true; o.RefreshPriceLines(); Pump();
        foreach (var l in o.PriceLines) l.UnitText = l.Key switch { "adultShort:main" => "1,450", "adultShort:xs" => "1,250", "adultLong" => "1,650", "kids" => "900", _ => "" };

        Check("1.0 PAYS: the size order (pre-schools, kids, adults - 29 sizes)", OrderViewModel.SizeOrder.Length == 29 && OrderViewModel.SizeOrder[0] == "P4XS"
              && OrderViewModel.SizeOrder[8] == "K3XS" && OrderViewModel.SizeOrder[^1] == "5XL" && OrderViewModel.InRange("S", "XL", "XS") && !OrderViewModel.InRange("2XL", "XS", "XL")
              && OrderViewModel.InRange("3B", "3B", "3B") && !OrderViewModel.InRange("3B", "XS", "XL"), "");
        Check("1.0 PAYS: Auto / Manual switch on garment orders, Auto first", o.ShowPaysModeSwitch && o.PaysAuto && !o.IsPaysManual, "");
        Check("1.0.1 PAYS: typing a size or range finds it (xs-xl, K3XS to KXL, xxl, 3b; 'xs-' still typing)",
              OrderViewModel.ParseRange("xs-xl") == ("XS", "XL") && OrderViewModel.ParseRange("K3XS to KXL") == ("K3XS", "KXL") && OrderViewModel.ParseRange("xxl") == ("2XL", "2XL")
              && OrderViewModel.ParseRange(" 2xl ") == ("2XL", "2XL") && OrderViewModel.ParseRange("3b") == ("3b", "3b") && OrderViewModel.ParseRange("xs-") == null
              && OrderViewModel.ParseRange("x") == null && OrderViewModel.ParseRange("p4xs–pxl") == ("P4XS", "PXL"), "");
        var dtfOrder = NewOrder(s, SheetLayout.Dtf); var flagOrder = NewOrder(s, SheetLayout.Flags);
        Check("1.0.1 PAYS: every sheet format has the Auto / Manual switch (DTF and Flags: Manual = typed items)", dtfOrder.ShowPaysModeSwitch && flagOrder.ShowPaysModeSwitch, "");

        // switching to Manual starts with one range per size group, with the group's price
        o.PaysManual = true; Pump();
        string Lines() => string.Join(", ", o.PriceLines.Select(l => $"{l.Label}={l.Qty}@{l.UnitText}"));
        var start = o.PriceLines.Where(l => l.IsRange).ToList();
        Check("1.0 PAYS Manual: starts from the size groups (4XS to M S/S 8, L to XL L/S 5, K3XS to K3XL 17) with their prices",
              start.Count == 3 && start.Any(l => l.From == "4XS" && l.To == "M" && l.Sleeve == "s" && l.Qty == 8 && l.UnitText == "1,450")
              && start.Any(l => l.From == "L" && l.To == "XL" && l.Sleeve == "l" && l.Qty == 5 && l.UnitText == "1,650")
              && start.Any(l => l.From == "K3XS" && l.To == "K3XL" && l.Qty == 17 && l.UnitText == "900") && !o.HasUncovered && !o.HasOverlap, Lines());

        // build the ranges by hand, like Finance does
        foreach (var l in start) o.RemoveRangeCommand.Execute(l);
        Pump();
        Check("1.0 PAYS Manual: every range removed - everything shows as not priced", o.PriceLines.Count(l => l.IsRange) == 0 && o.HasUncovered
              && o.UncoveredText.Contains("XS S/S 2") && o.UncoveredText.Contains("K3XL 2"), o.UncoveredText);
        PriceLine Add(bool single, string from, string to = "", string sleeve = "")
        {
            (single ? o.AddSingleCommand : o.AddRangeCommand).Execute(null); Pump();
            var l = o.PriceLines.Where(x => x.IsRange).OrderBy(x => int.Parse(x.Key[5..])).Last();
            l.From = from; if (!single) l.To = to; l.Sleeve = sleeve; Pump();
            return l;
        }
        var r1 = Add(false, "XS", "XL");
        var r2 = Add(false, "4XS", "2XS");
        var r3 = Add(false, "K3XS", "KXL");
        var r4 = Add(true, "K2XL");
        Check("1.0 PAYS Manual: XS to XL counts both sleeves (12), 4XS to 2XS 1, K3XS to KXL 12, single K2XL 3",
              r1.Qty == 12 && r2.Qty == 1 && r3.Qty == 12 && r4.Qty == 3 && r4.IsSingle && r4.RangeText == "K2XL" && r1.RangeText == "XS to XL", Lines());
        Check("1.0 PAYS Manual: a size no range counts is shown (K3XL 2)", o.HasUncovered && o.UncoveredText.Contains("K3XL 2") && !o.UncoveredText.Contains("XS S/S"), o.UncoveredText);
        r1.Sleeve = "s"; Pump();
        Check("1.0 PAYS Manual: XS to XL short sleeve only = 7; the long sleeves become not priced", r1.Qty == 7 && r1.Label.Contains("S/S")
              && o.UncoveredText.Contains("L L/S 3") && o.UncoveredText.Contains("XL L/S 2"), $"{r1.Qty} | {o.UncoveredText}");
        var r5 = Add(false, "L", "XL", "l");
        var r6 = Add(true, "K3XL");
        Check("1.0 PAYS Manual: L to XL long sleeve 5, K3XL 2 - everything priced once", r5.Qty == 5 && r6.Qty == 2 && !o.HasUncovered && !o.HasOverlap, $"{o.UncoveredText} | {o.OverlapText}");
        var r7 = Add(false, "M", "S");
        Check("1.0 PAYS Manual: a range typed backwards still counts (M to S = 5) and a size in two ranges is flagged", r7.Qty == 5 && o.HasOverlap && o.OverlapText == "S, M", o.OverlapText);
        o.RemoveRangeCommand.Execute(r7); Pump();
        Check("1.0 PAYS Manual: removing the range clears the warning", !o.HasOverlap && o.PriceLines.Count(l => l.IsRange) == 6, Lines());

        // prices, totals, the size table changing under the ranges
        r1.UnitText = "1,450"; r2.UnitText = "1,250"; r3.UnitText = "900"; r4.UnitText = "1,100"; r5.UnitText = "1,650"; r6.UnitText = "1,150";
        o.AddItemCommand.Execute(null); Pump();
        var item = o.PriceLines.Last(l => l.IsItem); item.Label = "Name printing"; item.QtyText = "4"; item.UnitText = "150"; Pump();
        decimal want = 7 * 1450 + 1 * 1250 + 12 * 900 + 3 * 1100 + 5 * 1650 + 2 * 1150 + 4 * 150;
        Check("1.0 PAYS Manual: amounts = quantity x unit price, items too", o.Subtotal == want && o.PaysQuantity == 34, $"{o.Subtotal} / {want}, qty {o.PaysQuantity}");
        Size(o.AdultShort, "S", 5); o.RefreshPriceLines(); Pump();
        Check("1.0 PAYS Manual: the range follows the size table (S 3 → 5: XS to XL S/S = 9)", r1.Qty == 9 && o.Subtotal == want + 2 * 1450, $"{r1.Qty} {o.Subtotal}");
        Size(o.AdultShort, "S", 3); o.RefreshPriceLines(); Pump();

        // saved and opened again (the keys the server counts with)
        var dto = o.CapturePricing();
        var keys = dto.Lines.Select(l => l.Key).ToList();
        Check("1.0 PAYS Manual: saved as ranges (range1:XS:XL:s …), single sizes, items - no size group lines",
              keys.Contains("range1:XS:XL:s") && keys.Contains("range4:K2XL:K2XL") && keys.Contains("range5:L:XL:l") && keys.Any(k => k.StartsWith("item"))
              && !keys.Any(k => k.StartsWith("adult") || k == "kids") && keys.All(k => k.Length <= 32), string.Join(", ", keys));
        var back = NewOrder(s, SheetLayout.Tops);
        foreach (var e in back.AdultShort.Concat(back.AdultLong)) e.Quantity = null;
        foreach (var (rows, lab, q) in new[] { (back.AdultShort, "4XS", 1), (back.AdultShort, "XS", 2), (back.AdultShort, "S", 3), (back.AdultShort, "M", 2), (back.AdultLong, "L", 3), (back.AdultLong, "XL", 2) })
            Size(rows, lab, q);
        back.IncludeKids = true;
        foreach (var (lab, q) in new[] { ("K3XS", 2), ("KM", 4), ("KXL", 6), ("K2XL", 3), ("K3XL", 2) }) Size(back.Kids, lab, q);
        back.Cloud = new CloudActions(() => Task.CompletedTask, _ => { });
        back.IsAdvanceSide = true;
        back.ApplyPricing(dto, null); Pump();
        Check("1.0 PAYS Manual: opened again - Manual mode, the same ranges, quantities and total", back.IsPaysManual && back.PriceLines.Count(l => l.IsRange) == 6
              && back.Subtotal == o.Subtotal && back.PriceLines.Any(l => l.IsRange && l.From == "XS" && l.To == "XL" && l.Sleeve == "s" && l.Qty == 7), $"{back.Subtotal} / {o.Subtotal}");
        back.PaysAuto = true; Pump();
        var auto = back.CapturePricing();
        Check("1.0 PAYS: back in Auto the ranges are kept aside but never saved", !back.IsPaysManual && !auto.Lines.Any(l => l.Key.StartsWith("range"))
              && back.PriceLines.Any(l => l.Key == "adultLong"), string.Join(", ", auto.Lines.Select(l => l.Key)));
        back.PaysManual = true; Pump();
        Check("1.0 PAYS: Manual again brings the same ranges back (not new ones)", back.PriceLines.Count(l => l.IsRange) == 6, back.PriceLines.Count(l => l.IsRange).ToString());

        // the page, day and night
        foreach (var dark in new[] { false, true })
        {
            ShellTheme.Apply(dark); Pump();
            var page = new Border { Width = 840, Height = o.DisplayHeight, Background = Brushes.White, Child = new Views.Sections.OrderSheetView { DataContext = o } };
            var w = TestWindow(page, 900, 900);
            try
            {
                Pump(); Pump();
                var pays = FindAll<Views.Sections.PaysSheetView>(page).First(IsShown);
                var manual = (FrameworkElement)pays.FindName("ManualPanel");
                var addRange = (FrameworkElement)pays.FindName("AddRangeButton");
                var addSingle = (FrameworkElement)pays.FindName("AddSingleButton");
                var boxes = FindAll<TextBox>(manual).Where(t => t.Name == "SizeBox" && IsShown(t)).ToList();
                var cut = boxes.Where(c => { var r = c.TransformToAncestor(manual).TransformBounds(new Rect(0, 0, c.ActualWidth, c.ActualHeight)); return r.Right > manual.ActualWidth + 0.5 || r.Width < 40; }).ToList();
                var toggle = FindAll<ToggleButton>(pays).FirstOrDefault(t => t.Name == "ModeToggle");
                Check($"1.0.1 PAYS Manual page ({(dark ? "night" : "day")}): one size box per range (XS-XL), fully in the card; a switch without text; no Amount column",
                      cut.Count == 0 && boxes.Count >= 6 && boxes.Any(b => b.Text == "XS-XL") && toggle is { IsChecked: true } && toggle.Content == null
                      && !Texts(manual).Contains("Amount") && IsShown(addRange) && IsShown(addSingle),
                      $"{boxes.Count} boxes, {cut.Count} cut, texts {string.Join(",", boxes.Select(b => b.Text))}");
                var bad = ContrastIssues(pays);
                Check($"1.0 PAYS Manual page readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(page, "v100_pays_manual_" + (dark ? "night" : "day"));
            }
            finally { w.Close(); }
        }
        ShellTheme.Apply(false);
    }

    // ------------------------------------------------------------------ daily schedule
    private static List<ScheduleRow> ScheduleRows(int n)
    {
        var names = new[] { "sulalitha pharmacy", "amaniyans hotel", "royal kings", "WASI Flags", "rosa lover", "Gro Market", "sea light", "spider cap", "max bottom", "police t shirt" };
        var customers = new[] { "kadawtha", "sana", "moment.lk", "giriulla buddhi", "rosa", "gro suneth", "dammith", "cap rshmi", "risenta", "hashan" };
        var list = new List<ScheduleRow>();
        for (int i = 0; i < n; i++)
            list.Add(new ScheduleRow
            {
                Id = "v100-" + i, OrderNumber = (1400 + i).ToString(), OrderName = names[i % names.Length] + " " + (i / names.Length + 1), Customer = customers[i % customers.Length],
                Material = i % 3 == 0 ? "crocodile" : "wetlook", Item = i % 4 == 0 ? "cap" : "tshirt", OrderType = "subp", PrintMethods = i % 5 == 0 ? "embroidery, sublimation" : "sublimation",
                OrderTypeName = i % 6 == 0 ? "Cut and Print" : "GMT", Qty = 5 + i * 3, Ocd = DateTime.Today.AddDays(-10 + i % 7), Delivery = DateTime.Today.AddDays(-2 + i % 9),
                Stage = "design", ProductionStatus = i == 3 ? "awaiting_final" : "in_production",
            });
        return list;
    }

    private static void V100Schedule()
    {
        if (File.Exists(DailySchedule.TestFile!)) File.Delete(DailySchedule.TestFile!);
        AppSession.SignedIn(new Profile { Id = "v100-pm", DisplayName = "Production", Department = "production_manager", Active = true });
        var vm = new DailyScheduleViewModel();
        var rows = ScheduleRows(46);
        vm.Use(rows); Pump();
        Check("1.0 daily schedule: unfinished orders in delivery order (orders waiting for the final OK too)", vm.Lines.Count == 46
              && vm.Lines.Select(l => l.Row.Delivery).SequenceEqual(vm.Lines.Select(l => l.Row.Delivery).OrderBy(d => d)), vm.Lines.Count.ToString());
        Check("1.0.1 daily schedule: only the paper's columns (No, Description, Customer, Material, Item, Order type, Qty, OCD, Delivery)",
              DailySchedule.AllColumns.Select(c => c.Key).SequenceEqual(new[] { "no", "description", "customer", "material", "item", "type", "qty", "ocd", "delivery" }),
              string.Join(",", DailySchedule.AllColumns.Select(c => c.Key)));
        Check("1.0 daily schedule: methods and job words like the paper (EMB + SUBP, '(cut & print)')", rows[0].Methods == "EMB + SUBP" && rows[0].Description.EndsWith("(cut & print)")
              && rows[1].Methods == "SUBP", rows[0].Methods + " | " + rows[0].Description);
        var portrait = vm.BuildPages();
        vm.Landscape = true;
        var landscape = vm.BuildPages();
        Check("1.0 daily schedule: A4 pages, portrait and landscape", Math.Abs(portrait[0].Width - 793.7) < 2 && Math.Abs(landscape[0].Width - 1122.5) < 2 && landscape.Count >= portrait.Count,
              $"{portrait.Count} portrait, {landscape.Count} landscape");
        vm.Landscape = false;
        double few = DailySchedule.TextSize(8, false), many = DailySchedule.TextSize(46, false), lots = DailySchedule.TextSize(120, false);
        Check("1.0.1 daily schedule: the text fills A4 - bigger with few orders, smaller with many (9 to 14 pt)", few > many && few <= 14 && many >= 9 && lots >= 9,
              $"8 orders {few:0.0} pt, 46 orders {many:0.0} pt, 120 orders {lots:0.0} pt");
        var texts = Texts(portrait[0]);
        Check("1.0.1 daily schedule: just the schedule on the page (no title, no notes column)", !texts.Contains("Daily Production Schedule") && !texts.Contains("PROMOTEES")
              && !texts.Contains("Notes") && texts.Contains("Customer") && texts.Contains("Delivery date"), string.Join(" | ", texts.Take(14)));
        vm.MoveDownCommand.Execute(vm.Lines[0]);
        Check("1.0 daily schedule: moving a row switches to your own order", vm.Sort == "manual", vm.Sort);

        // Complete (Production Manager): the order leaves the schedule once the server says yes; a refusal keeps it
        string? sent = null; bool raised = false;
        vm.SendComplete = id => { sent = id; return Task.CompletedTask; };
        vm.Completed += () => raised = true;
        var target = vm.Lines.First(l => l.Row.Id == "v100-7");
        Check("1.0.1 daily schedule: Complete for the Production Manager", vm.CanComplete && vm.CompleteCommand.CanExecute(target), "");
        vm.CompleteCommand.Execute(target); Pump(); Pump();
        Check("1.0.1 daily schedule: Complete sends the order and it leaves the list (Order progress refreshes)", sent == "v100-7" && raised && vm.Lines.All(l => l.Row.Id != "v100-7") && vm.Lines.Count == 45,
              vm.Status);
        vm.SendComplete = _ => Task.FromException(new CloudException("Only the Admin, the Production Manager or Final approval can complete an order."));
        var other = vm.Lines[0];
        vm.CompleteCommand.Execute(other); Pump(); Pump();
        Check("1.0.1 daily schedule: a refusal keeps the order on the list and says why", vm.Lines.Contains(other) && vm.Status.Contains("was not completed"), vm.Status);
        AppSession.SignedIn(new Profile { Id = "v100-dsg", DisplayName = "Design", Department = "design", StagePermissions = { "design" }, Active = true });
        Check("1.0.1 daily schedule: hidden for sections that do not complete orders (Design), shown for the Production Manager and the Order Clerk",
              !(AppSession.User!.SeesSchedule) && !vm.CanComplete
              && new Profile { Department = "production_manager", Active = true }.SeesSchedule
              && new Profile { StagePermissions = { "final_approval" }, Active = true }.CanCompleteOrders, "");
        AppSession.SignedIn(new Profile { Id = "v100-pm", DisplayName = "Production", Department = "production_manager", Active = true });

        var again = vm;
        again.MarkPrinted();
        var later = again.Lines.Select(l => l.Row).Where(r => r.Id is not ("v100-0" or "v100-5")).Append(new ScheduleRow { Id = "v100-new", OrderNumber = "1501", OrderName = "new order", Delivery = DateTime.Today.AddDays(3), ProductionStatus = "in_production" }).ToList();
        again.Use(later); Pump();
        Check("1.0 daily schedule: finished orders drop off and are listed; new orders are marked", again.HasFinished && again.FinishedText.StartsWith("2 finished")
              && again.Lines.All(l => l.Row.Id != "v100-0") && again.Lines.Single(l => l.Row.Id == "v100-new").IsNew && again.NewCount == 1, $"{again.FinishedText} | new {again.NewCount}");

        foreach (var dark in new[] { false, true })
        {
            ShellTheme.Apply(dark); Pump();
            var w = new Views.DailyScheduleWindow(again, load: false) { Left = -4000, Top = -4000, Width = 1366, Height = 768, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            w.Show(); Pump(); again.BuildPages(); Pump(); Pump();
            try
            {
                var t = Texts(w);
                Check($"1.0.1 daily schedule window ({(dark ? "night" : "day")}): print, PDF, portrait / landscape, Complete buttons, preview - no title box, no ticks",
                      t.Any(x => x.Contains("Print")) && t.Any(x => x.Contains("PDF")) && t.Contains("Portrait") && t.Contains("Landscape") && t.Count(x => x == "Complete") >= 3
                      && !t.Contains("TITLE") && !t.Contains("COLUMNS") && FindAll<CheckBox>(w).Count(IsShown) == 0
                      && FindAll<ItemsControl>(w).Any(i => i.Name == "PageList" && i.Items.Count > 0), string.Join(" | ", t.Take(20)));
                var bad = ContrastIssues((FrameworkElement)w.Content);
                Check($"1.0 daily schedule window readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot((FrameworkElement)w.Content, "v100_schedule_" + (dark ? "night" : "day"));
            }
            finally { w.Close(); }
        }
        UiShot(again.PagesForOutput()[0], "v100_schedule_page");
        ShellTheme.Apply(false);

        // "done by my sections" in Order progress
        var me = new Profile { Id = "v100-dsg", DisplayName = "Isuru", Department = "design", StagePermissions = { "design" }, Active = true };
        var stages = new List<string> { "design", "paper_printing", "sublimation_pressing", "fabric_cutting" };
        var past = new OrderRow { WorkflowStages = stages, CurrentStage = "fabric_cutting", ProductionStatus = "in_production", Status = "approved" };
        var here = new OrderRow { WorkflowStages = stages, CurrentStage = "design", ProductionStatus = "in_production", Status = "approved" };
        var done = new OrderRow { WorkflowStages = stages, CurrentStage = null, ProductionStatus = "completed", Status = "approved" };
        var notMine = new OrderRow { WorkflowStages = new List<string> { "paper_printing", "fabric_cutting" }, CurrentStage = "fabric_cutting", ProductionStatus = "in_production", Status = "approved" };
        Check("1.0 Order progress: 'done by my sections' = my section is behind the order, or the order is completed",
              ProgressViewModel.DoneByMe(past, me) && !ProgressViewModel.DoneByMe(here, me) && ProgressViewModel.DoneByMe(done, me) && !ProgressViewModel.DoneByMe(notMine, me)
              && !ProgressViewModel.DoneByMe(past, new Profile { Id = "x" }), "");
    }

    // ------------------------------------------------------------------ reliability
    private static void V100Reliability()
    {
        Check("1.0 press feedback: under 150 ms, a small dip (4 % on a button, a few pixels on a card)", PressFeedback.DownMs + PressFeedback.UpMs <= 200 && PressFeedback.DownMs < 150
              && Math.Abs(PressFeedback.ScaleFor(90, 32) - 0.96) < 0.001 && PressFeedback.ScaleFor(400, 160) > 0.985, "");
        var b = new Button { Width = 90, Height = 32, Content = "Save" };
        var w = TestWindow(b, 200, 100);
        try
        {
            Pump();
            PressFeedback.Press(b, true); Pump();
            bool down = b.RenderTransform is ScaleTransform;
            PressFeedback.Press(b, false); Pump();
            Check("1.0 press feedback: every button sinks when pressed and comes back", Motion.Off || down, b.RenderTransform?.GetType().Name ?? "none");
        }
        finally { w.Close(); }

        string? undone = null;
        void OnUndone(string m) => undone = m;
        Optimistic.Undone += OnUndone;
        try
        {
            int value = 1;
            bool ok = Optimistic.RunAsync(() => value = 2, () => value = 1, () => Task.FromException(new CloudException("The order was changed by someone else.")), "Marking the order done").GetAwaiter().GetResult();
            Check("1.0 optimistic save: shown at once, undone with a short message when the server says no", !ok && value == 1 && undone != null && undone.Contains("undone"), undone ?? "");
            undone = null;
            ok = Optimistic.RunAsync(() => value = 3, () => value = 1, () => Task.CompletedTask, "Saving").GetAwaiter().GetResult();
            Check("1.0 optimistic save: kept when saved", ok && value == 3 && undone == null, "");
            AppSession.SignedIn(new Profile { Id = "v100-q", DisplayName = "Queue", Department = "design", Active = true });
            int before = OfflineQueue.Count;
            ok = Optimistic.RunAsync(() => value = 4, () => value = 1, () => Task.FromException(new CloudException("offline", offline: true)), "Marking design done",
                                     ("complete_stage", new Dictionary<string, string> { ["order"] = "o1", ["stage"] = "design" })).GetAwaiter().GetResult();
            Check("1.0 offline queue: no connection keeps the change on this PC (not undone) to send later", !ok && value == 4 && OfflineQueue.Count == before + 1
                  && OfflineQueue.All().Last().Kind == "complete_stage", OfflineQueue.Count.ToString());
        }
        finally { Optimistic.Undone -= OnUndone; AppSession.SignOut(); }

        Features.SetForTest(new Dictionary<string, bool> { ["quotations"] = false });
        AppSession.SignedIn(new Profile { Id = "v100-mk", DisplayName = "Senuri", Department = "marketing", SheetRole = "marketing", Active = true });
        bool offForStaff = !Features.On("quotations") && Features.On("tasks");
        AppSession.SignedIn(new Profile { Id = "v100-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        Check("1.0 feature switches: off for everyone except the Admin", offForStaff && Features.On("quotations") && !Features.Switch("quotations"), "");
        Features.SetForTest(new());
        AppSession.SignOut();
    }

    // ------------------------------------------------------------------ admin activity
    private static void V100Admin()
    {
        AppSession.SignedIn(new Profile { Id = "v100-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        var now = DateTimeOffset.UtcNow;
        var dsg = new Profile { Id = "u2", DisplayName = "Isuru Design", Department = "design", StagePermissions = { "design" }, CanViewProgress = true, Active = true };
        var people = new List<PersonRow>
        {
            new(new AdminUserRow { Id = "u1", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true, CreatedAt = now.AddDays(-200), LastSignInAt = now.AddHours(-3), LastSeenAt = now.AddSeconds(-40), AppVersion = "1.0.0" }, null),
            new(new AdminUserRow { Id = "u2", DisplayName = "Isuru Design", Department = "design", Active = true, CreatedAt = now.AddDays(-90), LastSignInAt = now.AddDays(-2), LastSeenAt = now.AddHours(-5), AppVersion = "0.7.4" }, dsg),
            new(new AdminUserRow { Id = "u3", DisplayName = "Iresha Finance", Department = "finance", Active = false, CreatedAt = now.AddDays(-30) }, null),
        };
        var errors = new List<ClientErrorRow> { new() { Id = 1, At = now.AddMinutes(-40), UserName = "Isuru Design", AppVersion = "0.7.4", Place = "Order progress", Message = "NullReferenceException: Object reference not set", Detail = "at ProgressView…" } };
        var audit = new List<AuditLine> { new(new AuditRow { Id = 1, At = now.AddHours(-1), ActorName = "Neilee", Table = "profiles", Op = "update", Target = "Isuru Design",
                                                             Changes = System.Text.Json.JsonDocument.Parse("{\"department\":{\"from\":\"marketing\",\"to\":\"design\"}}").RootElement }) };
        var vm = new AdminActivityViewModel();
        vm.Use(people, errors, audit);
        vm.Search = "isu";
        bool found = vm.People.Count() == 1 && vm.People.First().Name == "Isuru Design";
        vm.Search = "";
        Check("1.0 Admin activity: users with added, last sign-in, last used, plan; the search finds anyone", found && people[0].IsOnline && people[0].LastUsed == "Just now"
              && people[1].LastSignIn == "2 d ago" && people[2].LastSignIn == "Never" && people[2].State == "Switched off" && vm.PeopleSummary.StartsWith("3 users"),
              $"found={found} {people[0].LastUsed} {people[1].LastSignIn} {people[2].LastSignIn} {people[2].State} {vm.PeopleSummary}");
        var see = AdminActivityViewModel.WhatTheySee(dsg);
        Check("1.0 Admin activity: what a person sees (read-only)", see.Any(l => l.Name.StartsWith("Active orders") && l.Detail.Contains("Design")) && see.Any(l => l.Name == "Reports" && !l.On), string.Join(" | ", see.Select(l => l.Name + ": " + l.Detail)));
        Check("1.0 Admin activity: errors with who hit them; the change log reads like a sentence", vm.HasErrors && vm.Errors[0].UserName == "Isuru Design"
              && audit[0].What == "Changed user: Isuru Design" && audit[0].Changes.Contains("marketing") && vm.Switches.Count == Features.All.Length, audit[0].What + " | " + audit[0].Changes);

        foreach (var dark in new[] { false, true })
        {
            ShellTheme.Apply(dark); Pump();
            var view = new Views.AdminActivityView { DataContext = vm };
            view.SetResourceReference(Control.BackgroundProperty, "ShellPanel");
            var w = Host(view, 1180, 700);
            try
            {
                foreach (var page in new[] { "people", "errors", "switches", "log" })
                {
                    vm.Page = page; Pump(); Pump();
                    var bad = ContrastIssues(view);
                    Check($"1.0 Admin activity {page} readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                    UiShot(view, $"v100_admin_{page}_{(dark ? "night" : "day")}");
                }
            }
            finally { w.Close(); }
        }
        vm.Page = "people";
        ShellTheme.Apply(false); AppSession.SignOut();
    }

    // ------------------------------------------------------------------ the new look
    private static void V100Look()
    {
        Check("1.0 Home clock: hours and minutes with AM / PM, no seconds", HomeClockFormat(new DateTime(2026, 12, 25, 20, 39, 42)) == "08:39 PM"
              && HomeClockFormat(new DateTime(2027, 1, 1, 0, 5, 0)) == "12:05 AM" && Views.HomeClock.DateLine(new DateTime(2026, 12, 25)) == "FRI, DECEMBER 25, 2026"
              && Math.Abs(Views.HomeClock.DayGone(new DateTime(2026, 12, 25, 12, 0, 0)) - 0.5) < 0.001, HomeClockFormat(new DateTime(2026, 12, 25, 20, 39, 42)));

        // accent colours: each one readable on every surface, day and night, with readable ink on top
        var issues = new List<string>();
        foreach (var p in Accent.Palette)
            foreach (var dark in new[] { false, true })
            {
                var t = Accent.Tokens(p.Key, p.Hex, dark);
                foreach (var bg in dark ? new[] { "#11151B", "#161B23", "#08090C", "#0C0F13", "#1A212B" } : new[] { "#FFFFFF", "#F3F4F6", "#F5F6F8", "#EAECEF" })
                    if (ColorMath.Contrast(t["BrandText"], Accent.Parse(bg)) < 4.5) issues.Add($"{p.Name} {(dark ? "night" : "day")} on {bg}");
                if (ColorMath.Contrast(t["OnBrand"], t["Brand"]) < 3) issues.Add($"{p.Name} ink {ColorMath.Contrast(t["OnBrand"], t["Brand"]):0.0}");
            }
        Check($"1.0 accent colours: {Accent.Palette.Count} colours, text in the accent readable (4.5:1) everywhere, button ink readable", Accent.Palette.Count >= 40 && issues.Count == 0,
              string.Join(" | ", issues.Take(8)));
        ShellTheme.Apply(false); Pump();
        ShellTheme.SetAccent("c27", "#00B7C3"); Pump();
        var seafoam = Res("Brand");
        ShellTheme.Apply(true); Pump();
        var seafoamNight = Res("Brand");
        ShellTheme.SetAccent(Accent.DefaultKey, ""); ShellTheme.Apply(false); Pump();
        Check("1.0 accent colours: picking one recolours at once, with a day and a night version; Ocean blue by default",
              seafoam != seafoamNight && Accent.ToHsl(seafoam).H is > 0.45 and < 0.56 && Accent.DefaultKey == "ocean" && HexOf(Res("Brand")) == "#2468D8", $"{HexOf(seafoam)} / {HexOf(seafoamNight)} / {HexOf(Res("Brand"))}");
        Check("1.0 day / night: one picture of the old look fades over the new colours (snapshot fade, under 300 ms)", ThemeRipple.FadeMs <= 300, "");

        AppSession.SignedIn(new Profile { Id = "v100-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        foreach (var (dark, accent) in new[] { (false, "ocean"), (true, "ocean"), (false, "gold"), (true, "c13") })
        {
            ShellTheme.SetAccent(accent, Accent.Palette.First(p => p.Key == accent).Hex);
            ShellTheme.Apply(dark); Pump();
            var tag = (dark ? "night" : "day") + "_" + accent;
            var main = new Views.MainWindow { Left = -4000, Top = -4000, Width = 1440, Height = 900, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            main.Show(); Pump(); Pump();
            var mvm = (MainViewModel)main.DataContext;
            try
            {
                var clock = FindAll<Views.HomeClock>(main).FirstOrDefault(IsShown);
                var nowA = HomeClockFormat(DateTime.Now); var nowB = HomeClockFormat(DateTime.Now.AddMinutes(-1));
                Check($"1.0 Home ({tag}): the clock card shows the time without seconds and the date", clock != null && (clock.ShownTime == nowA || clock.ShownTime == nowB)
                      && clock.ShownDate == Views.HomeClock.DateLine(DateTime.Now), clock?.ShownTime + " " + clock?.ShownDate);
                var texts = Texts(main);
                Check($"1.0 Home ({tag}): welcome, shortcuts (Orders, Products, Tasks), no update button in the top bar",
                      texts.Contains("Shortcuts") && texts.Contains("Orders") && texts.Contains("Products") && texts.Contains("Tasks") && !texts.Any(t => t.StartsWith("Update ") && t.EndsWith("available")),
                      string.Join(" | ", texts.Take(24)));
                var home = FindAll<Views.HomeView>(main).First(IsShown);
                var bad = ContrastIssues(home);
                Check($"1.0 Home readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot((FrameworkElement)main.Content, "v100_home_" + tag);
                if (accent == "ocean")
                {
                    var pw = new Views.ProfileWindow("Admin", () => { }) { Owner = main, ShowActivated = false, ShowInTaskbar = false, Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual };
                    pw.Show(); Pump();
                    try
                    {
                        pw.ShowPage("look"); Pump();
                        var sw = FindAll<RadioButton>(pw).Where(r => r.Tag is string t && t.Contains('|') && IsShown(r)).ToList();
                        Check($"1.0 profile ({tag}): pages on the left, the accent palette like Windows (the chosen one ticked)", Views.ProfileWindow.PageNames.Length == 5
                              && sw.Count >= Accent.Palette.Count && sw.Count(r => r.IsChecked == true) >= 1 && pw.CurrentPage == "look", $"{sw.Count} swatches");
                        var seaSwatch = sw.First(r => ((string)r.Tag).StartsWith("c27|"));
                        seaSwatch.IsChecked = true; Pump(); Pump();
                        bool applied = ShellTheme.AccentKey == "c27" && UiPrefs.Instance.AccentKey == "c27" && UiPrefs.Instance.AccentRecent.FirstOrDefault()?.StartsWith("c27|") == true;
                        UiShot((FrameworkElement)pw.Content, "v100_profile_accent_" + tag);
                        pw.ShowPage("about"); Pump();
                        Check($"1.0 profile ({tag}): choosing a colour applies it and keeps it with the recent colours; About shows the version", applied
                              && Texts(pw).Any(t => t.StartsWith("PromoSys v")), ShellTheme.AccentKey);
                        ShellTheme.SetAccent("ocean", Accent.Palette[0].Hex);
                        UiPrefs.Instance.AccentKey = Accent.DefaultKey; UiPrefs.Instance.AccentHex = ""; UiPrefs.Instance.AccentRecent.Clear();
                    }
                    finally { pw.Close(); }
                }
            }
            finally { mvm.Stop(); main.Close(); }
        }
        ShellTheme.SetAccent(Accent.DefaultKey, ""); ShellTheme.Apply(false); AppSession.SignOut();
    }

    private static string HomeClockFormat(DateTime t) { var (a, b) = Views.HomeClock.Format(t); return a + " " + b; }

    // ------------------------------------------------------------------ update prompt, New Year
    private static void V100Prompts()
    {
        AppSession.SignedIn(new Profile { Id = "v100-adm", DisplayName = "Neilee Perera", Department = "admin", IsAdmin = true, Active = true });
        UiPrefs.Instance.UpdateLaterUntil = null; UiPrefs.Instance.UpdateLaterVersion = "";
        foreach (var dark in new[] { false, true })
        {
            ShellTheme.Apply(dark); Pump();
            var tag = dark ? "night" : "day";
            var main = new Views.MainWindow { Left = -4000, Top = -4000, Width = 1366, Height = 768, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            main.Show(); Pump(); Pump();
            var mvm = (MainViewModel)main.DataContext;
            try
            {
                UpdateNotice.SetForTest("1.0.1"); Pump();
                var menu = main.BuildProfileMenu();
                Check($"1.0 update ({tag}): 'Update to 1.0.1' highlighted in the profile menu, a dot on the picture", menu.Items.OfType<MenuItem>().Any(m => (m.Tag as string) == "update-ready") && mvm.UpdateReady, "");
                var task = main.PromptUpdateAsync(); Pump(); Pump(); Pump();
                var panel = Views.UpdatePanel.Current;
                var layer = panel?.Layer as Grid;
                var t = layer != null ? Texts(layer) : new List<string>();
                Check($"1.0 update ({tag}): a prompt in the middle over a blurred picture of the app, Update / Later", layer != null && t.Contains("PromoSys 1.0.1 is ready")
                      && t.Contains("Update now") && t.Contains("Later") && layer.Children.OfType<Image>().Any(), string.Join(" | ", t));
                if (layer != null)
                {
                    var bad = ContrastIssues(layer);
                    Check($"1.0 update prompt readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                    UiShot((FrameworkElement)main.Content, "v100_update_prompt_" + tag);
                    // 1.0.2 after the download the same card offers Install now (no second window)
                    int windowsBefore = Application.Current.Windows.Count;
                    panel!.Ready(UpdateNotice.Latest!.Manifest!); Pump();
                    var t2 = Texts(layer);
                    Check($"1.0.2 update ({tag}): what's new, the download bar and Install now in the same card, in the app's colours, no other window",
                          panel.State == "ready" && t2.Contains("Install now") && t2.Any(x => x.Contains("downloaded and checked")) && Views.UpdatePanel.Current == panel
                          && Application.Current.Windows.Count == windowsBefore && ContrastIssues(layer).Count == 0, string.Join(" | ", t2.Take(12)));
                    UiShot((FrameworkElement)main.Content, "v102_update_ready_" + tag);
                    FindAll<Button>(layer).First(b => b.Content as string == "Later").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
                for (int i = 0; i < 20 && !task.IsCompleted; i++) { Pump(); System.Threading.Thread.Sleep(20); }
                var now = DateTime.Now;
                bool a1 = task.IsCompleted, a2 = !UpdateNotice.ShouldPrompt(now), a3 = !UpdateNotice.ShouldPrompt(now.AddHours(5)), a4 = UpdateNotice.ShouldPrompt(now.AddHours(6)), a5 = Views.UpdatePanel.Current == null;
                Check($"1.0 update ({tag}): Later asks again after five and a half hours", a1 && a2 && a3 && a4 && a5,
                      $"done={a1} now={a2} 5h={a3} 6h={a4} closed={a5} until={UiPrefs.Instance.UpdateLaterUntil:t} v={UiPrefs.Instance.UpdateLaterVersion} skipped={SettingsService.Instance.SkippedVersion}");
                UiPrefs.Instance.UpdateLaterUntil = null;
                UpdateNotice.SetForTest(null);

                Check("1.0 New Year: once per person, the first start in the first week of January 2027", Views.MainWindow.NewYearDue(new DateTime(2027, 1, 1, 8, 0, 0), 0)
                      && !Views.MainWindow.NewYearDue(new DateTime(2027, 1, 1, 8, 0, 0), 2027) && !Views.MainWindow.NewYearDue(new DateTime(2026, 12, 31, 23, 0, 0), 0)
                      && !Views.MainWindow.NewYearDue(new DateTime(2027, 1, 8), 0) && Views.MainWindow.NewYearDue(new DateTime(2028, 1, 2), 2027), "");
                UiPrefs.Instance.NewYearShownBy.Remove("v100-adm");
                var ny = main.NewYearAsync(new DateTime(2027, 1, 1, 8, 30, 0)); Pump(); Pump(); Pump();
                var nyLayer = CenterPrompt.Current;
                var nt = nyLayer != null ? Texts(nyLayer) : new List<string>();
                Check($"1.0 New Year ({tag}): 'Happy New Year 2027, Neilee!' with a short New Year line", nt.Contains("Happy New Year 2027, Neilee!")
                      && nt.Any(x => DailyQuote.NewYearLines.Any(l => x.Contains(l))) && UiPrefs.Instance.NewYearShownBy.TryGetValue("v100-adm", out var y) && y == 2027, string.Join(" | ", nt));
                if (nyLayer != null)
                {
                    UiShot((FrameworkElement)main.Content, "v100_new_year_" + tag);
                    FindAll<Button>(nyLayer).First().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
                for (int i = 0; i < 20 && !ny.IsCompleted; i++) { Pump(); System.Threading.Thread.Sleep(20); }
                UiPrefs.Instance.NewYearShownBy.Remove("v100-adm");
            }
            finally { mvm.Stop(); main.Close(); }
        }
        ShellTheme.Apply(false); AppSession.SignOut();
    }

    // ------------------------------------------------------------------ daily lines per person
    private static void V100Quotes()
    {
        var t = new DateTime(2026, 12, 25, 9, 0, 0);
        var ids = new[] { "99484403-228e-43de-9311-d1ce6cc74837", "8946a699-8ccb-42be-92ff-8dc6b9779881", "89a3b9d0-de33-4354-bf20-46770c7ad86e", "a1", "b2", "c3" };
        var sameTime = ids.Select(id => DailyQuote.ForUser(id, t)).ToList();
        // four parts of the day, one after another (morning 9:00, afternoon 14:00, evening 18:00, night 22:00)
        var week = Enumerable.Range(0, DailyQuote.Lines.Length).Select(i => DailyQuote.ForUser(ids[0], t.Date.AddDays(i / 4).AddHours(new[] { 9, 14, 18, 22 }[i % 4]))).ToList();
        Check("1.0 daily lines: different people see different lines at the same time", sameTime.Distinct().Count() >= ids.Length - 1, string.Join(" | ", sameTime));
        Check($"1.0 daily lines: {DailyQuote.Lines.Length} lines, each person sees every one before any comes back", DailyQuote.Lines.Length >= 100
              && week.Distinct().Count() == DailyQuote.Lines.Length && DailyQuote.ForUser(ids[0], t) == DailyQuote.ForUser(ids[0], t.AddHours(2)), $"{week.Distinct().Count()}");
        Check("1.0 New Year lines: short", DailyQuote.NewYearLines.Length >= 6 && DailyQuote.NewYearLines.All(l => l.Length <= 70), "");
    }
}
