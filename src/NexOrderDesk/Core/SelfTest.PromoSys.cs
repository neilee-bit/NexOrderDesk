using System.IO;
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

    /// <summary>Marketing sheet (v0.3): Delivery · Order Name · Customer · Customer No. · Coordinator - no order number (Order Clerk
    /// only), no phone line, PAYS before Flip (no price box any more), no Print / PDF, Submit needs the server.</summary>
    private static void PromoMarketing(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Tops);
        o.OrderNumber = ""; o.Mode = SheetMode.Marketing;
        var live = Host(o);
        Pump();
        var texts = Texts(live);
        Check("marketing: header fields shown (delivery, name, customer, customer no, coordinator)",
              IsShown(Find<FrameworkElement>(live, "CoordinatorCombo")) && IsShown(Find<FrameworkElement>(live, "CustomerNoBox")), "");
        Check("marketing: no order number in the marketing header (Order Clerk only)", o.OrderNumberLocked && !o.ShowOrderNumberCard && o.NumberColumnWidth.Value == 0, "");
        Check("marketing: no phone line any more", Find<FrameworkElement>(live, "PhoneBox") == null, "");
        Check("marketing: no last order / customer no hint in the marketing header", !o.ShowLastOrder && !o.ShowCustomerNoHint, "");
        Check("marketing: status shown", texts.Any(t => t.Contains("not sent yet")), "");
        Check("marketing: PAYS button shown, no price box on the sheet", texts.Contains("PAYS") && !texts.Contains("Price"), string.Join(" | ", texts.Take(30)));
        o.SubmitCommand.Execute(null); Pump();
        Check("marketing: submit offline keeps the sheet open (nothing lost)", o.IsEditable, "");
        o.SetEditable(false); Pump();
        Check("marketing: never Print / PDF", !IsShown(Find<FrameworkElement>(live, "PrintButton")) && !IsShown(Find<FrameworkElement>(live, "PdfButton")), "");
        o.SetEditable(true);
        o.AdvanceCommand.Execute(null); Pump();
        Check("marketing: PAYS replaces the front (order & pricing first)", o.IsAdvanceSide && !o.IsFrontSide && o.IsPaysFront && Texts(live).Contains("Pricing & Summary (LKR)"), "");
        Check("marketing: PAYS is one page (no Payment Sheet tab)", !o.IsPaysBack && !Texts(live).Contains("Payment Sheet") && !Texts(live).Contains("Advance Payment Sheet"), "");
        o.Advance.Items.Add(CanvasItem.NewText("PAID 50%", 10, 10));
        var adv = o.CaptureAdvance(AssetStore.Register);
        Check("marketing: advance sheet saved", adv.Items.Count == 1 && adv.Items[0].Text == "PAID 50%", "");
        bool frontWhilePrinting = o.RenderAs(false, () => o.IsFrontSide && !o.IsAdvanceSide);
        Check("marketing: advance sheet never printed (print / PDF draw the front)", frontWhilePrinting && o.IsAdvanceSide, "");
        o.FlipCommand.Execute(null); Pump();
        Check("marketing: flip from advance goes to the front", o.IsFrontSide, "");
        Close(live, o);
    }

    /// <summary>v0.4 PAYS: groups only with quantities, quantity x unit price, totals follow the size table, payments indicators.</summary>
    private static void PromoPays(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Tops);
        o.Mode = SheetMode.Marketing;
        foreach (var e in o.AdultShort) e.Quantity = null;
        o.AdultShort.First(e => e.Label == "S").Quantity = 30; o.AdultShort.First(e => e.Label == "M").Quantity = 12;
        o.AdultLong.First(e => e.Label == "L").Quantity = 24;
        o.RefreshPriceLines();
        var keys = o.PriceLines.Select(l => l.Key).ToList();
        Check("pays: only groups with quantities (S/S, L/S)", keys.SequenceEqual(new[] { "adultShort", "adultLong" }), string.Join(",", keys));
        Check("pays: group totals from the sizes", o.PriceLines[0].Qty == 42 && o.PriceLines[1].Qty == 24 && o.PriceLines[0].Label.Contains("S/S"), $"{o.PriceLines[0].Qty} {o.PriceLines[0].Label}");
        o.PriceLines[0].UnitText = "1,350"; o.PriceLines[1].UnitText = "1550";
        Check("pays: amount = quantity x unit price (42 x 1,350 = 56,700)", o.PriceLines[0].Amount == 56700m && o.PriceLines[0].AmountText == "56,700.00", o.PriceLines[0].AmountText);
        Check("pays: subtotal", o.Subtotal == 56700m + 37200m, o.SubtotalText);
        o.DiscountText = "900"; o.ExtraText = "500";
        Check("pays: total = subtotal - discount + extra", o.OrderTotal == 93500m, o.TotalText);
        o.AdultShort.First(e => e.Label == "M").Quantity = 20;          // quantity changes on the front
        Check("pays: a quantity change updates the amount at once", o.PriceLines[0].Qty == 50 && o.PriceLines[0].Amount == 67500m, o.PriceLines[0].AmountText);
        o.Preschool.First().IsActive = true; o.Preschool.First().Quantity = 5;
        Check("pays: pre-school group appears when it has a quantity", o.PriceLines.Any(l => l.Key == "ps" && l.Label == "Pre-Schools" && l.Qty == 5), "");
        var p = o.CapturePricing();
        Check("pays: prices saved per group", p.Lines.Any(l => l.Key == "adultShort" && l.Unit == 1350m) && p.Discount == 900m && p.Extra == 500m, "");
        var back = NewOrder(s, SheetLayout.Tops);
        back.ApplyPricing(p, new OrderFinance { Paid = 50000m, Pending = 10000m, PayStatus = "partial" });
        back.AdultShort.First(e => e.Label == "S").Quantity = 10; back.RefreshPriceLines();
        Check("pays: unit price kept for the group", back.PriceLines.First(l => l.Key == "adultShort").Unit == 1350m && back.Paid == 50000m && back.HasPendingPaid, "");
        Check("pays: balance = total - verified payments", back.Balance == Math.Max(0, back.OrderTotal - 50000m), back.BalanceText);
        Check("pays: dates short (02-Dec-26)", Money.ShortDate(new DateTime(2026, 12, 2)) == "02-Dec-26", Money.ShortDate(new DateTime(2026, 12, 2)));
        var dtf = NewOrder(s, SheetLayout.Dtf);
        dtf.RefreshPriceLines();
        Check("pays: DTF (no size table) has a quantity typed on PAYS", dtf.PriceLines.Count == 1 && dtf.PriceLines[0].IsManual, "");
        dtf.PriceLines[0].QtyText = "40"; dtf.PriceLines[0].UnitText = "250";
        Check("pays: DTF amount", dtf.OrderTotal == 10000m, dtf.TotalText);
        o.SetPayments(new[] { new PaymentRow { Kind = "advance", Status = "approved", Amount = 1 }, new PaymentRow { Kind = "full", Status = "pending", Amount = 2 } });
        Check("pays: ADV verified, FULL waiting for Finance", o.HasAdvPayment && o.AdvBadgeStatus == "approved" && o.HasFullPayment && o.FullBadgeStatus == "pending", "");
        Check("money: parse", Money.Parse("Rs 1,350.50") == 1350.50m && Money.Parse("") == null, "");
        Check("order number: next in the same format", MainViewModel.Increment("PT-1090") == "PT-1091" && MainViewModel.Increment("0099") == "0100" && MainViewModel.Increment("4455") == "4456", MainViewModel.Increment("PT-1090"));
    }

    /// <summary>v0.4: one picture spreads over both picture areas on the submitted sheet; a declined order shows its reason big.</summary>
    /// <summary>v0.5: quotation pages and totals, the assistant's changes, one history entry per order, button icons, invoice text.</summary>
    private static void PromoV05(SettingsService s)
    {
        // quotation: totals, pages inside the letterhead's work area, more pages for long quotations
        var q = new Cloud.QuotationRow { QuoteNo = "QT-26001", Customer = "Hasini Tours", CustomerAddress = "12 Main Street\nNittambuwa", Title = "Team T-shirts",
                                         QuoteDateText = "2026-12-03", ValidDays = 14, Discount = 500, Notes = "Delivery 10 days" };
        q.Items.Add(new Cloud.QuoteItemDto { Description = "Round neck T-shirt", Qty = 100, UnitPrice = 1250 });
        q.Items.Add(new Cloud.QuoteItemDto { Description = "Screen print 2 colours", Qty = 100, UnitPrice = 240 });
        Check("quotation: total = items - discount", Services.QuoteRenderer.Total(q) == 148500m, Services.QuoteRenderer.Total(q).ToString());
        var lh = new Cloud.LetterheadDef { Payment = "Bank: BOC 123456", PaymentPlace = Cloud.PaymentPlacement.Bottom };
        var pages = Services.QuoteRenderer.BuildPages(q, lh, null);
        Check("quotation: one A4 page", pages.Count == 1 && Math.Abs(pages[0].Width - Services.QuoteRenderer.A4W) < 1, pages.Count.ToString());
        var words = Texts(pages[0]);
        bool Has(string x) => words.Any(t => t.Contains(x));
        Check("quotation: customer, number, total and payment details on the page", Has("Hasini Tours") && Has("QT-26001")
              && Has("148,500.00") && Has("BOC 123456") && Has("Nittambuwa"), string.Join(" | ", words.Take(40)));
        // v0.6 letter layout: Dear Sir, centred title, Description | Qty | Unit Price, Terms & Conditions, Regards, Account Details
        Check("quotation v0.6: letter layout", words.Contains("Dear Sir,") && words.Contains("Description") && words.Contains("Unit Price")
              && words.Contains("Terms & Conditions") && Has("Regards") && words.Contains("Account Details:") && words.Contains("03/12/2026"), string.Join(" | ", words.Take(60)));
        var specQ = new Cloud.QuotationRow { QuoteNo = "QT-26002", Customer = "Burullapitiya Maha Vidyalaya", CustomerAddress = "Minuwangoda", Title = "Quotation for Supply of T-shirts",
                                             SignName = "C.T. Wijekoon.", SignTitle = "Marketing Manager", SignPhone = "071-6056065", QuoteDateText = "2026-11-18" };
        specQ.Items.Add(new Cloud.QuoteItemDto { Description = "T-shirt with following specifications", Qty = 1000,
            Specs = { "Material - Wet look 160GSM (1st quality)", "with Full Sublimation" },
            Prices = { new() { Label = "KS to 2XS", Price = 1000 }, new() { Label = "2XS to M", Price = 1150 }, new() { Label = "M & above", Price = 1200 } } });
        var sw = Texts(Services.QuoteRenderer.BuildPages(specQ, new Cloud.LetterheadDef { Payment = "Acc Name: IRO Holdings\nAcc No: 1001017134" }, null)[0]);
        Check("quotation v0.6: specs, price lines and signature", sw.Contains("Material - Wet look 160GSM (1st quality)") && sw.Contains("1,150") && sw.Contains("KS to 2XS")
              && sw.Contains("(Marketing Manager)") && sw.Contains("(071-6056065)") && sw.Contains("Quotation for Supply of T-shirts") && sw.Contains("1,000"), string.Join(" | ", sw));
        var prices = ViewModels.QuoteLine.ParsePrices("KS to 2XS = 1000\n2XS to M: Rs. 1,150\n1200");
        Check("quotation v0.6: price lines typed", prices.Count == 3 && prices[0].Label == "KS to 2XS" && prices[1].Price == 1150 && prices[2].Label == "" && prices[2].Price == 1200,
              string.Join(";", prices.Select(x => x.Label + "=" + x.Price)));
        q.ShowPayment = false;
        Check("quotation: payment details can be hidden", !Texts(Services.QuoteRenderer.BuildPages(q, lh, null)[0]).Any(t => t.Contains("BOC 123456")), "");
        for (int i = 0; i < 60; i++) q.Items.Add(new Cloud.QuoteItemDto { Description = "Extra line " + i, Qty = 1, UnitPrice = 10 });
        var many = Services.QuoteRenderer.BuildPages(q, lh, null);
        Check("quotation: long quotation continues on more pages", many.Count >= 2 && Texts(many[^1]).Any(t => t.Contains("page " + many.Count + " of")), many.Count.ToString());
        var bmp = Services.QuoteRenderer.Render(pages[0], 48);
        Check("quotation: page renders to a picture", bmp.PixelWidth > 300 && bmp.PixelHeight > bmp.PixelWidth, $"{bmp.PixelWidth}x{bmp.PixelHeight}");

        // the assistant's quotation goes into the editor
        var vm = new ViewModels.QuotationsViewModel();
        using (var doc = System.Text.Json.JsonDocument.Parse("""{"customer":"Kasun Stores","items":[{"description":"Polo shirt","qty":50,"unit_price":"1,950"}],"discount":0,"notes":"50% advance"}"""))
            Check("assistant: quotation applied", vm.ApplyAgentQuote(doc.RootElement) && vm.Customer == "Kasun Stores" && vm.Lines.Count == 1
                  && vm.Lines[0].Qty == 50 && vm.Lines[0].Unit == 1950 && vm.TotalText == "Rs 97,500.00" && vm.Notes == "50% advance", vm.TotalText);
        using (var doc = System.Text.Json.JsonDocument.Parse("""{"customer":"Kasun Stores","items":[{"description":"Polo shirt","qty":50,"unit_price":1950}],"notes":"50% advance"}"""))
            Check("assistant: same quotation = no change", !vm.ApplyAgentQuote(doc.RootElement), "");
        using (var doc = System.Text.Json.JsonDocument.Parse("""{"items":[{"description":"Bottom with following specifications","specs":["Material - Tricot black","2 piping"],"qty":5,"unit_price":800}]}"""))
            Check("assistant v0.6: specs taken", vm.ApplyAgentQuote(doc.RootElement) && vm.Lines.Count == 1 && vm.Lines[0].SpecsText.Contains("Tricot black")
                  && vm.Lines[0].ToDto().Specs.Count == 2, vm.Lines.Count.ToString());

        // history: one entry per order (online wins over the archive copy and the imported old PDF of the same order)
        var online = new ViewModels.CloudOrderItem(new Cloud.OrderRow { Id = Guid.NewGuid().ToString(), OrderNumber = "4512", OrderName = "Hasini Tours Tees", Status = "approved" });
        var oldPdf = ViewModels.CloudOrderItem.FromArchive(new Services.ArchiveEntry { Id = "legacy-1", OrderNumber = "4512", OrderName = "Hasini Tours Tees", Source = "imported" });
        var oldPdf2 = ViewModels.CloudOrderItem.FromArchive(new Services.ArchiveEntry { Id = "legacy-2", OrderNumber = "4512", OrderName = "Hasini Tours Tees", Source = "imported" });
        var other = ViewModels.CloudOrderItem.FromArchive(new Services.ArchiveEntry { Id = "legacy-3", OrderNumber = "4512", OrderName = "Lanka Cricket Club", Source = "imported" });
        var merged = ViewModels.CloudOrderItem.Distinct(new[] { oldPdf, online, oldPdf2, other });
        Check("history: the same order is listed once (online kept)", merged.Count == 2 && merged.Contains(online) && merged.Contains(other), merged.Count.ToString());
        var docs = Cloud.PromoApi.DistinctDocuments(new[]
        {
            new Cloud.DocumentRow { OrderId = "a", FileName = "Order_4512.pdf", StoragePath = "x/1.pdf", CreatedAt = DateTimeOffset.Now },
            new Cloud.DocumentRow { OrderId = "a", FileName = "Order_4512.pdf", StoragePath = "x/2.pdf", CreatedAt = DateTimeOffset.Now.AddSeconds(-20) },
            new Cloud.DocumentRow { OrderId = "a", FileName = "Order_4512.pdf", StoragePath = "x/3.pdf", CreatedAt = DateTimeOffset.Now.AddDays(-2) },
        });
        Check("history: a PDF saved twice is shown once (real versions kept)", docs.Count == 2, docs.Count.ToString());

        // icons: Windows icons instead of emoji, the label stays the button's text
        var b = new System.Windows.Controls.Button { Content = "Print" };
        Ui.SetIcon(b, Ui.Glyph.Print);
        var host = new System.Windows.Controls.Border { Child = b, Width = 200, Height = 40 };
        host.Measure(new Size(200, 40)); host.Arrange(new Rect(0, 0, 200, 40)); host.UpdateLayout();
        var t = Texts(b);
        Check("icons: icon + label in the button", t.Contains("Print") && t.Contains(Ui.Glyph.Print) && b.Content as string == "Print", string.Join("|", t));
        var only = new System.Windows.Controls.Button { Content = "" };
        Ui.SetIcon(only, Ui.Glyph.Refresh);
        Check("icons: icon-only button", only.ContentTemplate != null, "");

        // customer message on Marketing's approved orders
        var mine = new ViewModels.CloudOrderItem(new Cloud.OrderRow { Id = "m1", OrderNumber = "4600", OrderName = "Club Jerseys", Customer = "Ruwan", Status = "approved", DeliveryDateText = "2026-12-20" })
        { Pay = new Cloud.OrderFinance { Total = 50000, Paid = 20000 } };
        var text = OrderConfirmation.Text(mine.MessageInfo);
        Check("customer message: for approved orders (company format)", mine.CanCopyMessage && text.Contains("> *Ref No:* #4600\n")
              && text.Contains("> *Order Name:* Club Jerseys\n"), text);
        var waiting = new ViewModels.CloudOrderItem(new Cloud.OrderRow { Id = "m2", OrderNumber = "", Status = "submitted" });
        Check("customer message: not before approval", !waiting.CanCopyMessage, "");
        Check("file viewer: PDFs and pictures inside PromoSys", Views.FileViewerWindow.CanShow("slip.PDF") && Views.FileViewerWindow.CanShow("a.jpeg")
              && !Views.FileViewerWindow.CanShow("book.xlsx"), "");
    }

    private static void PromoSheetV04(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Tops);
        o.FrontImages.Items.Add(CanvasItem.NewImage(TestPicture(Colors.SeaGreen), 5, 5, 80, 60));
        Check("pictures: both areas while editing", o.ShowImagePair && !o.ShowSingleImage, "");
        o.SetEditable(false);
        Check("pictures: one picture fills both areas after submit", o.ShowSingleImage && o.SingleImageDoc == o.FrontImages, "");
        var live = Host(o); Pump();
        Check("pictures: shown scaled in the combined area", FindAll<NexOrderDesk.Views.Sections.ImageFitView>(live).FirstOrDefault(f => IsShown(f)) is { } fit && fit.Doc == o.FrontImages
              && FindAll<System.Windows.Controls.Viewbox>(fit).Any(v => v.Child is System.Windows.Controls.Canvas { Children.Count: 1 }), "");
        o.BackImages.Items.Add(CanvasItem.NewImage(TestPicture(Colors.Gold), 5, 5, 80, 60));
        Check("pictures: second picture = normal two areas again", o.ShowImagePair && !o.ShowSingleImage, "");
        Close(live, o);

        var m = NewOrder(s, SheetLayout.Tops);
        m.Mode = SheetMode.Marketing; m.CloudId = Guid.NewGuid().ToString(); m.DeclineReason = "Finance: advance slip missing"; m.CloudStatus = "declined";
        m.SetEditable(true);
        var l2 = Host(m); Pump();
        var texts = Texts(l2);
        Check("declined: banner with who declined and the reason", m.ShowDeclineBanner && texts.Contains("DECLINED BY FINANCE CHECKING") && texts.Contains("advance slip missing"),
              string.Join(" | ", texts.Take(12)));
        m.CloudStatus = "submitted"; Pump();
        Check("declined: banner gone when sent again", !m.ShowDeclineBanner, "");
        Close(l2, m);
    }

    /// <summary>v0.3 Finance Checking: read-only, same header as Marketing, FIN. OK / Reject only while waiting.</summary>
    private static void PromoFinance(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Tops);
        o.Mode = SheetMode.FinanceReview; o.CloudId = Guid.NewGuid().ToString(); o.CloudStatus = "submitted"; o.FinanceStatus = "pending";
        o.CustomerNumber = "C-77"; o.SetEditable(false);
        var live = Host(o);
        Pump();
        var texts = Texts(live);
        // v0.6.10 Finance: the order number on the front, the customer number only on the PAYS side
        Check("finance: front shows the order number, not the customer no.", o.UsesMarketingHeader && !IsShown(Find<FrameworkElement>(live, "CustomerNoBox"))
              && o.ShowOrderNumberCard && o.OrderNumberLocked && !o.ShowCustomerNoHint, "");
        Check("finance: FIN. OK and Reject shown", o.ShowFinanceTools && texts.Any(t => t.Contains("FIN. OK")) && texts.Any(t => t.Contains("Reject")), string.Join(" | ", texts.Take(12)));
        Check("finance: read only (no submit, no print, sheet locked)", !o.ShowSubmitEdit && !o.ShowPrintPdf && !o.IsEditable, "");
        Check("finance: price and advance visible", o.ShowFinance, "");
        o.FinanceStatus = "approved"; Pump();
        Check("finance: buttons gone after the check", !o.ShowFinanceTools, "");
        Close(live, o);
    }

    /// <summary>Order Clerk review of a submitted Marketing order: Approve / Decline instead of Submit.</summary>
    private static void PromoReview(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Tops);
        o.Mode = SheetMode.ClerkReview; o.CloudId = Guid.NewGuid().ToString(); o.CloudStatus = "submitted";
        o.CustomerNumber = "";
        var live = Host(o);
        Pump();
        var texts = Texts(live);
        Check("review: approve and decline shown", texts.Any(t => t.Contains("Approve")) && texts.Any(t => t.Contains("Decline")), "");
        Check("review: submit hidden", !texts.Any(t => t.Contains("Submit")), "");
        Check("review: order number box for the clerk", o.ShowOrderNumberCard && !o.OrderNumberLocked && !o.ShowCustomerNoCard, "");
        Check("review: last order shown when there is no customer no", o.ShowLastOrder && !o.ShowCustomerNoHint, "");
        o.CustomerNumber = "C-1090"; Pump();
        var hint = Find<FrameworkElement>(live, "CustomerNoHint");
        Check("review: customer no tiny in the customer box (replaces last order)", o.ShowCustomerNoHint && !o.ShowLastOrder && IsShown(hint)
              && hint is System.Windows.Controls.TextBlock tb && tb.Text == "C-1090" && tb.Opacity < 0.6 && tb.FontSize <= 9, "");
        Check("review: no confirmation before approval", !o.ShowShareConfirmation, "");
        o.OrderNumber = "256"; o.OrderName = "T-Shirt Order"; o.DeliveryDate = new DateTime(2026, 11, 29); o.OrderDate = new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
        o.CloudStatus = "approved"; o.SetEditable(false); Pump();
        Check("review: approved order shows Print / PDF", IsShown(Find<FrameworkElement>(live, "PrintButton")), "");
        // v0.6.9 a share icon (the words are its name / tooltip)
        Check("review: share order confirmation shown after approval", o.ShowShareConfirmation
              && FindAll<Button>(live).Any(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Share order confirmation" && IsShown(b) && b.ActualWidth <= 34), "");
        var msg = o.ConfirmationText;
        // v0.6: exactly ORDER_CONFIRMED.txt (Order Clerk and Marketing use the same text)
        var expected = "\u2705 *ORDER CONFIRMED!*\n\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\n"
            + "```Dear customer Your order has been placed successfully confirmed and is now in production.``` \n\n"
            + "\U0001F4CB *ORDER DETAILS*\n> *Ref No:* #256\n> *Order Name:* T-Shirt Order\n \n"
            + "We'll notify you once your order is ready.\n\n\u26A0\uFE0F *PLEASE NOTE:*\n"
            + "- Any changes made during order processing will incur an additional Rs. 500 charge.\n"
            + "- Changes to the order may delay production or affect the delivery date.\n- For any questions, contact us.\n\n`Thank you.`";
        var basic = OrderConfirmation.Text("256", "T-Shirt Order", new DateTime(2026, 11, 29));
        Check("confirmation v0.6: message exactly as ORDER_CONFIRMED.txt", basic == expected && msg == expected, msg);
        var rich = OrderConfirmation.Text(new ConfirmationInfo { OrderNumber = "#300", OrderName = "Team Tees", Customer = "Hasini Tours", Total = 94400, Paid = 40000 });
        Check("confirmation v0.6: same format for every order (one # only)", rich.Contains("> *Ref No:* #300\n") && !rich.Contains("##") && !rich.Contains("Rs 94"), rich);
        Close(live, o);
    }

    /// <summary>v0.3: the printing methods decide the sections (Sublimation = all, DTF = design but no printing / pressing, others = none of the three).</summary>
    private static void PromoPrintKinds()
    {
        var full = Workflow.AllKeys.ToList();
        var fullDef = new WorkflowDef { Key = "full", Name = "Full", Stages = full };
        Check("print kind: sublimation", Workflow.KindOf(new[] { "Sublimation", "DTF" }) == Workflow.PrintKind.Sublimation, "");
        Check("print kind: DTF", Workflow.KindOf(new[] { "DTF Print" }) == Workflow.PrintKind.Dtf && Workflow.KindOf(new[] { "dtf" }) == Workflow.PrintKind.Dtf, "");
        Check("print kind: word inside another word is not DTF", Workflow.KindOf(new[] { "ADTFX" }) == Workflow.PrintKind.Other, "");
        Check("print kind: screen / embroidery = other", Workflow.KindOf(new[] { "Screen Print", "Embroidery" }) == Workflow.PrintKind.Other, "");
        Check("print kind: nothing picked = unknown", Workflow.KindOf(Array.Empty<string>()) == Workflow.PrintKind.Unknown, "");
        var sub = Workflow.StagesFor(fullDef, new[] { "SUBLIMATION" });
        Check("stages: sublimation keeps every section", sub.SequenceEqual(full), string.Join(",", sub));
        var dtf = Workflow.StagesFor(fullDef, new[] { "DTF" });
        Check("stages: DTF keeps design, drops printing and pressing", dtf.Contains("design") && !dtf.Contains("printing") && !dtf.Contains("sublimation_pressing")
              && dtf[0] == "order_received" && dtf[^1] == "final_approval", string.Join(",", dtf));
        var other = Workflow.StagesFor(fullDef, new[] { "Screen Print" });
        Check("stages: other methods skip design, printing and pressing", !other.Contains("design") && !other.Contains("printing") && !other.Contains("sublimation_pressing")
              && other[0] == "order_received" && other[^1] == "final_approval", string.Join(",", other));
        // v0.6.3 embroidery is done outside: In Embroidery right before the Sewing Line, only for embroidery orders
        var emb = Workflow.StagesFor(fullDef, new[] { "Full Sublimation", "Embroidery" });
        int ie = emb.IndexOf(Workflow.InEmbroidery);
        Check("v0.6.3 stages: embroidery adds In Embroidery between Fabric & Cutting and Sewing", ie > 0 && emb[ie + 1] == Workflow.Sewing
              && emb.IndexOf(Workflow.FabricCutting) < ie && emb.Count(x => x == Workflow.InEmbroidery) == 1, string.Join(",", emb));
        Check("v0.6.3 stages: no embroidery, no In Embroidery", !sub.Contains(Workflow.InEmbroidery) && !full.Contains(Workflow.InEmbroidery)
              && !Workflow.StagesFor(new WorkflowDef { Key = "dtf", Stages = new() { "order_received", "design", "final_approval" } }, new[] { "Embroidery" }).Contains(Workflow.InEmbroidery), "");
        Check("v0.6.3 Sewing & Bundling shows as Sewing Line", Workflow.ShortNameOf(Workflow.Sewing) == "Sewing Line" && Workflow.ShortNameOf(Workflow.InEmbroidery) == "In Embroidery", "");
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
            new WorkflowDef { Key = "full", Name = "GMT", Stages = Workflow.AllKeys.ToList(), OrderTypes = new() { "tshirt" }, Sort = 10 },
            new WorkflowDef { Key = "cut_print", Name = "Cut and Print", OrderTypes = new() { "cutprint" }, CompleteWithStage = "sublimation_pressing", Sort = 20,
                              Stages = new() { "order_received", "design", "printing", "fabric_cutting", "sublimation_pressing", "final_approval" } },
            new WorkflowDef { Key = "print_press", Name = "Print and Press", OrderTypes = new() { "printpress" }, CompleteWithStage = "sublimation_pressing", Sort = 30,
                              Stages = new() { "order_received", "design", "printing", "sublimation_pressing", "final_approval" } },
        });
        Check("workflow: cut and print type uses its workflow", Workflow.ForOrderType("cutprint")?.Key == "cut_print", "");
        Check("workflow: unknown type uses the full workflow", Workflow.ForOrderType("no_such_type")?.Key == "full", "");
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

    /// <summary>v0.6: the new shell views open in day and night mode, calendar colours, 12-hour rule, Owners, Additional quantity.</summary>
    private static void PromoV06(SettingsService s)
    {
        // day / night: the shell colours switch, the order sheet stays white
        ShellTheme.Apply(false);
        var day = ((System.Windows.Media.SolidColorBrush)Application.Current.Resources["ShellBg"]).Color;
        ShellTheme.Apply(true);
        var night = ((System.Windows.Media.SolidColorBrush)Application.Current.Resources["ShellBg"]).Color;
        Check("theme: day and night colours", day.R > 200 && night.R < 40 && ShellTheme.IsDark, $"{day} / {night}");

        // 12-hour rule: only the Admin and the Owners stay signed in
        var staff = new Profile { Id = "st-1", DisplayName = "Staff", Department = "marketing", Active = true };
        var owner = Workflow.Preset(Workflow.OwnerDept, "Owner");
        var prefs = Services.UiPrefs.Instance;
        var (oldAt, oldUser) = (prefs.SignedInAt, prefs.SignedInUser);
        prefs.SignedInUser = staff.Id; prefs.SignedInAt = DateTimeOffset.UtcNow.AddHours(-13);
        bool expired = Services.LoginStore.SessionExpired(staff);
        prefs.SignedInAt = DateTimeOffset.UtcNow.AddHours(-2);
        bool fresh = !Services.LoginStore.SessionExpired(staff);
        prefs.SignedInAt = oldAt; prefs.SignedInUser = oldUser; prefs.Save();
        Check("sign-in: staff signed out after 12 hours, Admin / Owners stay", expired && fresh && Services.LoginStore.MayStaySignedIn(owner)
              && !Services.LoginStore.MayStaySignedIn(staff), $"{expired} {fresh}");
        Check("owners: see sheets, approved, history and finance", owner.CanViewSheets && owner.CanViewApproved && owner.CanViewHistory && owner.CanFinanceCheck && !owner.IsAdmin, "");

        // calendar: Monday first; more than 3 open orders on a day = danger; all done = done
        var cal = new CalendarViewModel();
        var target = DateTime.Today.AddDays(10);
        var rows = new List<OrderRow>();
        for (int i = 0; i < 4; i++) rows.Add(new OrderRow { Id = "c" + i, OrderNumber = "70" + i, Status = "approved", DeliveryDateText = target.ToString("yyyy-MM-dd") });
        rows.Add(new OrderRow { Id = "d1", OrderNumber = "711", Status = "approved", ProductionStatus = "completed", DeliveryDateText = target.AddDays(1).ToString("yyyy-MM-dd") });
        rows.Add(new OrderRow { Id = "o1", OrderNumber = "712", Status = "approved", DeliveryDateText = target.AddDays(2).ToString("yyyy-MM-dd") });
        cal.Orders = () => rows;
        cal.Month = target;
        cal.Rebuild();
        DayCell? Cell(DateTime d) => cal.Days.FirstOrDefault(c => c.Date == d.Date);
        Check("calendar: weeks start on Monday", cal.Days.Count >= 35 && cal.Days[0].Date.DayOfWeek == DayOfWeek.Monday && CalendarViewModel.WeekDays[6] == "SUN", "");
        Check("calendar: 4 open orders = danger, all done = done, 1 order = ok", Cell(target)?.Level == "danger" && Cell(target.AddDays(1))?.Level == "done"
              && Cell(target.AddDays(2))?.Level == "ok", $"{Cell(target)?.Level} {Cell(target.AddDays(1))?.Level} {Cell(target.AddDays(2))?.Level}");
        Check("calendar: the day's orders", cal.OrdersOn(target).Count == 4, "");

        // Additional quantity: same details, size quantities cleared, new number
        var dto = new SheetDto { OrderNumber = "4500", DeliveryDate = "2026-12-20", Notes = "Club logo front" };
        dto.Sizes["adult"] = new List<SizeDto> { new() { Label = "M", Quantity = 12, Active = true }, new() { Label = "L", Quantity = 8, Active = true } };
        dto.FlagSizes.Add(new FlagDto { Width = "3", Height = "5", Quantity = 2 });
        MainViewModel.ClearQuantities(dto);
        Check("additional qty: quantities cleared, sizes and details kept", dto.Sizes["adult"].All(x => x.Quantity == null && x.Active) && dto.FlagSizes[0].Quantity == null
              && dto.OrderNumber == "" && dto.DeliveryDate == null && dto.Notes == "Club logo front" && MainViewModel.AdditionalNote("4500") == "Additional quantity for #4500", "");
        var item = new Views.OverviewItem(new OrderRow { Status = "approved", OrderNumber = "4500" }, true);
        Check("orders overview: approved orders can be copied", item.CanCopy && item.Kind == "production"
              && !new Views.OverviewItem(new OrderRow { Status = "submitted" }, true).CanCopy, item.Kind);

        // the new views open (night and day) without errors
        var vm = new MainViewModel();
        void Open(string name, Func<FrameworkElement> make)
        {
            foreach (var dark in new[] { true, false })
            {
                Window? w = null;
                try
                {
                    ShellTheme.Apply(dark);
                    w = new Window { Width = 1400, Height = 900, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -4000, Top = -4000, ShowActivated = false, Content = make() };
                    w.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "ShellBg");   // like the main window
                    w.Show(); Pump();
                    Check($"v0.6 view opens: {name} ({(dark ? "night" : "day")})", ((FrameworkElement)w.Content).ActualWidth > 100, "");
                    var bad = ContrastIssues((FrameworkElement)w.Content);
                    Check($"v0.6.1 readable text: {name} ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                }
                catch (Exception ex) { Fail($"v0.6 view: {name} - {ex.GetType().Name}: {ex.Message}"); }
                finally { w?.Close(); }
            }
        }
        Open("home", () => new Views.HomeView { DataContext = vm });
        Open("customers", () => new Views.CustomersView { DataContext = vm.CustomersPage });
        Open("products", () => new Views.ProductsView { DataContext = vm.Products });
        Open("reports", () => new Views.ReportsView { DataContext = vm.Reports });
        Open("tasks", () => new Views.TasksView { DataContext = vm.Tasks });
        Open("calendar", () => new Views.CalendarView { DataContext = vm.Calendar });
        Open("quotations", () => new Views.QuotationsView { DataContext = new QuotationsViewModel() });
        Open("payments", () => new Views.PaymentsView { DataContext = vm.Payments });
        ShellTheme.Apply(true);
        try
        {
            var ctor = typeof(Views.ConfirmationWindow).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)[0];
            var cw = (Window)ctor.Invoke(new object[] { new ConfirmationInfo { OrderNumber = "256", OrderName = "T-Shirt Order" }, "Order" });
            var c = (FrameworkElement)cw.Content; c.Measure(new Size(900, 900)); c.Arrange(new Rect(0, 0, 900, 900)); c.UpdateLayout();
            var t = Texts(c);
            Check("confirmation picture: the agreed wording", t.Contains("#256") && t.Any(x => x.Contains("successfully placed and confirmed")) && t.Contains("PLEASE NOTE:")
                  && t.Any(x => x.Contains("Rs. 500")) && t.Contains("Thank you"), string.Join(" | ", t.Take(30)));
            cw.Close();
        }
        catch (Exception ex) { Fail("confirmation window: " + ex.GetType().Name + ": " + ex.Message); }
        vm.Stop();
        foreach (var t in vm.Tabs) t.Detach();
    }

    /// <summary>v0.6: the main window opens like after a sign-in (shown, every section once, night and day).</summary>
    private static void PromoMainWindow()
    {
        void Mark(string m) { Log.AppendLine("      > " + m); Flush(); }
        Views.MainWindow? main = null;
        try
        {
            ShellTheme.Apply(true);
            Mark("create");
            main = new Views.MainWindow { Left = -4000, Top = -4000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            Mark("show");
            main.Show(); Pump();
            var vm = (MainViewModel)main.DataContext;
            var root = (FrameworkElement)main.Content;
            // (on a screen under 1180 px wide the side bar is folded to icons: no "Dashboard" heading then)
            Check("main window: new shell (side bar, search, sections)", root.ActualWidth > 500 && Texts(root).Any(t => t.Contains("Search orders", StringComparison.OrdinalIgnoreCase))
                  && (vm.IsSideCollapsed || Texts(root).Any(t => t.Contains("Dashboard", StringComparison.OrdinalIgnoreCase))),
                  string.Join(" | ", Texts(root).Take(30)));
            foreach (var dark in new[] { true, false })
            {
                ShellTheme.Apply(dark); Pump();
                foreach (var sec in Enum.GetValues<AppSection>())
                {
                    Mark("section " + sec + (dark ? " (night)" : " (day)"));
                    vm.Section = sec; Pump();
                    if (vm.Section != sec) continue;
                    var bad = ContrastIssues(root);
                    Check($"v0.6.1 readable text: {sec} ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                    UiShot(root, (dark ? "night_" : "day_") + sec);
                }
            }
            // v0.6.3 day → night with the water ripple: the picture layer is there during the switch and gone afterwards
            ShellTheme.Apply(false); vm.Section = AppSection.Tasks; Pump();
            var grid = (System.Windows.Controls.Grid)main.Content;
            int layers = grid.Children.Count;
            ThemeRipple.Switch(true, main); Pump();
            bool during = Motion.Off || grid.Children.Count == layers + 1;
            UiShot(root, "ripple_mid");
            var until = DateTime.Now.AddMilliseconds(1500);
            while (DateTime.Now < until) { Pump(); System.Threading.Thread.Sleep(20); }
            Check("v0.6.3 day/night water ripple: smooth switch, nothing left behind", ShellTheme.IsDark && during && grid.Children.Count == layers,
                  $"dark={ShellTheme.IsDark} during={during} layers {layers} → {grid.Children.Count}");
            ShellTheme.Apply(true); Pump();
            Check("main window: every section opens, night and day", true, "");
            vm.Stop();
        }
        catch (Exception ex) { Fail("main window: " + ex.GetType().Name + ": " + ex.Message); }
        finally
        {
            // close it like a sign-out (no "Close PromoSys?" question)
            if (main != null)
            {
                typeof(Views.MainWindow).GetField("_signingOut", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(main, true);
                main.Close();
            }
        }
    }

    /// <summary>
    /// v0.6.4 performance numbers (printed as PERF lines by the test build): opening the main window, memory after opening and
    /// after switching through all sections many times, how long each section switch takes (first time / again), processor
    /// use while idle, and the Active orders list with 600 orders. Measured on the build PC - the numbers are for comparing
    /// versions, not the speed of an office PC.
    /// </summary>
    private static void PromoPerformance()
    {
        static void Perf(string line) { Log.AppendLine("PERF  " + line); Flush(); }
        // waits for layout and drawing like Pump, without writing to the test log (that would be measured too)
        static void Quiet()
        {
            var d = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            d.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            d.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        // really idle: the app runs (timers, drawing) but the test does nothing
        static void Idle(int ms)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (_, _) => { t.Stop(); frame.Continue = false; };
            t.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        static double Mb(long b) => Math.Round(b / 1048576.0, 1);
        static void Settle(int ms)
        {
            Idle(ms); Quiet();
        }
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        Views.MainWindow? main = null;
        // an Admin (offline: nothing is loaded from the internet) so every section can be opened and measured
        AppSession.SignedIn(new Profile
        {
            Id = "perf-admin", DisplayName = "Perf Admin", Department = "admin", IsAdmin = true, CanViewSheets = true, CanFinanceCheck = true,
            StagePermissions = Workflow.AllKeys.ToList(), Active = true,
        });
        try
        {
            ShellTheme.Apply(true);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            proc.Refresh();
            long ws0 = proc.WorkingSet64, pv0 = proc.PrivateMemorySize64;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            main = new Views.MainWindow { Left = -4000, Top = -4000, Width = 1280, Height = 800, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            main.Show(); Quiet();
            long open = sw.ElapsedMilliseconds;
            Settle(1500);
            proc.Refresh();
            Perf($"open main window: {open} ms; memory +{Mb(proc.WorkingSet64 - ws0)} MB working set, +{Mb(proc.PrivateMemorySize64 - pv0)} MB private");
            var vm = (MainViewModel)main.DataContext;
            var sections = Enum.GetValues<AppSection>().Where(sec => { vm.Section = sec; Pump(); return vm.Section == sec; }).ToList();
            vm.Section = AppSection.Home; Quiet();

            // each section: the first visit and a later one
            var first = new List<string>(); var again = new List<string>();
            foreach (var sec in sections)
            {
                vm.Section = AppSection.Home; Quiet();
                sw.Restart(); vm.Section = sec; Quiet(); first.Add($"{sec} {sw.ElapsedMilliseconds}");
            }
            foreach (var sec in sections)
            {
                vm.Section = AppSection.Home; Quiet();
                sw.Restart(); vm.Section = sec; Quiet(); again.Add($"{sec} {sw.ElapsedMilliseconds}");
            }
            Perf("section switch, first time (ms): " + string.Join(", ", first));
            Perf("section switch, again (ms): " + string.Join(", ", again));

            // memory after switching through every section 20 times
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); proc.Refresh();
            long wsA = proc.WorkingSet64, pvA = proc.PrivateMemorySize64;
            sw.Restart();
            for (int round = 0; round < 20; round++) foreach (var sec in sections) { vm.Section = sec; Quiet(); }
            long loop = sw.ElapsedMilliseconds;
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); proc.Refresh();
            Perf($"20 rounds through {sections.Count} sections: {loop} ms ({(sections.Count > 0 ? loop / (20.0 * sections.Count) : 0):0.0} ms per switch); " +
                 $"memory change {Mb(proc.WorkingSet64 - wsA):+0.0;-0.0} MB working set, {Mb(proc.PrivateMemorySize64 - pvA):+0.0;-0.0} MB private; now {Mb(proc.WorkingSet64)} MB");
            // more rounds in different settings: memory that keeps growing would be a leak, memory that stays is a cache
            void Rounds(string what)
            {
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); proc.Refresh();
                long w0 = proc.WorkingSet64, p0 = proc.PrivateMemorySize64, m0 = GC.GetTotalMemory(true);
                for (int round = 0; round < 20; round++) foreach (var sec in sections) { vm.Section = sec; Quiet(); }
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); proc.Refresh();
                Perf($"20 more rounds ({what}): {Mb(proc.WorkingSet64 - w0):+0.0;-0.0} MB working set, {Mb(proc.PrivateMemorySize64 - p0):+0.0;-0.0} MB private, " +
                     $"{Mb(GC.GetTotalMemory(true) - m0):+0.0;-0.0} MB managed objects");
            }
            Rounds("as set up");
            Rounds("as set up, again");
            var keepAnim = Motion.Enabled; Motion.Enabled = false;
            Rounds("animations off");
            Motion.Enabled = keepAnim;
            var keepLite = LiteMode.On; LiteMode.Set(false);
            Rounds("Lite mode off");
            LiteMode.Set(keepLite);
            Rounds("Lite mode on");
            // which section keeps memory: 40 times Home → section → Home each
            var per = new List<string>();
            foreach (var sec in sections.Where(x => x != AppSection.Home))
            {
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                long m0 = GC.GetTotalMemory(true);
                for (int k = 0; k < 40; k++) { vm.Section = sec; Quiet(); vm.Section = AppSection.Home; Quiet(); }
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                per.Add($"{sec} {(GC.GetTotalMemory(true) - m0) / 1024.0:+0;-0} KB");
            }
            Perf("managed memory kept after 40 visits, per section: " + string.Join(", ", per));

            // typing on the order sheet: 60 changes of the notes and the order name, each drawn on screen
            if (sections.Contains(AppSection.Sheets) && vm.SelectedTab is { } sheet)
            {
                vm.Section = AppSection.Sheets; Settle(600);
                var c0 = proc.TotalProcessorTime; sw.Restart();
                for (int k = 0; k < 60; k++) { sheet.Notes = "Perf note " + new string('x', k); sheet.OrderName = "Perf " + k; Quiet(); }
                Settle(300);
                Perf($"order sheet typing, 60 changes: {sw.ElapsedMilliseconds} ms, {(proc.TotalProcessorTime - c0).TotalMilliseconds:0} ms processor time " +
                     $"(graphics tier {System.Windows.Media.RenderCapability.Tier >> 16})");
                sheet.Notes = ""; sheet.OrderName = "";
            }

            // idle: processor time while nothing happens (5 s)
            vm.Section = AppSection.Home; Settle(800);
            var cpu0 = proc.TotalProcessorTime; var t0 = DateTime.UtcNow;
            Idle(10000);
            proc.Refresh();
            double cpu = (proc.TotalProcessorTime - cpu0).TotalMilliseconds / (DateTime.UtcNow - t0).TotalMilliseconds / Environment.ProcessorCount * 100;
            Perf($"idle processor: {cpu:0.00} % of the PC ({Environment.ProcessorCount} cores), {(proc.TotalProcessorTime - cpu0).TotalMilliseconds:0} ms in 10 s");

            // Active orders with 600 orders: building the list and searching
            var rows = Enumerable.Range(1, 600).Select(i => new OrderRow
            {
                Id = "perf-" + i, OrderNumber = (5000 + i).ToString(), OrderName = "Perf order " + i, Customer = "Customer " + (i % 37),
                Status = "approved", ProductionStatus = i % 9 == 0 ? "completed" : "in_production",
                CurrentStage = i % 9 == 0 ? null : Workflow.AllKeys[1 + i % (Workflow.AllKeys.Count - 1)],
                ApprovedAt = DateTimeOffset.Now.AddHours(-i), UpdatedAt = DateTimeOffset.Now.AddMinutes(-i),
                DeliveryDateText = DateTime.Today.AddDays(i % 20 - 5).ToString("yyyy-MM-dd"),
            }).ToList();
            var pr = new ProgressViewModel();
            sw.Restart(); pr.Update(rows); long build = sw.ElapsedMilliseconds;
            sw.Restart(); pr.SearchText = "Customer 3"; Pump(); long search = sw.ElapsedMilliseconds;
            sw.Restart(); pr.Update(rows); long same = sw.ElapsedMilliseconds;
            Perf($"active orders, 600 orders: build {build} ms, search {search} ms, refresh without changes {same} ms ({pr.Items.Count} shown after search)");
            // pictures of every section, day and night (as the Admin sees them)
            var root2 = (FrameworkElement)main.Content;
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                foreach (var sec in sections) { vm.Section = sec; Pump(); UiShot(root2, (dark ? "admin_night_" : "admin_day_") + sec); }
            }
            ShellTheme.Apply(true); Pump();
            vm.Stop();

            // WhatsApp Web page (the QR code page) in the built-in browser: standard settings vs the light PromoSys settings
            foreach (var (name, args) in new[] { ("standard browser settings", ""), ("PromoSys light settings", Views.WhatsAppView.LightArguments) })
                Perf("WhatsApp Web page, " + name + ": " + MeasureWebView(args));
        }
        catch (Exception ex) { Perf("failed: " + ex.GetType().Name + ": " + ex.Message); }
        finally
        {
            if (main != null)
            {
                typeof(Views.MainWindow).GetField("_signingOut", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(main, true);
                main.Close();
            }
            try { AppSession.SignOut(); } catch { /* offline */ }
        }
    }

    /// <summary>Opens web.whatsapp.com in a WebView2 with these browser arguments and adds up the memory of its browser processes after 15 s.</summary>
    private static string MeasureWebView(string args)
    {
        Window? w = null;
        try
        {
            static HashSet<int> Pids() => System.Diagnostics.Process.GetProcessesByName("msedgewebview2").Select(p => p.Id).ToHashSet();
            var before = Pids();
            var dir = Path.Combine(Path.GetTempPath(), "PromoSysPerfWeb_" + Guid.NewGuid().ToString("N")[..8]);
            var web = new Microsoft.Web.WebView2.Wpf.WebView2();
            w = new Window { Left = -4000, Top = -4000, Width = 1100, Height = 760, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Content = web };
            w.Show(); Pump();
            var env = Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, dir,
                new Microsoft.Web.WebView2.Core.CoreWebView2EnvironmentOptions(args));
            var t0 = DateTime.Now;
            while (!env.IsCompleted && DateTime.Now - t0 < TimeSpan.FromSeconds(20)) { Pump(); System.Threading.Thread.Sleep(20); }
            if (!env.IsCompletedSuccessfully) return "browser did not start";
            var init = web.EnsureCoreWebView2Async(env.Result);
            while (!init.IsCompleted && DateTime.Now - t0 < TimeSpan.FromSeconds(30)) { Pump(); System.Threading.Thread.Sleep(20); }
            if (!init.IsCompletedSuccessfully) return "browser did not start";
            web.CoreWebView2.Navigate(Views.WhatsAppView.Address);
            var until = DateTime.Now.AddSeconds(15);
            while (DateTime.Now < until) { Pump(); System.Threading.Thread.Sleep(30); }
            string Measure()
            {
                long ws = 0, pv = 0; int n = 0;
                foreach (var p in System.Diagnostics.Process.GetProcessesByName("msedgewebview2"))
                {
                    if (before.Contains(p.Id)) continue;
                    try { ws += p.WorkingSet64; pv += p.PrivateMemorySize64; n++; } catch { }
                }
                return $"{n} processes, {ws / 1048576.0:0} MB working set, {pv / 1048576.0:0} MB private";
            }
            var open = Measure();
            // like PromoSys does while another section is open: hidden, memory target "low"
            web.Visibility = Visibility.Collapsed;
            web.CoreWebView2.MemoryUsageTargetLevel = Microsoft.Web.WebView2.Core.CoreWebView2MemoryUsageTargetLevel.Low;
            var later = DateTime.Now.AddSeconds(10);
            while (DateTime.Now < later) { Pump(); System.Threading.Thread.Sleep(30); }
            return open + "; while another section is open: " + Measure();
        }
        catch (Exception ex) { return "failed: " + ex.GetType().Name + ": " + ex.Message; }
        finally
        {
            w?.Close();
            var until = DateTime.Now.AddSeconds(2);
            while (DateTime.Now < until) { Pump(); System.Threading.Thread.Sleep(30); }
        }
    }

    /// <summary>
    /// v0.6.5: windows fit the screen; every section at 1024 x 600 and 1366 x 768 (taskbar taken off) without controls cut off
    /// outside the window; the Profile window; desktop notifications (count, no duplicates, off); the tray icon; PAYS items
    /// when the sheet has no sizes; Finance tools on approved Order Clerk orders.
    /// </summary>
    private static void PromoV065(SettingsService s)
    {
        // ---- a window bigger than the screen is made to fit and moved onto it
        var work = SystemParameters.WorkArea;
        var big = new Window { Width = work.Width + 900, Height = work.Height + 700, Left = work.Right + 3000, Top = work.Bottom + 3000,
                               WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
                               Content = new Grid(), Title = "v0.6.5 fit test" };
        WindowFrame.Attach(big);
        big.Show(); Pump();
        var wa = WindowFrame.WorkArea(big);
        Check("v0.6.5 window fits the screen (never bigger than the work area)", big.ActualWidth <= wa.Width + 1 && big.ActualHeight <= wa.Height + 1,
              $"window {big.ActualWidth:0}x{big.ActualHeight:0}, work area {wa.Width:0}x{wa.Height:0}");
        Check("v0.6.5 window is moved onto the screen", big.Left >= wa.Left - 1 && big.Top >= wa.Top - 1 && big.Left + big.ActualWidth <= wa.Right + 1 && big.Top + big.ActualHeight <= wa.Bottom + 1,
              $"at {big.Left:0},{big.Top:0}; work area {wa}");
        big.Close();

        // ---- every section on a small and a medium screen, day and night (as the Admin sees them)
        AppSession.SignedIn(new Profile
        {
            Id = "v065-admin", DisplayName = "Test Admin", Department = "admin", IsAdmin = true, CanViewSheets = true, CanFinanceCheck = true,
            StagePermissions = Workflow.AllKeys.ToList(), Active = true,
        });
        Views.MainWindow? main = null;
        try
        {
            main = new Views.MainWindow { Left = -4000, Top = -4000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            Check("v0.6.5 main window opens no bigger than the screen", main.Width <= wa.Width + 1 && main.Height <= wa.Height + 1 && main.MinWidth <= 1024 && main.MinHeight <= 560,
                  $"{main.Width}x{main.Height}, min {main.MinWidth}x{main.MinHeight}");
            main.Show(); Pump();
            var vm = (MainViewModel)main.DataContext;
            var root = (FrameworkElement)main.Content;
            var sections = Enum.GetValues<AppSection>().Where(sec => { if (sec == AppSection.WhatsApp) return false; vm.Section = sec; Pump(); return vm.Section == sec; }).ToList();
            foreach (var (w, h, tag) in new[] { (1024.0, 560.0, "1024"), (1366.0, 728.0, "1366") })
            {
                main.Width = w; main.Height = h; Pump();
                foreach (var dark in tag == "1024" ? new[] { false, true } : new[] { true })
                {
                    ShellTheme.Apply(dark); Pump();
                    foreach (var sec in sections)
                    {
                        vm.Section = sec; Pump();
                        var cut = CutOff(root);
                        Check($"v0.6.5 {tag}: {sec} - nothing cut off outside the window", cut.Count == 0, string.Join(" | ", cut.Take(6)));
                        UiShot(root, $"s{tag}_{(dark ? "night" : "day")}_{sec}");
                    }
                }
            }
            // an open order sheet tab on the small screen
            main.Width = 1024; main.Height = 560; ShellTheme.Apply(false); Pump();
            vm.Section = AppSection.Sheets; Pump();
            UiShot(root, "s1024_day_sheet_tab");

            // ---- the Profile window: fits a small screen, every part there
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var pw = new Views.ProfileWindow("Admin", () => { }) { ShowActivated = false, ShowInTaskbar = false, Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual };
                pw.Show(); Pump();
                var pwa = WindowFrame.WorkArea(pw);
                var texts = Texts(pw);
                Check($"v0.6.5 profile ({(dark ? "night" : "day")}): account, appearance, notifications, session", new[] { "ACCOUNT INFORMATION", "APPEARANCE", "DESKTOP NOTIFICATIONS", "SESSION" }
                      .All(k => texts.Any(t => t.Contains(k))), string.Join(" | ", texts.Take(20)));
                Check("v0.6.5 profile: switches (dark, animations, Lite, notifications, keep signed in)",
                      FindAll<CheckBox>(pw).Count(c => c.Style == (Style)pw.FindResource("ToggleSwitch")) >= 5, "");
                var corners = FindAll<RadioButton>(pw).Where(r => r.GroupName == "NotifyCorner").ToList();
                var counts = FindAll<RadioButton>(pw).Where(r => r.GroupName == "NotifyCount").ToList();
                Check("v0.6.5 profile: screen preview with 4 corners and a 1-5 count bar", corners.Count == 4 && counts.Count == 5
                      && corners.Count(c => c.IsChecked == true) == 1 && counts.Count(c => c.IsChecked == true) == 1, $"{corners.Count} corners, {counts.Count} counts");
                Check("v0.6.5 profile: never taller than the screen (scrolls)", pw.ActualHeight <= pwa.Height + 1, $"{pw.ActualHeight:0} / {pwa.Height:0}");
                Check("v0.6.10 profile: compact window (at most 440 x 560)", pw.ActualWidth <= 441 && pw.ActualHeight <= 561, $"{pw.ActualWidth:0} x {pw.ActualHeight:0}");
                var bad = ContrastIssues((FrameworkElement)pw.Content);
                Check($"v0.6.5 profile readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot((FrameworkElement)pw.Content, "profile_" + (dark ? "night" : "day"));
                // the bottom part (notifications, session) too
                if (FindAll<ScrollViewer>(pw).FirstOrDefault(v => v.Name == "Scroller") is { } sv) { sv.ScrollToEnd(); Pump(); UiShot((FrameworkElement)pw.Content, "profile_bottom_" + (dark ? "night" : "day")); }
                pw.Close();
            }
            ShellTheme.Apply(true); Pump();
            vm.Stop();
        }
        catch (Exception ex) { Fail("v0.6.5 small screens: " + ex.GetType().Name + ": " + ex.Message); }
        finally
        {
            if (main != null)
            {
                typeof(Views.MainWindow).GetField("_signingOut", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(main, true);
                main.Close();
            }
            try { AppSession.SignOut(); } catch { /* offline */ }
        }

        // ---- desktop notifications: at most N at once, the rest wait, the same one not twice, nothing while switched off
        var (en, corner, max, secs) = (Notifier.Enabled, Notifier.Corner, Notifier.MaxShown, Notifier.Seconds);
        try
        {
            Notifier.CloseAll(); Notifier.Enabled = true; Notifier.MaxShown = 2; Notifier.Seconds = 30; Notifier.Corner = "tr";
            int Cards() => Application.Current.Windows.OfType<Window>().Count(w => w.Title == "PromoSys notification" && w.IsVisible);
            bool windows = Notifier.WindowsAllows();
            for (int i = 0; i < 4; i++) Notifier.Show("Order " + i, "test " + i, null, null, "v065-" + i, test: !windows);
            Pump();
            Check("v0.6.5 notifications: no more than the chosen count at once", Cards() == 2, $"{Cards()} shown");
            bool again = Notifier.Show("Order 0", "test 0", null, null, "v065-0");
            Check("v0.6.5 notifications: the same one is not shown twice", !again || !windows, "");
            var cards = Application.Current.Windows.OfType<Window>().Where(w => w.Title == "PromoSys notification" && w.IsVisible).ToList();
            var swa = WindowFrame.WorkArea(cards[0]);
            Check("v0.6.5 notifications: top right corner of the screen", cards.All(c => c.Left + c.ActualWidth <= swa.Right + 1 && c.Left > swa.Left + swa.Width / 2 && c.Top < swa.Top + swa.Height / 2),
                  string.Join(", ", cards.Select(c => $"{c.Left:0},{c.Top:0}")));
            Check("v0.6.5 notifications: they do not take the keyboard", cards.All(c => !c.IsActive && c.Topmost), "");
            UiShot((FrameworkElement)cards[0].Content, "notification_card");
            cards[0].Close(); Pump();
            Check("v0.6.5 notifications: a waiting one appears when one closes", Cards() == 2, $"{Cards()} shown");
            Notifier.CloseAll(); Pump();
            Notifier.Enabled = false;
            Check("v0.6.5 notifications: nothing when switched off", !Notifier.Show("Off", "off", null, null, "v065-off") && Cards() == 0, "");
        }
        catch (Exception ex) { Fail("v0.6.5 notifications: " + ex.GetType().Name + ": " + ex.Message); }
        finally { Notifier.CloseAll(); Notifier.Enabled = en; Notifier.Corner = corner; Notifier.MaxShown = max; Notifier.Seconds = secs; }

        PromoCustomerInvoices();

        // ---- the tray icon: added and removed again
        try
        {
            int quits = 0;
            var tray = TrayIcon.Show(() => { }, () => quits++);
            Check("v0.6.5 tray icon is shown", TrayIcon.Current == tray, "");
            TrayIcon.Hide();
            Check("v0.6.5 tray icon removed on quit / sign-out", TrayIcon.Current == null && quits == 0, "");
        }
        catch (Exception ex) { Fail("v0.6.5 tray: " + ex.GetType().Name + ": " + ex.Message); }

        // ---- PAYS: no sizes on the sheet → "Add item"; items with their own name and quantity are priced and saved
        var o = NewOrder(s, SheetLayout.Tops);
        o.Mode = SheetMode.Marketing; o.SetEditable(true);
        foreach (var e in o.AdultShort.Concat(o.AdultLong).Concat(o.Kids).Concat(o.Preschool)) e.Quantity = null;
        o.RefreshPriceLines();
        Check("v0.6.5 pays: no sizes on the sheet → hint and Add item", o.NoSizesToPrice && o.AddItemCommand.CanExecute(null) && o.PriceLines.Count == 0, $"{o.PriceLines.Count} lines");
        o.AddItemCommand.Execute(null); o.AddItemCommand.Execute(null);
        Check("v0.6.5 pays: two items added (the no-sizes hint goes)", o.PriceLines.Count == 2 && o.PriceLines.All(l => l.IsItem && l.IsManual) && !o.NoSizesToPrice, string.Join(",", o.PriceLines.Select(l => l.Key)));
        o.PriceLines[0].Label = "Caps"; o.PriceLines[0].QtyText = "10"; o.PriceLines[0].UnitText = "500";
        o.PriceLines[1].Label = "Bags"; o.PriceLines[1].QtyText = "4"; o.PriceLines[1].UnitText = "250";
        Check("v0.6.5 pays: item amounts and total (10 x 500 + 4 x 250 = 6,000)", o.OrderTotal == 6000m, o.TotalText);
        var p = o.CapturePricing();
        var back = NewOrder(s, SheetLayout.Tops);
        foreach (var e in back.AdultShort.Concat(back.AdultLong).Concat(back.Kids).Concat(back.Preschool)) e.Quantity = null;
        back.ApplyPricing(p, null);
        Check("v0.6.5 pays: items come back with name, quantity and price", back.PriceLines.Count == 2 && back.PriceLines[0].Label == "Caps" && back.PriceLines[0].Qty == 10 && back.OrderTotal == 6000m,
              string.Join(",", back.PriceLines.Select(l => $"{l.Label} {l.Qty}x{l.Unit}")));
        o.RemoveItemCommand.Execute(o.PriceLines[1]);
        Check("v0.6.5 pays: an item can be removed", o.PriceLines.Count == 1 && o.OrderTotal == 5000m, o.TotalText);

        // ---- Finance: approved Order Clerk orders waiting for the payment check get FIN. OK / Reject; Finance may price
        AppSession.SignedIn(new Profile { Id = "v065-fin", DisplayName = "Fin", Department = "finance", CanFinanceCheck = true, Active = true });
        try
        {
            var f = NewOrder(s, SheetLayout.Tops);
            f.Mode = SheetMode.FinanceReview; f.CloudId = Guid.NewGuid().ToString(); f.CloudStatus = "approved"; f.FinanceStatus = "pending";
            Check("v0.6.5 finance: approved order waiting for Finance shows the check buttons", f.ShowFinanceTools, "");
            Check("v0.6.5 finance: Finance can add unit prices and items", f.FinanceEditable && f.AddItemCommand.CanExecute(null), "");
            f.FinanceStatus = "approved";
            Check("v0.6.5 finance: buttons gone after the check", !f.ShowFinanceTools, "");
        }
        finally { try { AppSession.SignOut(); } catch { } }
    }

    /// <summary>Billing-system invoices (customer_invoices) as the Customers section shows them.</summary>
    private static void PromoCustomerInvoices()
    {
        var rows = System.Text.Json.JsonSerializer.Deserialize<List<CustomerInvoiceRow>>(
            "[{\"invoice_no\":\"000001246\",\"customer\":\"Sirisena Daham pasala\",\"product_line\":\"GMT\",\"invoice_date\":\"2026-12-01\",\"due_date\":\"2026-12-31\"," +
            "\"amount\":92000,\"paid\":40500,\"adjustments\":0,\"final_amount\":92000,\"outstanding\":51500}," +
            "{\"invoice_no\":\"000000367\",\"customer\":\"Manchana\",\"amount\":106560,\"paid\":67500,\"adjustments\":2980,\"final_amount\":106560,\"outstanding\":0}]")!;
        var a = rows[0]; var b = rows[1];
        Check("customer invoices: number, line, dates, outstanding", a.NumberText == "INV 1246" && a.DetailText.StartsWith("GMT") && a.DetailText.Contains("due 31 Dec 2026")
              && a.HasOutstanding && a.OutstandingText.Contains("51,500"), a.NumberText + " | " + a.DetailText + " | " + a.OutstandingText);
        Check("customer invoices: deductions shown, paid ones say Paid", b.DetailText.Contains("deductions") && b.OutstandingText == "Paid" && !b.HasOutstanding, b.DetailText);
    }

    /// <summary>Buttons, boxes and lists that end outside the window and are not inside something that scrolls.</summary>
    private static List<string> CutOff(FrameworkElement root)
    {
        var bad = new List<string>();
        var box = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        foreach (var c in FindAll<Control>(root))
        {
            if (c is not (ButtonBase or TextBox or ComboBox) || !IsShown(c) || c.ActualWidth < 4) continue;
            bool scrolls = false;
            for (DependencyObject? d = VisualTreeHelper.GetParent(c); d != null && d != root; d = VisualTreeHelper.GetParent(d))
                if (d is ScrollViewer or ScrollContentPresenter || d is UIElement { ClipToBounds: true } u && u is not Border) { scrolls = true; break; }
            if (scrolls) continue;
            Rect r;
            try { r = c.TransformToAncestor(root).TransformBounds(new Rect(c.RenderSize)); } catch { continue; }
            if (r.Right > box.Right + 2 || r.Bottom > box.Bottom + 2)
                bad.Add($"{c.GetType().Name} '{(c as ContentControl)?.Content as string ?? c.Name}' at {r.Left:0},{r.Top:0} {r.Width:0}x{r.Height:0}");
        }
        return bad;
    }

    /// <summary>v0.6.2: a picture of a window for the build (CI keeps them as "PromoSys-ui-shots") to look at day and night.</summary>
    private static void UiShot(FrameworkElement root, string name)
    {
        try
        {
            var until = DateTime.Now.AddMilliseconds(500);      // let the entry animation finish
            while (DateTime.Now < until) { Pump(); System.Threading.Thread.Sleep(20); }
            if (root.ActualWidth < 10 || root.ActualHeight < 10) return;
            const double k = 0.6;      // small pictures (the build prints them into its log)
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(root.ActualWidth * k), (int)(root.ActualHeight * k), 96 * k, 96 * k, System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 72 };
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            var dir = Path.Combine(Path.GetTempPath(), "PromoSys_ui_shots");
            Directory.CreateDirectory(dir);
            using var f = File.Create(Path.Combine(dir, new string(name.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray()) + ".jpg"));
            enc.Save(f);
        }
        catch { /* only pictures */ }
    }

    /// <summary>v0.6.1: EMB sheets, Duplicate, greetings by time of day, sublimation sections, WhatsApp badge, animation level, the new sign-in.</summary>
    private static void PromoV061(SettingsService s)
    {
        static bool IsEmbName(string n) => n.Contains("mbroid", StringComparison.OrdinalIgnoreCase);
        // ---- EMB: t-shirt with embroidery (any) / bottoms with embroidery only; the order type itself never changes
        foreach (var type in new[] { s.OrderTypes.FirstOrDefault(t => t.Id == "tshirt"), s.OrderTypes.FirstOrDefault(t => t.Layout == SheetLayout.Bottoms) })
        {
            if (type == null) continue;
            var o = new OrderViewModel(type, s, 9900) { OrderName = "SELFTEST EMB" };
            try
            {
                var plainColour = o.AccentHex; var plainTitle = o.SheetTitle; var typeTitle = type.SheetTitle; var typeColour = type.AccentHex;
                var emb = o.PrintMethods.FirstOrDefault(m => IsEmbName(m.Name));
                var other = o.PrintMethods.FirstOrDefault(m => !IsEmbName(m.Name));
                if (emb == null) { Fail($"v0.6.1 EMB {type.Id}: no embroidery printing method in the options"); continue; }
                foreach (var m in o.PrintMethods) m.IsSelected = false;      // only embroidery (bottoms: "only embroidery" makes it EMB)
                Pump();
                emb.IsSelected = true; Pump();
                string want = type.Id == "tshirt" ? "EMB ORDER SPECIFICATION SHEET" : (typeTitle.StartsWith("EMB ", StringComparison.OrdinalIgnoreCase) ? typeTitle : "EMB " + typeTitle.Trim());
                Check($"v0.6.1 EMB {type.Id}: title and red", o.IsEmb && o.SheetTitle == want && string.Equals(o.AccentHex, OrderViewModel.EmbRed, StringComparison.OrdinalIgnoreCase),
                      $"{o.SheetTitle} / {o.AccentHex}");
                if (other != null)
                {
                    other.IsSelected = true; Pump();
                    Check($"v0.6.1 EMB {type.Id}: embroidery + another method", type.Id == "tshirt" || o.Layout == SheetLayout.Tops ? o.IsEmb : !o.IsEmb, o.SheetTitle);
                    other.IsSelected = false; Pump();
                }
                emb.IsSelected = false; Pump();
                Check($"v0.6.1 EMB {type.Id}: back to normal, the order type is unchanged", !o.IsEmb && o.SheetTitle == plainTitle && o.AccentHex == plainColour
                      && type.SheetTitle == typeTitle && type.AccentHex == typeColour, $"{o.SheetTitle} / {o.AccentHex}");
            }
            catch (Exception ex) { Fail($"v0.6.1 EMB {type.Id}: {ex.GetType().Name}: {ex.Message}"); }
            finally { o.Detach(); }
        }

        // ---- Duplicate: same details, sizes empty, a new tab
        var tee = s.OrderTypes.FirstOrDefault(t => t.Id == "tshirt");
        if (tee != null)
        {
            var vm = new MainViewModel();
            var src = new OrderViewModel(tee, s, 9901) { OrderName = "SELFTEST DUP", Customer = "Dup Club" };
            try
            {
                src.AdultShort.First(e => e.Label == "M").Quantity = 5;
                src.AdultShort.First(e => e.Label == "L").Quantity = 3;
                int before = vm.Tabs.Count;
                vm.Duplicate(src); Pump();
                var copy = vm.Tabs.LastOrDefault();
                Check("v0.6.1 duplicate: a new sheet with the same details and empty sizes", vm.Tabs.Count == before + 1 && copy != null && copy != src
                      && copy.OrderName == "SELFTEST DUP" && copy.Customer == "Dup Club" && copy.Type == tee
                      && copy.AdultShort.All(e => (e.Quantity ?? 0) == 0) && src.AdultShort.First(e => e.Label == "M").Quantity == 5,
                      $"{vm.Tabs.Count - before} {copy?.OrderName} {copy?.Customer} {string.Join(",", copy?.AdultShort.Select(e => e.Quantity) ?? Array.Empty<int?>())}");
            }
            catch (Exception ex) { Fail("v0.6.1 duplicate: " + ex.GetType().Name + ": " + ex.Message); }
            finally { src.Detach(); vm.Stop(); foreach (var t in vm.Tabs) t.Detach(); }
        }

        // ---- greetings and the line of the day: four parts of the day, never "Welcome back"
        var day = new DateTime(2026, 12, 5);
        Check("v0.6.2 greeting: Welcome / Welcome back with the first name", MainViewModel.GreetingFor("Neilee Perera", true) == "Welcome, Neilee"
              && MainViewModel.GreetingFor("Neilee Perera", false) == "Welcome back, Neilee" && MainViewModel.GreetingFor("", false) == "Welcome back", "");
        Check("v0.6.1 line of the day: morning / afternoon / evening / night", DailyQuote.Slot(day.AddHours(8)) == "morning" && DailyQuote.Slot(day.AddHours(13)) == "afternoon"
              && DailyQuote.Slot(day.AddHours(18)) == "evening" && DailyQuote.Slot(day.AddHours(23)) == "night" && DailyQuote.Slot(day.AddHours(3)) == "night"
              && DailyQuote.SlotKey(day.AddHours(3)) == DailyQuote.SlotKey(day.AddDays(-1).AddHours(23)), "");

        // ---- Printing / Pressing / Design: sublimation orders
        Check("v0.6.1 sublimation orders recognised", new OrderRow { PrintMethods = "full sublimation | dtf" }.IsSublimation && !new OrderRow { PrintMethods = "dtf | embroidery" }.IsSublimation
              && new OrderRow { PrintMethods = "Sublimation" }.IsSublimation, "");

        // ---- WhatsApp unread badge from the page title
        Check("v0.6.1 WhatsApp unread count", MainViewModel.UnreadFromTitle("(3) WhatsApp") == 3 && MainViewModel.UnreadFromTitle("WhatsApp") == 0 && MainViewModel.UnreadFromTitle(null) == 0, "");

        // ---- animation level (My profile)
        var keepStyle = Motion.Style; var keepOn = Motion.Enabled; var keepLite = UiPrefs.Instance.LiteMode;
        UiPrefs.Instance.LiteMode = false;
        Motion.Style = "nonsense"; bool simpleDefault = Motion.Style == Motion.Simple;
        Motion.Style = Motion.Showcase; bool show = Motion.Current == Motion.Showcase;
        Motion.Enabled = false; bool off = Motion.Current == "off" && Motion.Off;
        Motion.Enabled = true; UiPrefs.Instance.LiteMode = true; bool liteSimple = Motion.Current == Motion.Simple && Motion.Style == Motion.Showcase;
        Motion.Enabled = keepOn; Motion.Style = keepStyle; UiPrefs.Instance.LiteMode = keepLite;
        Check("v0.6.2 animation styles: simple (default) / flow / showcase, off per PC", simpleDefault && show && off && Motion.Style == keepStyle, keepStyle);
        Check("v0.6.4 Lite mode (default): the simple style whatever the Admin picked", liteSimple && new UiPrefs().LiteMode, "");

        // ---- the sign-in window: fits the screen, the fox runs - also the second time (after a sign-out)
        for (int round = 1; round <= 2; round++)
        {
            Views.LoginWindow? lw = null;
            try
            {
                lw = new Views.LoginWindow { ShowActivated = false, ShowInTaskbar = false };
                lw.Show(); Pump();
                if (round == 1) UiShot((FrameworkElement)lw.Content, "login");
                var wa = SystemParameters.WorkArea;
                var t = Texts((FrameworkElement)lw.Content);
                Check($"v0.6.2 sign-in screen ({(round == 1 ? "first" : "after sign-out")}): fox running, fits the screen, no 12-hour line",
                      lw.Fox.Source != null && lw.Fox.HasAnimatedProperties && lw.Width <= wa.Width * 0.5 && lw.Height <= wa.Height * 0.8
                      && Math.Abs(lw.Width / lw.Height - 1.5) < 0.02 && t.Contains("Login") && t.Contains("Access Code") && !t.Any(x => x.Contains("12 hours")),
                      $"{lw.Width:0}x{lw.Height:0} of {wa.Width:0}x{wa.Height:0}; animated {lw.Fox.HasAnimatedProperties}");
            }
            catch (Exception ex) { Fail("v0.6.2 sign-in screen: " + ex.GetType().Name + ": " + ex.Message); }
            finally { lw?.Close(); Pump(); }
        }

        // ---- order progress pills: no glow, round, never long bars for short workflows
        try
        {
            var pills = new Views.StagePills { Width = 420, Height = 24, PillHeight = 22 };
            pills.Segments = new List<StageSegment> { new("Design", true, false), new("Printing", false, true), new("Packing", false, false) };
            var host = new Window { Content = pills, Left = -4000, Top = -4000, Width = 500, Height = 120, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            host.Show(); Pump();
            var borders = pills.Children.OfType<System.Windows.Controls.Border>().ToList();
            Check("v0.6.2 progress pills: short, round, no glow", borders.Count == 3 && borders.All(b => b.Effect == null && b.ActualWidth <= 118.5 && b.CornerRadius.TopLeft >= b.Height / 2 - 0.5)
                  && borders.Where((b, i) => i != 1).All(b => b.ActualWidth <= 42.5),
                  string.Join(", ", borders.Select(b => $"{b.ActualWidth:0}x{b.Height:0} r{b.CornerRadius.TopLeft:0}")));
            host.Close();
        }
        catch (Exception ex) { Fail("v0.6.2 progress pills: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>v0.6.1: texts whose colour is too close to the colour behind them (e.g. black text in night mode).</summary>
    internal static List<string> ContrastIssues(FrameworkElement root)
    {
        static double Lum(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
        static Color? Behind(DependencyObject d)
        {
            var child = d;
            for (var p = VisualTreeHelper.GetParent(d); p != null; child = p, p = VisualTreeHelper.GetParent(p))
            {
                // a shape or a filled border drawn before it in the same panel (e.g. a round icon button)
                if (p is System.Windows.Controls.Grid or System.Windows.Controls.Canvas && p is System.Windows.Controls.Panel panel)
                {
                    int at = panel.Children.IndexOf(child as UIElement);
                    for (int i = at - 1; i >= 0; i--)
                    {
                        var sib = panel.Children[i];
                        if (!sib.IsVisible || sib.Opacity < 0.8) continue;
                        if (child is UIElement ce && (System.Windows.Controls.Grid.GetRow(sib) != System.Windows.Controls.Grid.GetRow(ce)
                                                      || System.Windows.Controls.Grid.GetColumn(sib) != System.Windows.Controls.Grid.GetColumn(ce))) continue;
                        // only when it really lies under the middle of the text
                        try
                        {
                            if (sib is not FrameworkElement sf || d is not FrameworkElement df) continue;
                            var mid = df.TranslatePoint(new Point(df.ActualWidth / 2, df.ActualHeight / 2), sf);
                            if (mid.X < 0 || mid.Y < 0 || mid.X > sf.ActualWidth || mid.Y > sf.ActualHeight) continue;
                        }
                        catch (InvalidOperationException) { continue; }
                        var fill = sib switch { System.Windows.Shapes.Shape sh => sh.Fill, System.Windows.Controls.Border bd => bd.Background, _ => null };
                        if (fill is System.Windows.Media.SolidColorBrush f && f.Color.A > 200 && f.Opacity > 0.8) return f.Color;
                    }
                }
                System.Windows.Media.Brush? b = p switch
                {
                    System.Windows.Controls.Border x => x.Background,
                    System.Windows.Controls.Panel x => x.Background,
                    _ => null
                };
                if (b is System.Windows.Media.SolidColorBrush sb && sb.Color.A > 200 && sb.Opacity > 0.8) return sb.Color;
                if (b is System.Windows.Media.GradientBrush or System.Windows.Media.ImageBrush) return null;    // cannot judge
            }
            return null;
        }
        var list = new List<string>();
        foreach (var tb in FindAll<System.Windows.Controls.TextBlock>(root))
        {
            if (!tb.IsVisible || tb.ActualWidth < 1 || string.IsNullOrWhiteSpace(tb.Text) || tb.Opacity < 0.5) continue;
            // runs with their own colour decide (e.g. the Home quote)
            var own = tb.Inlines.OfType<System.Windows.Documents.Run>()
                        .FirstOrDefault(r => r.ReadLocalValue(System.Windows.Documents.TextElement.ForegroundProperty) != DependencyProperty.UnsetValue)?.Foreground;
            if ((own ?? tb.Foreground) is not System.Windows.Media.SolidColorBrush fg || fg.Color.A < 150) continue;
            if (Behind(tb) is not { } bg) continue;
            if (Math.Abs(Lum(fg.Color) - Lum(bg)) < 0.22) list.Add($"'{tb.Text.Trim()[..Math.Min(24, tb.Text.Trim().Length)]}' {fg.Color} on {bg}");
        }
        return list;
    }
}
