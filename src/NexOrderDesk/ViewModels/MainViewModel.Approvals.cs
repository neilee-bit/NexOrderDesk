using System.Collections.ObjectModel;
using System.Windows.Input;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.ViewModels;

/// <summary>
/// v0.7.3 "Approval before printing": the approver's side lists in Order Sheets - Waiting for approval (the Order Clerk's own
/// orders and the Marketing orders she approved) and Approved (recently approved). The lists sit above the Order Clerk /
/// Marketing lists as a small switch: Orders · Waiting · Approved.
/// </summary>
public partial class MainViewModel
{
    private string _approvalTab = "";
    private DateTime _approvalLoaded = DateTime.MinValue;
    private bool _approvalHooked;

    public ObservableCollection<CloudOrderItem> ApprovedForPrint { get; } = new();
    public int ApprovedForPrintCount => ApprovedForPrint.Count;
    public bool HasApprovedForPrint => ApprovedForPrint.Count > 0;

    /// <summary>The approver sees the approval lists (approval before printing on).</summary>
    public bool ShowApprovalTabs => PrintApproval.On && PrintApproval.CanApproveNow && AppSession.IsOnline;
    public bool IsSideOrders { get => _approvalTab == "" || !ShowApprovalTabs; set { if (value) SetApprovalTab(""); } }
    public bool IsSideWaiting { get => _approvalTab == "waiting" && ShowApprovalTabs; set { if (value) SetApprovalTab("waiting"); } }
    public bool IsSideApproved { get => _approvalTab == "approved" && ShowApprovalTabs; set { if (value) SetApprovalTab("approved"); } }
    public bool ShowClerkPanel => IsClerkLayout && IsSideOrders;
    public bool ShowMarketingPanel => IsMarketingLayout && IsSideOrders;
    public string ApproverText => PrintApproval.ApproverName.Length > 0 ? "Approver: " + PrintApproval.ApproverName : "Approver: Finance / Owners";

    private void SetApprovalTab(string tab)
    {
        _approvalTab = tab;
        RaiseApprovalUi();
    }

    private void RaiseApprovalUi()
    {
        foreach (var n in new[] { nameof(ShowApprovalTabs), nameof(IsSideOrders), nameof(IsSideWaiting), nameof(IsSideApproved), nameof(ShowClerkPanel),
                                  nameof(ShowMarketingPanel), nameof(ApproverText), nameof(ApprovedForPrintCount), nameof(HasApprovedForPrint) })
            OnPropertyChanged(n);
    }

    private void EnsureApprovalHooks()
    {
        if (!_approvalHooked)
        {
            _approvalHooked = true;
            PrintApproval.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                foreach (var t in Tabs) t.RaisePrintUi();
                RaiseApprovalUi();
            }));
            OrderViewModel.ApprovedForPrint += () => _ = RefreshAsync();
        }
    }

    /// <summary>After each refresh of the approved orders: the recently approved ones; the setting is read again once a minute.</summary>
    private void UpdateApprovals(List<OrderRow> approved)
    {
        var since = DateTimeOffset.Now.AddDays(-14);
        Replace(ApprovedForPrint, approved.Where(r => r.PrintApprovedAt is { } t && t > since).OrderByDescending(r => r.PrintApprovedAt).Take(60)
                                          .Select(r => new CloudOrderItem(r)));
        RaiseApprovalUi();
    }
}
