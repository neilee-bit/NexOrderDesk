using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.7.1 forgotten orders: an order in production that nobody has touched for a while (or whose delivery date has passed)
/// is probably finished but not marked done. The people holding it are asked, on a 50-second card with the order's picture:
/// <b>Ongoing</b> (ask again tomorrow) or <b>Completed</b>.
/// - A section worker (printing, pressing ...): Completed marks their own section done.
/// - v0.7.3: nobody else is asked (not Finance, not the Order Clerk) - only the sections given progress access.
/// No answer: asked again a few hours later. At most a few cards at a time, only in working hours.
/// </summary>
public static class ForgottenOrders
{
    /// <summary>A section worker's section untouched this long is asked about.</summary>
    public static readonly TimeSpan SectionIdle = TimeSpan.FromHours(36);
    /// <summary>The whole order (Clerk, Finance, Owners, Admin): untouched this long, or delivery passed by this many days.</summary>
    public static readonly TimeSpan OrderIdle = TimeSpan.FromDays(3);
    public const int OrderLateDays = 2;
    public const int PerRound = 3;
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan FirstAfter = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan NoAnswerAgain = TimeSpan.FromHours(4);
    /// <summary>v0.7.3 like every other notification: the user's time (10 seconds by default); longer while the mouse is on it.</summary>
    public static int Seconds => Notifier.Seconds;

    /// <summary>One question: the order, the section to mark done (null = the whole order) and why it is asked.</summary>
    public sealed record Ask(OrderRow Row, string? Stage, string Why)
    {
        public bool Whole => Stage == null;
        public string Key => Row.Id + ":" + (Stage ?? "order");
    }

    /// <summary>The Order Clerk, Finance, the Owners and the Admin complete a whole order.</summary>
    public static bool ClosesWholeOrder(Profile? me) => me is { Active: true } u &&
        (u.IsAdmin || u.CanFinanceCheck || u.CanUseClerk || u.Department is "order_clerk" or "admin" or Workflow.OwnerDept);

    /// <summary>The questions for this user now (oldest first), skipping those answered "Ongoing" today or unanswered lately.</summary>
    public static List<Ask> Find(IEnumerable<OrderRow> rows, Profile? me, DateTime now, IReadOnlyDictionary<string, DateTime> snoozed)
    {
        var list = new List<(Ask a, DateTime since)>();
        if (me is not { Active: true }) return new();
        if (me.StagePermissions.Count == 0) return new();           // v0.7.3 only the sections the Admin gave progress access to
        foreach (var r in rows)
        {
            if (r.Status != "approved" || r.IsCompleted || r.FinanceHold) continue;
            var idleSince = r.ActivityAt == default ? (r.ApprovedAt?.LocalDateTime ?? now) : r.ActivityAt.LocalDateTime;
            var idle = now - idleSince;
            var late = r.DeliveryDate is { } d ? (now.Date - d.Date).Days : 0;
            Ask? ask = null;
            // v0.7.3 asked only of the people responsible for the section the order is waiting in (their progress access),
            // never of Finance, the Order Clerk or others without that section
            var stage = new ProgressItem(r, me, now.Date).ActionStage;
            if (stage != null && stage != Workflow.FinalApproval && me.HasStage(stage) && (idle >= SectionIdle || late >= 1))
                ask = new Ask(r, stage, late >= 1 ? $"Delivery was {Days(late)} ago" : $"{Workflow.NameOf(stage)} open for {Days(Math.Max(1, (int)idle.TotalDays))}");
            if (ask == null) continue;
            if (snoozed.TryGetValue(Key(me, ask), out var until) && until > now) continue;
            list.Add((ask, idleSince));
        }
        return list.OrderBy(x => x.a.Row.DeliveryDate ?? DateTime.MaxValue).ThenBy(x => x.since).Select(x => x.a).ToList();
    }

    private static string Days(int n) => n == 1 ? "1 day" : $"{n} days";

    /// <summary>The snooze key (per signed-in user, as several people can use one PC).</summary>
    public static string Key(Profile me, Ask a) => me.Id + "/" + a.Key;

    /// <summary>"Ongoing": ask again tomorrow (from 8 in the morning).</summary>
    public static DateTime Tomorrow(DateTime now) => now.Date.AddDays(1).AddHours(8);

    /// <summary>Working hours: 8 in the morning to 7 in the evening, not on Sunday.</summary>
    public static bool WorkingHours(DateTime now) => now.DayOfWeek != DayOfWeek.Sunday && now.Hour >= 8 && now.Hour < 19;

    public static void Snooze(Profile me, Ask a, DateTime until)
    {
        var map = UiPrefs.Instance.ForgottenSnooze;
        map[Key(me, a)] = until;
        // forget answers older than two weeks
        foreach (var k in map.Where(x => x.Value < DateTime.Now.AddDays(-14)).Select(x => x.Key).ToList()) map.Remove(k);
        UiPrefs.Instance.Save();
    }

    /// <summary>"Completed": the section (section workers) or the whole order (Clerk, Finance, Owners, Admin).</summary>
    public static async Task CompleteAsync(Ask a)
    {
        if (a.Whole) await PromoApi.Instance.CloseForgottenOrderAsync(a.Row.Id);
        else await PromoApi.Instance.CompleteStageAsync(a.Row.Id, a.Stage!);
    }

    /// <summary>The card's question.</summary>
    public static string Question(Ask a) => a.Whole
        ? "Still ongoing, or is this order completed?"
        : $"Is {Workflow.NameOf(a.Stage)} still ongoing, or completed?";
}
