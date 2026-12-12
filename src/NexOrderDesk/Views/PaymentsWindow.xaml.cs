using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>One payment row in the Payments window.</summary>
public sealed class PaymentLine : ObservableObject
{
    private ImageSource? _thumb;
    public PaymentLine(PaymentRow row, int index) { Row = row; Index = index; }
    public PaymentRow Row { get; }
    public int Index { get; }
    /// <summary>v0.6.16 a payment still on the sheet (the order is not submitted yet).</summary>
    public NexOrderDesk.Services.QueuedPayment? Queued { get; init; }
    public bool IsQueued => Queued != null;
    public string NoText => IsQueued ? "NEW" : Row.PaymentNo.ToString();
    public string DateText => Money.ShortDate(Row.PaidOn);
    public string AmountText => Money.Text(Row.Amount);
    public string NoteText => Row.Note;
    /// <summary>v0.5: the reference field is the invoice number.</summary>
    public string InvoiceText => Row.Reference.Length > 0 ? "INV " + Row.Reference : "";
    public string StatusText => IsQueued ? (Queued!.VerifyNow ? "Verified on Submit" : "Goes with the order") : Row.Status switch { "approved" => "Verified", "rejected" => "Rejected", _ => "Waiting for Finance" };
    /// <summary>v0.6.14 ADV / FULL / SAMPLE with its colour (PAYS payment list).</summary>
    public string KindText => Row.IsSample ? "SAMPLE" : Row.IsFull ? "FULL" : "ADV";
    public Brush KindBrush => Row.IsSample ? new SolidColorBrush(Color.FromRgb(0x0E, 0x74, 0x90)) : Row.IsFull ? new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D)) : new SolidColorBrush(Color.FromRgb(0x6D, 0x28, 0xD9));
    public string ReviewText => IsQueued ? "Added on this PC - sent to Finance when the order is submitted" : Row.Status switch
    {
        "approved" => $"Verified by {Row.ReviewedByName} · {Row.ReviewedAt?.ToLocalTime():dd-MMM-yy HH:mm}",
        "rejected" => $"Rejected by {Row.ReviewedByName}: {Row.ReviewNote}",
        _ => $"Added by {Row.CreatedByName} · {Row.CreatedAt.ToLocalTime():dd-MMM-yy HH:mm}"
    };
    public Brush ReviewBrush => IsQueued ? new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09)) : Row.IsRejected ? Brushes.Firebrick : Row.IsApproved ? new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D)) : Brushes.Gray;
    private int FileCount => Queued?.Slips.Count ?? Row.Files.Count;
    private string FirstName => Queued?.Slips.FirstOrDefault()?.Name ?? Row.Files.FirstOrDefault()?.Name ?? "";
    public bool HasFiles => FileCount > 0;
    public string SlipLabel => Thumb != null ? "" : !HasFiles ? "no slip" : FileCount > 1 ? $"{FileCount} files" : PaymentsWindow.IsPdf(FirstName) ? "PDF" : "FILE";
    public ImageSource? Thumb { get => _thumb; set { if (Set(ref _thumb, value)) OnPropertyChanged(nameof(SlipLabel)); } }
    public bool CanReview => !IsQueued && Row.IsPending && (AppSession.User?.CanFinanceCheck == true || AppSession.IsAdmin);
    /// <summary>v0.6.8 Finance and the Admin delete any payment; the person who added one, while it is not verified.</summary>
    public bool CanDelete => IsQueued || AppSession.IsAdmin || AppSession.CanFinance || (Row.CreatedBy == AppSession.User?.Id && !Row.IsApproved);
    /// <summary>v0.6.9 Finance and the Admin change any payment; the person who added one, while it waits.</summary>
    public bool CanEdit => !IsQueued && (AppSession.IsAdmin || AppSession.CanFinance || (Row.CreatedBy == AppSession.User?.Id && Row.IsPending));
}

/// <summary>v0.6.10 one price line on the PAYS side of the Payments window.</summary>
public sealed class PaysLine
{
    public PaysLine(PriceLineDto l) { Label = l.Label.Length > 0 ? l.Label : l.Key; Qty = l.Qty; Unit = l.Unit; }
    public string Label { get; }
    public int Qty { get; }
    public decimal Unit { get; }
    public decimal Amount => Qty * Unit;
    public string QtyText => Qty.ToString("N0");
    public string UnitText => Money.Text(Unit);
    public string AmountText => Money.Text(Amount);
}

/// <summary>A slip chosen for the new payment (file or pasted picture).</summary>
public sealed class SlipItem
{
    public string Name { get; init; } = "";
    public byte[] Data { get; init; } = Array.Empty<byte>();
    public string ContentType { get; init; } = "application/octet-stream";
    public ImageSource? Thumb { get; init; }
    public bool IsPdf => PaymentsWindow.IsPdf(Name);
}

/// <summary>
/// v0.4 Payments: every payment of an order (date, amount, invoice no. (v0.5), note, slips), ADV / FULL, and Finance's
/// verification. Marketing (own orders), the Order Clerk and the Admin add payments; only Finance verifies them.
/// </summary>
public partial class PaymentsWindow : Window
{
    private const long MaxFile = 25L * 1024 * 1024;
    private readonly string _orderId;
    private readonly OrderViewModel? _order;
    private readonly ObservableCollection<SlipItem> _slips = new();
    private Guid _clientKey = Guid.NewGuid();          // the same payment is never added twice, also when Send is pressed again
    private decimal _total, _paid, _pending;
    private bool _busy;

    /// <summary>Raised after a payment was added, deleted or verified (lists refresh).</summary>
    public static event Action<string>? PaymentsChanged;
    /// <summary>A payment changed somewhere else (verified from the To Verify list).</summary>
    public static void RaiseChanged(string orderId) => PaymentsChanged?.Invoke(orderId);

    private PaymentsWindow(string orderId, string title, OrderViewModel? order)
    {
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        _orderId = orderId; _order = order;
        OrderTitle.Text = title;
        DateBox.SelectedDate = DateTime.Today;
        SlipList.ItemsSource = _slips;
        // v0.6.7 Finance adds payments and slips too (and confirms them at once)
        EntryCard.Visibility = CanAdd ? Visibility.Visible : Visibility.Collapsed;
        VerifyNowRow.Visibility = AppSession.CanFinance ? Visibility.Visible : Visibility.Collapsed;
        VerifyNowBox.IsChecked = AppSession.CanFinance;
        ShowSubmitText();
        // v0.6.9 payment terms of the order, and the way to its PAYS
        TermsBox.ItemsSource = TermChoices;
        TermsPanel.Visibility = Core.PayMenu.CanSetTerms ? Visibility.Visible : Visibility.Collapsed;
        OrderPaysButton.Visibility = Visibility.Collapsed;          // v0.6.10 the PAYS switch replaces it (the pane can open the sheet)
        if (!SelfTest.IsRunning) Loaded += async (_, _) => { await ReloadAsync(); await SuggestInvoiceAsync(); AmountBox.Focus(); };
    }

    public static readonly KeyValuePair<string, string>[] TermChoices =
    {
        new("", "As the customer"), new("advance", "Advance"), new("credit", "Pay after the job"), new("sample", "Sample (nothing owed)"),
    };
    private bool _showingTerms;

    private void ShowTerms(string terms)
    {
        _showingTerms = true;
        TermsBox.SelectedValue = TermChoices.Any(t => t.Key == terms) ? terms : "";
        _showingTerms = false;
    }

    private async void OnTermsChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_showingTerms || TermsBox.SelectedValue is not string terms || SelfTest.IsRunning) return;
        try
        {
            await PromoApi.Instance.SetOrderTermsAsync(_orderId, terms);
            AfterChange();
        }
        catch (CloudException ex) { MessageBox.Show(this, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // ------------------------------------------------------------------ v0.6.10 Payments | PAYS
    private bool _paysLoaded;
    private OrderRow? _paysRow;

    private async void OnSide(object sender, RoutedEventArgs e)
    {
        if (PaysPane == null) return;                              // while the window is being built
        bool pays = ShowPaysSide.IsChecked == true;
        PaysPane.Visibility = pays ? Visibility.Visible : Visibility.Collapsed;
        EntryCard.Visibility = !pays && CanAdd ? Visibility.Visible : Visibility.Collapsed;
        HistoryCard.Visibility = pays ? Visibility.Collapsed : Visibility.Visible;
        if (pays && !_paysLoaded && !SelfTest.IsRunning) await LoadPaysAsync();
    }

    private static bool CanAdd => AppSession.IsAdmin || AppSession.CanUseClerk || AppSession.CanUseMarketing || AppSession.CanFinance;

    /// <summary>The order's details and prices from the order record and its PAYS (no order sheet is loaded).</summary>
    private async Task LoadPaysAsync()
    {
        PaysBusy.Visibility = Visibility.Visible;
        try
        {
            var rowTask = PromoApi.Instance.OrderHeaderAsync(_orderId);
            var finTask = PromoApi.Instance.FinanceAsync(_orderId);
            await Task.WhenAll(rowTask, finTask);
            if (rowTask.Result is { } row) ShowPays(row, finTask.Result);
            _paysLoaded = true;
        }
        catch (CloudException ex) { MessageBox.Show(this, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { PaysBusy.Visibility = Visibility.Collapsed; }
    }

    /// <summary>Fills the PAYS side (also used by the self-test).</summary>
    internal void ShowPays(OrderRow row, OrderFinance? fin)
    {
        _paysRow = row;
        PaysNumber.Text = row.OrderNumber.Length > 0 ? "#" + row.OrderNumber : "no number yet";
        PaysName.Text = row.OrderName.Length > 0 ? row.OrderName : "—";
        PaysCustomer.Text = row.Customer.Length > 0 ? row.Customer : "—";
        ShowPhone(row.CustomerNumber);
        PaysNumberEdit.Visibility = AppSession.CanFinance ? Visibility.Visible : Visibility.Collapsed;
        PaysCoordinator.Text = row.Coordinator.Length > 0 ? row.Coordinator : row.CreatedByName;
        PaysDelivery.Text = row.DeliveryDate is { } d ? d.ToString("dd MMM yyyy") : "not set";
        PaysType.Text = row.OrderTypeName.Length > 0 ? row.OrderTypeName : "—";
        PaysOpenSheet.Visibility = Core.PayMenu.OpenOrder != null && _order == null ? Visibility.Visible : Visibility.Collapsed;

        var pricing = PricingDto.FromJson(fin?.Pricing);
        var lines = pricing.Lines.Where(l => l.Qty != 0 || l.Unit != 0).Select(l => new PaysLine(l)).ToList();
        PaysLines.ItemsSource = lines;
        PaysNoPrices.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var sub = lines.Sum(l => l.Amount);
        PaysSubtotal.Text = Money.Text(sub);
        PaysDiscount.Text = pricing.Discount != 0 ? "- " + Money.Text(pricing.Discount) : "—";
        PaysExtra.Text = pricing.Extra != 0 ? Money.Text(pricing.Extra) : "—";
        var total = fin?.Total is > 0 ? fin.Total : sub - pricing.Discount + pricing.Extra;
        PaysTotal.Text = Money.Text(total);
        var paid = fin?.Paid ?? 0;
        bool full = total > 0 && paid >= total;
        PaysBalanceLabel.Text = full ? "Paid" : $"Paid {Money.Text(paid)}  ·  balance";
        PaysBalance.Text = full ? "FULL PAYMENT COMPLETED" : Money.Text(Math.Max(0, total - paid));
        PaysBalance.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, full ? "ShellGreen" : "ShellRed");      // readable day and night
    }

    private void ShowPhone(string number)
    {
        PaysPhone.Text = number.Trim().Length > 0 ? number.Trim() : "";
        PaysPhone.Visibility = number.Trim().Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PaysPhoneMissing.Visibility = number.Trim().Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        PaysNumberEdit.Content = number.Trim().Length > 0 ? "Change" : "Add";
    }

    /// <summary>Finance adds / corrects the customer's phone number.</summary>
    private void OnPaysNumber(object sender, RoutedEventArgs e)
    {
        if (_paysRow is not { } row) return;
        var n = CustomerNumberDialog.Ask(this, _orderId, row.OrderNumber, row.Customer, row.CustomerNumber);
        if (n == null) return;
        row.CustomerNumber = n;
        ShowPhone(n);
        if (_order != null) _order.CustomerNumber = n;
        AfterChange();
    }

    private void OnOrderPays(object sender, RoutedEventArgs e)
    {
        var open = Core.PayMenu.OpenOrder;
        Close();
        if (open != null) _ = open(_orderId, true);
    }

    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PaymentLine l) return;
        if (PaymentEditWindow.Edit(this, l.Row) == null) return;
        AfterChange();
        await ReloadAsync();
    }

    private void OnKindChanged(object sender, RoutedEventArgs e) => UpdateKindHint();

    /// <summary>Finance's own payment is verified at once (when the switch is on).</summary>
    private bool VerifyNow => AppSession.CanFinance && VerifyNowBox.IsChecked == true;
    private void OnVerifyNow(object sender, RoutedEventArgs e) => ShowSubmitText();
    private void ShowSubmitText() => SubmitButton.Content = VerifyNow ? "Add verified payment" : "Send to Finance for verification";

    /// <summary>Self-test: the window without the cloud, showing these payments.</summary>
    internal static PaymentsWindow ForTest(string title, IEnumerable<PaymentRow> rows)
    {
        var w = new PaymentsWindow("test-order", title, null);
        var lines = rows.Select((r, i) => new PaymentLine(r, i + 1)).ToList();
        w.Rows.ItemsSource = lines;
        w.EmptyText.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        w.RefBox.Text = "000001278"; w.InvoiceHint.Text = "next number";
        return w;
    }

    public static void Show(Window? owner, OrderViewModel o)
    {
        if (o.CloudId == null) return;
        var title = (o.OrderNumber.Trim().Length > 0 ? "#" + o.OrderNumber.Trim() + "  ·  " : "") + (o.OrderName.Trim().Length > 0 ? o.OrderName.Trim() : o.Type.Name)
                    + (o.Customer.Trim().Length > 0 ? "  ·  " + o.Customer.Trim() : "");
        new PaymentsWindow(o.CloudId, title, o) { Owner = owner }.ShowDialog();
    }

    public static void ShowFor(Window? owner, string orderId, string title) => new PaymentsWindow(orderId, title, null) { Owner = owner }.ShowDialog();

    private string _suggestedInvoice = "";

    /// <summary>v0.6.1: only Finance, the Owners and the Admin type invoice numbers; everyone else gets the next number.</summary>
    public static bool CanTypeInvoice => AppSession.User is { Active: true } u && (u.IsAdmin || u.CanFinanceCheck || u.Department == Workflow.OwnerDept);

    /// <summary>v0.5: fills the next invoice number (after the last one used), unless something else was typed.</summary>
    private async Task SuggestInvoiceAsync()
    {
        if (EntryCard.Visibility != Visibility.Visible) return;
        if (!CanTypeInvoice)
        {
            RefBox.IsReadOnly = true; RefBox.Focusable = false; RefBox.Opacity = 0.75;
            RefBox.Text = await PromoApi.Instance.NextInvoiceNoAsync();
            InvoiceHint.Text = "automatic";
            return;
        }
        var next = await PromoApi.Instance.NextInvoiceNoAsync();
        if (RefBox.Text.Trim().Length > 0 && RefBox.Text.Trim() != _suggestedInvoice) return;
        _suggestedInvoice = next;
        RefBox.Text = next;
        InvoiceHint.Text = next.Length > 0 ? "next number" : "";
        if (next.Length == 0) RefBox.ToolTip = "Type the first invoice number - the next payments continue from it.";
    }

    public static bool IsPdf(string name) => name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
    private static bool IsImage(string name) => ImageLoader.IsImageFile(name);

    // ------------------------------------------------------------------ list
    private async Task ReloadAsync()
    {
        BusyText.Visibility = Visibility.Visible;
        try
        {
            var rows = await PromoApi.Instance.PaymentsAsync(_orderId);
            var fin = await PromoApi.Instance.FinanceAsync(_orderId);
            _total = fin?.Total ?? _order?.OrderTotal ?? 0; _paid = fin?.Paid ?? 0; _pending = fin?.Pending ?? 0;
            ShowTerms(fin?.Terms ?? "");
            if (_order != null && _order.OrderTotal > 0 && _order.IsEditable) _total = _order.OrderTotal;
            var lines = rows.Select((r, i) => new PaymentLine(r, i + 1)).ToList();
            Rows.ItemsSource = lines;
            EmptyText.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TotalText.Text = "Total  " + Money.Text(_total);
            PaidText.Text = "Paid (verified)  " + Money.Text(_paid);
            WaitText.Text = _pending > 0 ? "Waiting for Finance  " + Money.Text(_pending) : "";
            BalanceText.Text = _total > 0 && _paid >= _total ? "FULL PAYMENT COMPLETED" : "Balance  " + Money.Text(Math.Max(0, _total - _paid));
            BalanceText.Foreground = _total > 0 && _paid >= _total ? new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D)) : new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18));
            UpdateKindHint();
            if (_order != null)
            {
                _order.SetPayments(rows);
                if (fin != null) { _order.Paid = fin.Paid; _order.PendingPaid = fin.Pending; _order.PayStatus = fin.PayStatus; }
            }
            foreach (var l in lines) _ = LoadThumbAsync(l);
        }
        catch (CloudException ex) { MessageBox.Show(this, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { BusyText.Visibility = Visibility.Collapsed; }
    }

    private static async Task LoadThumbAsync(PaymentLine l)
    {
        var f = l.Row.Files.FirstOrDefault(x => IsImage(x.Name));
        if (f == null) return;
        try { l.Thumb = Thumb(await FileStore.LoadAsync("attachments", f.Path)); } catch { }
    }

    private static ImageSource? Thumb(byte[] data)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 180; b.StreamSource = new MemoryStream(data); b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ new payment
    private decimal? Amount => Money.Parse(AmountBox.Text);

    private void OnAmountChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => UpdateKindHint();

    private void UpdateKindHint()
    {
        if (KindHint == null) return;
        var a = Amount ?? 0;
        bool sample = KindSample.IsChecked == true || (KindAuto.IsChecked == true && a > 0 && a <= 1);
        if (sample)
        {
            KindHint.Text = a <= 0 ? "SAMPLE: free (Rs 0) - the order is marked as a sample, nothing is owed."
                                   : $"This will be a SAMPLE (Rs {Money.Text(a)}) - the order is marked as a sample, nothing is owed.";
            return;
        }
        bool full = KindFull.IsChecked == true || (KindAuto.IsChecked == true && _total > 0 && _paid + _pending + a >= _total);
        KindHint.Text = a <= 0 ? "Enter the amount and add the slip. Finance checks it before it counts as paid."
            : (full ? "This will be a FULL payment" : "This will be an ADVANCE (ADV)") +
              (_total > 0 ? $" - balance after it: {Money.Text(Math.Max(0, _total - _paid - _pending - a))}" : "");
    }

    private void OnAddSlip(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Add payment slips",
            Filter = "Slips (pictures, PDF)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.pdf|All files|*.*" };
        if (d.ShowDialog(this) == true) AddFiles(d.FileNames);
    }

    private void AddFiles(IEnumerable<string> files)
    {
        foreach (var f in files)
        {
            try
            {
                var info = new FileInfo(f);
                if (!info.Exists) continue;
                if (info.Length > MaxFile) { MessageBox.Show(this, $"{info.Name} is larger than 25 MB.", AppInfo.ProductName); continue; }
                if (_slips.Count >= 20) break;
                var data = File.ReadAllBytes(f);
                _slips.Add(new SlipItem { Name = info.Name, Data = data, ContentType = ContentType(info.Name), Thumb = IsImage(info.Name) ? Thumb(data) : null });
            }
            catch (IOException ex) { MessageBox.Show(this, "The file could not be read: " + ex.Message, AppInfo.ProductName); }
        }
        ShowSlips();
    }

    private void ShowSlips()
    {
        bool any = _slips.Count > 0;
        SlipScroll.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        MoreSlipButton.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        SlipPrompt.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        AddSlipButton.IsHitTestVisible = !any;
    }

    private void OnRemoveSlip(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SlipItem s) _slips.Remove(s);
        ShowSlips();
    }

    private static string ContentType(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp",
        ".gif" => "image/gif", ".bmp" => "image/bmp", _ => "application/octet-stream"
    };

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || EntryCard.Visibility != Visibility.Visible) return;
        e.Effects = DragDropEffects.Copy; e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (EntryCard.Visibility == Visibility.Visible && e.Data.GetData(DataFormats.FileDrop) is string[] files) AddFiles(files);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && Clipboard.ContainsImage() && !(Keyboard.FocusedElement is System.Windows.Controls.TextBox))
        {
            try
            {
                var img = Clipboard.GetImage();
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(img));
                using var ms = new MemoryStream(); enc.Save(ms);
                var data = ms.ToArray();
                _slips.Add(new SlipItem { Name = $"slip-{DateTime.Now:yyyyMMdd-HHmmss}.png", Data = data, ContentType = "image/png", Thumb = Thumb(data) });
                ShowSlips();
                e.Handled = true;
            }
            catch { }
        }
    }

    private async void OnSubmit(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var amount = Amount;
        bool isSample = KindSample.IsChecked == true;
        if (isSample && amount is null) amount = 0;                 // a free sample
        if (amount is null || amount < 0 || (amount == 0 && !isSample))
        { MessageBox.Show(this, "Enter the payment amount (Rs 0 only for a free SAMPLE).", AppInfo.ProductName); AmountBox.Focus(); return; }
        var date = DateBox.SelectedDate ?? DateTime.Today;
        if (date > DateTime.Today.AddDays(1)) { MessageBox.Show(this, "The payment date is in the future.", AppInfo.ProductName); return; }
        if (_slips.Count == 0 && amount > 1 && MessageBox.Show(this, "No slip is attached. Finance needs the slip or receipt to verify the payment.\n\nSend it without a slip?",
                AppInfo.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        string? kind = KindAdv.IsChecked == true ? "advance" : KindFull.IsChecked == true ? "full" : isSample ? "sample" : null;
        bool verifyNow = VerifyNow;
        _busy = true; SubmitButton.IsEnabled = false; SubmitButton.Content = "Sending…";
        try
        {
            var p = await PromoApi.Instance.AddPaymentAsync(_orderId, _clientKey, amount.Value, date, CanTypeInvoice ? RefBox.Text.Trim() : "", NoteBox.Text.Trim(), kind);
            if (_slips.Count > 0)
            {
                var files = new List<AttachmentInfo>();
                foreach (var s in _slips)
                {
                    var rel = $"{_orderId}/payments/P{p.PaymentNo}/{Guid.NewGuid():N}_{CloudActions.StorageSafe(s.Name)}";
                    var stored = await FileStore.SaveAsync("attachments", rel, s.Data, s.ContentType);       // company server when set up
                    files.Add(new AttachmentInfo { Name = s.Name, Path = stored, Size = s.Data.LongLength, ContentType = s.ContentType, AddedAt = DateTimeOffset.UtcNow });
                }
                await PromoApi.Instance.SetPaymentFilesAsync(p.Id, files);
            }
            if (verifyNow && p.IsPending)
            {
                try { p = await PromoApi.Instance.ReviewPaymentAsync(p.Id, true, ""); }
                catch (CloudException ex) { MessageBox.Show(this, "The payment was added, but not verified: " + ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
            }
            _clientKey = Guid.NewGuid();
            _slips.Clear(); ShowSlips();
            AmountBox.Text = ""; RefBox.Text = ""; NoteBox.Text = ""; KindAuto.IsChecked = true;
            await ReloadAsync();
            await SuggestInvoiceAsync();
            AfterChange();
            _order?.ShowStatus(p.IsApproved ? $"✔  Payment #{p.PaymentNo} ({(p.IsSample ? "SAMPLE" : p.IsFull ? "FULL" : "ADV")}) added and verified"
                                             : $"✔  Payment #{p.PaymentNo} ({(p.IsSample ? "SAMPLE" : p.IsFull ? "FULL" : "ADV")}) sent to Finance for verification", 8);
        }
        catch (CloudException ex)
        {
            MessageBox.Show(this, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
            if (ex.Message.Contains("Invoice No.", StringComparison.OrdinalIgnoreCase)) { _suggestedInvoice = RefBox.Text.Trim(); await SuggestInvoiceAsync(); RefBox.Focus(); RefBox.SelectAll(); }
        }
        finally { _busy = false; SubmitButton.IsEnabled = true; ShowSubmitText(); }
    }

    // ------------------------------------------------------------------ row actions
    private void OnOpenSlip(object sender, RoutedEventArgs e)
    {
        // v0.5: all slips of the payment in the in-app viewer (arrows to page)
        if ((sender as FrameworkElement)?.Tag is not PaymentLine l || l.Row.Files.Count == 0) return;
        FileViewerWindow.OpenMany(l.Row.Files.Select(f => CloudActions.StoredFile("attachments", f.Path, f.Name)).ToList());
    }

    private async void OnVerify(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PaymentLine l) return;
        if (MessageBox.Show(this, $"Payment #{l.Row.PaymentNo}: Rs {Money.Text(l.Row.Amount)} on {l.DateText}.\n\nThe amount and the slip are correct?",
                AppInfo.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await Review(l, true, "");
    }

    private async void OnReject(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PaymentLine l) return;
        var reason = PromptWindow.Ask(this, "Reject payment", $"Why is payment #{l.Row.PaymentNo} (Rs {Money.Text(l.Row.Amount)}) rejected? Marketing sees this.", "", true, "Reject");
        if (string.IsNullOrWhiteSpace(reason)) return;
        await Review(l, false, reason.Trim());
    }

    private async Task Review(PaymentLine l, bool ok, string note)
    {
        try
        {
            await PromoApi.Instance.ReviewPaymentAsync(l.Row.Id, ok, note);
            await ReloadAsync();
            AfterChange();
        }
        catch (CloudException ex) { MessageBox.Show(this, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PaymentLine l) return;
        if (MessageBox.Show(this, DeleteQuestion(l.Row), "Delete payment", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            var files = await PromoApi.Instance.DeletePaymentAsync(l.Row.Id);
            foreach (var f in files) { try { await FileStore.DeleteAsync("attachments", f.Path); } catch { } }
            await ReloadAsync();
            AfterChange();
        }
        catch (CloudException ex) { MessageBox.Show(this, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    /// <summary>The question before deleting a payment (a verified one lowers what is paid).</summary>
    public static string DeleteQuestion(PaymentRow r) =>
        $"Delete payment #{r.PaymentNo} - Rs {Money.Text(r.Amount)}{(r.Reference.Length > 0 ? " (invoice " + r.Reference + ")" : "")} - and its slips?" +
        (r.IsApproved ? "\n\nFinance verified this payment: the paid amount of the order goes down by this amount." : "") +
        "\n\nThis cannot be undone.";

    private void AfterChange()
    {
        PaymentsChanged?.Invoke(_orderId);
        _ = ServerHistory.SendPaymentsAsync(_orderId);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
