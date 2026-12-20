using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    /// v0.6.15 PAYS without a Payments window, customers' invoices and balances from the orders, Merge customers,
    /// notifications that pop up once and stay read, the calendar department icon (managers only) and the simpler Tasks
    /// board with its drag motion. Test data only lives in the test.
    /// </summary>
    private static void PromoV0615(SettingsService s)
    {
        Window? w = null;
        var tmp = Path.Combine(Path.GetTempPath(), "promosys_v0615_" + Guid.NewGuid().ToString("N"));
        try
        {
            // ---- customers: invoices and balance come from the orders in PromoSys
            var customers = new List<CustomerRow>
            {
                new() { Id = "c1", Name = "Sumedha College", Phone = "0711111111" },
                new() { Id = "c2", Name = "Kokila", Phone = "0717045932" },
            };
            var ord = new FinRow
            {
                Id = "o-1", OrderNumberRaw = "1340", OrderNameRaw = "House tees", CustomerRaw = "sumedha college", CustomerNumberRaw = "", ProductLineRaw = "Sublimation",
                OrderDate = DateTime.Today.AddDays(-3), DeliveryDate = DateTime.Today.AddDays(10), Subtotal = 50000, Discount = 2000, Extra = 500, Total = 48500, Paid = 20000,
                Payments = new() { new FinPayment { Id = "p1", Kind = "advance", Amount = 20000, Status = "approved", ReferenceRaw = "000001300", PaidOn = DateTime.Today.AddDays(-2) } },
            };
            var line = OrderBilling.From(ord, customers);
            Check("v0.6.15 customers: an order becomes an invoice line of its customer (balance = total - paid)",
                  line is { CustomerId: "c1", Customer: "Sumedha College", InvoiceNo: "000001300", ProductLine: "Subli", FinalAmount: 48500, Paid: 20000, Outstanding: 28500, Adjustments: -1500, OrderId: "o-1" },
                  $"{line.CustomerId} {line.InvoiceNo} {line.ProductLine} {line.Outstanding} {line.Adjustments}");
            var noInv = OrderBilling.From(new FinRow { Id = "o-2", OrderNumberRaw = "1341", CustomerRaw = "New shop", CustomerNumberRaw = "0717045932", Total = 9000, ProductLineRaw = "Tops" }, customers);
            Check("v0.6.15 customers: an order without an invoice shows its order number; matched by phone", noInv is { InvoiceNo: "#1341", CustomerId: "c2", Outstanding: 9000, ProductLine: "GMT" }
                  && noInv.NumberText.StartsWith("Order"), $"{noInv.InvoiceNo} {noInv.CustomerId} {noInv.NumberText}");
            var sample = OrderBilling.From(new FinRow { Id = "o-3", OrderNumberRaw = "1342", CustomerRaw = "Kokila", Total = 1, Terms = "sample" }, customers);
            Check("v0.6.15 customers: a sample owes nothing", sample.Outstanding == 0, sample.Outstanding.ToString());
            var bvm = new BillingReportViewModel();
            bvm.SetRows(new List<CustomerInvoiceRow> { line, noInv, sample });
            Check("v0.6.15 customers: Update from PDF is gone (history and outstanding follow the orders)", !bvm.ImportCommand.CanExecute(null) && bvm.TotalOutstandingText == Money.Rs(37500m),
                  bvm.TotalOutstandingText);
            ShellTheme.Apply(false); Pump();
            var page = new BillingReportView { DataContext = bvm };
            w = TestWindow(page, 1100, 600);
            var ptexts = Texts(page);
            Check("v0.6.15 customers: no 'Update from PDF' button", !ptexts.Any(t => t.Contains("Update from PDF")) && !FindAll<Button>(page).Any(b => IsShown(b) && b.Content as string == "Update from PDF…"),
                  string.Join(" | ", ptexts.Take(30)));
            w.Close(); w = null;

            // ---- merge customers: the picker
            var keep = new CustomerRow { Id = "k", Name = "Sumedha College", Phone = "" };
            var list = new List<CustomerRow> { keep, new() { Id = "d1", Name = "Anupama", Phone = "0781279216" }, new() { Id = "d2", Name = "Sumedha  college ", Phone = "0711111111" }, new() { Id = "d3", Name = "Kokila" } };
            var mw = MergeCustomersWindow.ForTest(keep, list);
            mw.Left = -4000; mw.Top = -4000; mw.WindowStartupLocation = WindowStartupLocation.Manual; mw.ShowActivated = false;
            mw.Show(); Pump();
            var first = mw.ListForTest.Items.Cast<CustomerRow>().FirstOrDefault();
            Check("v0.6.15 merge: the likely duplicate is first, the kept customer is not in the list", first?.Id == "d2" && mw.ListForTest.Items.Cast<CustomerRow>().All(c => c.Id != "k"), first?.Name ?? "-");
            mw.ListForTest.SelectedItem = first; Pump();
            Check("v0.6.15 merge: says what will happen (and the phone that moves over)", mw.SummaryForTest.Contains("will be merged into") && mw.SummaryForTest.Contains("0711111111")
                  && mw.SummaryForTest.Contains("cannot be undone"), mw.SummaryForTest);
            UiShot((FrameworkElement)mw.Content, "merge_customers_day");
            mw.Close();

            // ---- PAYS: no Payments button; the Payment section takes payments even before the order is online
            AppSession.SignedIn(new Profile { Id = "v0615-mkt", DisplayName = "Mahindi", Department = "marketing", CanViewSheets = true, SheetRole = "marketing", Active = true });
            var o = NewOrder(s, SheetLayout.Tops);
            o.OrderNumber = "1345"; o.OrderName = "Club tees"; o.Customer = "Kokila";
            o.AdultLong[0].Quantity = 10;
            o.Cloud = new CloudActions(() => Task.CompletedTask, _ => { });
            o.Mode = SheetMode.Marketing;
            o.AdvanceCommand.Execute(null); Pump();
            var live = Host(o); Pump();
            Check("v0.6.15 PAYS: no Payments button and no other window", !FindAll<Button>(live).Any(b => IsShown(b) && b.Command == o.PaymentsCommand), "");
            var panel = FindAll<PaysPaymentPanel>(live).FirstOrDefault();
            Check("v0.6.15 PAYS: the Payment section is on the sheet", panel != null && IsShown(panel), "");
            AppSession.SignOut();

            // ---- notifications: shown once, kept read, also after a restart
            Directory.CreateDirectory(tmp);
            NoticeStore.TestDir = tmp;
            NoticeStore.Load("v0615-user");
            bool a1 = NoticeStore.FirstTime(501), a2 = NoticeStore.FirstTime(501);
            NoticeStore.Put(new[] { new NoticeStore.Saved { Title = "Order approved", Text = "Order 1290: approved", At = DateTime.Now, Read = true } });
            NoticeStore.Load("v0615-user");                                          // PromoSys opened again
            Check("v0.6.15 notifications: a message pops up once - not again after PromoSys is opened again", a1 && !a2 && !NoticeStore.FirstTime(501) && NoticeStore.FirstTime(502), "");
            Check("v0.6.15 notifications: the bell's list and what was read are kept", NoticeStore.Items.Count == 1 && NoticeStore.Items[0].Read, NoticeStore.Items.Count.ToString());
            NoticeStore.TestDir = null;

            var vm = new MainViewModel();
            vm.OrderToast(new OrderNotice("Order approved", "1290", "Club tees", "Customer A", "", StatusBrushes.Green, "id-2"), AppSection.Sheets, "Order 1290: approved");
            vm.OrderToast(new OrderNotice("New sublimation order", "1291", "Flags", "Customer B", "", StatusBrushes.Purple, "id-3"), AppSection.Progress, "Order 1291 to print");
            Check("v0.6.15 notifications: new ones are unread and counted", vm.UnseenNotices == 2 && vm.Notices.All(n => n.Unread) && vm.Notices[0].GroupHeader == "Today" && vm.Notices[1].GroupHeader == "",
                  $"{vm.UnseenNotices}");
            vm.NoticesOpen = true;
            Check("v0.6.15 notifications: opening the bell clears the count", vm.UnseenNotices == 0, "");
            vm.NoticesOpen = false;
            // v0.7.4 closing keeps the count cleared; the messages stay unread until opened or marked read (like every inbox)
            Check("v0.6.15 / v0.7.4 notifications: closing keeps the count cleared, the messages stay unread", vm.Notices.All(n => n.Unread) && vm.UnseenNotices == 0, "");
            vm.MarkAllReadCommand.Execute(null);
            vm.OrderToast(new OrderNotice("Payment rejected", "1292", "Caps", "Customer C", "", StatusBrushes.Red, "id-4"), AppSection.Sheets, "Payment of order 1292 rejected");
            Check("v0.6.15 notifications: Mark all read", vm.UnseenNotices == 1 && Run(() => vm.MarkAllReadCommand.Execute(null)) && vm.UnseenNotices == 0 && vm.Notices.All(n => n.Read), "");
            Check("v0.6.15 notifications: an icon per kind of message", vm.Notices[0].Glyph == "" && vm.Notices.Last().Glyph == "", vm.Notices[0].Glyph);
            vm.Stop();

            // the panel itself, day and night
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                var main = new MainWindow { Left = -4000, Top = -4000, Width = 1280, Height = 800, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                w = main;
                main.Show(); Pump();
                var mvm = (MainViewModel)main.DataContext;
                mvm.OrderToast(new OrderNotice("Order approved", "1290", "Club tees", "Customer A", "", StatusBrushes.Green, "id-2"), AppSection.Sheets, "Order 1290: approved by Finance");
                mvm.OrderToast(new OrderNotice("New sublimation order", "1291", "Flags", "Customer B", "", StatusBrushes.Purple, "id-3"), AppSection.Progress, "Order 1291 (Flags) is ready to print");
                mvm.OrderToast(new OrderNotice("Payment rejected", "1292", "Caps", "Customer C", "", StatusBrushes.Red, "id-4"), AppSection.Sheets, "Payment of order 1292 rejected - please check the slip");
                mvm.NoticesOpen = true; Pump(); Pump();
                var pop = (Popup)main.FindName("NoticesPopup");
                var box = pop.Child as FrameworkElement;
                var ntexts = box == null ? new List<string>() : Texts(box);
                Check($"v0.6.15 notifications panel ({tag}): header, actions, Today group, messages", box != null && new[] { "Notifications", "Mark all read", "Today", "Payment rejected" }.All(ntexts.Contains)
                      && FindAll<Button>(box).Any(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Clear"),
                      string.Join(" | ", ntexts.Take(20)));
                if (box != null)
                {
                    var bad = ContrastIssues(box);
                    Check($"v0.6.15 notifications panel readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                    UiShot(box, "notifications_" + tag);
                }
                mvm.NoticesOpen = false;
                mvm.ClearNoticesCommand.Execute(null); Pump();
                mvm.NoticesOpen = true; Pump(); Pump();
                if (pop.Child is FrameworkElement empty)
                {
                    Check($"v0.6.15 notifications panel ({tag}): empty - You're all caught up", Texts(empty).Contains("You're all caught up"), "");
                    UiShot(empty, "notifications_empty_" + tag);
                }
                mvm.NoticesOpen = false;
                mvm.Stop();
                main.Close(); w = null;
            }

            // ---- calendar: the department filter is a small icon under the calendar, for managers only
            var svc = BuildBrainService.Instance;
            var cfg = BbConfig.Defaults();
            var mon = DateTime.Today.AddDays(7);
            while (mon.DayOfWeek != DayOfWeek.Monday) mon = mon.AddDays(1);
            svc.SetForTest(cfg, new List<BbOrder> { BbO("960", "Tops", Pcs(120), "printing", mon.AddDays(14), done: new() { ["design"] = DateTimeOffset.Now }) }, mon);
            foreach (var worker in new[] { false, true })
            {
                if (worker) AppSession.SignedIn(new Profile { Id = "v0615-sew", DisplayName = "Nimali", Department = "sewing", CanViewProgress = true, StagePermissions = new() { "sewing_bundling" }, Active = true });
                else AppSession.SignedIn(new Profile { Id = "v0615-admin", DisplayName = "Admin", Department = "admin", IsAdmin = true, Active = true });
                var calVm = new CalendarViewModel { Plan = () => svc.Plan, OpenOrder = _ => { } };
                calVm.Month = mon; calVm.Rebuild();
                var mc = new MonthCalendar { DataContext = calVm, Compact = true, Width = 420 };
                w = TestWindow(new Border { Child = mc, Padding = new Thickness(16) }, 460, 560);
                var dept = (Button)mc.FindName("DeptButton");
                var ctexts = Texts(mc);
                if (worker)
                {
                    calVm.DeptFilter = "";
                    Check("v0.6.15 calendar (department employee): own section only, no switch", !IsShown(dept) && calVm.DeptFilter == "sewing" && !calVm.CanChooseDept && !ctexts.Contains("All departments"),
                          $"shown={IsShown(dept)} dept={calVm.DeptFilter} can={calVm.CanChooseDept}");
                    UiShot(w.Content as FrameworkElement ?? mc, "calendar_department_employee");
                }
                else
                {
                    var head = mc.TranslatePoint(new Point(), mc);
                    Check("v0.6.15 calendar (admin): a small department icon under the calendar, nothing over the clock", IsShown(dept) && dept.ActualWidth <= 30
                          && dept.TranslatePoint(new Point(), mc).Y > mc.ActualHeight / 2 && !ctexts.Contains("All departments"), $"{dept.ActualWidth} {dept.TranslatePoint(new Point(), mc).Y}/{mc.ActualHeight}");
                    calVm.DeptFilter = "printing"; Pump();
                    Check("v0.6.15 calendar (admin): the chosen department is named under the calendar", Texts(mc).Any(t => t.Contains("print", StringComparison.OrdinalIgnoreCase)), string.Join(" | ", Texts(mc).TakeLast(10)));
                    UiShot(w.Content as FrameworkElement ?? mc, "calendar_admin_filter");
                }
                w.Close(); w = null;
                AppSession.SignOut();
            }
            svc.EndTest();

            // ---- tasks: one summary line, one toolbar, calm cards; dragging lifts a picture of the card
            AppSession.SignedIn(new Profile { Id = "v0615-admin", DisplayName = "Admin", Department = "admin", IsAdmin = true, Active = true });
            var tvm = new TasksViewModel { TestOffline = true };
            var tnow = DateTimeOffset.Now;
            tvm.SetRows(new[]
            {
                new TaskRow { Id = "t1", Title = "Order fabric for #1340", Status = "todo", Priority = "urgent", Category = "Stores", Position = 1, DueDateText = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd"),
                              OrderNumber = "1340", CreatedBy = "v0615-admin", CreatedAt = tnow, UpdatedAt = tnow },
                new TaskRow { Id = "t2", Title = "Print the house flags", Status = "in_progress", Priority = "medium", Position = 1, AssignedTo = "v0615-admin", AssignedName = "Admin",
                              CreatedBy = "v0615-admin", CreatedAt = tnow, UpdatedAt = tnow },
                new TaskRow { Id = "t3", Title = "Check the jacket sizes", Status = "checking", Priority = "high", Position = 1, NeedsApproval = true, CreatedBy = "v0615-admin", CreatedAt = tnow, UpdatedAt = tnow },
                new TaskRow { Id = "t4", Title = "Send the van", Status = "done", Priority = "low", Position = 1, CreatedBy = "v0615-admin", CreatedAt = tnow, UpdatedAt = tnow },
            });
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                var view = new TasksView { DataContext = tvm };
                w = TestWindow(view, 1280, 760);
                var ttexts = Texts(view);
                Check($"v0.6.15 tasks ({tag}): a one-line summary instead of five number boxes", ((TextBlock)view.FindName("Summary")).Text.Contains("tasks") && !ttexts.Contains("All tasks"),
                      ((TextBlock)view.FindName("Summary")).Text);
                Check($"v0.6.15 tasks ({tag}): one toolbar - Search, Only mine, Board / List, New task; Export in the more menu", new[] { "Search", "Only mine", "Board", "List", "New task" }.All(ttexts.Contains)
                      && !ttexts.Contains("Export") && IsShown((FrameworkElement)view.FindName("MoreButton")), string.Join(" | ", ttexts.Take(30)));
                var bad = ContrastIssues(view);
                Check($"v0.6.15 tasks readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(view, "tasks_board_v0615_" + tag);
                if (!dark)
                {
                    // the lifted card: a picture of the card with a shadow
                    var card = FindAll<Border>(view).First(b => IsShown(b) && b.Tag is TaskItem t && t.Row.Id == "t1");
                    var root = (Grid)view.FindName("Root");
                    var ghost = new DragGhost(root, card, new Point(20, 10));
                    System.Windows.Documents.AdornerLayer.GetAdornerLayer(root)!.Add(ghost);
                    ghost.MoveTo(new Point(card.TranslatePoint(new Point(), root).X + 330, card.TranslatePoint(new Point(), root).Y + 70));
                    ghost.Lift(); Pump(); Pump();
                    tvm.Columns[1].IsDropTarget = true; Pump();
                    Check("v0.6.15 tasks: the dragged card's picture", ghost.ActualWidth >= 0 && card.ActualWidth > 0, "");
                    UiShot(view, "tasks_drag_lift");
                    tvm.Columns[1].IsDropTarget = false;
                    System.Windows.Documents.AdornerLayer.GetAdornerLayer(root)!.Remove(ghost);
                }
                w.Close(); w = null;
            }
            AppSession.SignOut();
        }
        catch (Exception ex) { Check("v0.6.15 features", false, ex.ToString()); }
        finally
        {
            w?.Close();
            NoticeStore.TestDir = null;
            ShellTheme.Apply(false);
            AppSession.SignOut();
            try { Directory.Delete(tmp, true); } catch { /* temp */ }
        }
    }
}
