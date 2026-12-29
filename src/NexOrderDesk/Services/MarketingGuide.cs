using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Services;

/// <summary>
/// 1.0.3 the Marketing guide: for the first 7 days (per person, counted from the first Submit on this PC) Submit first shows a
/// short check of the order - one question per line, the delivery date first. OK sends the order to the Order Clerk (and the
/// sections that get it); Edit goes back to the sheet.
/// </summary>
public static class MarketingGuide
{
    public const int Days = 7;
    /// <summary>For the self-test: show the check even while the test runs.</summary>
    internal static bool TestShow { get; set; }

    /// <summary>True while this person's guide week runs (it starts at the first Submit).</summary>
    public static bool Active(string? userId, DateTime today)
    {
        if (string.IsNullOrEmpty(userId)) return false;
        var start = UiPrefs.Instance.GuideStart.TryGetValue(userId, out var s) ? s : (DateTime?)null;
        if (start == null) { UiPrefs.Instance.GuideStart[userId] = today.Date; UiPrefs.Instance.Save(); return true; }
        return today.Date < start.Value.Date.AddDays(Days);
    }

    public static int DaysLeft(string userId, DateTime today) =>
        UiPrefs.Instance.GuideStart.TryGetValue(userId, out var s) ? Math.Max(0, (s.Date.AddDays(Days) - today.Date).Days) : Days;

    /// <summary>The questions (label, value, warning) for an order - the delivery date first.</summary>
    public static List<(string Question, string Value, bool Warn)> Checks(OrderViewModel o, DateTime today)
    {
        var list = new List<(string, string, bool)>();
        var d = o.DeliveryDate.Date;
        int days = (d - today.Date).Days;
        var when = days switch { < 0 => "in the past!", 0 => "today!", 1 => "tomorrow", _ => $"in {days} days" };
        bool weekend = d.DayOfWeek == DayOfWeek.Sunday;
        list.Add(("Is the delivery date right?", $"{d:dddd, dd MMMM yyyy}  ({when})" + (weekend ? "  - a Sunday" : ""), days < 3 || weekend));
        list.Add(("Customer and phone number?", $"{Or(o.Customer.Trim())}   {Or(o.CustomerNumber.Trim(), "no number")}", o.Customer.Trim().Length == 0 || o.CustomerNumber.Trim().Length == 0));
        list.Add(("Order name?", Or(o.OrderName.Trim()), o.OrderName.Trim().Length == 0));
        int qty = o.IsFlags ? o.FlagTotal : o.TotalQuantity;
        list.Add(("Sizes and quantity checked one by one?", qty > 0 ? $"{qty} pcs in total" : "no quantities yet", qty == 0));
        list.Add(("Price and advance added (PAYS)?", o.OrderTotal > 0 ? $"Total Rs {o.OrderTotal:N2}" + (o.HasQueuedPayments ? " · payment added" : " · no payment yet") : "no price yet", o.OrderTotal <= 0));
        list.Add(("Artwork, colours and print details as the customer asked?", "Look at the sheet once more", false));
        return list;
    }

    private static string Or(string s, string empty = "not filled in") => s.Length > 0 ? s : empty;

    /// <summary>Shows the check (in the middle of the main window). True = send the order; false = back to editing.</summary>
    public static async Task<bool> ConfirmAsync(OrderViewModel o)
    {
        var me = AppSession.User?.Id;
        if (SelfTest.IsRunning && !TestShow) return true;                  // the self-test checks it on its own
        if (!Active(me, DateTime.Today) || Application.Current?.MainWindow is not { } win) return true;
        var panel = new StackPanel();
        foreach (var (q, v, warn) in Checks(o, DateTime.Today))
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 9) };
            var qt = new TextBlock { Text = (warn ? "⚠  " : "✓  ") + q, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            qt.SetResourceReference(TextBlock.ForegroundProperty, warn ? "ShellAmber" : "ShellText");
            var vt = new TextBlock { Text = v, FontSize = 12, Margin = new Thickness(22, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
            vt.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
            row.Children.Add(qt); row.Children.Add(vt);
            panel.Children.Add(row);
        }
        var left = DaysLeft(me!, DateTime.Today);
        var key = await CenterPrompt.ShowAsync(win, "\uE9D5", "Check the order before sending",
            "Go through each line. The delivery date matters most - a wrong date is the hardest mistake to fix later." +
            $" (This check is shown for your first week: {left} day{(left == 1 ? "" : "s")} left.)", panel,
            new CenterPrompt.Choice("Edit", "edit", Icon: "\uE70F"), new CenterPrompt.Choice("OK, send it", "ok", Main: true, Icon: "\uE73E"));
        return key == "ok";
    }
}
