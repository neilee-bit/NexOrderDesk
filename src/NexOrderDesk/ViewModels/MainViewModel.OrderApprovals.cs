using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.ViewModels;

/// <summary>1.0.3 one order waiting for approval (the Approvals section).</summary>
public sealed class ApprovalItem : ObservableObject
{
    public ApprovalItem(OrderRow r) { Row = r; }
    public OrderRow Row { get; }
    public string Id => Row.Id;
    public string NumberText => Row.OrderNumber.Length > 0 ? "#" + Row.OrderNumber : "(no number)";
    public string Title => Row.OrderName.Length > 0 ? Row.OrderName : Row.OrderTypeName;
    public string Customer => Row.Customer;
    public string TypeName => Row.OrderTypeName;
    public string ByText => $"Approved by {(Row.ApprovedByName is { Length: > 0 } n ? n : "the Order Clerk")}" +
                            (Row.CreatedByName.Length > 0 ? $" · sent by {Row.CreatedByName}" : "");
    public string DeliveryText => Row.DeliveryDate is { } d ? "Delivery " + d.ToString("ddd dd MMM") : "No delivery date";
    public bool DeliverySoon => Row.DeliveryDate is { } d && d <= DateTime.Today.AddDays(2);
    private bool _busy;
    public bool IsBusy { get => _busy; set => Set(ref _busy, value); }
}

public partial class MainViewModel
{
    // ------------------------------------------------------------------ 1.0.3 order approval
    public ObservableCollection<ApprovalItem> ApprovalsWaiting { get; } = new();
    public int ApprovalCount => ApprovalsWaiting.Count;
    public bool HasApprovals => ApprovalsWaiting.Count > 0;
    /// <summary>1.0.4 the Approvals section is there only while order approval is ON, for the approver (and the Admin).</summary>
    public bool CanSeeApprovals => OrderApproval.CanApprove(AppSession.User);
    public bool IsApprovalsSection { get => _section == AppSection.Approvals; set { if (value) Section = AppSection.Approvals; else OnPropertyChanged(); } }
    private string _approvalsStatus = "";
    public string ApprovalsStatus { get => _approvalsStatus; private set => Set(ref _approvalsStatus, value); }

    private ICommand? _approveCmd, _declineApprovalCmd, _viewApprovalCmd;
    public ICommand ApproveWaitingCommand => _approveCmd ??= new RelayCommand(p => { if (p is ApprovalItem a) _ = DecideAsync(a, true, ""); });
    public ICommand DeclineWaitingCommand => _declineApprovalCmd ??= new RelayCommand(p => { if (p is ApprovalItem a) _ = DeclineWaitingAsync(a); });
    /// <summary>1.0.4 View: the order sheet, its back and PAYS in one window with Approve / Decline (no jumping to other sections).</summary>
    public ICommand ViewWaitingCommand => _viewApprovalCmd ??= new RelayCommand(p => { if (p is ApprovalItem a) _ = ViewForApprovalAsync(a); });

    private async Task ViewForApprovalAsync(ApprovalItem a)
    {
        if (a.IsBusy) return;
        a.IsBusy = true;
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.AppStarting;
        try
        {
            var o = await LoadOrderAsync(a.Id, SheetMode.ClerkReview);
            if (o == null) return;
            o.SetEditable(false);
            Views.OrderSheetWindow.ShowForApproval(o, a.Row, async (ok, note) =>
            {
                await DecideAsync(a, ok, note);
                if (!ApprovalsWaiting.Contains(a)) return true;
                System.Windows.MessageBox.Show(ApprovalsStatus, ok ? "Approve order" : "Decline order");
                return false;
            });
        }
        catch (CloudException ex) { ApprovalsStatus = ex.Message; }
        finally { a.IsBusy = false; System.Windows.Input.Mouse.OverrideCursor = null; }
    }

    /// <summary>Loads the orders waiting for this approver (every 30 s, and when the section opens).</summary>
    public async Task LoadApprovalsAsync()
    {
        if (!CanSeeApprovals) { if (ApprovalsWaiting.Count > 0) { ApprovalsWaiting.Clear(); RaiseApprovals(); } return; }
        try
        {
            var rows = await PromoApi.Instance.ApprovalsWaitingAsync();
            var ids = rows.Select(r => r.Id).ToList();
            if (ids.SequenceEqual(ApprovalsWaiting.Select(a => a.Id))) return;
            ApprovalsWaiting.Clear();
            foreach (var r in rows) ApprovalsWaiting.Add(new ApprovalItem(r));
            ApprovalsStatus = "";
            RaiseApprovals();
        }
        catch (CloudException ex) { if (_section == AppSection.Approvals) ApprovalsStatus = ex.Message; }
    }

    private void RaiseApprovals()
    {
        OnPropertyChanged(nameof(ApprovalCount)); OnPropertyChanged(nameof(HasApprovals));
    }

    private async Task DeclineWaitingAsync(ApprovalItem a)
    {
        var note = Views.PromptWindow.Ask(Application.Current.MainWindow, "Decline order",
            $"Why is order {a.NumberText} not approved? The Order Clerk sees this and corrects the order.", "", multiline: true, okText: "Decline");
        if (note == null) return;
        if (note.Trim().Length == 0) { MessageBox.Show(Application.Current.MainWindow, "Please write why, so the order can be corrected.", "Decline order"); return; }
        await DecideAsync(a, false, note.Trim());
    }

    private async Task DecideAsync(ApprovalItem a, bool ok, string note)
    {
        try
        {
            a.IsBusy = true;
            await PromoApi.Instance.DecideApprovalAsync(a.Id, ok, note);
            ApprovalsWaiting.Remove(a);
            RaiseApprovals();
            ApprovalsStatus = ok ? $"✔  {a.NumberText} approved - the Order Clerk can print it now." : $"{a.NumberText} sent back to the Order Clerk.";
            _ = RefreshAsync(quiet: true);
        }
        catch (CloudException ex) { ApprovalsStatus = ex.Message; }
        finally { a.IsBusy = false; }
    }

    // ------------------------------------------------------------------ 1.0.3 "Ask for edit"
    /// <summary>The Marketing orders this Order Clerk has open for review (kept marked "open" online every minute).</summary>
    private readonly HashSet<string> _openForReview = new();
    private readonly HashSet<long> _editAsks = new();

    private void MarkOpen(string id, bool open)
    {
        if (open) _openForReview.Add(id); else if (!_openForReview.Remove(id)) return;
        _ = SetOpenQuietlyAsync(id, open);
    }

    private static async Task SetOpenQuietlyAsync(string id, bool open)
    {
        try { await PromoApi.Instance.SetOrderOpenAsync(id, open); } catch (CloudException) { /* an older server: no "Ask for edit" */ }
    }

    /// <summary>Every minute: still open (a tab closed elsewhere, e.g. by approve, is let go).</summary>
    private void KeepOpenMarks()
    {
        foreach (var id in _openForReview.ToList())
        {
            var t = Tabs.FirstOrDefault(t => t.CloudId == id && t.IsClerkReview);
            if (t == null || t.CloudStatus != "submitted") MarkOpen(id, false);
            else _ = SetOpenQuietlyAsync(id, true);
        }
    }

    /// <summary>
    /// The Order Clerk: Marketing asks to edit an order that is open here. A card in the middle of the window that cannot be
    /// closed for 5 seconds (and blocks the app behind it); OK closes the tab here and lets Marketing edit.
    /// </summary>
    private async Task HandleEditRequestAsync(OrderEvent e)
    {
        if (!_editAsks.Add(e.Id)) return;
        var tab = Tabs.FirstOrDefault(t => t.CloudId == e.OrderId);
        if (tab == null)
        {
            // not open here any more: Marketing can edit at once
            try { await PromoApi.Instance.AnswerEditRequestAsync(e.Id, true); } catch (CloudException) { }
            return;
        }
        if (Application.Current?.MainWindow is not { } win) return;
        var who = e.ActorName.Length > 0 ? e.ActorName : "Marketing";
        var details = $"Order {(tab.OrderNumber.Trim().Length > 0 ? "#" + tab.OrderNumber.Trim() : "")} {tab.OrderName}".Trim()
                      + (tab.Customer.Trim().Length > 0 ? $"\nCustomer: {tab.Customer.Trim()}" : "")
                      + $"\nDelivery: {tab.DeliveryDate:ddd dd MMM yyyy}";
        var key = await CenterPrompt.ShowLockedAsync(win, "\uE8BD", $"{who} wants to edit this order",
            details + $"\n\nOK closes the order here (changes you have not approved are not kept) and {who} can edit it. " +
            "You get it back when they submit it again.", null, 5,
            new CenterPrompt.Choice("Not now", "no"), new CenterPrompt.Choice("OK, close it", "ok", Main: true));
        bool ok = key == "ok";
        try { await PromoApi.Instance.AnswerEditRequestAsync(e.Id, ok); }
        catch (CloudException ex) { Toast("Ask for edit", ex.Message, StatusBrushes.Red); return; }
        if (ok)
        {
            _openForReview.Remove(e.OrderId);
            if (Tabs.Contains(tab)) RemoveTab(tab);
            Toast("Order closed", $"{who} can edit it now.", StatusBrushes.Green);
        }
    }

    /// <summary>Marketing: the answer to "Ask for edit".</summary>
    private void EditAnswered(OrderEvent e)
    {
        var tab = Tabs.FirstOrDefault(t => t.CloudId == e.OrderId && t.IsMarketingSheet);
        if (tab == null) return;
        if (e.Kind == "edit_allowed") tab.EditAllowed(); else tab.EditRefused(e.ActorName);
    }

    /// <summary>Marketing: keeps "Ask for edit" right on the open tabs (who has the order open now).</summary>
    private void UpdateOpenedBy(IEnumerable<OrderRow> rows)
    {
        var me = AppSession.User?.Id;
        foreach (var t in Tabs.Where(t => t.IsMarketingSheet && t.CloudId != null))
        {
            var r = rows.FirstOrDefault(x => x.Id == t.CloudId);
            if (r == null) continue;
            t.OpenedByOther = r.Status == "submitted" && r.IsOpenElsewhere && r.OpenedBy != me ? (r.OpenedByName.Length > 0 ? r.OpenedByName : "The Order Clerk") : "";
            if (t.OpenedByOther.Length == 0) t.EditAsked = false;
        }
    }
}
