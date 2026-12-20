using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// v0.7.3: themed menus (no white boxes at night), the sun / moon icon, tooltips, approval before printing, forgotten-order
    /// questions only for the section, order numbers, the Order Clerk's changes, shared order types, quotations (folded editor,
    /// item copy, saved-only actions, small screens), notification previews and the preview card, problem reports, request caps.
    /// </summary>
    private static void PromoV073(SettingsService s)
    {
        try
        {
            V073Menus();
            V073SunMoon();
            V073Approval();
            V073Numbers();
            V073ClerkChanges(s);
            V073Quotations();
            V073Notices();
            V073Feedback();
            Check("v0.7.3 every list request is capped (limit added when missing)",
                  CloudClient.Capped("orders?select=id") == "orders?select=id&limit=1000" && CloudClient.Capped("orders?select=id&limit=50") == "orders?select=id&limit=50"
                  && CloudClient.Capped("stages") == "stages?limit=1000", CloudClient.Capped("orders?select=id"));
        }
        catch (Exception ex) { Fail("v0.7.3: " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault()); }
        finally { ShellTheme.Apply(false); AppSession.SignOut(); PrintApproval.SetForTest(false); }
    }

    private static Window Host(FrameworkElement content, double w, double h)
    {
        var win = new Window { Width = w, Height = h, Left = -4000, Top = -4000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = content };
        win.SetResourceReference(Control.BackgroundProperty, "ShellBg");
        win.Show(); Pump(); Pump();
        return win;
    }

    private static Color PixelAt(FrameworkElement fe, int x, int y)
    {
        var bmp = new RenderTargetBitmap((int)Math.Max(1, fe.ActualWidth), (int)Math.Max(1, fe.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(fe);
        var px = new byte[4];
        bmp.CopyPixels(new Int32Rect(Math.Clamp(x, 0, bmp.PixelWidth - 1), Math.Clamp(y, 0, bmp.PixelHeight - 1), 1, 1), px, 4, 0);
        return Color.FromArgb(px[3], px[2], px[1], px[0]);
    }

    private static void V073Menus()
    {
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark);
            // the menu items as they sit in a right-click menu (a ContextMenu itself cannot be placed in a window)
            var list = new StackPanel { Width = 260 };
            list.Children.Add(new MenuItem { Header = "Overall (busiest department)", FontWeight = FontWeights.SemiBold, InputGestureText = "●" });
            list.Children.Add(new MenuItem { Header = "Design", IsCheckable = true, IsChecked = true });
            list.Children.Add(new Separator { Style = (Style)Application.Current.FindResource(MenuItem.SeparatorStyleKey) });
            list.Children.Add(new MenuItem { Header = "Quit PromoSys" });
            var panel = new Border { Padding = new Thickness(5), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = list };
            panel.SetResourceReference(Border.BackgroundProperty, "ShellCard");
            panel.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
            var cmStyle = Application.Current.TryFindResource(typeof(ContextMenu)) as Style;
            var cmTemplate = cmStyle?.Setters.OfType<Setter>().FirstOrDefault(x => x.Property == Control.TemplateProperty)?.Value as ControlTemplate;
            Check("v0.7.3 right-click and tray menus have PromoSys's own template (no Windows icon strip)", cmTemplate != null, "");
            Window? w = null;
            try
            {
                w = Host(panel, 320, 200);
                // the icon strip at the left of the first item: the menu's own colour, never white at night
                var c = PixelAt(panel, 12, 16);
                var card = Res("ShellCard");
                bool sameAsCard = Math.Abs(c.R - card.R) + Math.Abs(c.G - card.G) + Math.Abs(c.B - card.B) < 40;
                Check($"v0.7.3 menus ({(dark ? "night" : "day")}): no white box at the left, the menu's own colour", sameAsCard, $"pixel #{c.R:X2}{c.G:X2}{c.B:X2} card {HexOf(card)}");
                var bad = ContrastIssues(panel);
                Check($"v0.7.3 menus readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                UiShot(panel, "v073_menu_" + (dark ? "night" : "day"));
            }
            finally { w?.Close(); }
        }
        var tip = Application.Current.TryFindResource(typeof(ToolTip)) as Style;
        var tipTemplate = tip?.Setters.OfType<Setter>().FirstOrDefault(x => x.Property == Control.TemplateProperty)?.Value as ControlTemplate;
        Check("v0.7.3 tooltips fade up (labels of icon-only buttons)", tipTemplate?.Triggers.OfType<EventTrigger>().Any() == true, "");
        Check("v0.7.3 slower, softer day / night wave", ThemeRipple.Ms >= 1000, ThemeRipple.Ms.ToString());
    }

    private static void V073SunMoon()
    {
        var icon = new Views.SunMoonIcon { IsSun = false };
        var moon = icon.Shape3;
        icon.IsSun = true;
        var sun = icon.Shape3;
        Check("v0.7.3 day / night icon: a crescent moon (no rays) turns into a sun (rays out, small disc)",
              moon.Radius > 6 && moon.Rays < 0.01 && moon.Bite.X < 20 && sun.Radius < 5 && sun.Rays > 0.99 && sun.Bite.X > 20,
              $"moon r={moon.Radius:0.0} rays={moon.Rays:0.0} · sun r={sun.Radius:0.0} rays={sun.Rays:0.0}");
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark);
            var b = new Button { Content = new Views.SunMoonIcon { IsSun = dark } };
            b.SetResourceReference(FrameworkElement.StyleProperty, "TopIconButton");
            var holder = new Border { Padding = new Thickness(8), Child = b };
            holder.SetResourceReference(Border.BackgroundProperty, "ShellBar");
            var w = Host(holder, 60, 60);
            UiShot(holder, "v073_sunmoon_" + (dark ? "night" : "day"));
            w.Close();
        }
    }

    private static void V073Approval()
    {
        var clerk = new Profile { Id = "v073-clerk", DisplayName = "Clerk", Department = "order_clerk", CanViewSheets = true, SheetRole = "clerk", Active = true };
        var fin = new Profile { Id = "v073-fin", DisplayName = "Iresha", Department = "finance", CanFinanceCheck = true, Active = true };
        var fin2 = new Profile { Id = "v073-fin2", DisplayName = "Other finance", Department = "finance", CanFinanceCheck = true, Active = true };
        PrintApproval.SetForTest(true, "v073-fin", "Iresha");
        bool beforeOnline = PrintApproval.PrintAllowed(false, "", false, clerk);
        bool held = PrintApproval.PrintAllowed(true, "approved", true, clerk);
        bool released = PrintApproval.PrintAllowed(true, "approved", false, clerk);
        bool submittedOnly = PrintApproval.PrintAllowed(true, "submitted", false, clerk);
        Check("v0.7.3 approval before printing on: the Order Clerk prints only after approval (not before the order is online or approved)",
              !beforeOnline && !held && released && !submittedOnly, $"{beforeOnline}/{held}/{released}/{submittedOnly}");
        Check("v0.7.3 only the chosen approver (and the Admin) approves", PrintApproval.CanApprove(fin) && !PrintApproval.CanApprove(fin2) && !PrintApproval.CanApprove(clerk)
              && PrintApproval.CanApprove(new Profile { Id = "a", IsAdmin = true, Active = true }), "");
        PrintApproval.SetForTest(true);
        Check("v0.7.3 no approver chosen: Finance and the Owners approve", PrintApproval.CanApprove(fin2) && PrintApproval.CanApprove(new Profile { Id = "o", Department = Workflow.OwnerDept, Active = true }), "");
        PrintApproval.SetForTest(false);
        Check("v0.7.3 approval off: Print / PDF right after submitting", PrintApproval.PrintAllowed(false, "", false, clerk) && PrintApproval.PrintAllowed(true, "approved", false, clerk), "");
        var r = new OrderRow { Id = "x", Status = "approved", FinanceHold = true };
        PrintApproval.SetForTest(true, "v073-fin", "Iresha");
        AppSession.SignedIn(clerk);
        Check("v0.7.3 the PDF of an order waiting for approval does not open either (no printing around it)", PrintApproval.PdfWaits(r) && !PrintApproval.PdfWaits(new OrderRow { Status = "approved" }), "");
        // the sheet: Print hidden, the waiting note shown with the approver's name; the approver sees Approve for printing
        var type = SettingsService.Instance.OrderTypes.First();
        var o = new OrderViewModel(type, SettingsService.Instance, 9733) { OrderName = "SELFTEST APPROVAL" };
        o.SetEditable(false); o.CloudId = "v073-order"; o.CloudStatus = "approved"; o.FinanceHold = true;
        bool clerkView = !o.ShowPrintPdf && o.PrintWaitsForFinance && o.PrintWaitText.Contains("Iresha") && !o.ShowApproveForPrint;
        AppSession.SignedIn(fin);
        o.RaisePrintUi();
        bool approverView = o.ShowApproveForPrint && o.ShowPrintPdf;
        Check("v0.7.3 on the sheet: the Order Clerk sees 'Print after approval (Iresha)'; Iresha sees Approve for printing", clerkView && approverView, $"clerk={clerkView} approver={approverView}");
        o.Detach();
        AppSession.SignOut();
        PrintApproval.SetForTest(false);

        // forgotten orders: only people with the section
        var now = new DateTime(2026, 12, 16, 10, 0, 0);
        var row = new OrderRow
        {
            Id = "f9", OrderNumber = "1409", Status = "approved", ProductionStatus = "in_production", CurrentStage = Workflow.Printing, ActivityAt = new DateTimeOffset(now.AddDays(-3)),
            WorkflowStages = new List<string> { Workflow.OrderReceived, Workflow.Design, Workflow.Printing, Workflow.Pressing, Workflow.FinalApproval },
        };
        var none = new Dictionary<string, DateTime>();
        int forClerk = ForgottenOrders.Find(new[] { row }, clerk, now, none).Count, forFin = ForgottenOrders.Find(new[] { row }, fin, now, none).Count;
        int forPrinter = ForgottenOrders.Find(new[] { row }, new Profile { Id = "p", Department = "printing", StagePermissions = { Workflow.Printing }, Active = true }, now, none).Count;
        int forPresser = ForgottenOrders.Find(new[] { row }, new Profile { Id = "q", Department = "pressing", StagePermissions = { Workflow.Pressing }, Active = true }, now, none).Count;
        Check("v0.7.3 'still ongoing?' only to the section holding the order (not Finance, the Order Clerk or later sections)",
              forClerk == 0 && forFin == 0 && forPrinter == 1 && forPresser == 0, $"clerk {forClerk} finance {forFin} printing {forPrinter} pressing {forPresser}");
        Check("v0.7.3 every notification closes by itself after 10 seconds by default", Notifier.Seconds == 10 && ForgottenOrders.Seconds == Notifier.Seconds, Notifier.Seconds.ToString());
    }

    private static void V073Numbers()
    {
        var a = MainViewModel.LatestFree("1338", new[] { "1338", "1340", "" });
        var b = MainViewModel.LatestFree("PT-1090", new[] { "PT-1092", "1500" });
        var c = MainViewModel.LatestFree("1338", new[] { "1201" });
        Check("v0.7.3 order number: the latest number no open sheet uses, however many sheets are open", a == "1341" && b == "PT-1093" && c == "1338", $"{a} / {b} / {c}");
    }

    private static void V073ClerkChanges(SettingsService s)
    {
        var before = new SheetDto { OrderName = "House tees", Customer = "Sumedha College", Notes = "", PrintMethods = { "Sublimation" },
                                    Materials = { new MaterialDto { Material = "Wet look", ColorName = "Red" } } };
        before.Sizes["adultShort"] = new List<SizeDto> { new() { Label = "M", Quantity = 10, Active = true }, new() { Label = "L", Quantity = 5, Active = true } };
        var after = new SheetDto { OrderName = "House tees", Customer = "Sumedha College", Notes = "Rush", PrintMethods = { "Sublimation", "DTF" },
                                   Materials = { new MaterialDto { Material = "Wet look", ColorName = "Maroon" } }, OrderNumber = "1500" };
        after.Sizes["adultShort"] = new List<SizeDto> { new() { Label = "M", Quantity = 12, Active = true }, new() { Label = "L", Quantity = 5, Active = true } };
        var ch = ClerkDiff.Compute(before, after);
        var fields = ch.Select(c => c.Field).ToList();
        Check("v0.7.3 the Order Clerk's changes: each changed field with before / after (not the order number she adds)",
              fields.Contains("Notes") && fields.Contains("Printing methods") && fields.Contains("Material and colour") && fields.Contains("Size Adults S/S M")
              && !fields.Any(f => f.Contains("number", StringComparison.OrdinalIgnoreCase)) && ch.First(c => c.Field == "Size Adults S/S M") is { Before: "10", After: "12" }
              && ch.Count == 4, string.Join(" | ", ch.Select(c => $"{c.Field}: {c.Before} → {c.After}")));

        // shown one by one on the sheet (Marketing / the approver)
        var o = new OrderViewModel(s.OrderTypes.First(), s, 9734) { OrderName = "SELFTEST CHANGES" };
        o.Mode = SheetMode.Marketing; o.SetEditable(false);
        o.ClerkChanges = ch;
        var first = o.ChangeField; o.NextChangeCommand.Execute(null); var second = o.ChangeField; o.PrevChangeCommand.Execute(null);
        Check("v0.7.3 the changes card steps through the changes", o.ShowClerkChanges && first != second && o.ChangeField == first && o.ChangePosText == "1 of 4", $"{first} / {second} / {o.ChangePosText}");
        o.CloseChangesCommand.Execute(null);
        Check("v0.7.3 the changes card can be hidden", !o.ShowClerkChanges, "");
        // the title the order was sent with (another PC renamed its type)
        o.TitleOverride = "SKIRT ORDER SPECIFICATION SHEET";
        Check("v0.7.3 an order keeps the sheet title it was sent with", o.SheetTitle == "SKIRT ORDER SPECIFICATION SHEET", o.SheetTitle);
        o.Detach();

        // an order type made on the Order Clerk's PC: every PC shows it by its own name and title
        var vm = new MainViewModel();
        try
        {
            var dto = new SheetDto { TypeId = "v073-skirt", TypeName = "Skirt Order", SheetTitle = "SKIRT ORDER SPECIFICATION SHEET", Layout = "Dtf", TypeAccent = "#7C3AED", TypeIcon = "tshirt" };
            var t = vm.ResolveType("v073-skirt", "Skirt Order", "Dtf", dto);
            Check("v0.7.3 an order type from another PC shows with its own name and sheet title (not as DTF)",
                  t.Name == "Skirt Order" && t.SheetTitle == "SKIRT ORDER SPECIFICATION SHEET" && s.OrderTypes.Any(x => x.Id == "v073-skirt"), $"{t.Name} / {t.SheetTitle}");
            int added = CentralSync.MergeSharedTypes(new[] { new Data.OrderTypeDto { Id = "v073-cap2", Name = "Cap Order 2", SheetTitle = "CAP 2 SHEET", Layout = "Dtf", Icon = "tshirt", AccentHex = "#123456" } });
            Check("v0.7.3 shared order types join every PC's list", added == 1 && s.OrderTypes.Any(x => x.Id == "v073-cap2" && x.SheetTitle == "CAP 2 SHEET"), "");
        }
        finally
        {
            foreach (var x in s.OrderTypes.Where(x => x.Id.StartsWith("v073-")).ToList()) s.OrderTypes.Remove(x);
            s.Save(); vm.Stop();
        }
    }

    private static void V073Quotations()
    {
        var q = new QuotationsViewModel();
        q.AddLineCommand.Execute(null);
        var l = q.Lines.Last();
        l.Description = "Flag with following specifications"; l.QtyText = "7"; l.UnitText = "3000"; l.SpecsText = "Material - Satin\nsize - 10 * 2ft";
        q.DuplicateLineCommand.Execute(l);
        var copy = q.Lines[q.Lines.IndexOf(l) + 1];
        Check("v0.7.3 quotation: the copy button puts the same item right under it", copy != l && copy.Description == l.Description && copy.SpecsText == l.SpecsText && copy.UnitText == "3000", "");
        copy.SpecsText = "Material - Valentino\nsize - 10 * 2ft";
        q.MoveDownCommand.Execute(l);
        Check("v0.7.3 quotation: items move down too", q.Lines.IndexOf(l) > q.Lines.IndexOf(copy), "");
        Check("v0.7.3 quotation: folded parts say what is inside", q.SettingsSummary.Contains("valid") && q.SignSummary.Length > 0 && q.StateText == "Draft", q.SettingsSummary);

        foreach (var (w, h, name) in new[] { (1366.0, 768.0, "1366x768"), (1280.0, 1024.0, "1280x1024"), (1024.0, 768.0, "1024x768"), (1920.0, 1080.0, "1920x1080") })
            foreach (var dark in name == "1280x1024" ? new[] { false, true } : new[] { false })
            {
                ShellTheme.Apply(dark);
                var view = new Views.QuotationsView { DataContext = q };
                view.SetResourceReference(Control.BackgroundProperty, "ShellBg");
                var win = Host(view, w - 230, h - 70);          // the side bar and top bar take their part
                try
                {
                    Pump(); Pump();
                    var texts = Texts(view);
                    var buttons = FindAll<Button>(view).ToList();
                    bool save = buttons.Any(b => b.Content as string == "Save quotation" && b.IsVisible);
                    bool noPrint = !buttons.Any(b => b.Content as string is "Print" or "PDF" or "WhatsApp" && b.IsVisible);
                    var items = FindAll<Button>(view).Where(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Copy item below").ToList();
                    bool copyVisible = items.Count >= 2 && items.All(b => b.IsVisible && b.ActualWidth > 10);
                    var editor = (FrameworkElement)view.FindName("EditorScroll");
                    Check($"v0.7.3 quotation editor at {name}{(dark ? " night" : "")}: folded sections, title always, copy buttons, Save only until saved",
                          texts.Contains("Customer") && texts.Contains("Items & pricing") && texts.Contains("Quotation settings") && texts.Contains("Message & terms")
                          && texts.Contains("TITLE") && !texts.Contains("OPENING LINE") && save && noPrint && copyVisible && editor.ActualWidth >= 360,
                          $"save={save} noPrint={noPrint} copy={copyVisible} editor={editor.ActualWidth:0}");
                    var bad = ContrastIssues(view);
                    Check($"v0.7.3 quotation readable at {name}{(dark ? " night" : "")}", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                    UiShot(view, $"v073_quotation_{name}{(dark ? "_night" : "")}");
                }
                finally { win.Close(); }
            }
        ShellTheme.Apply(false);
    }

    private static void V073Notices()
    {
        var n = new NoticeItem("Approved for printing", "Order #1403 can be printed now", StatusBrushes.Green, DateTime.Now) { OrderId = "abc" };
        Check("v0.7.3 notification list: the icon until the order's picture is there", n.NoPreview && !n.HasPreview, "");
        var pic = new WriteableBitmap(40, 40, 96, 96, PixelFormats.Bgra32, null);
        n.Preview = pic;
        Check("v0.7.3 notification list: the order's picture like the pop-ups", n.HasPreview && !n.NoPreview, "");
        var row = new OrderRow
        {
            Id = "v073-card", OrderNumber = "1403", OrderName = "Club jerseys", Customer = "Sumedha College", OrderTypeName = "T-Shirt Order", Status = "approved",
            ProductionStatus = "in_production", CurrentStage = Workflow.Printing, Designer = "Isuru", DeliveryDateText = "2026-12-24",
        };
        foreach (var dark in new[] { false, true })
        {
            ShellTheme.Apply(dark);
            bool progress = false;
            var card = new Views.OrderPreviewWindow(row, null, () => progress = true, () => { }, () => { }) { Left = -4000, Top = -4000, ShowActivated = false };
            card.Show(); Pump(); Pump();
            try
            {
                Check($"v0.7.3 order preview card ({(dark ? "night" : "day")}): number, name, customer, where it is, and the buttons",
                      card.Summary.Contains("#1403") && card.Summary.Contains("Club jerseys") && card.Summary.Contains("Sumedha") && card.Summary.Contains("Now at")
                      && card.Summary.Contains("In production"), card.Summary);
                var bad = ContrastIssues((FrameworkElement)card.Content);
                Check($"v0.7.3 order preview card readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                UiShot((FrameworkElement)card.Content, "v073_preview_card_" + (dark ? "night" : "day"));
                var btn = FindAll<Button>(card).First(b => b.Content as string == "Order progress");
                btn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump();
                Check("v0.7.3 the card's Order progress button opens it there", progress, "");
            }
            finally { try { card.Close(); } catch (InvalidOperationException) { } }
        }
        ShellTheme.Apply(false);
    }

    private static void V073Feedback()
    {
        AppSession.SignedIn(new Profile { Id = "v073-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        try
        {
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark);
                var vm = new FeedbackViewModel("Sheets", () => null) { Title = "Print button missing after submit", Details = "Order 1403, after Submit the Print button did not show." };
                vm.Items.Add(new FeedbackItem(new FeedbackReport { Id = "1", Kind = "bug", Title = "Menu has a white box in night mode", Details = "Right-click on a payment.",
                                                                    CreatedByName = "Senuri", CreatedAt = DateTimeOffset.Now.AddHours(-3), Section = "Payments", AppVersion = "0.7.2", Status = "done",
                                                                    AdminNote = "Fixed in 0.7.3", CreatedBy = "v073-x" }));
                vm.Items.Add(new FeedbackItem(new FeedbackReport { Id = "2", Kind = "request", Title = "Sort payments by bank", CreatedByName = "Iresha", CreatedAt = DateTimeOffset.Now, Status = "open", CreatedBy = "v073-y" }));
                var w = new Views.FeedbackWindow(vm) { Left = -4000, Top = -4000, ShowActivated = false, ShowInTaskbar = false };
                w.Show(); Pump(); Pump();
                try
                {
                    var texts = Texts(w);
                    Check($"v0.7.3 problem reports ({(dark ? "night" : "day")}): the form, everyone's reports for the Admin, status and answer",
                          texts.Contains("Tell the Admin") && texts.Contains("Menu has a white box in night mode") && texts.Contains("Everyone's reports and requests")
                          && vm.SendCommand.CanExecute(null), string.Join(" | ", texts.Take(14)));
                    var bad = ContrastIssues((FrameworkElement)w.Content);
                    Check($"v0.7.3 problem reports readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                    UiShot((FrameworkElement)w.Content, "v073_feedback_" + (dark ? "night" : "day"));
                }
                finally { w.Close(); }
            }
        }
        finally { AppSession.SignOut(); ShellTheme.Apply(false); }
    }
}
