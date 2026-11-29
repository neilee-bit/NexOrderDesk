using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

/// <summary>PromoSys checks (no server needed): sheet snapshot round trip, Marketing / Order Clerk layouts, workflow rules.</summary>
public static partial class SelfTest
{
    private static BitmapSource TestPicture(Color c)
    {
        int w = 40, h = 30; var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = 255; }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4); b.Freeze(); return b;
    }

    /// <summary>Everything on a sheet survives the trip to the server format and back (what the Order Clerk receives).</summary>
    private static void PromoSnapshot(SettingsService s)
    {
        foreach (var layout in new[] { SheetLayout.Tops, SheetLayout.Jacket, SheetLayout.Bottoms, SheetLayout.Flags })
        {
            var a = NewOrder(s, layout);
            a.OrderNumber = "777"; a.Customer = "SNAP CUSTOMER"; a.CustomerNumber = "C-42"; a.Notes = "Notes line 1\nline 2";
            a.DeliveryDate = DateTime.Today.AddDays(9);
            a.MaterialColors[0].ColorName = "NAVY BLUE";
            if (a.AddMaterialCommand.CanExecute(null)) a.AddMaterialCommand.Execute(null);
            if (a.MaterialColors.Count > 1) { a.MaterialColors[1].ColorName = "RED"; a.MaterialColors[1].Note = "SLEEVES"; }
            if (a.IsTopLike) { a.AdultShort[2].Quantity = 12; a.AdultLong[0].Quantity = 3; a.HasPiping = true; a.PipingText = "WHITE PIPING"; }
            if (a.IsBottoms) { a.BottomSizes[1].Quantity = 7; a.IncludeExtraSizes = true; a.OptionalSizes[0].Label = "5XL"; a.OptionalSizes[0].Quantity = 2; }
            if (a.IsFlags) { a.FlagSizes[0].WidthText = "3"; a.FlagSizes[0].HeightText = "5"; a.FlagSizes[0].Quantity = 4; a.FlagUnit = "in"; }
            var pic = TestPicture(Colors.OrangeRed);
            (a.IsFlags ? a.Workspace : a.FrontImages).Items.Add(CanvasItem.NewImage(pic, 10, 12, 80, 60));
            a.Back.Items.Add(CanvasItem.NewText("BACK NOTE", 20, 30));
            var picked = a.PrintMethods.Where(m => m.IsSelected).Select(m => m.Name).ToList();

            var images = new Dictionary<string, ImageSource>();
            var dto = a.CaptureSheet(img => { var h = AssetStore.Register(img); images[h] = img; return h; });
            var json = dto.ToJson().GetRawText();
            var back = SheetDto.FromJson(System.Text.Json.JsonDocument.Parse(json).RootElement)!;
            var b = NewOrder(s, layout);
            b.ApplySheet(back, images);
            Pump();
            string L = layout.ToString();
            Check($"{L}: snapshot keeps header", b.OrderNumber == "777" && b.Customer == "SNAP CUSTOMER" && b.CustomerNumber == "C-42"
                  && b.DeliveryDate == DateTime.Today.AddDays(9), $"{b.OrderNumber} {b.Customer} {b.CustomerNumber} {b.DeliveryDate:d}");
            Check($"{L}: snapshot keeps notes", b.Notes == a.Notes, b.Notes);
            Check($"{L}: snapshot keeps materials", b.MaterialColors.Count == a.MaterialColors.Count && b.MaterialColors[0].ColorName == "NAVY BLUE",
                  string.Join(", ", b.MaterialColors.Select(m => m.Material + "/" + m.ColorName)));
            Check($"{L}: snapshot keeps total quantity", b.TotalQuantity == a.TotalQuantity && (a.IsFlags || a.TotalQuantity > 0), $"{a.TotalQuantity} -> {b.TotalQuantity}");
            Check($"{L}: snapshot keeps print methods", b.PrintMethods.Where(m => m.IsSelected).Select(m => m.Name).SequenceEqual(picked),
                  string.Join(", ", b.PrintMethods.Where(m => m.IsSelected).Select(m => m.Name)));
            Check($"{L}: snapshot keeps pictures and text boxes", (b.IsFlags ? b.Workspace : b.FrontImages).Items.Count == 1 && b.Back.Items.Count == 1
                  && b.Back.Items[0].Text == "BACK NOTE", "");
            if (a.IsBottoms) Check($"{L}: snapshot keeps optional sizes", b.IncludeExtraSizes && b.OptionalSizes[0].Label == "5XL" && b.OptionalSizes[0].Quantity == 2, "");
            if (a.IsFlags) Check($"{L}: snapshot keeps flag sizes", b.FlagUnit == "in" && b.FlagTotal == 4 && b.FlagSizes[0].WidthText == "3", "");
            if (a.IsTopLike) Check($"{L}: snapshot keeps piping", b.HasPiping && b.PipingText == "WHITE PIPING", "");
            a.Detach(); b.Detach();
        }
    }

    /// <summary>Marketing sheet (v0.2): header fields filled by Marketing except the order number (Order Clerk only), phone under
    /// the customer, Price + Advance before Flip, no Print / PDF, Submit needs the server.</summary>
    private static void PromoMarketing(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Tops);
        o.OrderNumber = ""; o.Mode = SheetMode.Marketing;
        var live = Host(o);
        Pump();
        var texts = Texts(live);
        Check("marketing: header fields shown (delivery, name, customer, coordinator)", IsShown(Find<FrameworkElement>(live, "CoordinatorCombo")), "");
        Check("marketing: only the Order Clerk gives order numbers", o.OrderNumberLocked && texts.Any(t => t.Contains("given by the Order Clerk")), string.Join(" | ", texts.Take(8)));
        Check("marketing: phone line under the customer", IsShown(Find<FrameworkElement>(live, "PhoneBox")), "");
        Check("marketing: status shown", texts.Any(t => t.Contains("not sent yet")), "");
        Check("marketing: no Customer No column any more", !texts.Contains("Customer No"), "");
        Check("marketing: price and advance shown", texts.Contains("Price") && texts.Any(t => t.Contains("Advance")), "");
        o.SubmitCommand.Execute(null); Pump();
        Check("marketing: submit offline keeps the sheet open (nothing lost)", o.IsEditable, "");
        o.SetEditable(false); Pump();
        Check("marketing: never Print / PDF", !IsShown(Find<FrameworkElement>(live, "PrintButton")) && !IsShown(Find<FrameworkElement>(live, "PdfButton")), "");
        o.SetEditable(true);
        o.AdvanceCommand.Execute(null); Pump();
        Check("marketing: advance sheet replaces the front", o.IsAdvanceSide && !o.IsFrontSide && Texts(live).Contains("ADVANCE PAYMENT"), "");
        o.Advance.Items.Add(CanvasItem.NewText("PAID 50%", 10, 10));
        var adv = o.CaptureAdvance(AssetStore.Register);
        Check("marketing: advance sheet saved", adv.Items.Count == 1 && adv.Items[0].Text == "PAID 50%", "");
        bool frontWhilePrinting = o.RenderAs(false, () => o.IsFrontSide && !o.IsAdvanceSide);
        Check("marketing: advance sheet never printed (print / PDF draw the front)", frontWhilePrinting && o.IsAdvanceSide, "");
        o.FlipCommand.Execute(null); Pump();
        Check("marketing: flip from advance goes to the front", o.IsFrontSide, "");
        Close(live, o);
    }

    /// <summary>Order Clerk review of a submitted Marketing order: Approve / Decline instead of Submit.</summary>
    private static void PromoReview(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Tops);
        o.Mode = SheetMode.ClerkReview; o.CloudId = Guid.NewGuid().ToString(); o.CloudStatus = "submitted";
        var live = Host(o);
        Pump();
        var texts = Texts(live);
        Check("review: approve and decline shown", texts.Any(t => t.Contains("Approve")) && texts.Any(t => t.Contains("Decline")), "");
        Check("review: submit hidden", !texts.Any(t => t.Contains("Submit")), "");
        Check("review: header fields shown for the clerk", IsShown(Find<FrameworkElement>(live, "CoordinatorCombo")), "");
        Check("review: no confirmation before approval", !o.ShowShareConfirmation, "");
        o.OrderNumber = "4321"; o.OrderName = "HASINI TOURS"; o.DeliveryDate = new DateTime(2026, 12, 5); o.OrderDate = new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
        o.CloudStatus = "approved"; o.SetEditable(false); Pump();
        Check("review: approved order shows Print / PDF", IsShown(Find<FrameworkElement>(live, "PrintButton")), "");
        Check("review: share order confirmation shown after approval", o.ShowShareConfirmation && Texts(live).Any(t => t.Contains("Share Order Confirmation")), "");
        var msg = o.ConfirmationText;
        Check("confirmation: message filled from the order", msg.StartsWith("*Order confirmed!*") && msg.Contains("Order number: 4321") && msg.Contains("Order name: HASINI TOURS")
              && msg.Contains("Order date: 29-Nov-2026") && msg.Contains("Delivery date: 05-Dec-2026") && msg.EndsWith("Thank you,\n*promotees*"), msg);
        o.CustomerNumber = ""; Pump();
        Check("review: empty phone line hidden on the finished sheet", !o.ShowPhoneLine, "");
        o.CustomerNumber = "0771234567"; Pump();
        Check("review: phone shown under the customer on the finished sheet", o.ShowPhoneLine && IsShown(Find<FrameworkElement>(live, "PhoneBox")), "");
        Close(live, o);
    }

    private static void PromoWorkflow()
    {
        var pm = Workflow.Preset("production_manager", "PM");
        var press = Workflow.Preset("pressing", "Press");
        var afterPrint = Workflow.DoneFromCurrent("fabric_cutting", "in_production");
        Check("workflow: pressing can be done while fabric & cutting is open", Workflow.CanComplete(press, "sublimation_pressing", afterPrint, "in_production", out _), "");
        Check("workflow: pressing completes fabric & cutting", Workflow.Completes("sublimation_pressing", afterPrint).Contains("fabric_cutting"), "");
        var all7 = Workflow.DoneFromCurrent("final_approval", "awaiting_final");
        Check("workflow: production manager gives the final OK", Workflow.CanComplete(pm, "final_approval", all7, "awaiting_final", out _), "");
        // v0.2: final approval can be given to anyone (e.g. the Order Clerk)
        var clerk = Workflow.Preset("order_clerk", "Clerk");
        clerk.StagePermissions = Workflow.CleanPermissions("order_clerk", new[] { "final_approval" });
        Check("workflow: final approval can be given to the Order Clerk", Workflow.CanComplete(clerk, "final_approval", all7, "awaiting_final", out _), "");

        // v0.2: workflows per order type
        var stages = Workflow.Stages.Select(x => new StageDef { Key = x.Key, Name = x.Name, Seq = x.Seq, Skippable = x.Skippable }).ToList();
        Workflow.LoadCatalog(stages, new[]
        {
            new WorkflowDef { Key = "full", Name = "T-Shirt / Jacket", Stages = Workflow.Stages.Select(x => x.Key).ToList(), OrderTypes = new() { "tshirt" }, Sort = 10 },
            new WorkflowDef { Key = "cut_print", Name = "Cut and Print", OrderTypes = new() { "cutprint" }, CompleteWithStage = "sublimation_pressing", Sort = 20,
                              Stages = new() { "order_received", "design", "printing", "fabric_cutting", "sublimation_pressing", "final_approval" } },
            new WorkflowDef { Key = "print_press", Name = "Print and Press", OrderTypes = new() { "printpress" }, CompleteWithStage = "sublimation_pressing", Sort = 30,
                              Stages = new() { "order_received", "design", "printing", "sublimation_pressing", "final_approval" } },
        });
        Check("workflow: cut and print type uses its workflow", Workflow.ForOrderType("cutprint")?.Key == "cut_print", "");
        Check("workflow: unknown type uses the full workflow", Workflow.ForOrderType("dtf")?.Key == "full", "");
        var pp = Workflow.FindWorkflow("print_press")!.Stages;
        var row = new OrderRow { WorkflowKey = "print_press", WorkflowStages = pp, CurrentStage = "sublimation_pressing", ProductionStatus = "in_production", Status = "approved" };
        var item = new ProgressItem(row, press, DateTime.Today);
        Check("workflow: print and press shows only its 5 sections", item.Segments.Count == 5 && item.StepText == "4 / 5", item.StepText);
        Check("workflow: pressing's Done completes a print and press order", item.CanAct && item.AlsoCompletes.Contains("final_approval"), string.Join(",", item.AlsoCompletes));
        var cp = Workflow.FindWorkflow("cut_print")!.Stages;
        var cpRow = new OrderRow { WorkflowKey = "cut_print", WorkflowStages = cp, CurrentStage = "fabric_cutting", ProductionStatus = "in_production", Status = "approved" };
        var cpItem = new ProgressItem(cpRow, press, DateTime.Today);
        Check("workflow: cut and print - pressing completes cutting and the order", cpItem.ActionStage == "sublimation_pressing"
              && cpItem.AlsoCompletes.Contains("fabric_cutting") && cpItem.AlsoCompletes.Contains("final_approval"), string.Join(",", cpItem.AlsoCompletes));
        var old = new OrderRow { CurrentStage = "design", ProductionStatus = "in_production", Status = "approved" };
        Check("workflow: orders from v0.1 keep all 8 sections", new ProgressItem(old, null, DateTime.Today).Segments.Count == 8, "");

        // v0.2: order history (old PDF names) and the duplicate-tab fix
        Check("archive: old PDF name gives number and name", OrderArchive.ParseName("Order_1234_HASINI_TOURS") == ("1234", "HASINI TOURS"), "");
        var tabs = new System.Collections.ObjectModel.ObservableCollection<OrderViewModel>();
        var view = new System.Windows.Data.ListCollectionView(tabs) { Filter = x => x is OrderViewModel t && !t.IsMarketingSheet };
        var one = NewOrder(SettingsService.Instance, SheetLayout.Tops);
        tabs.Add(one);
        Check("tabs: a new order appears as one tab", view.Count == 1, view.Count.ToString());
        one.Detach();
    }

    /// <summary>v0.2: opening the main window offline makes exactly one first tab, and a new order makes exactly one more.</summary>
    private static void PromoTabs()
    {
        var vm = new MainViewModel();
        int first = vm.TabsView.Cast<object>().Count();
        Check("tabs: start with one order sheet", first == 1 && vm.Tabs.Count == 1, $"{first} / {vm.Tabs.Count}");
        Thread.Sleep(600);
        vm.NewOrderCommand.Execute(SettingsService.Instance.OrderTypes[0]);
        vm.NewOrderCommand.Execute(SettingsService.Instance.OrderTypes[0]);      // a double click
        int after = vm.TabsView.Cast<object>().Count();
        Check("tabs: a new order (even double-clicked) adds exactly one tab", after == 2 && vm.Tabs.Count == 2, $"{after} / {vm.Tabs.Count}");
        Check("tabs: only the selected sheet is shown", vm.Tabs.Count(t => t.IsSelectedTab) == 1 && vm.SelectedTab?.IsSelectedTab == true, "");
        vm.Stop();
        foreach (var t in vm.Tabs) t.Detach();
    }
}
