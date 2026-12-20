using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// v0.6.10: "Finance first" (no print / not in production while Finance checks), the Order Clerk's "waiting for Finance"
    /// list, the PAYS side of the Payments window, Finance's front header, and the small cloud copies of pictures / slips.
    /// </summary>
    private static void PromoV0610(SettingsService s)
    {
        // ---- cloud copies: small picture (also on a background thread), slips readable, big PDFs not copied
        try
        {
            var big = TestJpeg(2400, 1600);
            var copy = System.Threading.Tasks.Task.Run(() => CloudMirror.Make(AssetStore.Bucket, big)).GetAwaiter().GetResult();
            int edge = 0;
            if (copy is { } c) { var d = BitmapDecoder.Create(new MemoryStream(c.Data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); edge = Math.Max(d.Frames[0].PixelWidth, d.Frames[0].PixelHeight); }
            Check("v0.6.10 cloud copy: preview picture made small (640 px), on a background thread",
                  copy != null && copy.Value.Data.Length < big.Length && edge <= CloudMirror.PreviewEdge && edge >= CloudMirror.PreviewEdge - 2, $"{big.Length} -> {copy?.Data.Length} bytes, {edge} px");
            var slip = CloudMirror.Make("attachments", big);
            int slipEdge = 0;
            if (slip is { } sc) { var d = BitmapDecoder.Create(new MemoryStream(sc.Data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); slipEdge = Math.Max(d.Frames[0].PixelWidth, d.Frames[0].PixelHeight); }
            Check("v0.6.10 cloud copy: payment slip stays readable (1400 px)", slipEdge == CloudMirror.SlipEdge, $"{slipEdge} px");
            var pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n% test\n");
            var bigPdf = new byte[2_000_000]; pdf.CopyTo(bigPdf, 0);
            Check("v0.6.10 cloud copy: small PDF slip copied, big PDF not, other files not",
                  CloudMirror.Make("attachments", pdf) is { Type: "application/pdf" } && CloudMirror.Make("attachments", bigPdf) == null
                  && CloudMirror.Make("attachments", new byte[] { 1, 2, 3, 4, 5, 6 }) == null && CloudMirror.Make(AssetStore.Bucket, pdf) == null, "");
            Check("v0.6.10 cloud copy: only sheet pictures and order attachments", CloudMirror.Wanted(AssetStore.Bucket) && CloudMirror.Wanted("attachments") && !CloudMirror.Wanted("documents"), "");
        }
        catch (Exception ex) { Fail("v0.6.10 cloud copy: " + ex.GetType().Name + ": " + ex.Message); }

        // ---- Finance first: the Order Clerk's lists and the sheet
        var held = new OrderRow { Id = "v0610-h", OrderNumber = "1301", OrderName = "Held order", Customer = "Hold Test", Status = "approved", FinanceStatus = "pending", FinanceHold = true, ApprovedAt = DateTimeOffset.Now };
        var rej = new OrderRow { Id = "v0610-r", OrderNumber = "1302", OrderName = "Rejected order", Customer = "Hold Test", Status = "approved", FinanceStatus = "rejected", FinanceHold = true, FinanceNote = "advance missing", ApprovedAt = DateTimeOffset.Now };
        var hi = new CloudOrderItem(held); var ri = new CloudOrderItem(rej);
        Check("v0.6.10 finance first: waiting order says so", hi.StatusText == "Waiting for Finance" && hi.StageText == "Waiting for Finance" && hi.HoldText.StartsWith("At Finance") && !hi.HoldRejected, $"{hi.StatusText} / {hi.StageText}");
        Check("v0.6.10 finance first: Finance's reason shown in red", ri.HoldRejected && ri.HoldText.Contains("advance missing") && ri.StageText.StartsWith("Finance:"), ri.HoldText);

        AppSession.SignedIn(new Profile { Id = "v0610-clerk", DisplayName = "Clerk", Department = "order_clerk", CanViewSheets = true, SheetRole = "clerk", Active = true });
        try
        {
            var o = NewOrder(s, SheetLayout.Tops);
            o.Mode = SheetMode.ClerkReview; o.CloudId = Guid.NewGuid().ToString(); o.CloudStatus = "approved"; o.FinanceStatus = "pending"; o.FinanceHold = true;
            o.OrderNumber = "1301"; o.SetEditable(false);
            var live = Host(o); Pump();
            var badge = FindAll<TextBlock>(live).FirstOrDefault(t => t.Text.Contains("Print after approval"));
            Check("v0.6.10 finance first: no Print / PDF for the Order Clerk while Finance checks", o.PrintWaitsForFinance && !o.ShowPrintPdf
                  && !IsShown(Find<FrameworkElement>(live, "PrintButton")) && badge != null && IsShown(badge), "");
            o.FinanceHold = false; o.FinanceStatus = "approved"; Pump();
            Check("v0.6.10 finance first: FIN. OK opens Print / PDF", o.ShowPrintPdf && IsShown(Find<FrameworkElement>(live, "PrintButton")) && !IsShown(badge), "");
            Close(live, o);
        }
        catch (Exception ex) { Fail("v0.6.10 finance first sheet: " + ex.GetType().Name + ": " + ex.Message); }
        finally { try { AppSession.SignOut(); } catch { } }

        // ---- Payments window: Payments | PAYS (Finance adds the customer number there)
        AppSession.SignedIn(new Profile { Id = "v0610-fin", DisplayName = "Fin", Department = "finance", CanFinanceCheck = true, Active = true });
        try
        {
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                var w = PaymentsWindow.ForTest("#1290  ·  PAYS test  ·  Customer A", Array.Empty<PaymentRow>());
                w.ShowActivated = false; w.ShowInTaskbar = false; w.Left = -4000; w.Top = -4000; w.WindowStartupLocation = WindowStartupLocation.Manual;
                w.Show(); Pump();
                var row = new OrderRow { Id = "test-order", OrderNumber = "1290", OrderName = "Cricket club jerseys", Customer = "Customer A", CustomerNumber = "",
                                         Coordinator = "Nimal", OrderTypeName = "T-Shirt Order", DeliveryDateText = DateTime.Today.AddDays(5).ToString("yyyy-MM-dd") };
                var pricing = new PricingDto { Discount = 500, Lines = { new PriceLineDto { Key = "S-XL", Label = "S to XL", Unit = 1450, Qty = 20 }, new PriceLineDto { Key = "2XL", Label = "2XL - 3XL", Unit = 1650, Qty = 4 } } };
                var fin = new OrderFinance { OrderId = "test-order", Pricing = pricing.ToJson(), Total = 20*1450 + 4*1650 - 500, Paid = 10000 };
                ((RadioButton)w.FindName("ShowPaysSide")).IsChecked = true; Pump();
                w.ShowPays(row, fin); Pump();
                var pane = (FrameworkElement)w.FindName("PaysPane");
                var texts = Texts(pane);
                Check($"v0.6.10 payments ({tag}): PAYS side in the same window (history hidden)", pane.IsVisible && !((FrameworkElement)w.FindName("HistoryCard")).IsVisible
                      && !((FrameworkElement)w.FindName("EntryCard")).IsVisible, "");
                Check($"v0.6.10 payments ({tag}): PAYS shows order no., customer, prices and total",
                      texts.Contains("#1290") && texts.Contains("Customer A") && texts.Any(t => t.Contains("29,000")) && texts.Any(t => t.Contains(Money.Text(fin.Total))),
                      string.Join(" | ", texts.Take(30)));
                Check($"v0.6.10 payments ({tag}): red box when the customer number is missing, Finance can add it",
                      ((FrameworkElement)w.FindName("PaysPhoneMissing")).IsVisible && ((Button)w.FindName("PaysNumberEdit")).IsVisible && ((Button)w.FindName("PaysNumberEdit")).Content as string == "Add", "");
                var bad = ContrastIssues((FrameworkElement)w.Content);
                Check($"v0.6.10 payments PAYS readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot((FrameworkElement)w.Content, "payments_pays_" + tag);
                ((RadioButton)w.FindName("ShowPaymentsSide")).IsChecked = true; Pump();
                Check($"v0.6.10 payments ({tag}): back to the payments", !pane.IsVisible && ((FrameworkElement)w.FindName("HistoryCard")).IsVisible, "");
                w.Close();
            }
        }
        catch (Exception ex) { Fail("v0.6.10 payments PAYS: " + ex.GetType().Name + ": " + ex.Message); }
        finally { try { AppSession.SignOut(); } catch { } ShellTheme.Apply(true); Pump(); }
    }

    private static byte[] TestJpeg(int w, int h)
    {
        var px = new byte[w * h * 3];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int i = (y * w + x) * 3; px[i] = (byte)(x * 255 / w); px[i + 1] = (byte)(y * 255 / h); px[i + 2] = (byte)((x ^ y) & 0xFF); }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, px, w * 3);
        var enc = new JpegBitmapEncoder { QualityLevel = 92 };
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
