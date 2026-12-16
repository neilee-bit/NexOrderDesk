using System.Windows;
using NexOrderDesk.Cloud;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>v0.7.1 forgotten orders: ask the people holding an old order whether it is still ongoing or completed.</summary>
public partial class MainViewModel
{
    private DateTime _forgottenNext = DateTime.Now + ForgottenOrders.FirstAfter;
    private readonly HashSet<string> _forgottenOpen = new();

    /// <summary>Called after the orders in production are refreshed; asks at most every 30 minutes, in working hours.</summary>
    private void CheckForgottenOrders()
    {
        var now = DateTime.Now;
        if (now < _forgottenNext || AppSession.User is not { Active: true } me || !AppSession.IsOnline) return;
        _forgottenNext = now + ForgottenOrders.Every;
        if (!ForgottenOrders.WorkingHours(now) || _forgottenOpen.Count > 0) return;
        var asks = ForgottenOrders.Find(Progress.AllRows, me, now, UiPrefs.Instance.ForgottenSnooze).Take(ForgottenOrders.PerRound).ToList();
        foreach (var a in asks) AskForgotten(me, a);
    }

    private void AskForgotten(Profile me, ForgottenOrders.Ask a)
    {
        var r = a.Row;
        var notice = new OrderNotice(a.Whole ? "Forgotten order?" : "Still on " + Workflow.NameOf(a.Stage) + "?",
            r.OrderNumber, r.OrderName.Length > 0 ? r.OrderName : r.OrderTypeName, r.Customer, r.Preview, StatusBrushes.Amber, r.Id, a.Why);
        var key = ForgottenOrders.Key(me, a);
        bool shown = Notifier.AskOrder(notice, ForgottenOrders.Question(a),
            completed: async () =>
            {
                try
                {
                    await ForgottenOrders.CompleteAsync(a);
                    _forgottenOpen.Remove(key);
                    _ = RefreshAsync();
                    return null;
                }
                catch (CloudException ex) { return ex.Message; }
            },
            ongoing: () => { _forgottenOpen.Remove(key); ForgottenOrders.Snooze(me, a, ForgottenOrders.Tomorrow(DateTime.Now)); },
            noAnswer: () => { _forgottenOpen.Remove(key); ForgottenOrders.Snooze(me, a, DateTime.Now + ForgottenOrders.NoAnswerAgain); },
            view: () => OpenDetail(r),
            seconds: ForgottenOrders.Seconds);
        if (shown) _forgottenOpen.Add(key);
    }
}
