using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views.Sections;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// v0.6.16 payments on PAYS before Submit (kept with the sheet, the balance recalculates, sent with the order), the
    /// short KLS+ / PS+ buttons and "+ Size" for sizes that are not on the sheet (3B to 18B ...).
    /// </summary>
    private static void PromoV0616(SettingsService s)
    {
        try
        {
            AppSession.SignedIn(new Profile { Id = "v0616-clerk", DisplayName = "Clerk", Department = "office", SheetRole = "clerk", CanViewSheets = true, Active = true });

            // ---- PAYS before Submit
            var o = NewOrder(s, SheetLayout.Tops);
            o.OrderNumber = "1343"; o.OrderName = "Club tees"; o.Customer = "Kokila";
            o.AdultShort[1].Quantity = 10; o.AdultShort[2].Quantity = 10;
            o.Cloud = new CloudActions(() => Task.CompletedTask, _ => { });
            o.IsAdvanceSide = true; Pump();
            o.PriceLines.First().UnitText = "1,500";
            var live = Host(o); Pump();
            var panel = FindAll<PaysPaymentPanel>(live).First();
            var texts = Texts(live);
            Check("v0.6.16 PAYS before Submit: the payment entry is there (no 'Submit the order first')",
                  !texts.Any(t => t.Contains("Submit the order first")) && texts.Contains("Add Slip") && texts.Contains("Add payment"), string.Join(" | ", texts.TakeLast(25)));
            panel.AddToSheetForTest(12000, null, "Advance cash", 1); Pump();
            Check("v0.6.16 PAYS before Submit: the payment is kept with the sheet and the balance recalculates at once",
                  o.HasQueuedPayments && o.WaitingPaid == 12000 && o.Balance == 30000 - 12000 && o.BalanceText == Money.Text(18000) && o.HasPendingPaid && o.HasAdvPayment,
                  $"{o.WaitingPaid} {o.BalanceText}");
            texts = Texts(live);
            Check("v0.6.16 PAYS before Submit: listed as NEW - goes with the order", texts.Contains("NEW") && texts.Contains("On Submit") && texts.Any(t => t.Contains("12,000.00")),
                  string.Join(" | ", texts.TakeLast(25)));
            panel.AddToSheetForTest(18000, null, "Balance", 1); Pump();
            Check("v0.6.16 PAYS before Submit: the second payment pays it off (Auto = FULL)", o.Balance == 0 && o.QueuedPayments[1].Row.IsFull && o.BalanceLabel == "Paid - waiting for Finance",
                  o.BalanceLabel);
            UiShot(live, "pays_before_submit_day");
            o.UnqueuePayment(o.QueuedPayments[1]); Pump();
            Check("v0.6.16 PAYS before Submit: removing a payment recalculates the balance", o.Balance == 18000 && o.QueuedPayments.Count == 1, o.BalanceText);

            // ---- sizes: KLS+ / PS+ / + Size
            var t = NewOrder(s, SheetLayout.Tops);
            var tl = Host(t); Pump();
            var pills = FindAll<ButtonBase>(tl).Where(b => IsShown(b) && b.Content is string c && (c is "KLS+" or "PS+" or "+ Size")).ToList();
            Check("v0.6.16 sizes: short KLS+, PS+ and + Size buttons", pills.Count == 3 && pills.All(b => b.ActualWidth <= 40) && !Texts(tl).Contains("+ Kids L/S") && !Texts(tl).Contains("+ PS sizes"),
                  string.Join(", ", pills.Select(b => $"{b.Content}:{b.ActualWidth}")));
            t.AddSizeCommand.Execute(null); Pump();
            Check("v0.6.16 sizes: + Size adds an 'Other sizes' column", t.IncludeOtherSizes && t.SizeColumns.Any(c => c.Header == "Other sizes"), string.Join(", ", t.SizeColumns.Select(c => c.Header)));
            var labels = Enumerable.Range(3, 16).Select(n => n + "B").ToList();          // 3B to 18B
            for (int i = 0; i < labels.Count; i++)
            {
                if (i >= t.OptionalSizes.Count) t.AddSizeCommand.Execute(null);
                t.OptionalSizes[i].Label = labels[i];
                t.OptionalSizes[i].Quantity = 2;
            }
            t.AdultShort[2].Quantity = 5;
            Pump();
            Check("v0.6.16 sizes: 3B to 18B with quantities count in the total", t.OptionalSizes.Count == 16 && t.TotalQuantity == 16 * 2 + 5, t.TotalQuantity.ToString());
            t.RefreshPriceLines();
            var other = t.PriceLines.FirstOrDefault(l => l.Key == "optional");
            Check("v0.6.16 sizes: PAYS prices the other sizes as their own line", other is { Qty: 32 } && other.Label == "Other sizes", other?.Qty.ToString() ?? "-");
            var tw = TestWindow(new SizeTablePanel { DataContext = t }, 620, 420);
            UiShot((FrameworkElement)tw.Content, "sizes_other_editing");
            tw.Close();

            var dto = t.CaptureSheet(img => AssetStore.Register(img));
            var back = SheetDto.FromJson(System.Text.Json.JsonDocument.Parse(dto.ToJson().GetRawText()).RootElement)!;
            var b2 = NewOrder(s, SheetLayout.Tops);
            b2.ApplySheet(back, new Dictionary<string, ImageSource>());
            Pump();
            Check("v0.6.16 sizes: the other sizes are kept with the order", b2.IncludeOtherSizes && b2.OptionalSizes.Count == 16 && b2.OptionalSizes[15].Label == "18B" && b2.TotalQuantity == t.TotalQuantity,
                  $"{b2.OptionalSizes.Count} {b2.TotalQuantity}");
            b2.SetEditable(false);
            var sub = Host(b2); Pump();
            var stexts = Texts(sub);
            Check("v0.6.16 sizes: the submitted sheet shows them", stexts.Contains("Other sizes") && stexts.Contains("3B") && stexts.Contains("18B"), string.Join(" | ", stexts.Take(40)));
            var sw = TestWindow(new SizeTablePanel { DataContext = b2 }, 620, 300);
            UiShot((FrameworkElement)sw.Content, "sizes_other_submitted");
            sw.Close();

            t.RemoveOtherSizesCommand.Execute(null); Pump();
            Check("v0.6.16 sizes: × takes the column away", !t.IncludeOtherSizes && t.SizeColumns.All(c => c.Header != "Other sizes") && t.TotalQuantity == 5, t.TotalQuantity.ToString());

            var bt = NewOrder(s, SheetLayout.Bottoms);
            bt.AddSizeCommand.Execute(null);
            Check("v0.6.16 sizes: + Size on bottoms opens the Optional sizes column", bt.IncludeExtraSizes, "");
        }
        catch (Exception ex) { Check("v0.6.16 features", false, ex.ToString()); }
        finally { AppSession.SignOut(); }
    }
}
