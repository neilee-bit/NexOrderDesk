using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Models;
namespace NexOrderDesk.ViewModels;

/// <summary>How an open order sheet is used.</summary>
public enum SheetMode
{
    /// <summary>Order Clerk's own sheet (or offline) - works exactly like NexOrderDesk 2.9; online it goes straight into production.</summary>
    Local,
    /// <summary>A Marketing order opened by the Order Clerk from the incoming list: check, complete, Approve or Decline.</summary>
    ClerkReview,
    /// <summary>Marketing layout: delivery / name / customer / customer no. / coordinator (no order number), with Price and Advance.</summary>
    Marketing,
    /// <summary>v0.3 Finance Checking: a Marketing order shown read-only (sheet, price, advance, payment documents) to approve or reject.</summary>
    FinanceReview
}

/// <summary>What the order sheet asks the online part of the app to do (implemented by Services.CloudActions).</summary>
public interface ICloudActions
{
    Task SubmitMarketingAsync(OrderViewModel o);
    Task ApproveAsync(OrderViewModel o);
    Task DeclineAsync(OrderViewModel o);
    /// <summary>After a normal (local) Submit by the Order Clerk: register the order online / update an approved order.</summary>
    Task AfterLocalSubmitAsync(OrderViewModel o);
    Task AttachFilesAsync(OrderViewModel o, IEnumerable<string> files);
    Task OpenAttachmentAsync(AttachmentItem a);
    /// <summary>Finance Checking: FIN. OK (to the Order Clerk) or reject (back to Marketing with the reason).</summary>
    Task FinanceReviewAsync(OrderViewModel o, bool ok);
    /// <summary>v0.4 PAYS: the payments of the order (advance / full, slips, Finance verification).</summary>
    Task OpenPaymentsAsync(OrderViewModel o);
    /// <summary>v0.6.15 PAYS → Payment: makes sure the order is online (a Marketing sheet is saved as a draft first).</summary>
    Task<bool> EnsureOnlineForPaymentAsync(OrderViewModel o);
    /// <summary>v0.4 Marketing: save online as a draft (not sent).</summary>
    Task SaveDraftAsync(OrderViewModel o, bool quiet);
    /// <summary>v0.6.1: a new sheet with the same details (pictures, materials, styles) and empty size quantities.</summary>
    void Duplicate(OrderViewModel o);
    /// <summary>v0.6.5 Finance / the Order Clerk: save the PAYS unit prices of an order that is online.</summary>
    Task SavePricesAsync(OrderViewModel o);
    /// <summary>v0.6.9 Finance: save the corrected details of an order (sheet, customer, phone, delivery).</summary>
    Task FinanceSaveOrderAsync(OrderViewModel o);
}

/// <summary>A file on the advance payment sheet: already online (StoragePath) or waiting to be sent with Submit (LocalPath).</summary>
public class AttachmentItem : ObservableObject
{
    public string Name { get; init; } = "";
    public long Size { get; init; }
    public string ContentType { get; init; } = "application/octet-stream";
    public string? StoragePath { get; set; }
    public string? LocalPath { get; set; }
    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.UtcNow;
    public bool IsPdf => Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
    public string Badge => IsPdf ? "PDF" : System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant() is { Length: > 0 and <= 4 } e ? e : "FILE";
    public string SizeText => Size >= 1048576 ? $"{Size / 1048576.0:0.0} MB" : $"{Math.Max(1, Size / 1024)} KB";

    public AttachmentInfo ToInfo() => new() { Name = Name, Path = StoragePath ?? "", Size = Size, ContentType = ContentType, AddedAt = AddedAt };
    public static AttachmentItem From(AttachmentInfo i) =>
        new() { Name = i.Name, Size = i.Size, ContentType = i.ContentType, StoragePath = i.Path, AddedAt = i.AddedAt };
}

public partial class OrderViewModel
{
    private SheetMode _mode = SheetMode.Local;
    private string? _cloudId;
    private string _cloudStatus = "", _declineReason = "", _customerNumber = "", _price = "";
    private bool _isAdvance, _hasFinance, _cloudBusy;
    private ICommand? _advanceCmd, _approveCmd, _declineCmd, _attachCmd, _openAttCmd, _removeAttCmd, _shareCmd;
    private bool _isSelectedTab;

    /// <summary>The tab on screen. Every open tab keeps its sheet ready (hidden), so switching tabs is instant.</summary>
    public bool IsSelectedTab { get => _isSelectedTab; set => Set(ref _isSelectedTab, value); }

    /// <summary>Set by the main window when signed in; null offline (and in the self-test) = NexOrderDesk 2.9 behaviour.</summary>
    public ICloudActions? Cloud { get; set; }

    public SheetMode Mode { get => _mode; set { if (Set(ref _mode, value)) RaiseCloudUi(); } }
    public bool IsMarketingSheet => _mode == SheetMode.Marketing;
    public bool IsClerkReview => _mode == SheetMode.ClerkReview;
    public bool IsFinanceReview => _mode == SheetMode.FinanceReview;
    /// <summary>v0.3: Marketing and Finance Checking see Delivery · Order Name · Customer · Customer No. · Coordinator.</summary>
    public bool UsesMarketingHeader => IsMarketingSheet || IsFinanceReview;
    // v0.6.10 Finance: the order number on the front (read-only) and no customer no. there - Finance adds / corrects the
    // customer number on the PAYS side
    public GridLength NumberColumnWidth => IsMarketingSheet ? new GridLength(0) : new GridLength(0.95, GridUnitType.Star);
    public GridLength CustomerNoColumnWidth => IsMarketingSheet ? new GridLength(1.0, GridUnitType.Star) : new GridLength(0);
    public bool ShowOrderNumberCard => !IsMarketingSheet;
    public bool ShowCustomerNoCard => IsMarketingSheet;
    /// <summary>v0.6.10 Finance adds or corrects the customer's phone number on the PAYS side.</summary>
    public bool CanFinanceSetNumber => IsFinanceReview && CloudId != null && AppSession.CanFinance;
    /// <summary>Order Clerk: the customer no. tiny at the top of the customer box (it replaces the "Last order" hint).</summary>
    public bool ShowCustomerNoHint => !UsesMarketingHeader && _customerNumber.Trim().Length > 0;
    public bool ShowLastOrder => !UsesMarketingHeader && !ShowCustomerNoHint;
    /// <summary>FIN. OK given (shown to the Order Clerk).</summary>
    public bool FinanceOk { get => _financeOk; set { if (Set(ref _financeOk, value)) RaiseCloudUi(); } }
    private bool _financeOk;
    public string FinanceStatus { get => _financeStatus; set { if (Set(ref _financeStatus, value ?? "")) RaiseCloudUi(); } }
    /// <summary>v0.6.10 "Finance first": approved, waiting for FIN. OK - the Order Clerk cannot print it yet.</summary>
    public bool FinanceHold { get => _financeHold; set { if (Set(ref _financeHold, value)) RaiseCloudUi(); } }
    private bool _financeHold;
    /// <summary>Print / PDF wait for FIN. OK (Finance and the Admin can still print).</summary>
    /// <summary>v0.7.3 Print / PDF wait for the approver ("Approval before printing" on): until the order is online, approved by
    /// the Order Clerk and approved for printing. Off: they open as soon as the order is submitted.</summary>
    public bool PrintWaitsForFinance => !UsesMarketingHeader && (_cloudId != null || PrintApproval.On) && !PrintApproval.PrintAllowed(_cloudId != null, _cloudStatus, _financeHold, AppSession.User);
    public string PrintWaitText => PrintApproval.ApproverName.Length > 0 ? "Print after approval (" + PrintApproval.ApproverName + ")" : "Print after approval";
    /// <summary>v0.7.3 the approver approves the order for printing right on the sheet.</summary>
    public bool ShowApproveForPrint => _financeHold && _cloudStatus == "approved" && _cloudId != null && PrintApproval.CanApproveNow && !IsEditable;
    public ICommand ApproveForPrintCommand => _approvePrintCmd ??= new RelayCommand(async _ =>
    {
        if (_cloudId is not { } id) return;
        IsCloudBusy = true;
        try
        {
            var row = await PromoApi.Instance.ApproveForPrintAsync(id);
            FinanceHold = row.FinanceHold;
            ShowStatus("✔  Approved for printing - the Order Clerk can print it now and it goes into production", 8);
            ApprovedForPrint?.Invoke();
        }
        catch (CloudException ex) { ShowStatus(ex.Message, 8); }
        finally { IsCloudBusy = false; }
    }, _ => ShowApproveForPrint && !IsCloudBusy);
    private ICommand? _approvePrintCmd;
    /// <summary>Refresh the lists after an approval.</summary>
    public static event Action? ApprovedForPrint;
    /// <summary>The approval setting changed: Print / PDF / Approve show or hide.</summary>
    public void RaisePrintUi() => RaiseCloudUi();
    private string _financeStatus = "";
    // v0.6.5: also the orders the Order Clerk adds (already in production) wait for Finance
    public bool ShowFinanceTools => IsFinanceReview && _cloudStatus is ("submitted" or "approved") && _financeStatus == "pending" && !_financeEditing;

    // ---- v0.6.9 Finance corrects the order details (pencil → Save / Cancel)
    private bool _financeEditing;
    public bool FinanceEditing { get => _financeEditing; private set { if (Set(ref _financeEditing, value)) RaiseCloudUi(); } }
    public bool CanFinanceEdit => IsFinanceReview && AppSession.CanFinance && _cloudId != null && _cloudStatus is ("submitted" or "approved") && !_financeEditing;
    /// <summary>Asks the main window to load the order again (Finance cancelled its changes).</summary>
    public static event Action<OrderViewModel>? ReopenRequested;
    public ICommand FinanceEditCommand => _finEditCmd ??= new RelayCommand(_ =>
    {
        FinanceEditing = true;
        SetEditable(true);
        if (IsAdvanceSide) IsAdvanceSide = false;
        ShowStatus("Finance: correct the details on the sheet, then press Save (the person who added the order is told)", 12);
    }, _ => CanFinanceEdit && !IsCloudBusy);
    /// <summary>v0.6.10 Finance adds / corrects the customer's phone number (PAYS side).</summary>
    public ICommand FinanceNumberCommand => _finNumCmd ??= new RelayCommand(_ =>
    {
        if (CloudId is not { } id) return;
        var n = Views.CustomerNumberDialog.Ask(null, id, OrderNumber.Trim(), Customer.Trim(), CustomerNumber);
        if (n == null) return;
        CustomerNumber = n;
        ShowStatus(n.Length > 0 ? $"✔  Customer number {n} saved" : "Customer number removed", 6);
    }, _ => CanFinanceSetNumber);
    private ICommand? _finNumCmd;
    public ICommand FinanceSaveCommand => _finSaveCmd ??= new RelayCommand(_ => { if (Cloud != null) _ = Cloud.FinanceSaveOrderAsync(this); },
        _ => _financeEditing && !IsCloudBusy && Cloud != null);
    public ICommand FinanceCancelCommand => _finCancelCmd ??= new RelayCommand(_ =>
    {
        if (System.Windows.MessageBox.Show(System.Windows.Application.Current.MainWindow, "Forget the changes to this order?", AppInfo.ProductName,
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
        EndFinanceEdit();
        ReopenRequested?.Invoke(this);
    }, _ => _financeEditing && !IsCloudBusy);
    private ICommand? _finEditCmd, _finSaveCmd, _finCancelCmd;
    /// <summary>After Save / Cancel: the sheet is read-only again.</summary>
    internal void EndFinanceEdit() { FinanceEditing = false; SetEditable(false); }
    /// <summary>v0.6.5 the Order Clerk's own sheet when signed in: PAYS too (prices, payment sheet, payments).</summary>
    public bool IsClerkOwnOnline => _mode == SheetMode.Local && Cloud != null && AppSession.CanUseClerk;

    /// <summary>Id of the order online (null = not online yet).</summary>
    public string? CloudId { get => _cloudId; set { if (Set(ref _cloudId, value)) RaiseCloudUi(); } }
    /// <summary>draft, submitted, approved, declined ("" = not online).</summary>
    public string CloudStatus { get => _cloudStatus; set { if (Set(ref _cloudStatus, value ?? "")) RaiseCloudUi(); } }
    public string DeclineReason { get => _declineReason; set { if (Set(ref _declineReason, value ?? "")) RaiseCloudUi(); } }
    public bool IsDeclined => _cloudStatus == "declined" && _declineReason.Length > 0;
    public string DeclinedText => IsDeclined ? "   \u00B7   Declined: " + _declineReason : "";
    public bool IsCloudBusy { get => _cloudBusy; set { if (Set(ref _cloudBusy, value)) CommandManager.InvalidateRequerySuggested(); } }

    /// <summary>Customer No. (stored as customer_number). Marketing enters it; the Order Clerk sees it tiny in the customer box.</summary>
    public string CustomerNumber
    {
        get => _customerNumber;
        set { if (Set(ref _customerNumber, value ?? "")) { OnPropertyChanged(nameof(ShowCustomerNoHint)); OnPropertyChanged(nameof(ShowLastOrder)); } }
    }

    /// <summary>The order's last change online when it was opened / saved (the server refuses to overwrite newer changes).</summary>
    public DateTimeOffset? CloudUpdatedAt { get; set; }
    /// <summary>Order date for the customer confirmation (approval date).</summary>
    public DateTimeOffset? OrderDate { get => _orderDate; set { if (Set(ref _orderDate, value)) RaiseCloudUi(); } }
    private DateTimeOffset? _orderDate;

    /// <summary>Only the Order Clerk gives order numbers: Marketing sees the field locked until the clerk has numbered the order.</summary>
    public bool OrderNumberLocked => UsesMarketingHeader;

    // ---- Marketing: price + advance payment sheet
    public string Price { get => _price; set => Set(ref _price, value ?? ""); }
    /// <summary>Advance payment sheet: text, pasted pictures (like the back side) ...</summary>
    public CanvasDoc Advance { get; } = new();
    /// <summary>... and attached files / PDF documents.</summary>
    public ObservableCollection<AttachmentItem> Attachments { get; } = new();
    /// <summary>True when a reviewed Marketing order came with a price / advance sheet.</summary>
    public bool HasFinance { get => _hasFinance; set { if (Set(ref _hasFinance, value)) RaiseCloudUi(); } }

    public bool IsAdvanceSide
    {
        get => _isAdvance;
        set
        {
            if (!Set(ref _isAdvance, value)) return;
            if (value && _isBack) IsBackSide = false;
            OnPropertyChanged(nameof(IsFrontSide)); OnPropertyChanged(nameof(FlipText)); OnPropertyChanged(nameof(AdvanceText));
            OnPropertyChanged(nameof(SheetHeight)); OnPropertyChanged(nameof(DisplayHeight));
        }
    }
    public bool IsFrontSide => !_isBack && !_isAdvance;
    public string AdvanceText => _isAdvance ? "←  Sheet" : "PAYS";

    // ---- what the sheet shows
    /// <summary>v0.2: Marketing fills the header too (delivery date, order name, customer, phone, coordinator) - only the
    /// order number is left to the Order Clerk.</summary>
    public bool ShowHeaderBar => true;
    public bool ShowMarketingBar => IsMarketingSheet;
    public bool ShowReviewTools => IsClerkReview && _cloudStatus == "submitted";     // 1.0.3 also before FIN. OK
    public bool ShowSubmitEdit => !ShowReviewTools && !IsFinanceReview && !AwaitingFinance && CanEditSheet;

    // ---- v0.6.14 an Order Clerk sheet that is saved here but NOT in production (the send failed)
    private bool _sendFailed;
    private string _sendFailedText = "";
    /// <summary>The file that keeps it on this PC until it is sent (UnsentStore).</summary>
    public string? UnsentKey { get; set; }
    public bool SendFailed { get => _sendFailed; set { if (Set(ref _sendFailed, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string SendFailedText { get => _sendFailedText; set => Set(ref _sendFailedText, value); }
    private ICommand? _sendAgain;
    /// <summary>"Send into production" on the red banner.</summary>
    public ICommand SendAgainCommand => _sendAgain ??= new RelayCommand(async _ => { if (Cloud != null) await Cloud.AfterLocalSubmitAsync(this); }, _ => !IsCloudBusy && !IsEditable);

    // ---- v0.6.13 who may edit an order sheet: the Admin, the Order Clerk, Finance (its own pencil) and Marketing
    //      (Marketing only the orders they submitted). Other sections (Design, Printing, Production...) only view sheets.
    private string? _cloudCreatedBy;
    /// <summary>Who submitted the online order (set when it is loaded).</summary>
    public string? CloudCreatedBy { get => _cloudCreatedBy; set { if (Set(ref _cloudCreatedBy, value)) RaiseCloudUi(); } }
    public bool CanEditSheet => EditRules.CanEdit(Cloud != null, _cloudId, _cloudCreatedBy, _mode, AppSession.User);
    /// <summary>v0.5: a Marketing order the Order Clerk can already see, but Finance has not checked yet (no Approve).</summary>
    public bool AwaitingFinance => IsClerkReview && _cloudStatus == "submitted" && _financeStatus == "pending";
    public bool ShowPrintPdf => !IsEditable && !UsesMarketingHeader && !PrintWaitsForFinance && !WaitsForApproval;

    // ---- 1.0.3 order approval (an approver checks new orders before printing / production) ----
    private string _approvalState = "";
    public string ApprovalState
    {
        get => _approvalState;
        set { if (Set(ref _approvalState, value ?? "")) { OnPropertyChanged(nameof(WaitsForApproval)); OnPropertyChanged(nameof(ShowPrintPdf)); OnPropertyChanged(nameof(ApprovalWaitText)); } }
    }
    public bool WaitsForApproval => _approvalState == "pending";

    /// <summary>1.0.3 "Copy from sheets" (Admin > Users): text and pictures of a sheet that is only looked at can be copied.</summary>
    public bool CopyAllowed => AppSession.User is { } u && (u.IsAdmin || u.CanCopySheets);
    /// <summary>The sheet answers the mouse: when it is edited, or (to select and copy only) for a user who may copy.</summary>
    public bool SheetInteractive => IsEditable || CopyAllowed;
    public string ApprovalWaitText => WaitsForApproval ? "Waiting for approval - Print / PDF appears when it is approved" : "";

    // ---- 1.0.3 "Ask for edit": the Order Clerk has this Marketing order open ----
    private string _openedByOther = "";
    public string OpenedByOther
    {
        get => _openedByOther;
        set { if (Set(ref _openedByOther, value ?? "")) { OnPropertyChanged(nameof(ShowAskEdit)); OnPropertyChanged(nameof(AskEditTip)); System.Windows.Input.CommandManager.InvalidateRequerySuggested(); } }
    }
    public bool ShowAskEdit => IsMarketingSheet && !IsEditable && _cloudStatus == "submitted" && _openedByOther.Length > 0 && CanEditSheet;
    public string AskEditTip => _openedByOther.Length > 0 ? $"{_openedByOther} has this order open. Ask them to close it so you can edit." : "";
    private bool _editAsked;
    public bool EditAsked { get => _editAsked; set { if (Set(ref _editAsked, value)) OnPropertyChanged(nameof(AskEditText)); } }
    public string AskEditText => _editAsked ? "Asked..." : "Ask for edit";

    /// <summary>1.0.3 Marketing asks the Order Clerk (who has the order open) to close it. "free": nobody has it now - edit at once.</summary>
    private async Task AskEditAsync()
    {
        if (_cloudId == null) return;
        try
        {
            IsCloudBusy = true;
            var r = await PromoApi.Instance.RequestOrderEditAsync(_cloudId);
            if (r == "free") { OpenedByOther = ""; IsEditable = true; ShowStatus("You can edit the order now.", 5); return; }
            EditAsked = true;
            ShowStatus($"Asked {(_openedByOther.Length > 0 ? _openedByOther : "the Order Clerk")} to close the order. You can edit as soon as they press OK.", 10);
        }
        catch (CloudException ex) { ShowStatus("⚠  " + ex.Message, 10); }
        finally { IsCloudBusy = false; }
    }

    /// <summary>1.0.3 the Order Clerk closed it for us: editing starts on this tab.</summary>
    public void EditAllowed()
    {
        OpenedByOther = ""; EditAsked = false;
        if (CanEditSheet && !IsEditable) IsEditable = true;
        ShowStatus("✔  The Order Clerk closed the order - you can edit it now. Press Submit when you are done.", 10);
    }

    public void EditRefused(string by)
    {
        EditAsked = false;
        ShowStatus($"{(by.Length > 0 ? by : "The Order Clerk")} is still working on the order. Ask again in a little while.", 10);
    }
    public bool ShowFinance => IsMarketingSheet || IsFinanceReview || (IsClerkReview && _hasFinance) || IsClerkOwnOnline;
    /// <summary>Who can type unit prices: Marketing while editing their order; v0.6.5 Finance (checking any order) and the Order Clerk on their own orders.</summary>
    public bool FinanceEditable => (IsMarketingSheet && IsEditable) || (IsFinanceReview && AppSession.CanFinance) || IsClerkOwnOnline;
    public bool FinanceReadOnly => !FinanceEditable;
    public string MarketingStatusText => _cloudStatus switch
    {
        "submitted" when _financeStatus == "pending" => "Submitted - waiting for Finance Checking",
        "submitted" => _financeOk ? "FIN. OK - waiting for the Order Clerk" : "Submitted - waiting for the Order Clerk",
        "approved" => "Approved by the Order Clerk",
        "declined" => "Declined - correct the order and submit again",
        "draft" => "Draft - not sent yet",
        _ => "New order - not sent yet"
    };
    public Brush MarketingStatusBrush => _cloudStatus switch
    {
        "approved" => StatusBrushes.Green,
        "declined" => StatusBrushes.Red,
        "submitted" => StatusBrushes.Amber,
        _ => StatusBrushes.Grey
    };
    public string SubmittedByText => _mode == SheetMode.Marketing ? $"Coordinator: {(Coordinator.Length > 0 ? Coordinator : AppSession.UserName)}" : "";

    /// <summary>After the Order Clerk submitted / approved: the customer confirmation can be shared.</summary>
    public bool ShowShareConfirmation => !IsEditable && OrderNumber.Trim().Length > 0
                                         && (!UsesMarketingHeader ? _cloudStatus == "approved" || Cloud == null || _cloudStatus == ""
                                                                  : IsMarketingSheet && _cloudStatus == "approved");   // v0.5: Marketing too

    /// <summary>The message the Order Clerk sends to the customer (WhatsApp / SMS / e-mail).</summary>
    public string ConfirmationText => OrderConfirmation.Text(ConfirmationInfo());
    public string ShareConfirmationText => IsMarketingSheet ? "Customer message" : "Share Order Confirmation";
    /// <summary>v0.6.9 the share button is an icon: its words are in the tooltip.</summary>
    public string ShareConfirmationTip => (IsMarketingSheet ? "Customer message" : "Share the order confirmation")
        + " - copies the message for the customer (WhatsApp, SMS, e-mail) and shows it as a picture too";

    /// <summary>v0.5: the details for the customer message (customer, type, quantity, payment summary, coordinator).</summary>
    public ConfirmationInfo ConfirmationInfo() => new()
    {
        OrderNumber = OrderNumber.Trim(), OrderName = OrderName.Trim(), DeliveryDate = DeliveryDate, Customer = Customer.Trim(),
        OrderType = ShortTypeName, Quantity = IsFlags ? FlagTotal : TotalQuantity,
        Total = OrderTotal, Paid = Paid, Coordinator = Coordinator.Trim(),
    };
    public string TabTitle => IsMarketingSheet || OrderNumber.Trim().Length == 0 ? (OrderNumber.Trim().Length > 0 ? "#" + OrderNumber : ShortTypeName) : "#" + OrderNumber;
    private string ShortTypeName => Type.Name.Replace(" Order", "", StringComparison.OrdinalIgnoreCase);
    public string ModeBadge => _mode switch { SheetMode.Marketing => "MKT", SheetMode.ClerkReview => "REVIEW", SheetMode.FinanceReview => "FIN", _ => "" };
    public bool HasModeBadge => ModeBadge.Length > 0;

    internal void SetEditable(bool editable) => IsEditable = editable;

    private void RaiseCloudUi()
    {
        foreach (var n in new[] { nameof(ShowPaysPaymentsButton), nameof(CanUsePayments), nameof(IsMarketingSheet), nameof(IsClerkReview), nameof(ShowHeaderBar), nameof(ShowMarketingBar),
                     nameof(ShowReviewTools), nameof(ShowSubmitEdit), nameof(ShowAskEdit), nameof(CanEditSheet), nameof(ShowPrintPdf), nameof(ShowFinance), nameof(FinanceEditable), nameof(ShowClerkChanges),
                     nameof(FinanceReadOnly), nameof(MarketingStatusText), nameof(MarketingStatusBrush), nameof(IsDeclined), nameof(DeclinedText), nameof(TabTitle),
                     nameof(ModeBadge), nameof(HasModeBadge), nameof(SubmittedByText), nameof(ShowShareConfirmation), nameof(OrderNumberLocked), nameof(CanFinanceSetNumber),
                     nameof(IsFinanceReview), nameof(UsesMarketingHeader), nameof(NumberColumnWidth), nameof(CustomerNoColumnWidth),
                     nameof(ShowOrderNumberCard), nameof(ShowCustomerNoCard), nameof(ShowCustomerNoHint), nameof(ShowLastOrder),
                     nameof(ShowFinanceTools), nameof(FinanceOk), nameof(FinanceStatus), nameof(FinanceHold), nameof(PrintWaitsForFinance), nameof(ShowApproveForPrint), nameof(PrintWaitText), nameof(CanUsePayments), nameof(ShowSaveDraft),
                     nameof(ShowDeclineBanner), nameof(DeclinedByText), nameof(AwaitingFinance), nameof(CanFinanceEdit), nameof(FinanceEditing) })
            OnPropertyChanged(n);
        CommandManager.InvalidateRequerySuggested();
    }

    partial void OnEditableChanged()
    {
        DtfShown(); AutoFillSide();
        OnPropertyChanged(nameof(ShowAskEdit)); OnPropertyChanged(nameof(SheetInteractive));
        OnPropertyChanged(nameof(ShowPrintPdf)); OnPropertyChanged(nameof(FinanceEditable)); OnPropertyChanged(nameof(FinanceReadOnly));
        OnPropertyChanged(nameof(PrintWaitsForFinance)); OnPropertyChanged(nameof(ShowApproveForPrint)); OnPropertyChanged(nameof(ShowClerkChanges));
        OnPropertyChanged(nameof(ShowSavePrices)); OnPropertyChanged(nameof(NoSizesToPrice)); OnPropertyChanged(nameof(IsClerkOwnOnline));
        OnPropertyChanged(nameof(ShowShareConfirmation)); OnPropertyChanged(nameof(ShowSaveDraft)); OnPropertyChanged(nameof(ShowDeclineBanner)); OnPropertyChanged(nameof(NumberSuggested));
        RaiseImageLayout();
    }

    partial void OnOrderNumberChanged()
    {
        OnPropertyChanged(nameof(TabTitle)); OnPropertyChanged(nameof(ShowShareConfirmation));
        if (_numberSuggested && OrderNumber.Trim() != _suggestedNumber) { _numberSuggested = false; OnPropertyChanged(nameof(NumberSuggested)); }
    }

    // ---- v0.4 order number suggestion (Order Clerk confirms it)
    private bool _numberSuggested;
    private string _suggestedNumber = "";
    /// <summary>True while the order number is the suggested next one (the Order Clerk has not typed another).</summary>
    public bool NumberSuggested => _numberSuggested && !UsesMarketingHeader && IsEditable;
    /// <summary>Fills the suggestion unless the Order Clerk already typed a number of their own.</summary>
    public void SetSuggestedNumber(string number)
    {
        if (string.IsNullOrWhiteSpace(number)) return;
        if (OrderNumber.Trim().Length > 0 && !_numberSuggested && OrderNumber.Trim() != _suggestedNumber) return;
        _suggestedNumber = number.Trim();
        OrderNumber = _suggestedNumber;
        _numberSuggested = true;
        OnPropertyChanged(nameof(NumberSuggested));
    }

    // ---- commands
    /// <summary>Copies the order confirmation for the customer to the clipboard and shows it (with a picture version).</summary>
    public ICommand ShareConfirmationCommand => _shareCmd ??= new RelayCommand(_ =>
    {
        var text = ConfirmationText;
        if (OrderConfirmation.CopyText(text)) ShowStatus("✔  Order confirmation copied - paste it in WhatsApp, SMS or e-mail", 8);
        else ShowStatus("The clipboard is busy - try again", 6);
        Views.ConfirmationWindow.Show(this);
    }, _ => ShowShareConfirmation);

    public ICommand AdvanceCommand => _advanceCmd ??= new RelayCommand(_ => IsAdvanceSide = !IsAdvanceSide, _ => ShowFinance);
    public ICommand ApproveCommand => _approveCmd ??= new RelayCommand(_ => { if (Cloud != null) _ = Cloud.ApproveAsync(this); },
        _ => ShowReviewTools && !IsCloudBusy && Cloud != null);
    public ICommand DeclineCommand => _declineCmd ??= new RelayCommand(_ => { if (Cloud != null) _ = Cloud.DeclineAsync(this); },
        _ => ShowReviewTools && !IsCloudBusy && Cloud != null);
    public ICommand FinanceOkCommand => _finOkCmd ??= new RelayCommand(_ => { if (Cloud != null) _ = Cloud.FinanceReviewAsync(this, true); },
        _ => ShowFinanceTools && !IsCloudBusy && Cloud != null);
    public ICommand FinanceRejectCommand => _finNoCmd ??= new RelayCommand(_ => { if (Cloud != null) _ = Cloud.FinanceReviewAsync(this, false); },
        _ => ShowFinanceTools && !IsCloudBusy && Cloud != null);
    private ICommand? _finOkCmd, _finNoCmd;

    public ICommand AttachCommand => _attachCmd ??= new RelayCommand(_ =>
    {
        var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Attach files to the advance payment sheet",
            Filter = "All files|*.*|PDF documents|*.pdf|Pictures|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif" };
        if (d.ShowDialog() == true) AddAttachments(d.FileNames);
    }, _ => FinanceEditable);
    public ICommand OpenAttachmentCommand => _openAttCmd ??= new RelayCommand(p =>
    {
        if (p is not AttachmentItem a) return;
        if (a.LocalPath != null && System.IO.File.Exists(a.LocalPath)) Views.FileViewerWindow.Open(a.LocalPath, a.Name);
        else if (Cloud != null) _ = Cloud.OpenAttachmentAsync(a);
    });
    public ICommand RemoveAttachmentCommand => _removeAttCmd ??= new RelayCommand(p => { if (p is AttachmentItem a) Attachments.Remove(a); }, _ => FinanceEditable);

    /// <summary>Files dropped / chosen for the advance sheet (max 25 MB each). They are uploaded with Submit.</summary>
    public void AddAttachments(IEnumerable<string> files)
    {
        foreach (var f in files)
        {
            try
            {
                var info = new System.IO.FileInfo(f);
                if (!info.Exists) continue;
                if (info.Length > 25 * 1024 * 1024) { ShowStatus($"{info.Name} is larger than 25 MB and was not attached", 8); continue; }
                if (Attachments.Any(a => a.LocalPath == info.FullName)) continue;
                Attachments.Add(new AttachmentItem { Name = info.Name, Size = info.Length, LocalPath = info.FullName, ContentType = ContentTypeOf(info.Name) });
            }
            catch (Exception ex) { ShowStatus("Could not attach the file: " + ex.Message, 8); }
        }
    }

    private static string ContentTypeOf(string name) => System.IO.Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp",
        ".gif" => "image/gif", ".bmp" => "image/bmp", ".txt" => "text/plain", ".csv" => "text/csv",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        _ => "application/octet-stream"
    };

    /// <summary>Header fields for the server (approval / update).</summary>
    public OrderHeader Header() => new()
    {
        OrderNumber = OrderNumber.Trim(), OrderName = OrderName.Trim(), Customer = Customer.Trim(), CustomerNumber = CustomerNumber.Trim(),
        Coordinator = Coordinator, DeliveryDate = DeliveryDate, OrderTypeId = Type.Id, OrderTypeName = Type.Name, Layout = Layout.ToString(),
        ExpectedUpdatedAt = CloudUpdatedAt,
    };

    // ===================================================================== snapshot: sheet <-> JSON
    /// <summary>Everything on the sheet. <paramref name="imageRef"/> turns a picture into its stored hash.</summary>
    public SheetDto CaptureSheet(Func<ImageSource, string> imageRef)
    {
        var d = new SheetDto
        {
            OrderNumber = OrderNumber, DeliveryDate = DeliveryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), OrderName = OrderName,
            Customer = Customer, CustomerNumber = CustomerNumber, Coordinator = Coordinator, Notes = Notes,
            DtfMaterial = IsDtf ? DtfMaterial.Trim() : null, DtfQty = IsDtf ? DtfQty.Trim() : null, SpecialNote = IsDtf || IsFlags ? SpecialNote.Trim() : null,
            SpecialNoteFmt = (IsDtf || IsFlags) && SpecialNoteFmt.Length > 0 && SpecialNote.Trim().Length > 0 ? SpecialNoteFmt : null,
            TypeId = Type.Id, TypeName = Type.Name, Layout = Layout.ToString(), CustomAccent = HasCustomAccent ? AccentHex : null,
            SheetTitle = (TitleOverride ?? Type.SheetTitle).Trim(), TypeAccent = Type.AccentHex, TypeIcon = Type.IconKey,
            NeckType = NeckType, CollarColor = CollarColor, SleeveType = SleeveType, SleeveLength = SleeveLength,
            PlacketText = PlacketText, ButtonText = ButtonText, PlacketType = PlacketType, ButtonCount = ButtonCount,
            HasPiping = HasPiping, PipingText = PipingText, PipingType = PipingType, PipingColor = PipingColor?.Name,
            HasCollarPatch = HasCollarPatch, CollarPatchColor = CollarPatchColor, HasPlacket = HasPlacket, PlacketColor = PlacketColor,
            CollarSizeLabel = CollarSizeLabel,
            BottomType = BottomType, WaistType = WaistType, LegOpening = LegOpening,
            Pockets = Pockets.Where(p => p.IsSelected).Select(p => p.Name).ToList(),
            Extras = Extras.Where(p => p.IsSelected).Select(p => p.Name).ToList(),
            JacketType = JacketType, JacketCollar = JacketCollar, JacketSleeve = JacketSleeve, JacketClosure = JacketClosure,
            JacketPockets = JacketPockets.Where(p => p.IsSelected).Select(p => p.Name).ToList(),
            JacketExtras = JacketExtras.Where(p => p.IsSelected).Select(p => p.Name).ToList(),
            Materials = MaterialColors.Select(m => new MaterialDto { Material = m.Material, Note = m.Note, ColorName = m.ColorName, PickedHex = m.PickedHex }).ToList(),
            PrintMethods = PrintMethods.Where(m => m.IsSelected).OrderBy(m => m.SelectionOrder).Select(m => m.Name).ToList(),
            IncludeExtraSizes = IncludeExtraSizes, IncludeOtherSizes = IncludeOtherSizes, IncludeKids = IncludeKids, IncludeKidsLong = IncludeKidsLong, IncludeBottomPs = IncludeBottomPs,
            AdultShortCategory = AdultShortColumn.Category, AdultShortSleeve = AdultShortColumn.Sleeve,
            AdultLongCategory = AdultLongColumn.Category, AdultLongSleeve = AdultLongColumn.Sleeve, BottomCategory = BottomAdultColumn.Category,
            FlagUnit = FlagUnit,
            FlagSizes = FlagSizes.Select(f => new FlagDto { Width = f.WidthText, Height = f.HeightText, Quantity = f.Quantity, DoubleSided = f.IsDoubleSided }).ToList(),
            FrontImages = CaptureCanvas(FrontImages, imageRef), BackImages = CaptureCanvas(BackImages, imageRef),
            Back = CaptureCanvas(Back, imageRef), Workspace = CaptureCanvas(Workspace, imageRef), BackPaper = BackPaper,
        };
        foreach (var (key, list) in SizeListsByKey()) d.Sizes[key] = list.Select(e => new SizeDto { Label = e.Label, Quantity = e.Quantity, Active = e.IsActive }).ToList();
        return d;
    }

    public AdvanceDto CaptureAdvance(Func<ImageSource, string> imageRef) => new()
    {
        Items = CaptureCanvas(Advance, imageRef),
        Files = Attachments.Where(a => a.StoragePath != null).Select(a => a.ToInfo()).ToList(),
    };

    private IEnumerable<(string, ObservableCollection<SizeEntry>)> SizeListsByKey() => new[]
    {
        ("adultShort", AdultShort), ("adultLong", AdultLong), ("kids", Kids), ("kidsLong", KidsLong), ("ps", Preschool), ("bottom", BottomSizes), ("optional", OptionalSizes)
    };

    private static List<CanvasItemDto> CaptureCanvas(CanvasDoc doc, Func<ImageSource, string> imageRef) =>
        doc.Items.Where(i => i.HasContent).Select(i => i.IsText
            ? new CanvasItemDto { Kind = "text", X = i.X, Y = i.Y, W = i.W, H = i.H, Rotation = i.Rotation, Text = i.Text, FontSize = i.FontSize, Bold = i.IsBold, Color = i.ColorHex }
            : new CanvasItemDto { Kind = "image", X = i.X, Y = i.Y, W = i.W, H = i.H, Rotation = i.Rotation, Image = imageRef(i.Image!),
                                  Crop = new[] { i.Crop.X, i.Crop.Y, i.Crop.Width, i.Crop.Height } }).ToList();

    private static void ApplyCanvas(CanvasDoc doc, IEnumerable<CanvasItemDto> items, IReadOnlyDictionary<string, ImageSource> images)
    {
        doc.Items.Clear();
        foreach (var d in items)
        {
            CanvasItem? it = null;
            if (d.Kind == "text") it = CanvasItem.NewText(d.Text ?? "", d.X, d.Y, d.W <= 0 ? 220 : d.W, d.FontSize);
            else if (d.Image != null && images.TryGetValue(d.Image, out var img))
            {
                Rect? crop = d.Crop is { Length: 4 } c ? new Rect(c[0], c[1], c[2], c[3]) : null;
                it = CanvasItem.NewImage(img, d.X, d.Y, d.W, d.H, crop);
            }
            if (it == null) continue;
            if (d.Kind == "text") { it.H = d.H; it.IsBold = d.Bold; if (d.Color != null) it.ColorHex = d.Color; }
            it.Rotation = d.Rotation;
            doc.Items.Add(it);
        }
    }

    /// <summary>A value from another PC that is not in this PC's option list is added to the list, so it shows and prints.</summary>
    private static string? Ensure(ObservableCollection<string> list, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        if (!list.Any(x => x.Equals(value, StringComparison.OrdinalIgnoreCase))) list.Add(value);
        return list.First(x => x.Equals(value, StringComparison.OrdinalIgnoreCase));
    }

    private void SelectChecks(ObservableCollection<CheckOption> target, List<string> names, PropertyChangedEventHandler handler)
    {
        foreach (var c in target) c.IsSelected = false;
        foreach (var n in names)
        {
            var c = target.FirstOrDefault(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (c == null) { c = new CheckOption(n); c.PropertyChanged += handler; target.Add(c); }
            c.IsSelected = true;
        }
    }

    /// <summary>Fills the sheet from a snapshot (pictures already loaded by hash).</summary>
    public void ApplySheet(SheetDto d, IReadOnlyDictionary<string, ImageSource> images, bool includeHeader = true)
    {
        if (includeHeader)
        {
            OrderNumber = d.OrderNumber; OrderName = d.OrderName; Customer = d.Customer; CustomerNumber = d.CustomerNumber;
            if (d.Coordinator.Length > 0) Coordinator = Ensure(_s.Coordinators, d.Coordinator) ?? "";
            if (DateTime.TryParseExact(d.DeliveryDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dd)) DeliveryDate = dd;
        }
        Notes = d.Notes;
        DtfMaterial = d.DtfMaterial ?? ""; DtfQty = d.DtfQty ?? ""; SpecialNoteFmt = d.SpecialNoteFmt ?? ""; SpecialNote = d.SpecialNote ?? "";
        if (d.CustomAccent != null) SetAccent(d.CustomAccent);

        NeckType = Ensure(_s.NeckTypes, d.NeckType)!; CollarColor = d.CollarColor ?? ""; SleeveType = Ensure(_s.SleeveTypes, d.SleeveType)!;
        if (d.SleeveLength != null) SleeveLength = d.SleeveLength;
        if (d.PlacketText != null) PlacketText = d.PlacketText;
        if (d.ButtonText != null) ButtonText = d.ButtonText;
        PlacketType = Ensure(_s.PlacketTypes, d.PlacketType)!; ButtonCount = Ensure(_s.ButtonCounts, d.ButtonCount)!;
        HasPiping = d.HasPiping; PipingText = d.PipingText ?? ""; PipingType = Ensure(_s.PipingTypes, d.PipingType)!;
        if (d.PipingColor != null) PipingColor = _s.Colors.FirstOrDefault(c => c.Name.Equals(d.PipingColor, StringComparison.OrdinalIgnoreCase)) ?? PipingColor;
        HasCollarPatch = d.HasCollarPatch; CollarPatchColor = d.CollarPatchColor ?? ""; HasPlacket = d.HasPlacket; PlacketColor = d.PlacketColor ?? "";
        if (d.CollarSizeLabel != null) CollarSizeLabel = d.CollarSizeLabel;

        BottomType = Ensure(_s.BottomTypes, d.BottomType)!; WaistType = Ensure(_s.WaistTypes, d.WaistType)!; LegOpening = Ensure(_s.LegOpenings, d.LegOpening)!;
        SelectChecks(Pockets, d.Pockets, OnPocketChanged); SelectChecks(Extras, d.Extras, OnExtraChanged);
        JacketType = Ensure(_s.JacketTypes, d.JacketType)!; JacketCollar = Ensure(_s.JacketCollars, d.JacketCollar)!;
        JacketSleeve = Ensure(_s.JacketSleeves, d.JacketSleeve)!; JacketClosure = Ensure(_s.JacketClosures, d.JacketClosure)!;
        SelectChecks(JacketPockets, d.JacketPockets, OnJacketPocketChanged); SelectChecks(JacketExtras, d.JacketExtras, OnJacketExtraChanged);

        // material + colour rows
        while (MaterialColors.Count > 1) MaterialColors.RemoveAt(MaterialColors.Count - 1);
        for (int i = 0; i < d.Materials.Count && i < 4; i++)
        {
            var m = d.Materials[i];
            var e = i == 0 ? MaterialColors[0] : NewMaterial(false);
            if (i > 0) MaterialColors.Add(e);
            e.Material = Ensure(MaterialOptions, m.Material) ?? e.Material;
            e.Note = m.Note ?? "";
            if (m.PickedHex != null) e.Pick(m.ColorName, m.PickedHex); else e.ColorName = m.ColorName ?? "";
        }

        // print methods (in the order they were picked; max 2)
        foreach (var name in d.PrintMethods) Ensure(_s.PrintTypes, name);
        foreach (var m in PrintMethods) m.IsSelected = false;
        foreach (var name in d.PrintMethods)
            if (PrintMethods.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } pm) pm.IsSelected = true;
        RefreshEmb();                                                       // v0.6.1 EMB title / red

        // sizes: switch the optional columns on first, then the quantities
        IncludeExtraSizes = d.IncludeExtraSizes; IncludeKids = d.IncludeKids; IncludeKidsLong = d.IncludeKidsLong; IncludeBottomPs = d.IncludeBottomPs;
        IncludeOtherSizes = d.IncludeOtherSizes && !IsBottoms;
        if (d.Sizes.TryGetValue("optional", out var opt))
            while (OptionalSizes.Count < Math.Min(opt.Count, DefaultOptionsMaxOptional))
                OptionalSizes.Add(new SizeEntry("", "", true, true) { IsActive = IsBottoms ? d.IncludeExtraSizes : d.IncludeOtherSizes });
        foreach (var (key, list) in SizeListsByKey())
        {
            if (!d.Sizes.TryGetValue(key, out var rows)) continue;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                var e = list.Count > i && (list[i].IsCustom || list[i].Label.Equals(r.Label, StringComparison.OrdinalIgnoreCase))
                    ? list[i] : list.FirstOrDefault(x => !x.IsCustom && x.Label.Equals(r.Label, StringComparison.OrdinalIgnoreCase));
                if (e == null) continue;
                if (e.IsCustom) e.Label = r.Label;
                e.Quantity = r.Quantity;
            }
        }
        if (d.AdultShortCategory != null) AdultShortColumn.Category = d.AdultShortCategory;
        if (d.AdultShortSleeve != null) AdultShortColumn.Sleeve = d.AdultShortSleeve;
        if (d.AdultLongCategory != null) AdultLongColumn.Category = d.AdultLongCategory;
        if (d.AdultLongSleeve != null) AdultLongColumn.Sleeve = d.AdultLongSleeve;
        if (d.BottomCategory != null) BottomAdultColumn.Category = d.BottomCategory;

        // flags
        if (d.FlagUnit != null) FlagUnit = d.FlagUnit;
        while (FlagSizes.Count < Math.Min(d.FlagSizes.Count, Data.DefaultOptions.FlagRowsMax)) FlagSizes.Add(NewFlagRow());
        for (int i = 0; i < FlagSizes.Count; i++)
        {
            var f = FlagSizes[i];
            var src = i < d.FlagSizes.Count ? d.FlagSizes[i] : new FlagDto();
            f.WidthText = src.Width; f.HeightText = src.Height; f.Quantity = src.Quantity; f.IsDoubleSided = src.DoubleSided;
        }

        ApplyCanvas(FrontImages, d.FrontImages, images); ApplyCanvas(BackImages, d.BackImages, images);
        ApplyCanvas(Back, d.Back, images); ApplyCanvas(Workspace, d.Workspace, images);
        if (d.BackPaper != null) BackPaper = d.BackPaper;
        OnPropertyChanged(nameof(TotalQuantity)); OnPropertyChanged(nameof(SizeRowCount)); OnPropertyChanged(nameof(PrintSummary));
    }

    private static int DefaultOptionsMaxOptional => Data.DefaultOptions.OptionalRowsMax;

    public void ApplyAdvance(AdvanceDto a, string price, IReadOnlyDictionary<string, ImageSource> images)
    {
        Price = price;
        ApplyCanvas(Advance, a.Items, images);
        Attachments.Clear();
        foreach (var f in a.Files) Attachments.Add(AttachmentItem.From(f));
        HasFinance = price.Trim().Length > 0 || a.Items.Count > 0 || a.Files.Count > 0;
    }
}

/// <summary>Small status colours (used on light sheet backgrounds and the dark dashboard alike).</summary>
public static class StatusBrushes
{
    public static readonly Brush Green = Frozen("#2E9E5B"), Red = Frozen("#E5484D"), Amber = Frozen("#F5A524"), Grey = Frozen("#8A8F98"),
        Yellow = Frozen("#FFC914"), Blue = Frozen("#3B82F6"), Purple = Frozen("#8B5CF6");
    private static Brush Frozen(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
}

/// <summary>v0.6.13 the order-sheet edit rule (one place, tested by the self-test).</summary>
public static class EditRules
{
    /// <summary>
    /// A new sheet, or offline: yes. Online orders: the Admin and the Order Clerk; Marketing only the orders they submitted
    /// themselves; Finance corrects orders with its own pencil (Finance Checking); every other section only views.
    /// </summary>
    public static bool CanEdit(bool online, string? cloudId, string? createdBy, SheetMode mode, Profile? me)
    {
        if (!online || cloudId == null) return true;
        if (me == null || !me.Active) return false;
        if (me.IsAdmin) return true;
        if (mode == SheetMode.FinanceReview) return false;
        if (me.CanUseClerk && mode != SheetMode.Marketing) return true;
        if (me.CanUseMarketing && mode == SheetMode.Marketing) return createdBy != null && createdBy == me.Id;
        return false;
    }
}
