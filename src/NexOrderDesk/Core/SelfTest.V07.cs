using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Data;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views.Sections;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// v0.7: WhatsApp removed, Build Brain for the Admin only, Ladies, PAYS without scrolling (Extra Small / kids split prices),
    /// quotations keep the signature and look like their letterhead, suggestions while typing, short brave line, small pictures.
    /// </summary>
    private static void PromoV07(SettingsService s)
    {
        try
        {
            // ---- WhatsApp is gone for good
            Check("v0.7 WhatsApp removed", !Enum.GetNames<AppSection>().Contains("WhatsApp") && typeof(MainViewModel).GetProperty("CanSeeWhatsApp") == null
                  && Type.GetType("NexOrderDesk.Views.WhatsAppView") == null, "");

            // ---- Build Brain: the Admin only
            AppSession.SignedIn(new Profile { Id = "v07-prog", DisplayName = "Kasun", Department = "office", CanViewProgress = true, Active = true });
            var vmw = new MainViewModel();
            bool worker = vmw.CanSeeBuildBrain;
            vmw.Stop();
            AppSession.SignedIn(new Profile { Id = "v07-admin", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
            var vma = new MainViewModel();
            Check("v0.7 Build Brain only for the Admin", !worker && vma.CanSeeBuildBrain, $"worker={worker} admin={vma.CanSeeBuildBrain}");
            vma.Stop();

            // ---- Ladies
            var o = NewOrder(s, SheetLayout.Tops);
            o.AdultShortColumn.Category = "Lads";
            Check("v0.7 Ladies (old 'Lads' orders too)", DefaultOptions.GarmentCategories.Contains("Ladies") && !DefaultOptions.GarmentCategories.Contains("Lads")
                  && o.AdultShortColumn.Header.StartsWith("Ladies"), o.AdultShortColumn.Header);
            o.AdultShortColumn.Category = "Adults";

            // ---- PAYS: Extra Small priced apart, kids one price unless split
            o.OrderNumber = "1350"; o.OrderName = "House tees"; o.Customer = "Sumedha College";
            Size(o.AdultShort, "3XS", 2); Size(o.AdultShort, "XS", 5); Size(o.AdultShort, "M", 3);
            o.IncludeKids = true;
            Size(o.Kids, "KS", 3); Size(o.Kids, "K3XL", 4);
            o.Cloud = new CloudActions(() => Task.CompletedTask, _ => { });
            o.IsAdvanceSide = true; o.RefreshPriceLines(); Pump();
            var keys = o.PriceLines.Select(l => $"{l.Key}={l.Qty}").ToList();
            Check("v0.7 PAYS: 4XS-2XS priced as Extra Small, XS-5XL as Adults", o.PriceLines.Any(l => l.Key == "adultShort:main" && l.Qty == 8 && l.Label.StartsWith("Adults"))
                  && o.PriceLines.Any(l => l.Key == "adultShort:xs" && l.Qty == 2 && l.Label.StartsWith("Extra Small")) && o.PriceLines.All(l => l.Key != "adultShort"), string.Join(", ", keys));
            Check("v0.7 PAYS: kids one price K3XS-K3XL by default", o.PriceLines.Any(l => l.Key == "kids" && l.Qty == 7) && !o.SplitKidsPrice, string.Join(", ", keys));
            o.PriceLines.First(l => l.Key == "kids").UnitText = "900";
            o.SplitKidsPrice = true; Pump();
            keys = o.PriceLines.Select(l => $"{l.Key}={l.Qty}").ToList();
            Check("v0.7 PAYS: the split button prices K2XL-K3XL apart (starting with the same price)", o.PriceLines.Any(l => l.Key == "kids:small" && l.Qty == 3)
                  && o.PriceLines.Any(l => l.Key == "kids:big" && l.Qty == 4 && l.UnitText == "900"), string.Join(", ", keys));
            o.PriceLines.First(l => l.Key == "kids:big").UnitText = "1,100";
            var dto = o.CapturePricing();
            Check("v0.7 PAYS: a split group is never counted twice when saved", !dto.Lines.Any(l => l.Key == "kids") && dto.Lines.Any(l => l.Key == "kids:big" && l.Unit == 1100)
                  && !dto.Lines.Any(l => l.Key == "adultShort"), string.Join(", ", dto.Lines.Select(l => l.Key)));
            var back = NewOrder(s, SheetLayout.Tops);
            back.ApplyPricing(dto, null);
            Check("v0.7 PAYS: the split stays on when the prices come back", back.SplitKidsPrice, "");
            o.PriceLines.First(l => l.Key == "adultShort:main").UnitText = "1,450";
            o.PriceLines.First(l => l.Key == "adultShort:xs").UnitText = "1,250";
            o.PriceLines.First(l => l.Key == "kids:small").UnitText = "900";
            Pump();
            Check("v0.7 PAYS: totals with the split prices", o.Subtotal == 8 * 1450 + 2 * 1250 + 3 * 900 + 4 * 1100, o.Subtotal.ToString());

            // the page: taller than A5 on screen, no scrolling on the top cards, a small "+ Item"
            foreach (var dark in new[] { false })
            {
                ShellTheme.Apply(dark); Pump();
                var page = new Border { Width = 840, Height = o.DisplayHeight, Background = Brushes.White, Child = new OrderSheetView { DataContext = o } };
                var w = TestWindow(page, 900, 760);
                Pump(); Pump();
                var pays = FindAll<PaysSheetView>(page).First(IsShown);
                var addItem = (FrameworkElement)pays.FindName("AddItemButton");
                var scrolls = FindAll<ScrollViewer>(pays).Where(sv => IsShown(sv) && sv.ComputedVerticalScrollBarVisibility == Visibility.Visible).ToList();
                Check("v0.7 PAYS page: taller than A5 on screen, the printed sheet stays A5", o.DisplayHeight > SheetOutput.SheetH && o.SheetHeight == SheetOutput.SheetH, o.DisplayHeight.ToString());
                Check("v0.7 PAYS page: nothing scrolls", scrolls.Count == 0, scrolls.Count.ToString());
                Check("v0.7 PAYS page: a small + Item", addItem != null && addItem.ActualHeight <= 18 && addItem.ActualWidth <= 50, $"{addItem?.ActualWidth}x{addItem?.ActualHeight}");
                var bad = ContrastIssues(pays);
                Check("v0.7 PAYS page readable", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(page, "pays_v07_day");
                w.Close();
            }
            AppSession.SignOut();

            // ---- quotations: signature kept, table frame, PRO / IRO looks, account box
            var q = new QuotationRow { QuoteNo = "QT-27001", Letterhead = "pro", Customer = "Sumedha College", CustomerAddress = "Nittambuwa", Title = "Quotation for Satin Flags",
                                       QuoteDateText = "2026-12-15", Discount = 4500, ShowTotal = false, SignName = "Neilee", SignTitle = "Admin", SignPhone = "0771234567",
                                       Notes = "Order confirmation by paying 50% advance.\nThis quotation is valid for one month." };
            q.Items.Add(new QuoteItemDto { Description = "Satin Flag", Qty = 30, UnitPrice = 1600, Specs = { "One side flags (8ft * 1.5ft)" } });
            var lh = new LetterheadDef { Payment = "Acc Name: IRO Holdings\nAcc No: 1001017134\nBank: Commercial Bank\nBranch: Nittambuwa" };
            var pro = QuoteRenderer.BuildPages(q, lh, null)[0];
            var words = Texts(pro);
            Check("v0.7 quotation: Signed by, position and phone on the page", words.Contains("Neilee") && words.Contains("(Admin)") && words.Contains("(0771234567)"), string.Join(" | ", words.TakeLast(20)));
            Check("v0.7 quotation: account details as tidy rows", words.Contains("ACCOUNT DETAILS") && words.Contains("Acc No") && words.Contains("1001017134"), string.Join(" | ", words.TakeLast(14)));
            // the table: with a discount the last row does not close the table (the totals box does)
            var rowBorders = FindAll<Border>(pro).Where(b => b.BorderThickness.Left == 1 && b.BorderThickness.Right == 1 && b.BorderThickness.Bottom == 1 && b.BorderThickness.Top == 0).ToList();
            Check("v0.7 quotation: one closed table frame (no second box under the rows)", rowBorders.Count == 2 && rowBorders[0].CornerRadius.BottomLeft == 0 && rowBorders[1].CornerRadius.BottomLeft > 0,
                  string.Join(", ", rowBorders.Select(b => b.CornerRadius.BottomLeft)));
            Color HeadColor(FrameworkElement p) => FindAll<Border>(p).Select(b => b.Background).OfType<SolidColorBrush>().First(b => b.Color == QuoteRenderer.ThemeColor("pro") || b.Color == QuoteRenderer.ThemeColor("iro")).Color;
            q.Letterhead = "iro";
            var iro = QuoteRenderer.BuildPages(q, lh, null)[0];
            Check("v0.7 quotation: PRO dark green, IRO dark blue", HeadColor(pro) == QuoteRenderer.ThemeColor("pro") && HeadColor(iro) == QuoteRenderer.ThemeColor("iro")
                  && QuoteRenderer.ThemeColor("pro").G > QuoteRenderer.ThemeColor("pro").B && QuoteRenderer.ThemeColor("iro").B > QuoteRenderer.ThemeColor("iro").G, "");
            foreach (var (name, pg) in new[] { ("quote_pro", pro), ("quote_iro", iro) })
            {
                var host = new Border { Width = QuoteRenderer.A4W, Height = QuoteRenderer.A4H, Child = new Image { Source = QuoteRenderer.Render(pg, 96) } };
                var w = TestWindow(host, 820, 1150);
                UiShot(host, name);
                w.Close();
            }

            // ---- suggestions while typing
            AppSession.SignedIn(new Profile { Id = "v07-admin", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
            var qvm = new QuotationsViewModel();
            UiPrefs.Instance.Signers.Insert(0, new UiPrefs.Signature { Name = "Neilee Perera", Title = "Admin", Phone = "0771234567" });
            qvm.SignName = ""; qvm.SignTitle = ""; qvm.SignPhone = "";
            qvm.SignName = "Nei";
            var sug = qvm.SignerSuggestions.FirstOrDefault();
            Check("v0.7 quotation: half a name suggests the signer", qvm.HasSignerSuggestions && sug?.Name == "Neilee Perera", string.Join(", ", qvm.SignerSuggestions.Select(x => x.Name)));
            if (sug != null) qvm.PickSignerCommand.Execute(sug);
            Check("v0.7 quotation: picking a signer fills position and phone", qvm.SignName == "Neilee Perera" && qvm.SignTitle == "Admin" && qvm.SignPhone == "0771234567" && !qvm.HasSignerSuggestions,
                  $"{qvm.SignName}|{qvm.SignTitle}|{qvm.SignPhone}");
            UiPrefs.Instance.Signers.RemoveAll(x => x.Name == "Neilee Perera");
            qvm.List.Add(new QuotationRow { Customer = "Bairaha Garments", CustomerPhone = "0712223334", CustomerAddress = "Kurunegala" });
            qvm.Customer = "Baira";
            var cs = qvm.CustomerSuggestions.FirstOrDefault(x => x.Name == "Bairaha Garments");
            if (cs != null) qvm.PickCustomerSuggestionCommand.Execute(cs);
            Check("v0.7 quotation: half a customer name suggests the customer and fills phone and address", cs != null && qvm.Customer == "Bairaha Garments" && qvm.Phone == "0712223334"
                  && qvm.Address.Contains("Kurunegala"), $"{qvm.Customer}|{qvm.Phone}|{qvm.Address}");
            var qv = new Views.QuotationsView { DataContext = qvm };
            var qw = TestWindow(qv, 1280, 820);
            qvm.SignName = "Nei";
            UiPrefs.Instance.Signers.Insert(0, new UiPrefs.Signature { Name = "Neilee Perera", Title = "Admin", Phone = "0771234567" });
            qvm.SignName = "Neil"; Pump(); Pump();
            UiShot(qv, "quote_signer_suggestion");
            UiPrefs.Instance.Signers.RemoveAll(x => x.Name == "Neilee Perera");
            qw.Close();
            AppSession.SignOut();

            // ---- the short, brave line on Home with the name in colour
            var (line, _) = DailyQuote.Short("Neilee");
            var parts = DailyQuote.SplitName(line, "Neilee");
            Check("v0.7 Home line: short, with the name", line.Contains("Neilee") && line.Split(' ').Length <= 8 && parts.Name == "Neilee" && parts.Before + parts.Name + parts.After == line, line);

            // ---- memory: cards get small pictures, not the 2400 px artwork
            var big = new System.Windows.Media.Imaging.RenderTargetBitmap(2400, 1600, 96, 96, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) { dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(0, 0, 2400, 1600)); dc.DrawEllipse(Brushes.Orange, null, new Point(1200, 800), 600, 500); }
            big.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(big));
            using var ms = new System.IO.MemoryStream(); enc.Save(ms);
            var thumb = ImageLoader.DecodeThumb(ms.ToArray(), 360);
            Check("v0.7 memory: a card picture is decoded small", thumb is { PixelWidth: 360, IsFrozen: true }, thumb?.PixelWidth.ToString() ?? "-");
            Log.AppendLine($"PERF  card picture: {2400 * 1600 * 4 / 1048576.0:0.0} MB full size, {(thumb?.PixelWidth ?? 0) * (thumb?.PixelHeight ?? 0) * 4 / 1048576.0:0.00} MB as a card picture");
        }
        catch (Exception ex) { Check("v0.7 features", false, ex.ToString()); }
        finally { ShellTheme.Apply(false); AppSession.SignOut(); }
    }

    private static void Size(IEnumerable<SizeEntry> rows, string label, int qty)
    {
        var e = rows.First(r => r.Label == label);
        e.IsActive = true; e.Quantity = qty;
    }
}
