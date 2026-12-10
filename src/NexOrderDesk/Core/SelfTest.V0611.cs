using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// v0.6.11: Finance Checking (sort, compact rows, "checked recently" folded at the bottom, icon-only close), icons that
    /// render (no blank boxes), KIDS (L/S), one order number per order, scroll bars only while scrolling, Explorer-style
    /// View / Sort menus in Order Progress and Payment Management, order notifications (round picture, number, name,
    /// customer, View on hover, the sound) and the Amber light theme.
    /// </summary>
    private static void PromoV0611(SettingsService s)
    {
        var prefs = UiPrefs.Instance;
        var before = (prefs.FinanceSort, prefs.FinanceCompact, prefs.ProgressView, prefs.ProgressSort, prefs.ProgressGrid, prefs.ProgressCompact,
                      prefs.PaymentsView, prefs.PaymentsSort, prefs.PaymentsCompact);
        try
        {
            IconGlyphs();
            FinanceList();
            KidsLongSizes(s);
            OrderNumbers();
            ScrollBarsHide();
            ProgressViews();
            PaymentViews();
            OrderNotifications();
        }
        finally
        {
            (prefs.FinanceSort, prefs.FinanceCompact, prefs.ProgressView, prefs.ProgressSort, prefs.ProgressGrid, prefs.ProgressCompact,
             prefs.PaymentsView, prefs.PaymentsSort, prefs.PaymentsCompact) = before;
            try { prefs.Save(); } catch { }
            ShellTheme.Apply(true); Pump();
        }
    }

    /// <summary>Text drawn with a Segoe icon code point (E000-F8FF) but not in the icon font = a blank box on screen.</summary>
    internal static List<string> BlankIcons(DependencyObject root)
    {
        var bad = new List<string>();
        foreach (var t in FindAll<TextBlock>(root))
        {
            if (!IsShown(t) || string.IsNullOrEmpty(t.Text) || !t.Text.Any(c => c >= '' && c <= '')) continue;
            var f = t.FontFamily?.Source ?? "";
            if (!f.Contains("Icons", StringComparison.OrdinalIgnoreCase) && !f.Contains("MDL2", StringComparison.OrdinalIgnoreCase))
                bad.Add($"U+{(int)t.Text.First(c => c >= '' && c <= ''):X4} in \"{f}\" ({(t.TemplatedParent as FrameworkElement)?.GetType().Name ?? t.Parent?.GetType().Name})");
        }
        return bad;
    }

    private static Window TestWindow(FrameworkElement content, double w = 1280, double h = 820)
    {
        var win = new Window { Content = content, Width = w, Height = h, Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual,
                               ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        win.SetResourceReference(Control.BackgroundProperty, "ShellBg");
        win.Show(); Pump();
        return win;
    }

    private static void IconGlyphs()
    {
        Window? w = null;
        try
        {
            var panel = new StackPanel();
            foreach (var style in new[] { "ActionButton", "PrimaryButton", "ShellButton", "BrandButton", "RoundIconButton", "ToolMenuButton" })
                if (Application.Current.TryFindResource(style) is Style st) panel.Children.Add(new Button { Style = st, Content = "", FontFamily = Ui.IconFont, Width = 40, Height = 32 });
            w = TestWindow(panel, 400, 400);
            var bad = BlankIcons(panel);
            Check("v0.6.11 icons: pencil / share glyphs use the icon font in every button style (no blank boxes)", bad.Count == 0 && panel.Children.Count >= 5, string.Join(" | ", bad));
        }
        catch (Exception ex) { Fail("v0.6.11 icons: " + ex.GetType().Name + ": " + ex.Message); }
        finally { w?.Close(); }
    }

    private static void FinanceList()
    {
        AppSession.SignedIn(new Profile { Id = "v0611-fin", DisplayName = "Fin", Department = "finance", CanFinanceCheck = true, Active = true });
        MainViewModel? vm = null;
        Window? w = null;
        try
        {
            vm = new MainViewModel();
            var now = DateTimeOffset.Now;
            OrderRow R(string n, int sentHoursAgo, int modMinutesAgo, int deliveryDays) => new()
            {
                Id = "v0611-" + n, OrderNumber = n, OrderName = "Finance order " + n, Customer = "Customer " + n, Status = "submitted", FinanceStatus = "pending",
                SubmittedAt = now.AddHours(-sentHoursAgo), UpdatedAt = now.AddMinutes(-modMinutesAgo), DeliveryDateText = DateTime.Today.AddDays(deliveryDays).ToString("yyyy-MM-dd"),
            };
            var rows = new[] { R("1402", 5, 1, 9), R("1399", 1, 30, 3), R("1410", 9, 10, 1) };
            vm.FinanceSort = "sent";
            foreach (var r in vm.SortFinance(rows.Select(r => new CloudOrderItem(r)))) vm.FinanceQueue.Add(r);
            string Order() => string.Join(",", vm.FinanceQueue.Select(i => i.Row.OrderNumber));
            Check("v0.6.11 finance sort: newest sent first", Order() == "1399,1402,1410", Order());
            vm.FinanceSort = "number";
            Check("v0.6.11 finance sort: order number", Order() == "1399,1402,1410" && vm.FinanceSortText == "Order number", Order());
            vm.FinanceSort = "delivery";
            Check("v0.6.11 finance sort: delivery date", Order() == "1410,1399,1402", Order());
            vm.FinanceSort = "modified";
            Check("v0.6.11 finance sort: last modified", Order() == "1402,1410,1399" && UiPrefs.Instance.FinanceSort == "modified", Order());
            for (int i = 0; i < 12; i++)
                vm.FinanceChecked.Add(new CloudOrderItem(new OrderRow { Id = "v0611-c" + i, OrderNumber = (1300 + i).ToString(), OrderName = "Checked " + i, Customer = "Cust", Status = "approved",
                                                                        FinanceStatus = "approved", FinanceAt = now.AddHours(-i), UpdatedAt = now }));

            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                vm.FinanceCompact = false; vm.FinanceCheckedOpen = false;
                var view = new FinanceView { DataContext = vm };
                w = TestWindow(view);
                var toggle = Find<ToggleButton>(view, "CheckedToggle");
                var checkedShown = FindAll<TextBlock>(view).Count(t => IsShown(t) && t.Text.Contains("Checked "));
                Check($"v0.6.11 finance ({tag}): \"checked recently\" folded in a box at the bottom", toggle != null && IsShown(toggle) && checkedShown == 0
                      && toggle.TranslatePoint(new Point(), view).Y > view.ActualHeight / 2, $"{checkedShown} shown, y={toggle?.TranslatePoint(new Point(), view).Y:0} of {view.ActualHeight:0}");
                vm.FinanceCheckedOpen = true; Pump();
                var list = FindAll<ItemsControl>(view).FirstOrDefault(ic => ReferenceEquals(ic.ItemsSource, vm.FinanceChecked));
                DependencyObject? up = list;
                while (up != null && up is not ScrollViewer) up = VisualTreeHelper.GetParent(up);
                var box = up as ScrollViewer;
                Check($"v0.6.11 finance ({tag}): opened, the checked orders scroll inside their own small box",
                      list != null && box != null && IsShown(box) && list.Items.Count == 12 && box.ActualHeight <= 242 && box.ExtentHeight > box.ViewportHeight,
                      $"list={list != null} box={box != null} shown={(box != null && IsShown(box))} items={list?.Items.Count} h={box?.ActualHeight:0} extent={box?.ExtentHeight:0}");
                var rowsBefore = FindAll<Button>(view).Where(b => IsShown(b) && b.DataContext is CloudOrderItem ci && vm.FinanceQueue.Contains(ci)).Select(b => b.ActualHeight).DefaultIfEmpty(0).Max();
                vm.FinanceCompact = true; Pump();
                var rowsAfter = FindAll<Button>(view).Where(b => IsShown(b) && b.DataContext is CloudOrderItem ci && vm.FinanceQueue.Contains(ci)).Select(b => b.ActualHeight).DefaultIfEmpty(0).Max();
                Check($"v0.6.11 finance ({tag}): compact view makes the rows smaller", rowsAfter > 0 && rowsAfter < rowsBefore, $"{rowsBefore:0} -> {rowsAfter:0}");
                var sortButton = Find<Button>(view, "FinanceSortButton");
                Check($"v0.6.11 finance ({tag}): sort button on top", sortButton != null && IsShown(sortButton) && sortButton.TranslatePoint(new Point(), view).Y < 200, "");
                var bad = ContrastIssues(view);
                Check($"v0.6.11 finance list readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                var blank = BlankIcons(view);
                Check($"v0.6.11 finance ({tag}): no blank icon boxes", blank.Count == 0, string.Join(" | ", blank.Take(6)));
                UiShot(view, "finance_list_" + tag);
                w.Close(); w = null;
            }
            // the sort menu: an icon per choice, the current one marked
            var anchor = new Button { Content = "Sort" };
            var host = TestWindow(new StackPanel { Children = { anchor } }, 300, 200);
            string picked = "";
            var menu = OptionsMenu.Show(anchor, new[] { new MenuChoice("a", "First", ""), new MenuChoice("-", ""), new MenuChoice("b", "Second", "") }, "b", k => picked = k,
                                        new (string, bool, Action<bool>)[] { ("Compact view", true, _ => { }) });
            Pump();
            var items = menu.Items.OfType<MenuItem>().ToList();
            Check("v0.6.11 options menu: icons, separator, current choice marked, compact toggle",
                  items.Count == 3 && menu.Items.OfType<Separator>().Count() == 2 && items[1].InputGestureText == "●" && items[0].InputGestureText == ""
                  && items[0].Icon is TextBlock { FontFamily.Source: var ff } && ff.Contains("Icons") && items[2].IsCheckable && items[2].IsChecked, "");
            items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check("v0.6.11 options menu: a click picks", picked == "a", picked);
            menu.IsOpen = false; host.Close();
        }
        catch (Exception ex) { Fail("v0.6.11 finance: " + ex.GetType().Name + ": " + ex.Message); }
        finally
        {
            w?.Close();
            if (vm != null) { vm.Stop(); foreach (var t in vm.Tabs) t.Detach(); }
            try { AppSession.SignOut(); } catch { }
        }
    }

    private static void KidsLongSizes(SettingsService s)
    {
        try
        {
            var o = NewOrder(s, SheetLayout.Tops);
            o.IncludeKids = true;
            Check("v0.6.11 kids: \"+ Kids L/S\" offered on garment sheets", o.ShowKidsLongToggle, "");
            o.IncludeKidsLong = true; Pump();
            Check("v0.6.11 kids: while editing, KIDS (L/S) is its own column after KIDS (S/S)",
                  o.SizeColumns.Contains(o.KidsLongColumn) && o.SizeColumns.IndexOf(o.KidsLongColumn) == o.SizeColumns.IndexOf(o.KidsColumn) + 1 && !o.KidsStacked,
                  string.Join(", ", o.SizeColumns.Select(c => c.Header)));
            o.Kids[0].Quantity = 4; o.Kids[1].Quantity = 6; o.KidsLong[0].Quantity = 3; o.KidsLong[2].Quantity = 2;
            o.SetEditable(false); Pump();
            Check("v0.6.11 kids: on the sent sheet, KIDS (L/S) sits under KIDS (S/S) in the same column when there is room",
                  o.KidsStacked && !o.SizeColumns.Contains(o.KidsLongColumn), string.Join(", ", o.SizeColumns.Select(c => c.Header)));
            var live = Host(o); Pump();
            var head = FindAll<TextBlock>(live).FirstOrDefault(t => IsShown(t) && t.Text == "KIDS (L/S)");
            Check("v0.6.11 kids: the KIDS (L/S) heading is shown in the kids column", head != null, string.Join(" | ", Texts(live).Where(t => t.Contains("KIDS", StringComparison.OrdinalIgnoreCase)).Take(6)));
            Check("v0.6.11 kids: the kids column counts both", o.KidsColumn.Entries.Sum(e => e.Quantity ?? 0) == 15, $"{o.KidsColumn.Entries.Sum(e => e.Quantity ?? 0)}");
            UiShot(live, "kids_long_sheet");
            Close(live, o);

            // saved and opened again
            var dto = o.CaptureSheet(_ => "");
            var again = NewOrder(s, SheetLayout.Tops);
            again.ApplySheet(dto, new Dictionary<string, ImageSource>());
            Check("v0.6.11 kids: KIDS (L/S) is saved with the sheet", again.IncludeKidsLong && again.KidsLong[0].Quantity == 3 && again.KidsLong[2].Quantity == 2, "");
            again.Detach(); o.Detach();
        }
        catch (Exception ex) { Fail("v0.6.11 kids L/S: " + ex.GetType().Name + ": " + ex.Message); }
    }

    private static void OrderNumbers()
    {
        try
        {
            var owner = new OrderNumberOwner { OrderNumber = "1288", OrderName = "atthanagalla", Customer = "sapumal", Status = "approved", At = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero) };
            Check("v0.6.11 order number: the message names the order that has it", owner.Describe.StartsWith("atthanagalla (sapumal, approved ") && owner.Describe.Contains("2026"), owner.Describe);
            OrderNumberGuard.TestOwner = _ => null;
            var o = NewOrder(SettingsService.Instance, SheetLayout.Tops); o.OrderNumber = "9001";
            bool free = OrderNumberGuard.EnsureFreeAsync(o, () => Task.FromResult("9002")).GetAwaiter().GetResult();
            Check("v0.6.11 order number: a free number goes on", free && o.OrderNumber == "9001", o.OrderNumber);
            var blank = NewOrder(SettingsService.Instance, SheetLayout.Tops); blank.OrderNumber = "";
            Check("v0.6.11 order number: no number yet is not checked", OrderNumberGuard.EnsureFreeAsync(blank, () => Task.FromResult("")).GetAwaiter().GetResult(), "");
            o.Detach(); blank.Detach();
        }
        catch (Exception ex) { Fail("v0.6.11 order number: " + ex.GetType().Name + ": " + ex.Message); }
        finally { OrderNumberGuard.TestOwner = null; }
    }

    private static void ScrollBarsHide()
    {
        Window? w = null;
        try
        {
            var stack = new StackPanel();
            for (int i = 0; i < 80; i++) stack.Children.Add(new TextBlock { Text = "Line " + i, Height = 20 });
            var sv = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Visible, Height = 300 };
            w = TestWindow(new Border { Child = sv }, 400, 400);
            var bar = FindAll<ScrollBar>(sv).FirstOrDefault(b => b.Orientation == Orientation.Vertical);
            Check("v0.6.11 scroll bars: hidden when not scrolling", bar != null && AutoHideScroll.GetEnabled(bar) && bar.Opacity < 0.05, $"{bar?.Opacity}");
            sv.ScrollToVerticalOffset(200); Pump();
            var deadline = DateTime.UtcNow.AddMilliseconds(400);
            while (DateTime.UtcNow < deadline && bar!.Opacity < 0.9) Pump();
            Check("v0.6.11 scroll bars: shown while scrolling", bar!.Opacity > 0.5, $"{bar.Opacity:0.00}");
            deadline = DateTime.UtcNow + AutoHideScroll.Linger + TimeSpan.FromMilliseconds(900);
            while (DateTime.UtcNow < deadline && bar.Opacity > 0.05) Pump();
            Check("v0.6.11 scroll bars: hidden again after scrolling stops", bar.Opacity < 0.05, $"{bar.Opacity:0.00}");
        }
        catch (Exception ex) { Fail("v0.6.11 scroll bars: " + ex.GetType().Name + ": " + ex.Message); }
        finally { w?.Close(); }
    }

    private static void ProgressViews()
    {
        AppSession.SignedIn(new Profile { Id = "v0611-clerk", DisplayName = "Clerk Test", Department = "order_clerk", CanViewSheets = true, SheetRole = "clerk", CanViewProgress = true, Active = true });
        Window? w = null;
        try
        {
            var keys = Workflow.AllKeys;
            var rows = Enumerable.Range(0, 6).Select(i => new OrderRow
            {
                Id = "v0611-p" + i, OrderNumber = (1500 + (i * 7) % 6).ToString(), OrderName = "Progress order " + (char)('F' - i), Customer = "Customer " + i,
                Status = "approved", ProductionStatus = "in_production", CurrentStage = keys[Math.Min(keys.Count - 1, 1 + i)],
                ApprovedAt = DateTimeOffset.Now.AddHours(-i), UpdatedAt = DateTimeOffset.Now.AddMinutes(-i), DeliveryDateText = DateTime.Today.AddDays(6 - i).ToString("yyyy-MM-dd"),
            }).ToList();
            var host = new ProgressHost();
            host.Progress.Update(rows);
            host.Progress.SortKey = "number";
            var nums = host.Progress.Items.Select(i => i.Row.OrderNumber).ToList();
            Check("v0.6.11 progress sort: order number", nums.SequenceEqual(nums.OrderBy(long.Parse)), string.Join(",", nums));
            host.Progress.SortKey = "name";
            var names = host.Progress.Items.Select(i => i.Row.OrderName).ToList();
            Check("v0.6.11 progress sort: order name", names.SequenceEqual(names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)), string.Join(",", names));
            host.Progress.SortKey = "delivery";
            var due = host.Progress.Items.Select(i => i.Row.DeliveryDate).ToList();
            Check("v0.6.11 progress sort: delivery date", due.SequenceEqual(due.OrderBy(d => d)) && UiPrefs.Instance.ProgressSort == "delivery", "");

            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                host.Progress.ViewMode = "medium"; host.Progress.Compact = false;
                var view = new ProgressView { DataContext = host };
                w = TestWindow(view, 1180, 820);
                double Width() => FindAll<SegmentBar>(view).Where(IsShown).Select(b => b.ActualWidth).DefaultIfEmpty(0).Max();
                var medium = Width();
                host.Progress.ViewMode = "small"; Pump(); Pump();
                var small = Width();
                host.Progress.ViewMode = "large"; Pump(); Pump();
                var large = Width();
                Check($"v0.6.11 progress view ({tag}): small < medium < large cards", small > 0 && small < medium && medium < large, $"{small:0} / {medium:0} / {large:0}");
                UiShot(view, "progress_large_" + tag);
                host.Progress.ViewMode = "tiles"; Pump(); Pump();
                var tiles = FindAll<SegmentBar>(view).Where(IsShown).ToList();
                Check($"v0.6.11 progress view ({tag}): tiles - a small picture beside the details, one bar each", tiles.Count == host.Progress.Items.Count && host.Progress.IsTiles && !host.Progress.IsList, $"{tiles.Count}");
                var bad = ContrastIssues(view);
                Check($"v0.6.11 progress tiles readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(view, "progress_tiles_" + tag);
                host.Progress.ViewMode = "list"; Pump();
                Check($"v0.6.11 progress view ({tag}): list", host.Progress.IsList && FindAll<ListBox>(view).Any(IsShown) && !FindAll<SegmentBar>(view).Any(IsShown), "");
                var menus = FindAll<Button>(view).Where(b => IsShown(b) && System.Windows.Automation.AutomationProperties.GetName(b) is "Sort" or "View").ToList();
                Check($"v0.6.11 progress ({tag}): Sort ▾ and View ▾ buttons", menus.Count == 2, $"{menus.Count}");
                var blank = BlankIcons(view);
                Check($"v0.6.11 progress ({tag}): no blank icon boxes", blank.Count == 0, string.Join(" | ", blank.Take(6)));
                host.Progress.ViewMode = "medium"; host.Progress.Compact = true; Pump(); Pump();
                Check($"v0.6.11 progress view ({tag}): compact remembered", UiPrefs.Instance.ProgressCompact && host.Progress.ViewText.Contains("compact"), host.Progress.ViewText);
                w.Close(); w = null;
            }
        }
        catch (Exception ex) { Fail("v0.6.11 progress views: " + ex.GetType().Name + ": " + ex.Message); }
        finally { w?.Close(); try { AppSession.SignOut(); } catch { } }
    }

    private static void PaymentViews()
    {
        AppSession.SignedIn(new Profile { Id = "v0611-fin2", DisplayName = "Fin", Department = "finance", CanFinanceCheck = true, Active = true });
        Window? w = null;
        PaymentsViewModel? vm = null;
        try
        {
            vm = new PaymentsViewModel();
            var rows = new[]
            {
                new PayOrderRow { Id = "p1", OrderNumber = "1601", OrderName = "Polo shirts", Customer = "Zeta", Total = 50000, Paid = 10000, DeliveryDateText = DateTime.Today.AddDays(9).ToString("yyyy-MM-dd"), CreatedAt = DateTimeOffset.Now.AddDays(-3) },
                new PayOrderRow { Id = "p2", OrderNumber = "1598", OrderName = "Jerseys", Customer = "Alpha", Total = 90000, Paid = 0, DeliveryDateText = DateTime.Today.AddDays(2).ToString("yyyy-MM-dd"), CreatedAt = DateTimeOffset.Now.AddDays(-1) },
                new PayOrderRow { Id = "p3", OrderNumber = "1610", OrderName = "Caps", Customer = "Mike", Total = 20000, Paid = 15000, DeliveryDateText = DateTime.Today.AddDays(5).ToString("yyyy-MM-dd"), CreatedAt = DateTimeOffset.Now },
            };
            foreach (var r in rows) vm.Pending.Add(new PayOrderItem(r));
            string Order() => string.Join(",", vm.Pending.Select(p => p.Row.OrderNumber));
            vm.SortKey = "balance";
            Check("v0.6.11 payments sort: biggest balance first", Order() == "1598,1601,1610", Order());
            vm.SortKey = "customer";
            Check("v0.6.11 payments sort: customer", Order() == "1598,1610,1601", Order());
            vm.SortKey = "delivery";
            Check("v0.6.11 payments sort: delivery", Order() == "1598,1610,1601", Order());
            vm.SortKey = "newest";
            Check("v0.6.11 payments sort: newest", Order() == "1610,1598,1601" && UiPrefs.Instance.PaymentsSort == "newest", Order());
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                vm.ViewMode = "medium"; vm.Compact = false;
                var view = new PaymentsView { DataContext = vm };
                w = TestWindow(view, 1180, 760);
                double Card() => FindAll<Button>(view).Where(b => IsShown(b) && b.DataContext is PayOrderItem && b.Width > 100).Select(b => b.ActualWidth).DefaultIfEmpty(0).Max();
                var medium = Card();
                vm.ViewMode = "small"; Pump();
                var small = Card();
                vm.ViewMode = "large"; Pump();
                var large = Card();
                Check($"v0.6.11 payments view ({tag}): small < medium < large cards", small > 0 && small < medium && medium < large, $"{small:0} / {medium:0} / {large:0}");
                vm.Compact = true; Pump();
                var pictures = FindAll<Image>(view).Count(i => IsShown(i) && i.DataContext is PayOrderItem);
                Check($"v0.6.11 payments view ({tag}): compact hides the pictures", pictures == 0, $"{pictures}");
                var menus = FindAll<Button>(view).Where(b => IsShown(b) && System.Windows.Automation.AutomationProperties.GetName(b) is "Sort" or "View").ToList();
                Check($"v0.6.11 payments ({tag}): Sort ▾ and View ▾ buttons", menus.Count == 2, $"{menus.Count}");
                var bad = ContrastIssues(view);
                Check($"v0.6.11 payments cards readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(view, "payments_cards_" + tag);
                vm.ViewMode = "list"; Pump();
                Check($"v0.6.11 payments view ({tag}): list", vm.IsList && !vm.IsGrid, "");
                w.Close(); w = null;
            }
        }
        catch (Exception ex) { Fail("v0.6.11 payments views: " + ex.GetType().Name + ": " + ex.Message); }
        finally { w?.Close(); vm?.Detach(); try { AppSession.SignOut(); } catch { } }
    }

    private static void OrderNotifications()
    {
        bool enabled = Notifier.Enabled, sound = Notifier.Sound;
        try
        {
            Notifier.CloseAll(); Pump();
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                Notifier.Sound = true;
                Notifier.ResetSoundPause();
                int sounds = Notifier.SoundsPlayed;
                bool viewed = false;
                Notifier.ShowOrder(new OrderNotice("New order", "1288", "Atthanagalla jerseys", "Sapumal", "", StatusBrushes.Green, "id-1"),
                                   () => viewed = true, "v0611-n-" + tag + DateTime.UtcNow.Ticks, test: true);
                Pump();
                var card = Notifier.Cards.LastOrDefault();
                var root = card?.Content as FrameworkElement;
                var texts = root == null ? new List<string>() : Texts(root);
                Check($"v0.6.11 notification ({tag}): round picture, number, name and customer - nothing else to read",
                      root != null && FindAll<Ellipse>(root).Count() >= 2 && texts.Any(t => t.Contains("#1288") && t.Contains("Atthanagalla jerseys")) && texts.Contains("Sapumal")
                      && texts.Count(t => t.Length > 0) <= 6, string.Join(" | ", texts));
                Check($"v0.6.11 notification ({tag}): the sound plays", Notifier.SoundsPlayed > sounds, "");
                var view = root == null ? null : FindAll<Button>(root).FirstOrDefault(b => b.Content as string == "View");
                var actions = view?.Parent as FrameworkElement;
                Check($"v0.6.11 notification ({tag}): View appears only when the mouse comes near", view != null && actions != null && actions.Opacity < 0.05, $"{actions?.Opacity}");
                var blank = root == null ? new List<string>() : BlankIcons(root);
                Check($"v0.6.11 notification ({tag}): no blank icon boxes", blank.Count == 0, string.Join(" | ", blank));
                if (root != null)
                {
                    var bad = ContrastIssues(root);
                    Check($"v0.6.11 notification readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                    actions!.BeginAnimation(UIElement.OpacityProperty, null); actions.Opacity = 1; Pump();
                    UiShot(root, "notification_" + tag);
                    view!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump();
                    Check($"v0.6.11 notification ({tag}): View opens the order", viewed, "");
                }
                Notifier.Sound = false;
                sounds = Notifier.SoundsPlayed;
                Notifier.ShowOrder(new OrderNotice("Order approved", "1289", "Silent", "", "", StatusBrushes.Green), null, "v0611-s-" + tag + DateTime.UtcNow.Ticks, test: true);
                Check($"v0.6.11 notification ({tag}): no sound when switched off", Notifier.SoundsPlayed == sounds, "");
                Notifier.CloseAll(); Pump();
            }

            // in the app: the same compact order message
            var vm = new MainViewModel();
            vm.OrderToast(new OrderNotice("Order approved", "1290", "Club tees", "Customer A", "", StatusBrushes.Green, "id-2"), AppSection.Sheets, "Order 1290: approved");
            var t = vm.Toasts.LastOrDefault();
            Check("v0.6.11 in-app order message: number, name, customer; full text kept under the bell",
                  t is { IsOrder: true, NumberText: "#1290", Name: "Club tees", Customer: "Customer A" } && vm.Notices.FirstOrDefault()?.Text == "Order 1290: approved", "");
            vm.Stop();
        }
        catch (Exception ex) { Fail("v0.6.11 notifications: " + ex.GetType().Name + ": " + ex.Message); }
        finally { Notifier.CloseAll(); Notifier.Sound = sound; Notifier.Enabled = enabled; }
    }
}
