using System.IO;
using System.Windows;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// v0.6.14 an Order Clerk order that cannot be sent into production is never silently lost: red banner with
    /// "Send into production", kept on this PC (opens again at the next start), a log line, an automatic retry.
    /// </summary>
    private static void PromoV0614(SettingsService s)
    {
        Window? w = null;
        string? key = null;
        try
        {
            var o = NewOrder(s, SheetLayout.Tops);
            o.OrderNumber = "991334"; o.OrderName = "Send test"; o.Customer = "Test customer";
            o.Kids[0].Quantity = 5;
            var actions = new CloudActions(() => Task.CompletedTask, _ => { });
            o.Cloud = actions;
            o.SetEditable(false);
            // offline (the self-test has no server): the send fails
            actions.AfterLocalSubmitAsync(o).GetAwaiter().GetResult();
            key = o.UnsentKey;
            Check("v0.6.14 not sent: the sheet says NOT in production with Send into production", o.SendFailed && o.SendFailedText.Contains("NOT in production") && o.SendAgainCommand.CanExecute(null),
                  o.SendFailedText);
            var kept = UnsentStore.All().FirstOrDefault(e => e.Key == key);
            Check("v0.6.14 not sent: kept safe on this PC (number, name, sheet)", kept != null && kept.OrderNumber == "991334" && kept.OrderName == "Send test" && kept.Sheet.ValueKind == System.Text.Json.JsonValueKind.Object,
                  kept?.Error ?? "-");
            Check("v0.6.14 not sent: written in the log", File.Exists(AppLog.FilePath) && File.ReadAllText(AppLog.FilePath).Contains("991334 NOT sent"), AppLog.FilePath);
            var dto = SheetDto.FromJson(kept!.Sheet)!;
            var again = NewOrder(s, SheetLayout.Tops);
            again.ApplySheet(dto, new Dictionary<string, System.Windows.Media.ImageSource>());
            Check("v0.6.14 not sent: the kept sheet opens again with its sizes", again.Kids[0].Quantity == 5, $"{again.Kids[0].Quantity}");
            var live = Host(o); Pump();
            var texts = Texts(live);
            Check("v0.6.14 not sent: the red banner is on the sheet", texts.Contains("NOT IN PRODUCTION YET") && texts.Contains("Send into production"), string.Join(" | ", texts.Where(t => t.Contains("production", StringComparison.OrdinalIgnoreCase)).Take(5)));
            UiShot(live, "sheet_not_sent_banner");
            Close(live, o);
            UnsentStore.Remove(o);
            Check("v0.6.14 sent: the kept copy is removed", !UnsentStore.All().Any(e => e.Key == key), "");
            again.Detach(); o.Detach();
        }
        catch (Exception ex) { Fail("v0.6.14 not sent: " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault()); }
        finally
        {
            w?.Close();
            if (key != null) try { File.Delete(Path.Combine(UnsentStore.Dir, key + ".json")); } catch { }
        }
    }
}
