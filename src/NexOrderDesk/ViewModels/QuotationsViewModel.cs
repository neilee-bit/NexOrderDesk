using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>One line of the quotation editor.</summary>
public sealed class QuoteLine : ObservableObject
{
    private string _description = "", _qty = "", _unit = "";
    public event Action? Changed;
    public string Description { get => _description; set { if (Set(ref _description, value ?? "")) Changed?.Invoke(); } }
    public string QtyText { get => _qty; set { if (Set(ref _qty, value ?? "")) { OnPropertyChanged(nameof(AmountText)); Changed?.Invoke(); } } }
    public string UnitText { get => _unit; set { if (Set(ref _unit, value ?? "")) { OnPropertyChanged(nameof(AmountText)); Changed?.Invoke(); } } }
    public decimal Qty => Money.Parse(_qty) ?? 0;
    public decimal Unit => Money.Parse(_unit) ?? 0;
    public string AmountText => QuoteRenderer.Money(Math.Round(Qty * Unit, 2));
    public QuoteItemDto ToDto() => new() { Description = _description.Trim(), Qty = Qty, UnitPrice = Unit };
    public static QuoteLine From(QuoteItemDto d) => new()
    {
        _description = d.Description, _qty = d.Qty == 0 ? "" : d.Qty.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
        _unit = d.UnitPrice == 0 ? "" : QuoteRenderer.Money(d.UnitPrice),
    };
}

/// <summary>A chat bubble in the quotation assistant.</summary>
public sealed class ChatBubble
{
    public ChatBubble(ChatMsg m) { Msg = m; }
    public ChatMsg Msg { get; }
    public bool IsUser => Msg.Role == "user";
    public bool IsAssistant => !IsUser;
    public string Text => Msg.Content;
    public string TimeText => Msg.At.ToLocalTime().ToString("HH:mm");
}

/// <summary>
/// v0.5 Quotations: a list of quotations, an editor (letterhead Pro / Iro, customer, items, discount, notes, payment details),
/// a live A4 preview, PDF (main) / PNG export and an AI assistant that builds and keeps changing the quotation in a chat.
/// </summary>
public sealed class QuotationsViewModel : ObservableObject
{
    private string _search = "", _status = "", _chatInput = "", _quoteNo = "", _letterhead = "pro", _customer = "", _phone = "", _address = "",
                   _title = "", _notes = "", _discount = "", _validDays = "14";
    private DateTime _date = DateTime.Today;
    private bool _showPayment = true, _busy, _chatBusy, _dirty, _loading, _isPreview = true;
    private string? _id;
    private QuotationRow? _row;
    private QuotationRow? _selected;
    private readonly DispatcherTimer _searchTimer, _previewTimer;
    private bool _loadedOnce;

    public QuotationsViewModel()
    {
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _searchTimer.Tick += async (_, _) => { _searchTimer.Stop(); await LoadListAsync(); };
        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); PreviewChanged?.Invoke(); };
        Lines.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null) foreach (QuoteLine l in e.NewItems) l.Changed += Touch;
            Touch();
        };
        NewCommand = new RelayCommand(async _ => await NewAsync(), _ => !_busy);
        SaveCommand = new RelayCommand(async _ => await SaveAsync(), _ => !_busy && CanEdit);
        CopyCommand = new RelayCommand(async _ => await CopyAsync(), _ => !_busy && _id != null);
        DeleteCommand = new RelayCommand(async _ => await DeleteAsync(), _ => !_busy && _id != null && CanEdit);
        AddLineCommand = new RelayCommand(_ => Lines.Add(new QuoteLine()), _ => CanEdit);
        RemoveLineCommand = new RelayCommand(p => { if (p is QuoteLine l) Lines.Remove(l); }, _ => CanEdit);
        MoveUpCommand = new RelayCommand(p => { if (p is QuoteLine l && Lines.IndexOf(l) is > 0 and var i) Lines.Move(i, i - 1); }, _ => CanEdit);
        SendCommand = new RelayCommand(async _ => await SendChatAsync(), _ => !_chatBusy && _chatInput.Trim().Length > 0 && CanEdit);
        ClearChatCommand = new RelayCommand(_ => { Chat.Clear(); Touch(); }, _ => Chat.Count > 0 && CanEdit);
        OpenCommand = new RelayCommand(async p => { if (p is QuotationRow r) await OpenAsync(r.Id); });
        PickCustomerCommand = new RelayCommand(_ => Views.CustomersWindow.Show(Application.Current.MainWindow, c =>
        {
            Customer = c.Name; Phone = c.Phone; Address = c.Address.Replace("\n", Environment.NewLine);
        }, _customer), _ => CanEdit);
    }

    // ------------------------------------------------------------------ list
    public ObservableCollection<QuotationRow> List { get; } = new();
    public bool HasList => List.Count > 0;
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) { _searchTimer.Stop(); _searchTimer.Start(); } } }
    public QuotationRow? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value) && value != null && value.Id != _id) _ = OpenAsync(value.Id); }
    }

    public async Task LoadAsync()
    {
        await LetterheadStore.LoadAsync();
        await CustomerStore.LoadAsync();
        await LoadListAsync();
        if (!_loadedOnce) { _loadedOnce = true; if (_id == null && !_dirty) await NewAsync(); }
        OnPropertyChanged(nameof(LetterheadReady));
        PreviewChanged?.Invoke();
    }

    private async Task LoadListAsync()
    {
        if (!AppSession.IsOnline) return;
        try
        {
            var rows = await PromoApi.Instance.QuotationsAsync(_search);
            List.Clear();
            foreach (var r in rows) List.Add(r);
            OnPropertyChanged(nameof(HasList));
            _selected = List.FirstOrDefault(r => r.Id == _id); OnPropertyChanged(nameof(Selected));
        }
        catch (CloudException ex) { Status = ex.Message; }
    }

    // ------------------------------------------------------------------ editor
    public string QuoteNo { get => _quoteNo; set { if (Set(ref _quoteNo, value ?? "")) Touch(); } }
    public bool QuoteNoEditable => _id == null && CanEdit;
    public string Letterhead { get => _letterhead; set { if (Set(ref _letterhead, value == "iro" ? "iro" : "pro")) { OnPropertyChanged(nameof(IsPro)); OnPropertyChanged(nameof(IsIro)); ApplyPaymentDefault(); Touch(); } } }
    public bool IsPro { get => _letterhead == "pro"; set { if (value) Letterhead = "pro"; } }
    public bool IsIro { get => _letterhead == "iro"; set { if (value) Letterhead = "iro"; } }
    public string ProName => LetterheadStore.Settings.Pro.Name.Length > 0 ? LetterheadStore.Settings.Pro.Name : "Pro";
    public string IroName => LetterheadStore.Settings.Iro.Name.Length > 0 ? LetterheadStore.Settings.Iro.Name : "Iro";
    public DateTime QuoteDate { get => _date; set { if (Set(ref _date, value.Date)) Touch(); } }
    public string ValidDays { get => _validDays; set { if (Set(ref _validDays, value ?? "")) Touch(); } }
    public string Customer { get => _customer; set { if (Set(ref _customer, value ?? "")) { FillFromRegister(); Touch(); } } }
    public string Phone { get => _phone; set { if (Set(ref _phone, value ?? "")) Touch(); } }
    public string Address { get => _address; set { if (Set(ref _address, value ?? "")) Touch(); } }
    public string Title { get => _title; set { if (Set(ref _title, value ?? "")) Touch(); } }
    public string Notes { get => _notes; set { if (Set(ref _notes, value ?? "")) Touch(); } }
    public string Discount { get => _discount; set { if (Set(ref _discount, value ?? "")) Touch(); } }
    public bool ShowPayment { get => _showPayment; set { if (Set(ref _showPayment, value)) Touch(); } }
    public ObservableCollection<QuoteLine> Lines { get; } = new();
    public ObservableCollection<ChatBubble> Chat { get; } = new();
    public bool HasChat => Chat.Count > 0;
    public string ChatInput { get => _chatInput; set { Set(ref _chatInput, value ?? ""); CommandManager.InvalidateRequerySuggested(); } }
    public bool ChatBusy { get => _chatBusy; private set { Set(ref _chatBusy, value); CommandManager.InvalidateRequerySuggested(); } }
    public bool IsPreview { get => _isPreview; set { if (Set(ref _isPreview, value)) OnPropertyChanged(nameof(IsAssistant)); } }
    public bool IsAssistant { get => !_isPreview; set => IsPreview = !value; }

    public string SubtotalText => QuoteRenderer.Money(Lines.Sum(l => Math.Round(l.Qty * l.Unit, 2)));
    public string TotalText => "Rs " + QuoteRenderer.Money(Math.Max(0, Lines.Sum(l => Math.Round(l.Qty * l.Unit, 2)) - (Money.Parse(_discount) ?? 0)));
    public string Status { get => _status; set => Set(ref _status, value ?? ""); }
    public bool IsBusy { get => _busy; private set { Set(ref _busy, value); CommandManager.InvalidateRequerySuggested(); } }
    public bool IsDirty => _dirty;
    public string HeaderText => _id == null ? "New quotation" : $"Quotation {_quoteNo}";
    public string OwnerText => _row == null ? "" : $"Made by {_row.CreatedByName} · saved {_row.UpdatedAt.ToLocalTime():dd MMM yyyy HH:mm}";
    /// <summary>Only the person who made it (or the Admin) changes a quotation; others use Copy.</summary>
    public bool CanEdit => _row == null || AppSession.IsAdmin || _row.CreatedBy == AppSession.User?.Id;
    public bool IsReadOnly => !CanEdit;
    public bool LetterheadReady => LetterheadStore.Settings.Get(_letterhead).HasImage;
    public LetterheadDef CurrentLetterhead => LetterheadStore.Settings.Get(_letterhead);

    /// <summary>The preview should be drawn again (debounced).</summary>
    public event Action? PreviewChanged;

    public ICommand NewCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand CopyCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand AddLineCommand { get; }
    public ICommand RemoveLineCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand SendCommand { get; }
    public ICommand ClearChatCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand PickCustomerCommand { get; }

    private void Touch()
    {
        OnPropertyChanged(nameof(SubtotalText)); OnPropertyChanged(nameof(TotalText)); OnPropertyChanged(nameof(HasChat));
        if (_loading) return;
        _dirty = true;
        _previewTimer.Stop(); _previewTimer.Start();
    }

    private void FillFromRegister()
    {
        if (_loading || CustomerStore.Find(_customer) is not { } c) return;
        if (_phone.Trim().Length == 0 && c.Phone.Length > 0) Phone = c.Phone;
        if (_address.Trim().Length == 0 && c.Address.Length > 0) Address = c.Address.Replace("\n", Environment.NewLine);
    }

    private void ApplyPaymentDefault()
    {
        if (_loading || _id != null) return;
        ShowPayment = CurrentLetterhead.PaymentDefault;
    }

    /// <summary>The quotation as it is in the editor (also what the assistant and the preview get).</summary>
    public QuotationRow Snapshot() => new()
    {
        Id = _id ?? "", QuoteNo = _quoteNo.Trim(), Letterhead = _letterhead, QuoteDateText = _date.ToString("yyyy-MM-dd"),
        ValidDays = int.TryParse(_validDays.Trim(), out var v) ? Math.Clamp(v, 0, 365) : 14,
        Customer = _customer.Trim(), CustomerPhone = _phone.Trim(), CustomerAddress = CustomerStore.NormAddress(_address), Title = _title.Trim(),
        Items = Lines.Where(l => l.Description.Trim().Length > 0 || l.Qty > 0 || l.Unit > 0).Select(l => l.ToDto()).ToList(),
        Discount = Money.Parse(_discount) ?? 0, Notes = _notes.Trim(), ShowPayment = _showPayment,
        Chat = Chat.Select(c => c.Msg).ToList(),
        CreatedBy = _row?.CreatedBy, CreatedByName = _row?.CreatedByName ?? AppSession.UserName,
        CreatedAt = _row?.CreatedAt ?? DateTimeOffset.Now, UpdatedAt = _row?.UpdatedAt ?? DateTimeOffset.Now,
    };

    private void Fill(QuotationRow? r)
    {
        _loading = true;
        try
        {
            _row = r; _id = r?.Id;
            QuoteNo = r?.QuoteNo ?? ""; Letterhead = r?.Letterhead ?? LetterheadStore.Settings.Default;
            QuoteDate = r?.QuoteDate ?? DateTime.Today; ValidDays = (r?.ValidDays ?? 14).ToString();
            Customer = r?.Customer ?? ""; Phone = r?.CustomerPhone ?? ""; Address = (r?.CustomerAddress ?? "").Replace("\n", Environment.NewLine);
            Title = r?.Title ?? ""; Notes = r?.Notes ?? ""; Discount = r is { Discount: > 0 } ? QuoteRenderer.Money(r.Discount) : "";
            ShowPayment = r?.ShowPayment ?? CurrentLetterhead.PaymentDefault;
            Lines.Clear();
            foreach (var i in r?.Items ?? new()) Lines.Add(QuoteLine.From(i));
            if (Lines.Count == 0) Lines.Add(new QuoteLine());
            Chat.Clear();
            foreach (var m in r?.Chat ?? new()) Chat.Add(new ChatBubble(m));
        }
        finally { _loading = false; }
        _dirty = false;
        foreach (var n in new[] { nameof(HeaderText), nameof(OwnerText), nameof(CanEdit), nameof(IsReadOnly), nameof(QuoteNoEditable), nameof(HasChat),
                     nameof(SubtotalText), nameof(TotalText), nameof(LetterheadReady), nameof(ProName), nameof(IroName) })
            OnPropertyChanged(n);
        CommandManager.InvalidateRequerySuggested();
        PreviewChanged?.Invoke();
    }

    private bool ConfirmDiscard()
    {
        if (!_dirty || !CanEdit) return true;
        return MessageBox.Show(Application.Current.MainWindow, "The quotation has changes that are not saved. Discard them?", AppInfo.ProductName,
                               MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    public async Task NewAsync()
    {
        if (!ConfirmDiscard()) return;
        Fill(null);
        _selected = null; OnPropertyChanged(nameof(Selected));
        try { if (AppSession.IsOnline) { _loading = true; QuoteNo = await PromoApi.Instance.NextQuoteNoAsync(); } }
        catch (CloudException) { }
        finally { _loading = false; }
        _dirty = false;
        Status = "New quotation: fill it in, or ask the assistant to build it.";
    }

    public async Task OpenAsync(string id)
    {
        if (id == _id) return;
        if (!ConfirmDiscard()) { _selected = List.FirstOrDefault(r => r.Id == _id); OnPropertyChanged(nameof(Selected)); return; }
        IsBusy = true;
        try
        {
            var r = await PromoApi.Instance.QuotationAsync(id);
            if (r == null) { Status = "This quotation was deleted."; await LoadListAsync(); return; }
            Fill(r);
            Status = "";
        }
        catch (CloudException ex) { Status = ex.Message; }
        finally { IsBusy = false; }
    }

    public async Task<bool> SaveAsync()
    {
        if (!CanEdit) return false;
        var q = Snapshot();
        if (q.Customer.Length == 0 && q.Items.Count == 0) { Status = "Add the customer or an item first."; return false; }
        IsBusy = true;
        try
        {
            var saved = await PromoApi.Instance.SaveQuotationAsync(_id, q);
            if (q.Customer.Length > 1) _ = CustomerStore.RegisterQuietlyAsync(q.Customer, q.CustomerPhone);
            Fill(saved);
            await LoadListAsync();
            Status = $"✔  Quotation {saved.QuoteNo} saved.";
            return true;
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; return false; }
        finally { IsBusy = false; }
    }

    private async Task CopyAsync()
    {
        if (!ConfirmDiscard()) return;
        var q = Snapshot();
        Fill(null);
        _loading = true;
        try
        {
            Letterhead = q.Letterhead; Customer = q.Customer; Phone = q.CustomerPhone; Address = q.CustomerAddress.Replace("\n", Environment.NewLine);
            Title = q.Title; Notes = q.Notes; Discount = q.Discount > 0 ? QuoteRenderer.Money(q.Discount) : ""; ShowPayment = q.ShowPayment; ValidDays = q.ValidDays.ToString();
            Lines.Clear(); foreach (var i in q.Items) Lines.Add(QuoteLine.From(i));
            try { QuoteNo = await PromoApi.Instance.NextQuoteNoAsync(); } catch (CloudException) { }
        }
        finally { _loading = false; }
        _dirty = true;
        _selected = null; OnPropertyChanged(nameof(Selected));
        PreviewChanged?.Invoke();
        Status = "Copy made - change it and Save (it gets its own number).";
    }

    private async Task DeleteAsync()
    {
        if (_id == null) return;
        if (MessageBox.Show(Application.Current.MainWindow, $"Delete quotation {_quoteNo}?", AppInfo.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Question)
            != MessageBoxResult.Yes) return;
        try
        {
            await PromoApi.Instance.DeleteQuotationAsync(_id);
            _dirty = false;
            await NewAsync();
            await LoadListAsync();
            Status = "Quotation deleted.";
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; }
    }

    // ------------------------------------------------------------------ AI assistant
    private async Task SendChatAsync()
    {
        var text = _chatInput.Trim();
        if (text.Length == 0) return;
        ChatInput = "";
        Chat.Add(new ChatBubble(new ChatMsg { Role = "user", Content = text }));
        ChatBusy = true;
        try
        {
            var q = Snapshot();
            var quote = new
            {
                letterhead = q.Letterhead, title = q.Title, customer = q.Customer, customer_phone = q.CustomerPhone, customer_address = q.CustomerAddress,
                items = q.Items, discount = q.Discount, notes = q.Notes, valid_days = q.ValidDays,
            };
            var messages = Chat.TakeLast(20).Select(c => new { role = c.Msg.Role, content = c.Msg.Content }).ToList();
            var res = await PromoApi.Instance.QuoteAgentAsync(new { action = "chat", messages, quotation = quote });
            if (res.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String)
            {
                Chat.Add(new ChatBubble(new ChatMsg { Role = "assistant", Content = "⚠ " + err.GetString() }));
                return;
            }
            var reply = res.TryGetProperty("reply", out var rp) ? rp.GetString() ?? "" : "";
            bool changed = false;
            if (res.TryGetProperty("quotation", out var qj) && qj.ValueKind == JsonValueKind.Object) changed = ApplyAgentQuote(qj);
            Chat.Add(new ChatBubble(new ChatMsg { Role = "assistant", Content = (reply.Length > 0 ? reply : "(done)") + (changed ? "\n✔ Quotation updated" : "") }));
            Touch();
            if (changed && _id != null && CanEdit) Status = "The assistant changed the quotation - check it and Save.";
        }
        catch (CloudException ex) { Chat.Add(new ChatBubble(new ChatMsg { Role = "assistant", Content = "⚠ " + ex.Message })); }
        finally { ChatBusy = false; OnPropertyChanged(nameof(HasChat)); }
    }

    /// <summary>Takes the assistant's complete quotation into the editor (only the fields it sent).</summary>
    public bool ApplyAgentQuote(JsonElement q)
    {
        bool changed = false;
        string? S(string name) => q.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        decimal? D(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDecimal(),
            JsonValueKind.String => Money.Parse(v.GetString()),
            _ => null
        } : null;
        void Str(string name, Action<string> set, string current) { if (S(name) is { } s && s.Trim() != current.Trim()) { set(s.Trim()); changed = true; } }
        Str("title", v => Title = v, _title);
        Str("customer", v => Customer = v, _customer);
        Str("customer_phone", v => Phone = v, _phone);
        if (S("customer_address") is { } addr && CustomerStore.NormAddress(addr) != CustomerStore.NormAddress(_address)) { Address = addr.Replace("\n", Environment.NewLine); changed = true; }
        Str("notes", v => Notes = v, _notes);
        if (S("letterhead") is "pro" or "iro" && S("letterhead") != _letterhead) { Letterhead = S("letterhead")!; changed = true; }
        if (D(q, "discount") is { } disc && disc != (Money.Parse(_discount) ?? 0)) { Discount = disc > 0 ? QuoteRenderer.Money(disc) : ""; changed = true; }
        if (q.TryGetProperty("valid_days", out var vd) && vd.ValueKind == JsonValueKind.Number && vd.TryGetInt32(out var days) && days.ToString() != _validDays.Trim())
        { ValidDays = Math.Clamp(days, 0, 365).ToString(); changed = true; }
        if (q.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            var list = items.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).Select(i => new QuoteItemDto
            {
                Description = i.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "",
                Qty = Math.Max(0, D(i, "qty") ?? 0), UnitPrice = Math.Max(0, D(i, "unit_price") ?? 0),
            }).Where(i => i.Description.Trim().Length > 0 || i.Qty > 0).Take(100).ToList();
            var now = Lines.Select(l => l.ToDto()).Where(i => i.Description.Length > 0 || i.Qty > 0).ToList();
            bool same = list.Count == now.Count && list.Zip(now).All(p => p.First.Description.Trim() == p.Second.Description && p.First.Qty == p.Second.Qty
                                                                          && p.First.UnitPrice == p.Second.UnitPrice);
            if (!same)
            {
                Lines.Clear();
                foreach (var i in list) Lines.Add(QuoteLine.From(i));
                if (Lines.Count == 0) Lines.Add(new QuoteLine());
                changed = true;
            }
        }
        return changed;
    }

    // ------------------------------------------------------------------ export
    public string FileBaseName
    {
        get
        {
            var name = $"Quotation {_quoteNo} {_customer}".Trim();
            return string.Concat(name.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        }
    }
}
