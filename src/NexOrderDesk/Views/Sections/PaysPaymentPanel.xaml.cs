using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views.Sections;

/// <summary>
/// v0.6.14 PAYS → Payment: add a payment (type, date, amount, invoice no., note, slips) on the order sheet itself, Finance
/// can mark it checked at once, and every payment of the order is listed with verify / reject / edit / delete. After each
/// change the order's paid amount, waiting amount and balance on PAYS are recalculated straight away. The same rules and
/// database calls as the Payments window (Payment Management is unchanged).
/// </summary>
public partial class PaysPaymentPanel : UserControl
{
    private const long MaxFile = 25L * 1024 * 1024;
    private readonly ObservableCollection<SlipItem> _slips = new();
    private Guid _clientKey = Guid.NewGuid();
    private OrderViewModel? _order;
    private string? _loadedFor;
    private string _suggested = "";
    private bool _busy, _sending;
    private List<PaymentRow> _serverRows = new();

    public PaysPaymentPanel()
    {
        InitializeComponent();
        DateBox.SelectedDate = DateTime.Today;
        SlipList.ItemsSource = _slips;
        VerifyRow.Visibility = AppSession.CanFinance ? Visibility.Visible : Visibility.Collapsed;
        VerifyNowBox.IsChecked = AppSession.CanFinance;
        ShowSubmitText();
        DataContextChanged += (_, _) => Attach(DataContext as OrderViewModel);
        IsVisibleChanged += (_, _) => { if (IsVisible) _ = EnsureLoadedAsync(); };
        Unloaded += (_, _) => PaymentsWindow.PaymentsChanged -= OnChangedElsewhere;
        Loaded += (_, _) => { PaymentsWindow.PaymentsChanged -= OnChangedElsewhere; PaymentsWindow.PaymentsChanged += OnChangedElsewhere; };
    }

    private void Attach(OrderViewModel? o)
    {
        if (_order != null) _order.PropertyChanged -= OnOrderChanged;
        _order = o;
        if (_order != null) _order.PropertyChanged += OnOrderChanged;
        _loadedFor = null;
        ShowState();
        if (IsVisible) _ = EnsureLoadedAsync();
    }

    private void OnOrderChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OrderViewModel.CloudId) or nameof(OrderViewModel.CanUsePayments) or nameof(OrderViewModel.IsEditable)) { ShowState(); if (IsVisible) _ = EnsureLoadedAsync(); }
        else if (e.PropertyName is nameof(OrderViewModel.OrderTotal) or nameof(OrderViewModel.PaidText) or nameof(OrderViewModel.PendingPaidText)) { UpdateKindHint(); ShowSummary(); }
        else if (e.PropertyName is nameof(OrderViewModel.HasQueuedPayments)) { ShowLines(); ShowSummary(); }
    }

    private void OnChangedElsewhere(string orderId)
    {
        if (_order?.CloudId == orderId && !_busy) { _loadedFor = null; if (IsVisible) _ = EnsureLoadedAsync(); }
    }

    private bool Online => _order is { CloudId: not null, CanUsePayments: true };
    /// <summary>
    /// v0.6.16 before Submit (the order is not online yet) payments are added here too: they stay with the sheet, count in
    /// the balance at once, and go to Finance with their slips when the order is submitted.
    /// </summary>
    private bool QueueMode => _order is { Cloud: not null, CloudId: null } && CanAdd;
    private static bool CanAdd => AppSession.IsAdmin || AppSession.CanUseClerk || AppSession.CanUseMarketing || AppSession.CanFinance || SelfTest.IsRunning;

    private void ShowState()
    {
        bool on = Online || SelfTest.IsRunning && _order != null && _order.CloudId != null;
        bool start = on || QueueMode;
        NotOnline.Text = _order?.CloudId != null ? "Payments are added by Marketing, the Order Clerk, Finance or the Admin." : "Sign in to add payments.";
        NotOnline.Visibility = start ? Visibility.Collapsed : Visibility.Visible;
        EntryArea.Visibility = start && CanAdd ? Visibility.Visible : Visibility.Collapsed;
        ListArea.Visibility = start ? Visibility.Visible : Visibility.Collapsed;
        ShowSubmitText();
        ShowLines();
        ShowSummary();
    }

    private void ShowSummary()
    {
        if (_order == null) { Summary.Text = ""; return; }
        int n = _order.Payments.Count(p => !p.IsRejected) + _order.QueuedPayments.Count;
        Summary.Text = n == 0 ? "" :
            $"{n} payment(s)  ·  verified Rs {_order.PaidText}" + (_order.HasPendingPaid ? $"  ·  waiting Rs {_order.PendingPaidText}" : "")
            + (_order.HasQueuedPayments ? $"  ·  {_order.QueuedPayments.Count} go with the order" : "");
    }

    private async Task EnsureLoadedAsync()
    {
        if (SelfTest.IsRunning || _order == null) return;
        if (QueueMode)
        {
            if (_loadedFor == "queue" || !AppSession.IsOnline) return;
            _loadedFor = "queue";
            try { await SuggestInvoiceAsync(); } catch (CloudException) { }
            return;
        }
        if (!Online || _order.CloudId is not { } id || _loadedFor == id) return;
        _loadedFor = id;
        await SendWaitingAsync();
        await ReloadAsync();
        await SuggestInvoiceAsync();
    }

    /// <summary>Payments that could not go with the order (e.g. no internet at that moment) are sent now.</summary>
    private async Task SendWaitingAsync()
    {
        if (_order is not { HasQueuedPayments: true } || _sending) return;
        _sending = true;
        try
        {
            var (sent, problem) = await QueuedPaymentSender.SendAsync(_order);
            if (sent > 0) _order.ShowStatus($"✔  {sent} payment(s) sent to Finance", 8);
            if (problem != null) _order.ShowStatus("⚠  Payments not sent yet: " + problem, 10);
        }
        finally { _sending = false; }
    }

    /// <summary>Payments and the order's paid / waiting amounts from the server; PAYS recalculates from them.</summary>
    private async Task ReloadAsync()
    {
        if (_order?.CloudId is not { } id) return;
        try
        {
            var rowsT = PromoApi.Instance.PaymentsAsync(id);
            var finT = PromoApi.Instance.FinanceAsync(id);
            await Task.WhenAll(rowsT, finT);
            Show(rowsT.Result);
            if (finT.Result is { } fin) { _order.Paid = fin.Paid; _order.PendingPaid = fin.Pending; _order.PayStatus = fin.PayStatus; }
            ShowSummary();
            UpdateKindHint();
        }
        catch (CloudException ex) { _order.ShowStatus("⚠  " + ex.Message, 8); }
    }

    private void Show(List<PaymentRow> rows)
    {
        _serverRows = rows;
        _order?.SetPayments(rows);
        ShowLines();
    }

    /// <summary>The payments online, then the ones still waiting on this sheet.</summary>
    private void ShowLines()
    {
        if (Rows == null) return;
        var lines = _serverRows.Select((r, i) => new PaymentLine(r, i + 1)).ToList();
        if (_order != null)
            foreach (var q in _order.QueuedPayments)
                lines.Add(new PaymentLine(q.Row, lines.Count + 1) { Queued = q, Thumb = q.Slips.FirstOrDefault(x => x.Thumb != null)?.Thumb });
        Rows.ItemsSource = lines;
        EmptyText.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var l in lines.Where(l => !l.IsQueued)) _ = LoadThumbAsync(l);
    }

    /// <summary>Self-test: these payments, no cloud.</summary>
    internal void ShowForTest(IEnumerable<PaymentRow> rows)
    {
        var list = rows.ToList();
        Show(list);
        if (_order != null)
        {
            _order.Paid = list.Where(p => p.IsApproved).Sum(p => p.Amount);
            _order.PendingPaid = list.Where(p => p.IsPending).Sum(p => p.Amount);
        }
        RefBox.Text = "000001295"; InvoiceHint.Text = "next number";
        ShowState(); UpdateKindHint();
    }

    private static async Task LoadThumbAsync(PaymentLine l)
    {
        var f = l.Row.Files.FirstOrDefault(x => ImageLoader.IsImageFile(x.Name));
        if (f == null) return;
        try { l.Thumb = Thumb(await FileStore.LoadAsync("attachments", f.Path)); } catch { }
    }

    private static ImageSource? Thumb(byte[] data)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 160; b.StreamSource = new MemoryStream(data); b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }

    private async Task SuggestInvoiceAsync()
    {
        if (EntryArea.Visibility != Visibility.Visible) return;
        var next = await PromoApi.Instance.NextInvoiceNoAsync();
        if (!PaymentsWindow.CanTypeInvoice)
        {
            RefBox.IsReadOnly = true; RefBox.Focusable = false;
            RefBox.Text = next; InvoiceHint.Text = "automatic";
            return;
        }
        if (RefBox.Text.Trim().Length > 0 && RefBox.Text.Trim() != _suggested) return;
        _suggested = next; RefBox.Text = next;
        InvoiceHint.Text = next.Length > 0 ? "next number" : "";
    }

    // ------------------------------------------------------------------ new payment
    private decimal? Amount => Money.Parse(AmountBox.Text);
    private bool VerifyNow => AppSession.CanFinance && VerifyNowBox.IsChecked == true;
    private void OnVerifyNow(object sender, RoutedEventArgs e) => ShowSubmitText();
    private void ShowSubmitText() => SubmitButton.Content = VerifyNow ? "Add verified payment" : QueueMode ? "Add payment" : "Send to Finance";
    private void OnKindChanged(object sender, RoutedEventArgs e) => UpdateKindHint();
    private void OnAmountChanged(object sender, TextChangedEventArgs e) => UpdateKindHint();

    /// <summary>What the payment will be, and the balance after it (calculated as it is typed).</summary>
    private void UpdateKindHint()
    {
        if (KindHint == null || _order == null) return;
        var a = Amount ?? 0;
        decimal total = _order.OrderTotal, paid = _order.Paid, waiting = _order.WaitingPaid;
        bool sample = KindSample.IsChecked == true || (KindAuto.IsChecked == true && a > 0 && a <= 1);
        if (sample) { KindHint.Text = a <= 0 ? "SAMPLE: free - nothing is owed." : $"SAMPLE (Rs {Money.Text(a)}) - nothing is owed."; return; }
        bool full = KindFull.IsChecked == true || (KindAuto.IsChecked == true && total > 0 && paid + waiting + a >= total);
        KindHint.Text = a <= 0 ? (total > 0 ? $"Balance now: Rs {Money.Text(Math.Max(0, total - paid - waiting))}" : "Enter the unit prices above to see the balance.")
            : (full ? "FULL payment" : "ADVANCE (ADV)") + (total > 0 ? $"  ·  balance after it: Rs {Money.Text(Math.Max(0, total - paid - waiting - a))}" : "");
    }

    private void OnAddSlip(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Add payment slips",
            Filter = "Slips (pictures, PDF)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.pdf|All files|*.*" };
        if (d.ShowDialog(Window.GetWindow(this)) == true) AddFiles(d.FileNames);
    }

    private void AddFiles(IEnumerable<string> files)
    {
        foreach (var f in files)
        {
            try
            {
                var info = new FileInfo(f);
                if (!info.Exists) continue;
                if (info.Length > MaxFile) { MessageBox.Show(Window.GetWindow(this), $"{info.Name} is larger than 25 MB.", AppInfo.ProductName); continue; }
                if (_slips.Count >= 20) break;
                var data = File.ReadAllBytes(f);
                _slips.Add(new SlipItem { Name = info.Name, Data = data, ContentType = ContentType(info.Name), Thumb = ImageLoader.IsImageFile(info.Name) ? Thumb(data) : null });
            }
            catch (IOException ex) { MessageBox.Show(Window.GetWindow(this), "The file could not be read: " + ex.Message, AppInfo.ProductName); }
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
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || EntryArea.Visibility != Visibility.Visible) return;
        e.Effects = DragDropEffects.Copy; e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (EntryArea.Visibility != Visibility.Visible || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        AddFiles(files); e.Handled = true;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control || !Clipboard.ContainsImage() || Keyboard.FocusedElement is TextBox) return;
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

    private async void OnSubmit(object sender, RoutedEventArgs e)
    {
        if (_busy || _order == null) return;
        var owner = Window.GetWindow(this);
        var amount = Amount;
        bool isSample = KindSample.IsChecked == true;
        if (isSample && amount is null) amount = 0;
        if (amount is null || amount < 0 || (amount == 0 && !isSample))
        { MessageBox.Show(owner, "Enter the payment amount (Rs 0 only for a free SAMPLE).", AppInfo.ProductName); AmountBox.Focus(); return; }
        var date = DateBox.SelectedDate ?? DateTime.Today;
        if (date > DateTime.Today.AddDays(1)) { MessageBox.Show(owner, "The payment date is in the future.", AppInfo.ProductName); return; }
        if (_slips.Count == 0 && amount > 1 && MessageBox.Show(owner, "No slip is attached. Finance needs the slip or receipt to verify the payment.\n\nAdd it without a slip?",
                AppInfo.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        string? kind = KindAdv.IsChecked == true ? "advance" : KindFull.IsChecked == true ? "full" : isSample ? "sample" : null;
        bool verifyNow = VerifyNow;
        if (_order.CloudId == null)
        {
            // v0.6.16 not submitted yet: the payment stays with the sheet and goes to Finance with the order
            if (!QueueMode) { MessageBox.Show(owner, "Sign in to add payments.", AppInfo.ProductName); return; }
            AddToSheet(amount.Value, date, kind, verifyNow);
            return;
        }
        var orderId = _order.CloudId;
        _loadedFor = orderId;
        _busy = true; SubmitButton.IsEnabled = false; SubmitButton.Content = "Sending…";
        try
        {
            var p = await PromoApi.Instance.AddPaymentAsync(orderId, _clientKey, amount.Value, date, PaymentsWindow.CanTypeInvoice ? RefBox.Text.Trim() : "", NoteBox.Text.Trim(), kind);
            await QueuedPaymentSender.UploadSlipsAsync(orderId, p, _slips.ToList());
            if (verifyNow && p.IsPending)
            {
                try { p = await PromoApi.Instance.ReviewPaymentAsync(p.Id, true, ""); }
                catch (CloudException ex) { MessageBox.Show(owner, "The payment was added, but not verified: " + ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
            }
            _clientKey = Guid.NewGuid();
            _slips.Clear(); ShowSlips();
            AmountBox.Text = ""; RefBox.Text = ""; NoteBox.Text = ""; KindAuto.IsChecked = true;
            await ReloadAsync();
            await SuggestInvoiceAsync();
            AfterChange(orderId);
            _order.ShowStatus(p.IsApproved ? $"✔  Payment #{p.PaymentNo} added and verified - the balance is updated" : $"✔  Payment #{p.PaymentNo} sent to Finance for verification", 8);
        }
        catch (CloudException ex)
        {
            MessageBox.Show(owner, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
            if (ex.Message.Contains("Invoice No.", StringComparison.OrdinalIgnoreCase)) { _suggested = RefBox.Text.Trim(); await SuggestInvoiceAsync(); }
        }
        finally { _busy = false; SubmitButton.IsEnabled = true; ShowSubmitText(); }
    }

    /// <summary>v0.6.16 the payment is kept with the sheet; PAYS recalculates the balance at once.</summary>
    private void AddToSheet(decimal amount, DateTime date, string? kind, bool verifyNow)
    {
        if (_order == null) return;
        decimal total = _order.OrderTotal;
        // what Auto will make of it (the server decides the same when it is sent)
        string shown = kind ?? (amount <= 1 ? "sample" : total > 0 && _order.Paid + _order.WaitingPaid + amount >= total ? "full" : "advance");
        var me = AppSession.User;
        var q = new QueuedPayment
        {
            ClientKey = _clientKey,
            KindArg = kind,
            VerifyNow = verifyNow,
            Slips = _slips.ToList(),
            Row = new PaymentRow
            {
                Id = "queued-" + _clientKey.ToString("N"), Kind = shown, Amount = amount, PaidOnText = date.ToString("yyyy-MM-dd"),
                Reference = PaymentsWindow.CanTypeInvoice ? RefBox.Text.Trim() : "", Note = NoteBox.Text.Trim(), Status = "queued",
                CreatedBy = me?.Id, CreatedByName = me?.DisplayName ?? "", CreatedAt = DateTimeOffset.Now,
            },
        };
        _order.QueuePayment(q);
        _clientKey = Guid.NewGuid();
        _slips.Clear(); ShowSlips();
        AmountBox.Text = ""; NoteBox.Text = ""; KindAuto.IsChecked = true;
        if (RefBox.Text.Trim() == _suggested && _suggested.Length > 0 && long.TryParse(_suggested, out var n))
        { _suggested = (n + 1).ToString(new string('0', _suggested.Length)); RefBox.Text = _suggested; }      // the next one for a second payment
        else if (PaymentsWindow.CanTypeInvoice) RefBox.Text = "";
        ShowLines(); ShowSummary(); UpdateKindHint();
        _order.ShowStatus($"✔  Payment of Rs {Money.Text(amount)} added - it goes to Finance with the order when you press Submit", 9);
    }

    /// <summary>Self-test: add a payment to a sheet that is not submitted yet.</summary>
    internal void AddToSheetForTest(decimal amount, string? kind, string note, int slips)
    {
        for (int i = 0; i < slips; i++) _slips.Add(new SlipItem { Name = $"slip{i + 1}.png", Data = new byte[] { 1, 2, 3 }, ContentType = "image/png" });
        NoteBox.Text = note;
        AddToSheet(amount, DateTime.Today, kind, false);
    }

    // ------------------------------------------------------------------ row actions
    private void OnOpenSlip(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is PaymentLine { Queued: { } q } && q.Slips.Count > 0)
        {
            // still on this PC: shown from a temporary copy
            var dir = Path.Combine(Path.GetTempPath(), "PromoSys", "slips", q.ClientKey.ToString("N"));
            Directory.CreateDirectory(dir);
            var files = q.Slips.Select(x => { var f = Path.Combine(dir, CloudActions.StorageSafe(x.Name)); File.WriteAllBytes(f, x.Data); return ViewerFile.Local(f, x.Name); }).ToList();
            FileViewerWindow.OpenMany(files);
            return;
        }
        if ((sender as FrameworkElement)?.Tag is not PaymentLine l || l.Row.Files.Count == 0) return;
        FileViewerWindow.OpenMany(l.Row.Files.Select(f => CloudActions.StoredFile("attachments", f.Path, f.Name)).ToList());
    }

    private async void OnVerify(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PaymentLine l) return;
        if (MessageBox.Show(Window.GetWindow(this), $"Payment #{l.Row.PaymentNo}: Rs {Money.Text(l.Row.Amount)} on {l.DateText}.\n\nThe amount and the slip are correct?",
                AppInfo.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await Review(l, true, "");
    }

    private async void OnReject(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PaymentLine l) return;
        var reason = PromptWindow.Ask(Window.GetWindow(this), "Reject payment", $"Why is payment #{l.Row.PaymentNo} (Rs {Money.Text(l.Row.Amount)}) rejected? Marketing sees this.", "", true, "Reject");
        if (string.IsNullOrWhiteSpace(reason)) return;
        await Review(l, false, reason.Trim());
    }

    private async Task Review(PaymentLine l, bool ok, string note)
    {
        try { await PromoApi.Instance.ReviewPaymentAsync(l.Row.Id, ok, note); await ReloadAsync(); AfterChange(l.Row.OrderId); }
        catch (CloudException ex) { MessageBox.Show(Window.GetWindow(this), ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PaymentLine l) return;
        if (PaymentEditWindow.Edit(Window.GetWindow(this), l.Row) == null) return;
        await ReloadAsync();
        AfterChange(l.Row.OrderId);
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PaymentLine l) return;
        if (l.Queued is { } q)
        {
            if (MessageBox.Show(Window.GetWindow(this), $"Remove the payment of Rs {Money.Text(q.Row.Amount)} from this sheet?", "Remove payment",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _order?.UnqueuePayment(q);
            ShowLines(); ShowSummary(); UpdateKindHint();
            return;
        }
        if (MessageBox.Show(Window.GetWindow(this), PaymentsWindow.DeleteQuestion(l.Row), "Delete payment", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            var files = await PromoApi.Instance.DeletePaymentAsync(l.Row.Id);
            foreach (var f in files) { try { await FileStore.DeleteAsync("attachments", f.Path); } catch { } }
            await ReloadAsync();
            AfterChange(l.Row.OrderId);
        }
        catch (CloudException ex) { MessageBox.Show(Window.GetWindow(this), ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void AfterChange(string orderId)
    {
        _busy = true;
        try { PaymentsWindow.RaiseChanged(orderId); } finally { _busy = false; }
        _ = ServerHistory.SendPaymentsAsync(orderId);
    }
}
