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

    /// <summary>Marketing sheet: no order header fields, Price + Advance before Flip, no Print / PDF, Submit needs the server.</summary>
    private static void PromoMarketing(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Tops);
        o.OrderNumber = ""; o.Mode = SheetMode.Marketing;
        var live = Host(o);
        Pump();
        var texts = Texts(live);
        Check("marketing: order header fields hidden", Find<FrameworkElement>(live, "CoordinatorCombo") is var c && !IsShown(c), "");
        Check("marketing: marketing bar shown", texts.Any(t => t.Contains("MARKETING ORDER")), string.Join(" | ", texts.Take(8)));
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
        o.CloudStatus = "approved"; o.SetEditable(false); Pump();
        Check("review: approved order shows Print / PDF", IsShown(Find<FrameworkElement>(live, "PrintButton")), "");
        Close(live, o);
    }

    private static void PromoWorkflow()
    {
        var pm = Workflow.Preset("production_manager", "PM");
        var press = Workflow.Preset("pressing", "Press");
        var afterPrint = Workflow.DoneFromCurrent("fabric_cutting", "in_production");
        Check("workflow: pressing can be done while fabric & cutting is open", Workflow.CanComplete(press, "sublimation_pressing", afterPrint, "in_production", out _), "");
        Check("workflow: pressing completes fabric & cutting", Workflow.Completes("sublimation_pressing", afterPrint).Contains("fabric_cutting"), "");
        Check("workflow: production manager only has its four sections",
              Workflow.CleanPermissions("production_manager", Workflow.Stages.Select(x => x.Key)).SequenceEqual(Workflow.ProductionManagerStages), "");
        Check("workflow: final approval only by the production manager",
              !Workflow.CleanPermissions("design", new[] { "final_approval" }).Any(), "");
        var all7 = Workflow.DoneFromCurrent("final_approval", "awaiting_final");
        Check("workflow: production manager gives the final OK", Workflow.CanComplete(pm, "final_approval", all7, "awaiting_final", out _), "");
    }
}
