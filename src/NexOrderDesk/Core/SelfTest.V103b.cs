using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// 1.0.3 (second part): search across sections, daily lines from a pasted list, the Marketing check, copy from sheets,
    /// the locked "Ask for edit" card, order types saved only with Save, the week calendar, display size, approvals and the fixes.
    /// Everything here is offline with made-up orders.
    /// </summary>
    private static void PromoV103b()
    {
        void Part(string name, Action a)
        {
            try { a(); }
            catch (Exception ex) { Fail($"1.0.3 {name}: {ex.GetType().Name}: {ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault()}"); }
        }
        try
        {
            Part("search", V103Search);
            Part("daily lines", V103DailyLines);
            Part("marketing check", V103Guide);
            Part("copy", V103Copy);
            Part("ask for edit", V103AskEdit);
            Part("order types", V103OrderTypes);
            Part("calendar", V103Calendar);
            Part("display size", V103DisplaySize);
            Part("approvals", V103Approvals);
        }
        finally { ShellTheme.Apply(false); AppSession.SignOut(); }
    }

    // ------------------------------------------------------------------ Order progress: a search finds ongoing and completed orders
    private static void V103Search()
    {
        AppSession.SignedIn(new Profile { Id = "v103s-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        var host = new ProgressHost();
        var now = DateTimeOffset.Now;
        var stages = new List<string> { "design", "printing" };
        var rows = new List<OrderRow>
        {
            new() { Id = "s1", OrderNumber = "7101", OrderName = "Lions club", Customer = "Kasun", Coordinator = "Risenta", Status = "approved", ProductionStatus = "in_production", WorkflowStages = stages, CurrentStage = "design", ApprovedAt = now, UpdatedAt = now },
            new() { Id = "s2", OrderNumber = "7102", OrderName = "Lions club caps", Customer = "Kasun", Status = "approved", ProductionStatus = "completed", WorkflowStages = stages, CurrentStage = "printing", ApprovedAt = now.AddDays(-9), UpdatedAt = now.AddDays(-2) },
            new() { Id = "s3", OrderNumber = "7103", OrderName = "School", Customer = "Nimal", Status = "approved", ProductionStatus = "in_production", WorkflowStages = stages, CurrentStage = "printing", ApprovedAt = now, UpdatedAt = now },
            new() { Id = "s4", OrderNumber = "7104", OrderName = "Waiting", Customer = "Ruwan", Status = "approved", ProductionStatus = "in_production", WorkflowStages = stages, CurrentStage = "design", ApprovedAt = now, UpdatedAt = now, ApprovalState = "pending" },
        };
        host.Progress.Update(rows);
        host.Progress.CompletedView = false;
        host.Progress.SearchText = "lions"; Pump();
        var found = host.Progress.Items.Select(i => i.Row.OrderNumber).ToList();
        bool both = found.SequenceEqual(new[] { "7101", "7102" });
        host.Progress.CompletedView = true; Pump();
        bool fromCompleted = host.Progress.Items.Select(i => i.Row.OrderNumber).OrderBy(x => x).SequenceEqual(new[] { "7101", "7102" });
        host.Progress.SearchText = "risenta"; Pump();
        bool coord = host.Progress.Items.Count == 1 && host.Progress.Items[0].Row.OrderNumber == "7101";
        host.Progress.SearchText = ""; host.Progress.CompletedView = false; Pump();
        Check("1.0.3 Order progress search: finds ongoing and completed orders in any view (ongoing first), also by coordinator",
              both && fromCompleted && coord, string.Join(",", found));

        // an order waiting for approval is not in production: not shown to a production section, shown to the Admin
        bool adminSees = host.Progress.Items.Any(i => i.Row.OrderNumber == "7104");
        AppSession.SignedIn(new Profile { Id = "v103s-pr", DisplayName = "Janith", Department = "printing", CanViewProgress = true, StagePermissions = new() { "printing", "design" }, Active = true });
        var host2 = new ProgressHost();
        host2.Progress.Update(rows); Pump();
        bool printerHidden = !host2.Progress.Items.Any(i => i.Row.OrderNumber == "7104") && host2.Progress.Items.Any(i => i.Row.OrderNumber == "7103");
        Check("1.0.3 approval mode: an order waiting for approval stays out of the production sections' list", adminSees && printerHidden, $"{adminSees} {printerHidden}");

        // Payments: the section of an order found from another section
        var pay = new PayOrderRow { Section = "completed" };
        Check("1.0.3 Payments search: an order found in another section says which one", pay.SectionText == "FULLY PAID", pay.SectionText);
    }

    // ------------------------------------------------------------------ daily lines: one per line, or a pasted list of quotes
    private static void V103DailyLines()
    {
        var a = Views.DailyLinesWindow.SplitLines("[\"Have a nice day\" \"love to see you with that dress\" \"have a lovely dat\"]");
        var b = Views.DailyLinesWindow.SplitLines("Keep going\r\nYou did great yesterday\n\n- Lunch on Friday");
        var c = Views.DailyLinesWindow.SplitLines("He said \"hello\" to me");
        var d = Views.DailyLinesWindow.SplitLines("“Smile today”, “Good luck”");
        Check("1.0.3 daily lines: a list of quotes becomes one line each, every Enter a new line, bullets removed, a single quote stays in its line",
              a.SequenceEqual(new[] { "Have a nice day", "love to see you with that dress", "have a lovely dat" })
              && b.SequenceEqual(new[] { "Keep going", "You did great yesterday", "Lunch on Friday" })
              && c.Count == 1 && c[0] == "He said \"hello\" to me" && d.SequenceEqual(new[] { "Smile today", "Good luck" }),
              string.Join(" | ", a) + " // " + string.Join(" | ", b) + " // " + string.Join(" | ", d));
    }

    // ------------------------------------------------------------------ the Marketing check (first week)
    private static void V103Guide()
    {
        var keep = new Dictionary<string, DateTime>(UiPrefs.Instance.GuideStart);
        try
        {
            UiPrefs.Instance.GuideStart.Remove("v103-m");
            var today = new DateTime(2027, 1, 4);
            bool first = MarketingGuide.Active("v103-m", today) && UiPrefs.Instance.GuideStart["v103-m"] == today;
            bool day7 = MarketingGuide.Active("v103-m", today.AddDays(6)) && !MarketingGuide.Active("v103-m", today.AddDays(7));
            Check("1.0.3 Marketing check: shown for the first 7 days from the first Submit, then not any more", first && day7, "");

            AppSession.SignedIn(new Profile { Id = "v103-m", DisplayName = "Risenta", Department = "marketing", Active = true });
            var o = new OrderViewModel(SettingsService.Instance.OrderTypes[0], SettingsService.Instance, 0)
            { Customer = "Kasun", CustomerNumber = "", OrderName = "Lions club", DeliveryDate = DateTime.Today.AddDays(1) };
            var checks = MarketingGuide.Checks(o, DateTime.Today);
            Check("1.0.3 Marketing check: the delivery date first (tomorrow is flagged), then customer, name, sizes, price, artwork",
                  checks.Count == 6 && checks[0].Question.Contains("delivery date") && checks[0].Warn && checks[0].Value.Contains("tomorrow")
                  && checks[1].Warn && !checks[2].Warn && checks[3].Warn, string.Join(" | ", checks.Select(x => x.Question + "=" + x.Value)));
            o.Detach();
        }
        finally { UiPrefs.Instance.GuideStart.Clear(); foreach (var kv in keep) UiPrefs.Instance.GuideStart[kv.Key] = kv.Value; UiPrefs.Instance.Save(); }
    }

    // ------------------------------------------------------------------ copy from sheets; a text piece (Run) no longer breaks right-click
    private static void V103Copy()
    {
        var tb = new TextBlock();
        var run = new Run("Kamal");
        tb.Inlines.Add(run);
        var border = new Border { Child = tb };
        var host = new ListBox(); host.Items.Add(new ListBoxItem { Content = border });
        bool safe = CopyGuard.Parent(run) == tb && CopyGuard.VisualOf(run) == tb;
        var bmp = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8);
        var pic = new Border { Background = new ImageBrush(bmp) };
        var inner = new Grid(); pic.Child = inner;
        bool picture = CopyGuard.PictureAt(inner) == bmp && CopyGuard.PictureAt(tb) == null;
        Check("1.0.3 fix: right-click on a text piece (Run) walks up safely (was 'Run is not a Visual'); pictures are found for Copy / Save",
              safe && picture, $"{safe} {picture}");

        AppSession.SignedIn(new Profile { Id = "v103-c", DisplayName = "Dinithi", Department = "marketing", CanCopySheets = true, Active = true });
        var o = new OrderViewModel(SettingsService.Instance.OrderTypes[0], SettingsService.Instance, 0) { Customer = "Kasun", OrderName = "Copy test" };
        o.SetEditable(false);
        bool can = o.CopyAllowed && o.SheetInteractive && !o.IsEditable;
        AppSession.SignedIn(new Profile { Id = "v103-n", DisplayName = "Janith", Department = "printing", Active = true });
        bool cannot = !o.CopyAllowed && !o.SheetInteractive;
        var view = new Views.Sections.OrderSheetView { DataContext = o };
        AppSession.SignedIn(new Profile { Id = "v103-c", DisplayName = "Dinithi", Department = "marketing", CanCopySheets = true, Active = true });
        var w = TestWindow(view, 1200, 800);
        try
        {
            Pump();
            bool active = CopyGuard.Active(view);
            var box = FindAll<TextBox>(view).FirstOrDefault(t => IsShown(t) && t.IsEnabled);
            bool typingBlocked = true;
            if (box != null)
            {
                var args = new System.Windows.Input.TextCompositionEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    new System.Windows.Input.TextComposition(System.Windows.Input.InputManager.Current, box, "x")) { RoutedEvent = UIElement.PreviewTextInputEvent };
                box.RaiseEvent(args);
                typingBlocked = args.Handled;
            }
            Check("1.0.3 Copy from sheets (Admin > Users): a looked-at sheet can be selected and copied, but nothing can be typed; others cannot",
                  can && cannot && active && typingBlocked, $"{can} {cannot} {active} {typingBlocked}");
        }
        finally { w.Close(); o.Detach(); }
    }

    // ------------------------------------------------------------------ "Ask for edit": the locked card in the middle
    private static void V103AskEdit()
    {
        var w = TestWindow(new Grid { Children = { new Button { Content = "behind" } } }, 900, 600);
        try
        {
            Pump();
            var task = CenterPrompt.ShowLockedAsync(w, "\uE8BD", "Risenta wants to edit this order", "Order #7101 Lions club", null, 5,
                new CenterPrompt.Choice("Not now", "no"), new CenterPrompt.Choice("OK, close it", "ok", Main: true));
            Pump(); Pump();
            var layer = CenterPrompt.Current;
            var buttons = layer == null ? new List<Button>() : FindAll<Button>(layer).ToList();
            bool locked = layer != null && CenterPrompt.LockLeft == 5 && buttons.Count == 2 && buttons.All(b => !b.IsEnabled)
                          && buttons.Any(b => (b.Content as string ?? "").Contains("(5)"));
            layer?.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, System.Windows.Input.Key.Escape)
            { RoutedEvent = UIElement.PreviewKeyDownEvent });
            Pump();
            bool stays = !task.IsCompleted && CenterPrompt.Current != null;
            UiShot(layer ?? (FrameworkElement)w.Content, "v103_ask_for_edit_locked");
            var until = DateTime.Now.AddSeconds(7);
            while (CenterPrompt.LockLeft > 0 && DateTime.Now < until) { Pump(); Thread.Sleep(100); }
            bool open = CenterPrompt.LockLeft == 0 && buttons.All(b => b.IsEnabled);
            buttons.FirstOrDefault(b => (b.Content as string ?? "").StartsWith("OK"))?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Pump(); Pump();
            Check("1.0.3 Ask for edit: the Order Clerk's card stays 5 seconds (buttons count down, Esc does nothing), then OK closes it",
                  locked && stays && open && task.IsCompleted && task.Result == "ok", $"{locked} {stays} {open} {task.Status}");
        }
        finally { w.Close(); }

        var r = new OrderRow { OpenedBy = "clerk", OpenedByName = "Senuri", OpenedAt = DateTimeOffset.UtcNow.AddMinutes(-1) };
        var old = new OrderRow { OpenedBy = "clerk", OpenedAt = DateTimeOffset.UtcNow.AddMinutes(-5) };
        Check("1.0.3 Ask for edit: an order counts as open by the Order Clerk for 3 minutes after the last sign of life", r.IsOpenElsewhere && !old.IsOpenElsewhere, "");
    }

    // ------------------------------------------------------------------ Order types & theme colours: nothing changes until Save
    private static void V103OrderTypes()
    {
        var live = SettingsService.Instance.OrderTypes;
        if (live.Count == 0) { Check("1.0.3 order types: Save", false, "no order types"); return; }
        var original = live[0].Name;
        var w = new Views.OrderTypesWindow { Left = -4000, Top = -4000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        try
        {
            w.Show(); Pump();
            var copy = w.WorkTypes[0];
            copy.Name = original + " (test)";
            bool separate = !ReferenceEquals(copy, live[0]) && live[0].Name == original;
            w.DiscardAndClose(); Pump();
            bool discarded = live[0].Name == original;
            var w2 = new Views.OrderTypesWindow { Left = -4000, Top = -4000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            w2.Show(); Pump();
            w2.WorkTypes[0].Name = original + " (test)";
            w2.OnSave(null, null);
            bool saved = live[0].Name == original + " (test)" && !w2.IsDirty;
            w2.DiscardAndClose();
            Check("1.0.3 Order types & theme colours: changes stay in the window until Save (closing without Save changes nothing)",
                  separate && discarded && saved, $"{separate} {discarded} {saved}");
        }
        finally { live[0].Name = original; SettingsService.Instance.Save(); if (w.IsLoaded) w.Close(); }
    }

    // ------------------------------------------------------------------ Home: the week strip first, the month on demand
    private static void V103Calendar()
    {
        AppSession.SignedIn(new Profile { Id = "v103-cal", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark); Pump();
            var tag = dark ? "night" : "day";
            var vm = new CalendarViewModel { Plan = () => null };
            var mc = new Views.MonthCalendar { DataContext = vm, Compact = true, WeekMode = true, Width = 420 };
            var w = TestWindow(new Border { Child = mc, Padding = new Thickness(16) }, 460, 560);
            try
            {
                Pump(); Pump();
                var strip = (ItemsControl)mc.FindName("WeekStrip"); var grid = (ItemsControl)mc.FindName("DaysGrid");
                bool weekFirst = IsShown(strip) && !IsShown(grid) && vm.Week.Count == 7 && vm.Week.Count(d => d.IsSelected) == 1 && vm.Week[0].Date.DayOfWeek == DayOfWeek.Monday
                                 && Texts(mc).Contains(vm.SelectedBig) && Texts(mc).Contains(vm.SelectedMonthCaps);
                UiShot(w.Content as FrameworkElement ?? mc, "v103_calendar_week_" + tag);
                var pick = DateTime.Today.AddDays(DateTime.Today.DayOfWeek == DayOfWeek.Sunday ? -1 : 1);
                vm.Select(pick); Pump();
                mc.SetExpanded(true); Pump(); Pump();
                bool month = !IsShown(strip) && IsShown(grid) && vm.Days.Count(d => d.IsSelected) == 1 && vm.Days.First(d => d.IsSelected).Date == pick;
                UiShot(w.Content as FrameworkElement ?? mc, "v103_calendar_month_" + tag);
                vm.NextWeekCommand.Execute(null);
                mc.SetExpanded(false); Pump();
                bool synced = vm.SelectedDate == pick.AddDays(7) && vm.Week.Any(d => d.IsSelected && d.Date == pick.AddDays(7)) && IsShown(strip);
                var bad = ContrastIssues(mc);
                Check($"1.0.3 Home calendar ({tag}): the week strip first, expands to the month and back, the chosen day the same in both",
                      weekFirst && month && synced, $"{weekFirst} {month} {synced}");
                Check($"1.0.3 Home calendar readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
            }
            finally { w.Close(); }
            var clock = new Views.HomeClock { Small = true, VerticalAlignment = VerticalAlignment.Top };
            var cw = TestWindow(new Border { Child = clock, Width = 360 }, 400, 200);
            try
            {
                Pump();
                Check($"1.0.3 Home clock ({tag}): small, no day bar or date line", clock.ActualHeight < 140 && !FindAll<TextBlock>(clock).Any(t => IsShown(t) && t.Text.Contains(", 20")), $"{clock.ActualHeight:0}");
            }
            finally { cw.Close(); }
        }
    }

    // ------------------------------------------------------------------ display size per person
    private static void V103DisplaySize()
    {
        AppSession.SignedIn(new Profile { Id = "v103-z", DisplayName = "Dinithi", Department = "marketing", Active = true });
        var keep = new Dictionary<string, double>(UiPrefs.Instance.DisplaySize);
        var w = TestWindow(new Border { Child = new TextBlock { Text = "Size" } }, 500, 400);
        try
        {
            Pump();
            DisplaySize.Set(0.9); Pump();
            var root = (FrameworkElement)w.Content;
            bool small = root.LayoutTransform is ScaleTransform { ScaleX: 0.9 } && DisplaySize.Current == 0.9;
            AppSession.SignedIn(new Profile { Id = "v103-z2", DisplayName = "Senuri", Department = "order_clerk", Active = true });
            bool other = DisplaySize.Current == 1.0;
            AppSession.SignedIn(new Profile { Id = "v103-z", DisplayName = "Dinithi", Department = "marketing", Active = true });
            DisplaySize.Set(1.0); Pump();
            bool back = root.LayoutTransform is not ScaleTransform { ScaleX: 0.9 };
            Check("1.0.3 display size: per person (another person keeps 100%), applied to open windows at once, back to normal",
                  small && other && back && DisplaySize.Clamp(0.83) == 0.8 && DisplaySize.Clamp(2) == 1.25, $"{small} {other} {back}");
        }
        finally { w.Close(); UiPrefs.Instance.DisplaySize.Clear(); foreach (var kv in keep) UiPrefs.Instance.DisplaySize[kv.Key] = kv.Value; UiPrefs.Instance.Save(); }
    }

    // ------------------------------------------------------------------ approvals and the new permissions
    private static void V103Approvals()
    {
        var approver = new Profile { Id = "v103-a", DisplayName = "Owner", Department = "owner", CanApproveOrders = true, Active = true };
        var vice = new Profile { Id = "v103-v", DisplayName = "Iresha", Department = "finance", IsViceAdmin = true, Active = true };
        var plain = new Profile { Id = "v103-p", DisplayName = "Janith", Department = "printing", Active = true };
        Check("1.0.3 permissions: Vice-Admin deletes orders and adds users (not the Admin settings); others do not",
              vice.CanDeleteOrders && vice.CanAddUsers && vice.CanManageUsers && !vice.IsAdmin && !plain.CanDeleteOrders && !plain.CanAddUsers, "");

        AppSession.SignedIn(approver);
        var item = new ApprovalItem(new OrderRow { Id = "x1", OrderNumber = "7110", OrderName = "Lions club", OrderTypeName = "T-Shirt", Customer = "Kasun",
                                                   ApprovedByName = "Senuri", CreatedByName = "Risenta", DeliveryDateText = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd") });
        Check("1.0.3 Approvals: each order with its number, customer, delivery and who sent it",
              item.NumberText == "#7110" && item.ByText.Contains("Senuri") && item.ByText.Contains("Risenta") && item.DeliverySoon, item.ByText);

        var o = new OrderViewModel(SettingsService.Instance.OrderTypes[0], SettingsService.Instance, 0);
        o.SetEditable(false);
        o.ApprovalState = "pending";
        bool waits = !o.ShowPrintPdf && !o.PrintCommand.CanExecute(null) && o.WaitsForApproval;
        o.ApprovalState = "approved";
        bool free = !o.WaitsForApproval;
        o.Detach();
        Check("1.0.3 approval mode: Print / PDF stay hidden for the Order Clerk until the order is approved", waits && free, $"{waits} {free}");
    }
}
