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
    /// v0.7.4: the quotation editor in thin rows with icon-only actions and Quotation History, designed date boxes (no "15" picture),
    /// the approver's tabs not cut, many order types in a compact scrolling menu, the upgraded bell (filters, unread, remind later,
    /// pause, settings), the command palette, the profile menu and the keyboard shortcuts page.
    /// </summary>
    private static void PromoV074(SettingsService s)
    {
        try
        {
            V074Quotation();
            V074Dates();
            V074Sheets(s);
            V074Notices();
            V074Palette();
        }
        catch (Exception ex) { Fail("v0.7.4: " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault()); }
        finally
        {
            ShellTheme.Apply(false); AppSession.SignOut(); MainViewModel.TestApprovalTabs = false; PrintApproval.SetForTest(false);
            UiPrefs.Instance.NotifyPausedUntil = null; UiPrefs.Instance.NotifyMuted.Clear();
        }
    }

    private static string Name(DependencyObject d) => System.Windows.Automation.AutomationProperties.GetName(d);

    private static void V074Quotation()
    {
        AppSession.SignedIn(new Profile { Id = "v074-admin", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        var q = new QuotationsViewModel();
        for (int i = 0; i < 8; i++)
            q.List.Add(new QuotationRow { Id = "v074-" + i, QuoteNo = "QT-2600" + i, Customer = "Customer " + i, QuoteDateText = DateTime.Today.AddDays(-i).ToString("yyyy-MM-dd") });
        q.Customer = "Bairaha Garments"; q.Phone = "0712223334";
        q.AddLineCommand.Execute(null);
        var l = q.Lines.Last();
        l.Description = "Short Sleeve T-shirt"; l.QtyText = "25"; l.UnitText = "1350"; l.SpecsText = "Material - Wet look 160GSM\nWith Full Sublimation";
        q.DuplicateLineCommand.Execute(l);
        Check("v0.7.4 quotation: folded rows say what is inside (customer, items with the total)",
              q.CustomerSummary.Contains("Bairaha") && q.ItemsSummary.Contains("item") && q.ItemsSummary.Contains("Rs"), q.CustomerSummary + " | " + q.ItemsSummary);
        Check("v0.7.4 quotation history: five latest, View all shows every quotation", q.HistoryItems.Count() == 5 && Run(() => q.HistoryAllCommand.Execute(null))
              && q.HistoryItems.Count() == 8 && Run(() => q.HistoryAllCommand.Execute(null)) && q.HistoryItems.Count() == 5, q.HistoryItems.Count().ToString());

        foreach (var (w, h, name) in new[] { (1366.0, 768.0, "1366x768"), (1280.0, 1024.0, "1280x1024"), (1024.0, 768.0, "1024x768"), (1920.0, 1080.0, "1920x1080") })
            foreach (var dark in name is "1280x1024" or "1920x1080" ? new[] { false, true } : new[] { false })
            {
                ShellTheme.Apply(dark);
                var view = new Views.QuotationsView { DataContext = q };
                view.SetResourceReference(Control.BackgroundProperty, "ShellBg");
                var win = Host(view, w - 230, h - 70);
                try
                {
                    Pump(); Pump();
                    var tag = name + (dark ? " night" : "");
                    var texts = Texts(view);
                    var buttons = FindAll<Button>(view).Where(b => IsShown(b)).ToList();
                    Button? B(string n) => buttons.FirstOrDefault(b => Name(b) == n);
                    bool iconsOnly = new[] { "Clear", "Duplicate", "More" }.All(n => B(n) is { } b && (b.Content as string ?? "") == "" && b.ActualWidth <= 34 && b.ToolTip != null);
                    bool save = buttons.Any(b => b.Content as string == "Save quotation");
                    bool noPrint = new[] { "Print", "WhatsApp", "PDF" }.All(n => B(n) == null);
                    var row = (FrameworkElement)view.FindName("SettingsRow");
                    var date = (FrameworkElement)view.FindName("QuoteDateBox");
                    bool settingsRow = IsShown(row) && row.ActualHeight <= 76 && IsShown(date) && FindAll<CheckBox>(row).Count(c => IsShown(c)) == 2;
                    bool noSettingsBox = !texts.Contains("Quotation settings") && !texts.Contains("TITLE") && !texts.Contains("OPENING LINE");
                    var copies = FindAll<Button>(view).Where(b => Name(b) == "Copy item below").ToList();
                    bool copyVisible = copies.Count >= 2 && copies.All(b => IsShown(b) && b.ActualWidth > 10);
                    var editor = (FrameworkElement)view.FindName("EditorScroll");
                    // every item field fully inside the editor (nothing cut on square / 4:3 screens)
                    var fields = FindAll<TextBox>(editor).Where(t => IsShown(t) && t.ActualWidth > 0).ToList();
                    bool inside = fields.All(t => { var r = t.TransformToAncestor(editor).TransformBounds(new Rect(t.RenderSize)); return r.Right <= editor.ActualWidth + 0.5 && t.ActualWidth >= 30; });
                    Check($"v0.7.4 quotation at {tag}: thin settings row on top, folded rows, icon-only header, Save until saved, copy buttons, nothing cut",
                          texts.Contains("Customer") && texts.Contains("Items & pricing") && texts.Contains("Message & terms") && texts.Contains("Signature")
                          && noSettingsBox && iconsOnly && save && noPrint && settingsRow && copyVisible && inside && editor.ActualWidth >= 360
                          && buttons.Any(b => b.Content as string == "New") && FindAll<ToggleButton>(view).Any(t => Name(t) == "Quotation History" && IsShown(t)),
                          $"icons={iconsOnly} save={save} noPrint={noPrint} row={settingsRow}({row.ActualHeight:0}) noBox={noSettingsBox} copy={copyVisible} inside={inside} editor={editor.ActualWidth:0}");
                    var bad = ContrastIssues(view);
                    Check($"v0.7.4 quotation readable at {tag}", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                    UiShot(view, $"v074_quotation_{name}{(dark ? "_night" : "")}");
                    if (name == "1366x768")
                    {
                        q.IsHistoryOpen = true; Pump(); Pump();
                        var pop = (Popup)view.FindName("HistoryPopup");
                        if (pop.Child is FrameworkElement box)
                        {
                            var ht = Texts(box);
                            Check("v0.7.4 Quotation History: recent quotations with View all", ht.Contains("Recent quotations") && ht.Contains("View all") && ht.Contains("QT-26000"),
                                  string.Join(" | ", ht.Take(12)));
                            UiShot(box, "v074_quotation_history");
                            q.HistoryAll = true; Pump(); Pump();
                            Check("v0.7.4 Quotation History: View all shows the search box", IsShown((UIElement)view.FindName("SearchBox")), "");
                            UiShot(box, "v074_quotation_history_all");
                        }
                        else Fail("v0.7.4 Quotation History did not open");
                        q.IsHistoryOpen = false; Pump();
                    }
                }
                finally { win.Close(); }
            }
        ShellTheme.Apply(false);
        AppSession.SignOut();
    }

    private static void V074Dates()
    {
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark);
            var tag = dark ? "night" : "day";
            var dp = new DatePicker { SelectedDate = new DateTime(2026, 12, 20), Width = 150, Height = 30, Margin = new Thickness(10) };
            dp.SetResourceReference(FrameworkElement.StyleProperty, "ShellDate");
            var panel = new StackPanel { Width = 360, Height = 380 };
            panel.Children.Add(dp);
            var win = Host(panel, 380, 400);
            try
            {
                var btn = dp.Template?.FindName("PART_Button", dp) as Button;
                bool designed = btn != null && FindAll<TextBlock>(btn).Any(t => t.Text == "\uE787") && !FindAll<TextBlock>(btn).Any(t => t.Text.Contains("15"));
                Check($"v0.7.4 date box ({tag}): a designed calendar icon, not the Windows \"15\" picture", designed, "");
                dp.IsDropDownOpen = true; Pump(); Pump();
                var cal = (dp.Template?.FindName("PART_Popup", dp) as Popup)?.Child as Calendar;
                if (cal == null) { Fail($"v0.7.4 date box ({tag}): the calendar did not open"); continue; }
                cal.UpdateLayout(); Pump();
                var card = FindAll<Border>(cal).FirstOrDefault(b => b.CornerRadius.TopLeft >= 10);
                var want = ((SolidColorBrush)Application.Current.FindResource("ShellCard")).Color;
                bool themed = card?.Background is SolidColorBrush sb && sb.Color == want;
                var days = FindAll<CalendarDayButton>(cal).Count(b => IsShown(b));
                Check($"v0.7.4 date box ({tag}): the calendar follows day / night (no white box at night) and shows the month", themed && days >= 28, $"themed={themed} days={days}");
                var bad = ContrastIssues(cal);
                Check($"v0.7.4 date box calendar readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                UiShot(cal, "v074_calendar_" + tag);
                UiShot(dp, "v074_datebox_" + tag);
                dp.IsDropDownOpen = false; Pump();
            }
            finally { win.Close(); }
        }
        ShellTheme.Apply(false);
    }

    private static void V074Sheets(SettingsService s)
    {
        var added = new List<OrderTypeDef>();
        var vm = new MainViewModel();
        try
        {
            // many order types: two columns, a search box, a scroll
            var baseType = s.OrderTypes.First();
            for (int i = 0; s.OrderTypes.Count < 14; i++)
            {
                var t = new OrderTypeDef("v074-type-" + i, "Skirt Order Specification Sheet " + (i + 1), "SKIRT ORDER SPECIFICATION SHEET", baseType.AccentHex, baseType.Layout, baseType.IconKey);
                s.OrderTypes.Add(t); added.Add(t);
            }
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark);
                var tag = dark ? "night" : "day";
                MainViewModel.TestApprovalTabs = true;           // the side list and the approver's tabs without being online
                var view = new Views.SheetsView { DataContext = vm };
                var win = Host(view, 1280, 760);
                try
                {
                    view.OpenNewOrderMenu(); Pump(); Pump();
                    var (cols, search) = view.NewOrderMenuShape();
                    var pop = (Popup)view.FindName("NewOrderPopup");
                    var box = pop.Child as FrameworkElement;
                    double height = box?.ActualHeight ?? 0;
                    Check($"v0.7.4 many order types ({tag}): two columns, a search box, and the menu stays compact", cols == 2 && search && height > 0 && height <= 520,
                          $"cols={cols} search={search} h={height:0}");
                    var find = (TextBox)view.FindName("TypeSearch");
                    find.Text = "sheet 5"; Pump();
                    var shown = FindAll<Button>(box!).Count(b => IsShown(b) && Name(b).StartsWith("Skirt"));
                    Check($"v0.7.4 many order types ({tag}): typing finds the type", shown == 1, shown.ToString());
                    find.Text = ""; Pump();
                    if (box != null)
                    {
                        var bad = ContrastIssues(box);
                        Check($"v0.7.4 new-order menu readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                        UiShot(box, "v074_new_order_menu_" + tag);
                    }
                    ((ToggleButton)view.FindName("AddToggle")).IsChecked = false; Pump();

                    // the approver's tabs: "Waiting" with its count is not cut
                    vm.IsSideWaiting = true; Pump(); Pump();
                    var waiting = FindAll<RadioButton>(view).FirstOrDefault(r => Name(r) == "Waiting");
                    bool fits = waiting != null && IsShown(waiting) && FindAll<TextBlock>(waiting).All(t => t.ActualWidth + 0.5 >= t.DesiredSize.Width && t.DesiredSize.Width > 0);
                    var title = Texts(view).FirstOrDefault(t => t == "WAITING FOR APPROVAL");
                    Check($"v0.7.4 approver tabs ({tag}): 'Waiting' and its count fit; the list title says what it shows", fits && title != null, $"fits={fits} title={title}");
                    UiShot(view, "v074_sheets_approver_" + tag);
                    vm.IsSideOrders = true; MainViewModel.TestApprovalTabs = false; Pump();
                }
                finally { win.Close(); }
            }
        }
        finally
        {
            foreach (var t in added) s.OrderTypes.Remove(t);
            vm.Stop();
            ShellTheme.Apply(false);
        }
    }

    private static void V074Notices()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "PromoSys_v074_notices");
        Directory.CreateDirectory(tmp);
        NoticeStore.TestDir = tmp;
        AppSession.SignedIn(new Profile { Id = "v074-user", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        NoticeStore.Load("v074-user");
        foreach (var f in Directory.GetFiles(tmp)) File.Delete(f);
        UiPrefs.Instance.NotifyPausedUntil = null; UiPrefs.Instance.NotifyMuted.Clear();
        try
        {
            Check("v0.7.4 kinds of message", NoticeKinds.Of("Payment rejected") == NoticeKinds.Payments && NoticeKinds.Of("New task") == NoticeKinds.Tasks
                  && NoticeKinds.Of("Order approved") == NoticeKinds.Approvals && NoticeKinds.Of("New sublimation order") == NoticeKinds.Orders, "");
            var vm = new MainViewModel();
            vm.OrderToast(new OrderNotice("Order approved", "1290", "Club tees", "Customer A", "", StatusBrushes.Green, "id-2"), AppSection.Sheets, "Order 1290: approved by Finance");
            vm.OrderToast(new OrderNotice("New sublimation order", "1291", "Flags", "Customer B", "", StatusBrushes.Purple, "id-3"), AppSection.Progress, "Order 1291 (Flags) is ready to print");
            vm.OrderToast(new OrderNotice("Payment rejected", "1292", "Caps", "Customer C", "", StatusBrushes.Red, "id-4"), AppSection.Sheets, "Payment of order 1292 rejected - please check the slip");
            vm.NoticesOpen = true; vm.NoticesOpen = false;
            Check("v0.7.4 bell: opening clears the red count, the messages stay unread until opened or marked", vm.UnseenNotices == 0 && vm.UnreadNotices == 3, $"{vm.UnseenNotices}/{vm.UnreadNotices}");
            var chips = vm.NoticeChips.Select(c => c.Key).ToList();
            Check("v0.7.4 bell: filter chips All, Unread and the kinds there are", chips.Take(2).SequenceEqual(new[] { "all", "unread" }) && chips.Contains("payments") && chips.Contains("orders")
                  && !chips.Contains("tasks"), string.Join(",", chips));
            vm.NoticeFilter = "payments";
            Check("v0.7.4 bell: a chip shows only its kind", vm.NoticesView.Count == 1 && vm.NoticesView[0].Title == "Payment rejected" && vm.NoticesView[0].GroupHeader == "Today", vm.NoticesView.Count.ToString());
            vm.ToggleReadCommand.Execute(vm.NoticesView[0]);
            vm.NoticeFilter = "unread";
            Check("v0.7.4 bell: mark one read; Unread shows the rest", vm.NoticesView.Count == 2 && vm.UnreadNotices == 2, vm.NoticesView.Count.ToString());
            var first = vm.NoticesView[0];
            vm.RemindLaterCommand.Execute(first);
            bool quiet = first.IsSnoozed && first.Read && first.RemindText.Length > 0;
            vm.CheckReminders(DateTime.Now.AddHours(2));
            Check("v0.7.4 bell: remind me in 1 hour - quiet now, back unread at the top an hour later", quiet && !first.IsSnoozed && first.Unread && vm.Notices[0] == first, $"quiet={quiet}");
            vm.NoticeFilter = "all";
            int before = vm.Notices.Count;
            vm.RemoveNoticeCommand.Execute(vm.Notices.Last());
            Check("v0.7.4 bell: remove one message", vm.Notices.Count == before - 1, "");

            vm.PauseNoticesCommand.Execute("60");
            int kept = vm.Notices.Count;
            vm.Toast("Order approved", "Order 1293 approved", StatusBrushes.Green);
            Check("v0.7.4 pause pop-ups: nothing pops up, the bell still gets it", Notifier.Paused && !Notifier.MayPopUp("Order approved") && vm.Toasts.Count == 0
                  && vm.Notices.Count == kept + 1 && vm.PausedText.StartsWith("Pop-ups paused until"), $"{vm.Toasts.Count}/{vm.Notices.Count - kept} '{vm.PausedText}'");
            vm.PauseNoticesCommand.Execute("0");
            Notifier.SetMuted(NoticeKinds.Payments, true);
            Check("v0.7.4 a muted kind does not pop up; the others do", !Notifier.MayPopUp("Payment rejected") && Notifier.MayPopUp("Order approved") && !Notifier.Paused, "");
            Notifier.SetMuted(NoticeKinds.Payments, false);
            var t = new ToastItem("Order approved", "x", StatusBrushes.Green) { Hovered = true };
            vm.ShowToastOnly(t);
            var until = DateTime.Now.AddMilliseconds(400);
            while (DateTime.Now < until) { Pump(); System.Threading.Thread.Sleep(30); }
            Check("v0.7.4 in-app message waits while the mouse is on it", vm.Toasts.Contains(t) && t.Left > 0.98, t.Left.ToString("0.00"));
            vm.Stop();

            // the panel, day and night: chips, unread, rows; and the settings page
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                var main = new Views.MainWindow { Left = -4000, Top = -4000, Width = 1280, Height = 800, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                main.Show(); Pump();
                var mvm = (MainViewModel)main.DataContext;
                try
                {
                    mvm.ClearNoticesCommand.Execute(null);
                    mvm.OrderToast(new OrderNotice("Order approved", "1290", "Club tees", "Customer A", "", StatusBrushes.Green, "id-2"), AppSection.Sheets, "Order 1290: approved by Finance");
                    mvm.OrderToast(new OrderNotice("New sublimation order", "1291", "Flags", "Customer B", "", StatusBrushes.Purple, "id-3"), AppSection.Progress, "Order 1291 (Flags) is ready to print");
                    mvm.OrderToast(new OrderNotice("Payment rejected", "1292", "Caps", "Customer C", "", StatusBrushes.Red, "id-4"), AppSection.Sheets, "Payment of order 1292 rejected - please check the slip");
                    mvm.Toast("New task", "Neilee: check the jacket sizes", StatusBrushes.Purple);
                    Pump(); Pump();
                    // the in-app messages show the time left (a thin bar)
                    var toasts = FindAll<ItemsControl>(main).FirstOrDefault(i => i.ItemsSource == mvm.Toasts);
                    if (toasts != null && mvm.Toasts.Count > 0) UiShot(toasts, "v074_toasts_" + tag);
                    mvm.PauseNoticesCommand.Execute("60");
                    mvm.NoticesOpen = true; Pump(); Pump();
                    var pop = (Popup)main.FindName("NoticesPopup");
                    var box = pop.Child as FrameworkElement;
                    var nt = box == null ? new List<string>() : Texts(box);
                    Check($"v0.7.4 bell ({tag}): header, unread count, chips, paused banner, rows, footer",
                          box != null && new[] { "Notifications", "4 unread", "All  4", "Unread  4", "Payments  1", "Tasks  1", "Today", "Payment rejected", "Pause pop-ups", "Resume" }.All(nt.Contains)
                          && nt.Any(x => x.StartsWith("Pop-ups paused until")), string.Join(" | ", nt.Take(24)));
                    if (box != null)
                    {
                        var bad = ContrastIssues(box);
                        Check($"v0.7.4 bell readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                        UiShot(box, "v074_bell_" + tag);
                        mvm.NoticeSettingsOpen = true; Pump(); Pump();
                        var st = Texts(box);
                        Check($"v0.7.4 bell settings ({tag}): pop-ups, sound, seconds and the kinds that pop up",
                              new[] { "Notification settings", "Pop-up messages", "Sound", "Stays for", "POP UP FOR", "Orders", "Approvals", "Payments", "Tasks" }.All(st.Contains), string.Join(" | ", st.Take(20)));
                        var bad2 = ContrastIssues(box);
                        Check($"v0.7.4 bell settings readable ({tag})", bad2.Count == 0, string.Join(" | ", bad2.Take(6)));
                        UiShot(box, "v074_bell_settings_" + tag);
                        mvm.NoticeSettingsOpen = false;
                    }
                    mvm.PauseNoticesCommand.Execute("0");
                    mvm.NoticesOpen = false; Pump();
                }
                finally { mvm.Stop(); main.Close(); }
            }
        }
        finally
        {
            NoticeStore.TestDir = null;
            UiPrefs.Instance.NotifyPausedUntil = null; UiPrefs.Instance.NotifyMuted.Clear();
            AppSession.SignOut();
            ShellTheme.Apply(false);
        }
    }

    private static void V074Palette()
    {
        AppSession.SignedIn(new Profile { Id = "v074-admin", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark); Pump();
            var tag = dark ? "night" : "day";
            var main = new Views.MainWindow { Left = -4000, Top = -4000, Width = 1280, Height = 800, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            main.Show(); Pump();
            var mvm = (MainViewModel)main.DataContext;
            try
            {
                var cmds = main.Commands();
                var names = cmds.Select(c => c.Name).ToList();
                var secs = main.VisibleSections();
                Check($"v0.7.4 command palette ({tag}): sections with Ctrl+1…, new things, notifications, look, help",
                      names.Contains("Go to Quotations") && cmds.First().Keys == "Ctrl+1" && names.Contains("New quotation") && names.Contains("Keyboard shortcuts")
                      && names.Contains("Pause pop-ups for 1 hour") && names.Any(n => n is "Day mode" or "Night mode") && secs.Count >= 5,
                      string.Join(", ", names.Take(14)));
                var pal = Views.CommandPaletteWindow.Open(main, cmds, _ => { });
                try
                {
                    pal.Left = -4000; Pump(); Pump();
                    var all = pal.Shown.Count;
                    pal.Type(dark ? "day" : "night"); Pump();
                    var firstHit = pal.Shown.FirstOrDefault();
                    pal.Type("zzqx"); Pump();
                    bool searchOnly = pal.Shown.Count == 1 && pal.Shown[0].StartsWith("Search for");
                    pal.Type("quot"); Pump();
                    Check($"v0.7.4 command palette ({tag}): typing finds the command; anything else searches", all == cmds.Count && firstHit is "Day mode" or "Night mode" && searchOnly
                          && pal.Shown.First() == "Go to Quotations", $"all={all} first={firstHit} search={searchOnly} quot={pal.Shown.FirstOrDefault()}");
                    var bad = ContrastIssues((FrameworkElement)pal.Content);
                    Check($"v0.7.4 command palette readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                    UiShot((FrameworkElement)pal.Content, "v074_palette_" + tag);
                }
                finally { try { pal.Close(); } catch (InvalidOperationException) { } }

                var menu = main.BuildProfileMenu();
                menu.PlacementTarget = main; menu.Placement = PlacementMode.Absolute; menu.HorizontalOffset = -3000; menu.VerticalOffset = -3000;
                menu.IsOpen = true; Pump(); Pump();
                var headers = menu.Items.OfType<MenuItem>().Select(m => m.Header as string).Where(h => h != null).ToList();
                Check($"v0.7.4 profile menu ({tag}): profile, day / night, notifications, pause, palette, shortcuts, report, sign out",
                      new[] { "My profile", "Notifications", "Pause pop-ups", "Command palette", "Keyboard shortcuts", "Report a problem", "Sign out" }.All(headers.Contains)
                      && headers.Any(h => h is "Day mode" or "Night mode"), string.Join(", ", headers));
                var mbad = ContrastIssues(menu);
                Check($"v0.7.4 profile menu readable ({tag})", mbad.Count == 0, string.Join(" | ", mbad.Take(5)));
                UiShot(menu, "v074_profile_menu_" + tag);
                menu.IsOpen = false;

                var sw = new Views.ShortcutsWindow { Left = -4000, Top = -4000, ShowActivated = false };
                sw.Show(); Pump(); Pump();
                try
                {
                    var st = Texts(sw);
                    Check($"v0.7.4 keyboard shortcuts page ({tag})", new[] { "Keyboard shortcuts", "EVERYWHERE", "ORDER SHEETS", "QUOTATIONS", "Command palette - type what you want", "Ctrl", "K" }.All(st.Contains),
                          string.Join(" | ", st.Take(16)));
                    var sbad = ContrastIssues((FrameworkElement)sw.Content);
                    Check($"v0.7.4 keyboard shortcuts page readable ({tag})", sbad.Count == 0, string.Join(" | ", sbad.Take(5)));
                    UiShot((FrameworkElement)sw.Content, "v074_shortcuts_" + tag);
                }
                finally { sw.Close(); }
            }
            finally { mvm.Stop(); main.Close(); }
        }
        ShellTheme.Apply(false);
        AppSession.SignOut();
    }
}
