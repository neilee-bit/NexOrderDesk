using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>One item of the quotation editor (v0.6: title, specification lines, qty, a unit price or price lines).</summary>
public sealed class QuoteLine : ObservableObject
{
    private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
    private string _description = "", _qty = "", _unit = "", _specs = "", _prices = "";
    public event Action? Changed;
    public string Description { get => _description; set { if (Set(ref _description, value ?? "")) Changed?.Invoke(); } }
    /// <summary>One specification per line (shown as ■ bullets).</summary>
    public string SpecsText { get => _specs; set { if (Set(ref _specs, value ?? "")) Changed?.Invoke(); } }
    /// <summary>Optional price lines, one per line: "KS to 2XS = 1000" (or just "1000").</summary>
    public string PricesText { get => _prices; set { if (Set(ref _prices, value ?? "")) { OnPropertyChanged(nameof(HasPriceLines)); OnPropertyChanged(nameof(AmountText)); Changed?.Invoke(); } } }
    public string QtyText { get => _qty; set { if (Set(ref _qty, value ?? "")) { OnPropertyChanged(nameof(AmountText)); Changed?.Invoke(); } } }
    public string UnitText { get => _unit; set { if (Set(ref _unit, value ?? "")) { OnPropertyChanged(nameof(AmountText)); Changed?.Invoke(); } } }
    public decimal Qty => Money.Parse(_qty) ?? 0;
    public decimal Unit => Money.Parse(_unit) ?? 0;
    public bool HasPriceLines => ParsePrices(_prices).Count > 0;
    public string AmountText => HasPriceLines ? "price lines" : QuoteRenderer.Money(Math.Round(Qty * Unit, 2));

    /// <summary>v0.7.3 the same item again (title, quantity, price, specifications, price lines).</summary>
    public QuoteLine Copy() => new() { Description = _description, QtyText = _qty, UnitText = _unit, SpecsText = _specs, PricesText = _prices };

    public static List<string> SplitLines(string text) =>
        text.Replace("\r", "").Split('\n').Select(l => l.Trim().TrimStart('-', '•', '*', '■', '▪').Trim()).Where(l => l.Length > 0).ToList();

    /// <summary>"label = 1,000" / "label: 1000" / "1000" → price lines.</summary>
    public static List<QuotePriceDto> ParsePrices(string text)
    {
        var list = new List<QuotePriceDto>();
        foreach (var line in SplitLines(text))
        {
            var m = System.Text.RegularExpressions.Regex.Match(line, @"^(?<label>.*?)[\s=:\-–]*(?:rs\.?\s*)?(?<price>\d[\d,]*(?:\.\d+)?)\s*(?:/-)?$",
                                                               System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success || Money.Parse(m.Groups["price"].Value) is not { } price) continue;
            list.Add(new QuotePriceDto { Label = m.Groups["label"].Value.Trim().TrimEnd('=', ':', '-', '–').Trim(), Price = price });
        }
        return list;
    }

    public QuoteItemDto ToDto() => new()
    {
        Description = _description.Trim(), Specs = SplitLines(_specs), Prices = ParsePrices(_prices), Qty = Qty, UnitPrice = HasPriceLines ? 0 : Unit,
    };
    public static QuoteLine From(QuoteItemDto d) => new()
    {
        _description = d.Description, _qty = d.Qty == 0 ? "" : d.Qty.ToString("0.##", Inv),
        _unit = d.UnitPrice == 0 ? "" : QuoteRenderer.Money(d.UnitPrice),
        _specs = string.Join(Environment.NewLine, d.Specs),
        _prices = string.Join(Environment.NewLine, d.Prices.Select(p => (p.Label.Length > 0 ? p.Label + " = " : "") + p.Price.ToString("0.##", Inv))),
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
    /// <summary>1.0 the AI assistant button (the Admin can switch the assistant off for everyone).</summary>
    public bool ShowAssistant => Services.Features.On("assistant");
    private string _search = "", _status = "", _chatInput = "", _quoteNo = "", _letterhead = "pro", _customer = "", _phone = "", _address = "",
                   _title = "", _notes = "", _discount = "", _validDays = "14",
                   _salutation = "Dear Sir,", _intro = "", _closing = "", _signName = "", _signTitle = "", _signPhone = "", _copiedFrom = "";
    private bool _showTotal, _locked;
    /// <summary>Quotations saved in this session can still be changed under the same number; an older one opened later gets a new number.</summary>
    private readonly HashSet<string> _savedHere = new();
    private DateTime _date = DateTime.Today;
    private bool _showPayment = true, _busy, _chatBusy, _dirty, _loading, _isPreview = true;
    private string? _id;
    private QuotationRow? _row;
    private QuotationRow? _selected;
    private readonly DispatcherTimer _searchTimer, _previewTimer;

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
        ClearCommand = new RelayCommand(async _ => await ClearAsync(), _ => !_busy);
        SaveCommand = new RelayCommand(async _ => await SaveAsync(), _ => !_busy && CanEdit && (_dirty || _id == null));
        CopyCommand = new RelayCommand(async _ => await CopyAsync(), _ => !_busy && _id != null);
        DeleteCommand = new RelayCommand(async _ => await DeleteAsync(), _ => !_busy && _id != null && IsMine);
        AddLineCommand = new RelayCommand(_ => Lines.Add(new QuoteLine()), _ => CanEdit);
        RemoveLineCommand = new RelayCommand(p => { if (p is QuoteLine l) Lines.Remove(l); }, _ => CanEdit);
        MoveUpCommand = new RelayCommand(p => { if (p is QuoteLine l && Lines.IndexOf(l) is > 0 and var i) Lines.Move(i, i - 1); }, _ => CanEdit);
        // v0.7.3 move down, and a copy of an item right under it (the same flag / T-shirt in another material)
        MoveDownCommand = new RelayCommand(p => { if (p is QuoteLine l && Lines.IndexOf(l) is var i && i >= 0 && i < Lines.Count - 1) Lines.Move(i, i + 1); }, _ => CanEdit);
        DuplicateLineCommand = new RelayCommand(p =>
        {
            if (p is not QuoteLine l || Lines.IndexOf(l) is not (>= 0 and var i)) return;
            Lines.Insert(i + 1, l.Copy());
        }, _ => CanEdit);
        SendCommand = new RelayCommand(async _ => await SendChatAsync(), _ => !_chatBusy && _chatInput.Trim().Length > 0 && CanEdit);
        ClearChatCommand = new RelayCommand(_ => { Chat.Clear(); Touch(); Status = "New chat - the assistant only sees the quotation as it is now."; }, _ => Chat.Count > 0 && CanEdit);
        OpenCommand = new RelayCommand(async p => { if (p is QuotationRow r) await OpenAsync(r.Id); });
        EditCommand = new RelayCommand(async _ => await EditAsync(), _ => !_busy && _id != null && _locked);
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
        _ = LoadModelsAsync();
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
            OnPropertyChanged(nameof(HasList)); OnPropertyChanged(nameof(HistoryItems));
            _selected = List.FirstOrDefault(r => r.Id == _id); OnPropertyChanged(nameof(Selected));
        }
        catch (CloudException ex) { Status = ex.Message; }
    }

    // ------------------------------------------------------------------ editor
    public string QuoteNo { get => _quoteNo; set { if (Set(ref _quoteNo, value ?? "")) { Touch(); OnPropertyChanged(nameof(HeaderText)); } } }
    public bool QuoteNoEditable => _id == null && CanEdit;
    public string Letterhead { get => _letterhead; set { if (Set(ref _letterhead, value == "iro" ? "iro" : "pro")) { OnPropertyChanged(nameof(IsPro)); OnPropertyChanged(nameof(IsIro)); ApplyPaymentDefault(); Touch(); } } }
    public bool IsPro { get => _letterhead == "pro"; set { if (value) Letterhead = "pro"; } }
    public bool IsIro { get => _letterhead == "iro"; set { if (value) Letterhead = "iro"; } }
    public string ProName => LetterheadStore.Settings.Pro.Name.Length > 0 ? LetterheadStore.Settings.Pro.Name : "Pro";
    public string IroName => LetterheadStore.Settings.Iro.Name.Length > 0 ? LetterheadStore.Settings.Iro.Name : "Iro";
    public DateTime QuoteDate { get => _date; set { if (Set(ref _date, value.Date)) Touch(); } }
    public string ValidDays { get => _validDays; set { if (Set(ref _validDays, value ?? "")) Touch(); } }
    public string Customer
    {
        get => _customer;
        set
        {
            if (!Set(ref _customer, value ?? "")) return;
            FillFromRegister(); Touch(); SuggestCustomers();
            // v0.6.10 a new quotation never brings back an older quotation's chat or details
        }
    }
    public string Phone { get => _phone; set { if (Set(ref _phone, value ?? "")) Touch(); } }
    public string Address { get => _address; set { if (Set(ref _address, value ?? "")) Touch(); } }
    public string Title { get => _title; set { if (Set(ref _title, value ?? "")) Touch(); } }
    public string Notes { get => _notes; set { if (Set(ref _notes, value ?? "")) Touch(); } }
    public string Discount { get => _discount; set { if (Set(ref _discount, value ?? "")) Touch(); } }
    public bool ShowPayment { get => _showPayment; set { if (Set(ref _showPayment, value)) Touch(); } }
    // v0.6 letter layout
    public string Salutation { get => _salutation; set { if (Set(ref _salutation, value ?? "")) Touch(); } }
    public string Intro { get => _intro; set { if (Set(ref _intro, value ?? "")) Touch(); } }
    public string Closing { get => _closing; set { if (Set(ref _closing, value ?? "")) Touch(); } }
    public string SignName { get => _signName; set { if (Set(ref _signName, value ?? "")) { Touch(); SuggestSigners(); } } }
    public string SignTitle { get => _signTitle; set { if (Set(ref _signTitle, value ?? "")) Touch(); } }
    public string SignPhone { get => _signPhone; set { if (Set(ref _signPhone, value ?? "")) Touch(); } }
    public bool ShowTotal { get => _showTotal; set { if (Set(ref _showTotal, value)) Touch(); } }
    /// <summary>Saved: only Download PDF / Save picture (and Edit, which makes a new number for older quotations).</summary>
    public bool IsLocked => _locked;
    public bool IsEditing => !_locked;
    public string EditText => _id != null && _savedHere.Contains(_id) ? "Edit" : "Edit (new number)";
    public string CopiedFromText => _copiedFrom.Length > 0 ? "Made from " + _copiedFrom : "";
    public ObservableCollection<QuoteLine> Lines { get; } = new();
    public ObservableCollection<ChatBubble> Chat { get; } = new();
    public bool HasChat => Chat.Count > 0;
    public string ChatInput { get => _chatInput; set { Set(ref _chatInput, value ?? ""); CommandManager.InvalidateRequerySuggested(); } }
    public bool ChatBusy { get => _chatBusy; private set { Set(ref _chatBusy, value); CommandManager.InvalidateRequerySuggested(); } }
    public bool IsPreview { get => _isPreview; set { if (Set(ref _isPreview, value)) { OnPropertyChanged(nameof(IsAssistant)); OnPropertyChanged(nameof(ShowModelPicker)); } } }
    /// <summary>v0.6.1: the floating assistant chat is open (the preview stays visible behind it).</summary>
    public bool IsAssistant { get => !_isPreview; set => IsPreview = !value; }
    public bool HasModelChoice => AgentModels.Count > 1;

    // v0.6: the model the assistant uses (the Admin chooses which are available)
    public ObservableCollection<string> AgentModels { get; } = new();
    public bool ShowModelPicker => !_isPreview && AgentModels.Count > 1;
    public string? SelectedModel
    {
        get => AgentModels.Contains(UiPrefs.Instance.AgentModel) ? UiPrefs.Instance.AgentModel : AgentModels.FirstOrDefault();
        set { if (value == null || value == UiPrefs.Instance.AgentModel) return; UiPrefs.Instance.AgentModel = value; UiPrefs.Instance.Save(); OnPropertyChanged(); }
    }

    private async Task LoadModelsAsync()
    {
        try
        {
            var a = await PromoApi.Instance.SettingAsync<AgentSettings>("quote_agent");
            AgentModels.Clear();
            if (a != null)
            {
                foreach (var m in a.Models.Where(m => m.Trim().Length > 0).Distinct()) AgentModels.Add(m.Trim());
                if (AgentModels.Count == 0 && a.Model.Trim().Length > 0) AgentModels.Add(a.Model.Trim());
            }
        }
        catch (CloudException) { }
        OnPropertyChanged(nameof(SelectedModel)); OnPropertyChanged(nameof(ShowModelPicker)); OnPropertyChanged(nameof(HasModelChoice));
    }

    public string SubtotalText => QuoteRenderer.Money(Lines.Sum(l => Math.Round(l.Qty * l.Unit, 2)));
    public string TotalText => "Rs " + QuoteRenderer.Money(Math.Max(0, Lines.Sum(l => Math.Round(l.Qty * l.Unit, 2)) - (Money.Parse(_discount) ?? 0)));
    public string Status { get => _status; set => Set(ref _status, value ?? ""); }
    public bool IsBusy { get => _busy; private set { Set(ref _busy, value); CommandManager.InvalidateRequerySuggested(); } }
    public bool IsDirty => _dirty;
    public string HeaderText => _id == null ? (_quoteNo.Length > 0 ? $"New quotation  {_quoteNo}" : "New quotation") : $"Quotation {_quoteNo}";
    public string OwnerText => _row == null ? "" : $"Made by {_row.CreatedByName} · saved {_row.UpdatedAt.ToLocalTime():dd MMM yyyy HH:mm}";
    /// <summary>Only the person who made it (or the Admin) changes a quotation; others use Copy.</summary>
    public bool IsMine => _row == null || AppSession.IsAdmin || _row.CreatedBy == AppSession.User?.Id;
    public bool CanEdit => !_locked && (_row == null || AppSession.IsAdmin || _row.CreatedBy == AppSession.User?.Id);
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
    public ICommand MoveDownCommand { get; }
    public ICommand DuplicateLineCommand { get; }
    public ICommand SendCommand { get; }
    public ICommand ClearChatCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand PickCustomerCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand ClearCommand { get; }

    // ---- v0.7.3 the editor shows less: rarely changed parts are folded, each with a one-line summary
    public string StateText => _id == null ? "Draft" : _locked ? "Saved" : "Editing";
    public bool IsSavedState => _id != null && _locked;
    public string QuoteNoText => _quoteNo.Length > 0 ? _quoteNo : "New";
    public string SettingsSummary => string.Join("  ·  ", new[] { IsPro ? ProName : IroName, _date.ToString("dd MMM yyyy"),
        int.TryParse(_validDays, out var d) && d > 0 ? $"valid {d} days" : "", _showPayment ? "account details" : "" }.Where(x => x.Length > 0));
    public string MessageSummary
    {
        get
        {
            int terms = QuoteLine.SplitLines(_notes).Count;
            return string.Join("  ·  ", new[] { _salutation.Trim(), _intro.Trim().Length > 0 ? "opening line" : "", terms > 0 ? $"{terms} terms" : "", _closing.Trim().Length > 0 ? "closing" : "" }
                .Where(x => x.Length > 0));
        }
    }
    public string SignSummary => _signName.Trim().Length == 0 ? "Not signed yet" : string.Join("  ·  ", new[] { _signName.Trim(), _signTitle.Trim(), _signPhone.Trim() }.Where(x => x.Length > 0));

    // ---- v0.7.4 thin rows: the customer and items say what is inside when folded; the number chip's tip says who made it
    public string CustomerSummary => _customer.Trim().Length == 0 ? "No customer yet"
        : string.Join("  ·  ", new[] { _customer.Trim(), _phone.Trim() }.Where(x => x.Length > 0));
    public string ItemsSummary
    {
        get
        {
            int n = Lines.Count(l => l.Description.Trim().Length > 0 || l.Qty > 0 || l.Unit > 0);
            return n == 0 ? "No items yet" : $"{n} item{(n == 1 ? "" : "s")}  ·  {TotalText}";
        }
    }
    public string InfoText
    {
        get
        {
            var parts = new[] { OwnerText, CopiedFromText }.Where(x => x.Length > 0).ToList();
            return parts.Count == 0 ? "A new quotation - it gets its number when it is saved" : string.Join("\n", parts);
        }
    }

    // ---- v0.7.4 Quotation History (bottom bar): the latest few, "View all" shows every quotation with a search
    private bool _historyOpen, _historyAll;
    public bool IsHistoryOpen { get => _historyOpen; set { if (Set(ref _historyOpen, value) && !value) HistoryAll = false; } }
    public bool HistoryAll { get => _historyAll; set { if (Set(ref _historyAll, value)) { OnPropertyChanged(nameof(HistoryItems)); OnPropertyChanged(nameof(HistoryRecent)); } } }
    public bool HistoryRecent => !_historyAll;
    /// <summary>The five latest, or all of them (with the search) after View all.</summary>
    public IEnumerable<QuotationRow> HistoryItems => _historyAll ? List : List.Take(5);
    public ICommand ToggleHistoryCommand => _toggleHistoryCmd ??= new RelayCommand(_ => IsHistoryOpen = !IsHistoryOpen);
    public ICommand HistoryAllCommand => _historyAllCmd ??= new RelayCommand(_ => HistoryAll = !HistoryAll);
    public ICommand OpenHistoryCommand => _openHistoryCmd ??= new RelayCommand(async p =>
    {
        if (p is not QuotationRow r) return;
        IsHistoryOpen = false;
        await OpenAsync(r.Id);
    });
    private ICommand? _toggleHistoryCmd, _historyAllCmd, _openHistoryCmd;

    private void Touch()
    {
        OnPropertyChanged(nameof(CustomerSummary)); OnPropertyChanged(nameof(ItemsSummary));
        OnPropertyChanged(nameof(SubtotalText)); OnPropertyChanged(nameof(TotalText)); OnPropertyChanged(nameof(HasChat));
        OnPropertyChanged(nameof(SettingsSummary)); OnPropertyChanged(nameof(MessageSummary)); OnPropertyChanged(nameof(SignSummary)); OnPropertyChanged(nameof(QuoteNoText));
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
        Items = Lines.Where(l => l.Description.Trim().Length > 0 || l.SpecsText.Trim().Length > 0 || l.Qty > 0 || l.Unit > 0 || l.HasPriceLines).Select(l => l.ToDto()).ToList(),
        Discount = Money.Parse(_discount) ?? 0, Notes = _notes.Trim(), ShowPayment = _showPayment,
        Chat = Chat.Select(c => c.Msg).ToList(),
        Salutation = _salutation.Trim(), Intro = _intro.Trim(), Closing = _closing.Trim(), SignName = _signName.Trim(), SignTitle = _signTitle.Trim(),
        SignPhone = _signPhone.Trim(), ShowTotal = _showTotal, CopiedFrom = _copiedFrom,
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
            var sig = MySignature();
            Salutation = r?.Salutation ?? "Dear Sir,"; Intro = r != null ? r.Intro : QuotationRow.DefaultIntro;
            Closing = r != null ? r.Closing : QuotationRow.DefaultClosing;
            if (r == null) Notes = QuotationRow.DefaultTerms;
            SignName = r != null ? r.SignName : sig.Name; SignTitle = r != null ? r.SignTitle : sig.Title; SignPhone = r != null ? r.SignPhone : sig.Phone;
            ShowTotal = r?.ShowTotal ?? false; _copiedFrom = r?.CopiedFrom ?? "";
            _locked = r != null;
            Lines.Clear();
            foreach (var i in r?.Items ?? new()) Lines.Add(QuoteLine.From(i));
            if (Lines.Count == 0) Lines.Add(new QuoteLine());
            Chat.Clear();
            foreach (var m in r?.Chat ?? new()) Chat.Add(new ChatBubble(m));
        }
        finally { _loading = false; }
        _dirty = false;
        RaiseLock();
        foreach (var n in new[] { nameof(StateText), nameof(IsSavedState), nameof(QuoteNoText), nameof(SettingsSummary), nameof(MessageSummary), nameof(SignSummary),
                                  nameof(CustomerSummary), nameof(ItemsSummary), nameof(InfoText) })
            OnPropertyChanged(n);
        foreach (var n in new[] { nameof(HeaderText), nameof(OwnerText), nameof(CanEdit), nameof(IsReadOnly), nameof(QuoteNoEditable), nameof(HasChat),
                     nameof(SubtotalText), nameof(TotalText), nameof(LetterheadReady), nameof(ProName), nameof(IroName) })
            OnPropertyChanged(n);
        CommandManager.InvalidateRequerySuggested();
        PreviewChanged?.Invoke();
    }

    private void RaiseLock()
    {
        foreach (var n in new[] { nameof(IsLocked), nameof(IsEditing), nameof(EditText), nameof(CanEdit), nameof(IsReadOnly), nameof(QuoteNoEditable), nameof(CopiedFromText),
                                  nameof(StateText), nameof(IsSavedState), nameof(InfoText) })
            OnPropertyChanged(n);
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>The signature this user last used (or their name).</summary>
    private static UiPrefs.Signature MySignature()
    {
        var key = AppSession.User?.Id ?? "";
        return UiPrefs.Instance.Signatures.TryGetValue(key, out var s) ? s : new UiPrefs.Signature { Name = AppSession.UserName };
    }

    /// <summary>Saved (and v0.7: also when a PDF or picture is made): the signature is remembered for this person, and the
    /// signer is added to the names suggested while typing "Signed by".</summary>
    public void RememberSignature()
    {
        var key = AppSession.User?.Id ?? "";
        if (_signName.Trim().Length == 0) return;
        var sig = new UiPrefs.Signature { Name = _signName.Trim(), Title = _signTitle.Trim(), Phone = _signPhone.Trim() };
        if (key.Length > 0) UiPrefs.Instance.Signatures[key] = sig;
        var list = UiPrefs.Instance.Signers;
        list.RemoveAll(x => string.Equals(x.Name.Trim(), sig.Name, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, sig);
        if (list.Count > 40) list.RemoveRange(40, list.Count - 40);
        UiPrefs.Instance.Save();
    }

    // ---------------------------------------------------------------- v0.7 suggestions while typing
    public sealed record Suggestion(string Name, string Detail, string Phone, string Extra)
    {
        public bool HasDetail => Detail.Length > 0;
    }
    public ObservableCollection<Suggestion> SignerSuggestions { get; } = new();
    public ObservableCollection<Suggestion> CustomerSuggestions { get; } = new();
    public bool HasSignerSuggestions => SignerSuggestions.Count > 0;
    public bool HasCustomerSuggestions => CustomerSuggestions.Count > 0;
    private ICommand? _pickSignerCmd, _pickCustomerSugCmd;

    /// <summary>Half a name typed: signers from this PC and from the saved quotations.</summary>
    private void SuggestSigners()
    {
        SignerSuggestions.Clear();
        var t = _signName.Trim();
        if (!_loading && t.Length >= 2)
        {
            var all = UiPrefs.Instance.Signers.Select(x => new Suggestion(x.Name, x.Title, x.Phone, ""))
                .Concat(List.Where(q => q.SignName.Trim().Length > 0).Select(q => new Suggestion(q.SignName.Trim(), q.SignTitle.Trim(), q.SignPhone.Trim(), "")));
            foreach (var x in all.Where(x => x.Name.Contains(t, StringComparison.OrdinalIgnoreCase) && !x.Name.Equals(t, StringComparison.OrdinalIgnoreCase))
                                 .DistinctBy(x => x.Name.ToLowerInvariant()).Take(6))
                SignerSuggestions.Add(x);
        }
        OnPropertyChanged(nameof(HasSignerSuggestions));
    }

    /// <summary>Half a customer name typed: the registered customers and the customers of earlier quotations.</summary>
    private void SuggestCustomers()
    {
        CustomerSuggestions.Clear();
        var t = _customer.Trim();
        if (!_loading && t.Length >= 2)
        {
            var all = CustomerStore.All.Select(c => new Suggestion(c.Name, c.Phone, c.Phone, c.Address))
                .Concat(List.Where(q => q.Customer.Trim().Length > 0).Select(q => new Suggestion(q.Customer.Trim(), q.CustomerPhone.Trim(), q.CustomerPhone.Trim(), q.CustomerAddress)));
            foreach (var x in all.Where(x => x.Name.Contains(t, StringComparison.OrdinalIgnoreCase) && !x.Name.Equals(t, StringComparison.OrdinalIgnoreCase))
                                 .OrderBy(x => x.Name.StartsWith(t, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                                 .DistinctBy(x => x.Name.ToLowerInvariant()).Take(6))
                CustomerSuggestions.Add(x);
        }
        OnPropertyChanged(nameof(HasCustomerSuggestions));
    }

    /// <summary>A suggested signer: name, position and phone are filled in.</summary>
    public ICommand PickSignerCommand => _pickSignerCmd ??= new RelayCommand(p =>
    {
        if (p is not Suggestion x) return;
        _signName = x.Name; OnPropertyChanged(nameof(SignName));
        if (x.Detail.Length > 0 || _signTitle.Length == 0) SignTitle = x.Detail;
        if (x.Phone.Length > 0 || _signPhone.Length == 0) SignPhone = x.Phone;
        Touch();
        SignerSuggestions.Clear(); OnPropertyChanged(nameof(HasSignerSuggestions));
    });

    /// <summary>A suggested customer: phone and address are filled in.</summary>
    public ICommand PickCustomerSuggestionCommand => _pickCustomerSugCmd ??= new RelayCommand(p =>
    {
        if (p is not Suggestion x) return;
        _customer = x.Name; OnPropertyChanged(nameof(Customer));
        if (x.Phone.Length > 0) Phone = x.Phone;
        if (x.Extra.Trim().Length > 0) Address = x.Extra.Replace("\r", "").Replace("\n", Environment.NewLine);
        Touch();
        CustomerSuggestions.Clear(); OnPropertyChanged(nameof(HasCustomerSuggestions));
    });

    public void CloseSuggestions()
    {
        SignerSuggestions.Clear(); CustomerSuggestions.Clear();
        OnPropertyChanged(nameof(HasSignerSuggestions)); OnPropertyChanged(nameof(HasCustomerSuggestions));
    }

    /// <summary>
    /// Edit a saved quotation: the one just saved here keeps its number; an older one (opened again later) becomes a new
    /// quotation with a new number ("made from Q-…"), so the one the customer already has never changes.
    /// </summary>
    private async Task EditAsync()
    {
        if (_id == null) return;
        bool mine = _row == null || AppSession.IsAdmin || _row.CreatedBy == AppSession.User?.Id;
        if (_savedHere.Contains(_id) && mine)
        {
            _locked = false; RaiseLock();
            Status = "Editing - Save when you are done.";
            return;
        }
        await CopyAsync(asEdit: true);
    }

    private bool ConfirmDiscard()
    {
        if (!_dirty || !CanEdit) return true;
        return MessageBox.Show(Application.Current.MainWindow, "The quotation has changes that are not saved. Discard them?", AppInfo.ProductName,
                               MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    /// <summary>v0.6.1 Clear: every field emptied. A new (not saved) quotation keeps its number; a saved one starts a new quotation.</summary>
    public async Task ClearAsync()
    {
        if (_id != null) { await NewAsync(); return; }
        if (!ConfirmDiscard()) return;
        var no = _quoteNo;
        Fill(null);
        _loading = true; QuoteNo = no; _loading = false;
        _dirty = false;
        Status = "Cleared - fill it in, or ask the assistant to build it.";
    }

    private int _openSeq;

    /// <summary>v0.6.1: the Quotations section always starts with a new, empty quotation (unsaved changes are asked about).</summary>
    private DateTime _enteredAt = DateTime.MinValue;
    private bool _fresh;

    public async Task EnterAsync()
    {
        var seq = _openSeq;
        // v0.6.4: the list, letterheads and AI models are loaded again only when the last load is older than a minute
        if (DateTime.UtcNow - _enteredAt > TimeSpan.FromSeconds(60)) { _enteredAt = DateTime.UtcNow; await LoadAsync(); }
        if (seq != _openSeq) return;                         // a quotation was opened meanwhile (search)
        // already a fresh one (v0.6.4: also without a number, e.g. offline - it is not built again on every visit)
        if (_id == null && !_dirty && (_quoteNo.Length > 0 || _fresh)) return;
        await NewAsync();
    }

    public async Task NewAsync()
    {
        if (!ConfirmDiscard()) return;
        Fill(null);
        _selected = null; OnPropertyChanged(nameof(Selected));
        try { if (AppSession.IsOnline) { _loading = true; QuoteNo = await PromoApi.Instance.NextQuoteNoAsync(); } }
        catch (CloudException) { }
        finally { _loading = false; }
        _dirty = false; _fresh = true;
        Status = "New quotation: fill it in, or ask the assistant to build it.";
    }

    public async Task OpenAsync(string id)
    {
        _openSeq++;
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
            _savedHere.Add(saved.Id);
            RememberSignature();
            Fill(saved);
            await LoadListAsync();
            Status = $"✔  Quotation {saved.QuoteNo} saved - download the PDF or save the picture.";
            return true;
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; return false; }
        finally { IsBusy = false; }
    }

    private Task CopyAsync() => CopyAsync(false);

    private async Task CopyAsync(bool asEdit)
    {
        if (!ConfirmDiscard()) return;
        var q = Snapshot();
        var chat = Chat.Select(c => c.Msg).ToList();
        Fill(null);
        _loading = true;
        try
        {
            Letterhead = q.Letterhead; Customer = q.Customer; Phone = q.CustomerPhone; Address = q.CustomerAddress.Replace("\n", Environment.NewLine);
            Title = q.Title; Notes = q.Notes; Discount = q.Discount > 0 ? QuoteRenderer.Money(q.Discount) : ""; ShowPayment = q.ShowPayment; ValidDays = q.ValidDays.ToString();
            Salutation = q.Salutation; Intro = q.Intro; Closing = q.Closing; ShowTotal = q.ShowTotal;
            if (asEdit) { SignName = q.SignName; SignTitle = q.SignTitle; SignPhone = q.SignPhone; foreach (var m in chat) Chat.Add(new ChatBubble(m)); }
            _copiedFrom = q.QuoteNo;
            Lines.Clear(); foreach (var i in q.Items) Lines.Add(QuoteLine.From(i));
            try { QuoteNo = await PromoApi.Instance.NextQuoteNoAsync(); } catch (CloudException) { }
        }
        finally { _loading = false; }
        _dirty = true;
        _selected = null; OnPropertyChanged(nameof(Selected));
        PreviewChanged?.Invoke();
        RaiseLock();
        Status = asEdit ? $"Editing as a new quotation {_quoteNo} (made from {q.QuoteNo}) - the old one stays as it was. Save when done."
                        : "Copy made - change it and Save (it gets its own number).";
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
                items = q.Items, discount = q.Discount, notes = q.Notes, valid_days = q.ValidDays, salutation = q.Salutation, intro = q.Intro,
                show_total = q.ShowTotal,
            };
            var messages = Chat.TakeLast(20).Select(c => new { role = c.Msg.Role, content = c.Msg.Content }).ToList();
            var customer = await CustomerContextAsync(q.Customer);
            var model = SelectedModel ?? "";
            var res = await PromoApi.Instance.QuoteAgentAsync(new { action = "chat", messages, quotation = quote, customer, model = model.Length > 0 ? model : null });
            if (res.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String)
            {
                Chat.Add(new ChatBubble(new ChatMsg { Role = "assistant", Content = "⚠ " + err.GetString() }));
                return;
            }
            var reply = res.TryGetProperty("reply", out var rp) ? rp.GetString() ?? "" : "";
            if (res.TryGetProperty("remembered", out var rem) && rem.ValueKind == JsonValueKind.Array && rem.GetArrayLength() > 0)
                reply += "\nRemembered: " + string.Join("; ", rem.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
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
        Str("salutation", v => Salutation = v, _salutation);
        Str("intro", v => Intro = v, _intro);
        if (q.TryGetProperty("show_total", out var st) && st.ValueKind is JsonValueKind.True or JsonValueKind.False && st.GetBoolean() != _showTotal) { ShowTotal = st.GetBoolean(); changed = true; }
        if (S("letterhead") is "pro" or "iro" && S("letterhead") != _letterhead) { Letterhead = S("letterhead")!; changed = true; }
        if (D(q, "discount") is { } disc && disc != (Money.Parse(_discount) ?? 0)) { Discount = disc > 0 ? QuoteRenderer.Money(disc) : ""; changed = true; }
        if (q.TryGetProperty("valid_days", out var vd) && vd.ValueKind == JsonValueKind.Number && vd.TryGetInt32(out var days) && days.ToString() != _validDays.Trim())
        { ValidDays = Math.Clamp(days, 0, 365).ToString(); changed = true; }
        if (q.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            List<string> Strs(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
                ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x.Length > 0).Take(30).ToList() : new();
            List<QuotePriceDto> Prices(JsonElement e) => e.TryGetProperty("prices", out var v) && v.ValueKind == JsonValueKind.Array
                ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Select(x => new QuotePriceDto
                  {
                      Label = x.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString()!.Trim() : "",
                      Price = Math.Max(0, D(x, "price") ?? 0),
                  }).Where(x => x.Price > 0).Take(12).ToList() : new();
            var list = items.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).Select(i => new QuoteItemDto
            {
                Description = i.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "",
                Specs = Strs(i, "specs"), Prices = Prices(i),
                Qty = Math.Max(0, D(i, "qty") ?? 0), UnitPrice = Math.Max(0, D(i, "unit_price") ?? 0),
            }).Where(i => i.Description.Trim().Length > 0 || i.Qty > 0).Take(100).ToList();
            // numbers as text: 1950 and 1950.00 are the same price
            static string N(decimal v) => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            static string Key(QuoteItemDto x) => JsonSerializer.Serialize(new { d = x.Description.Trim(), x.Specs, p = x.Prices.Select(p => p.Label + "=" + N(p.Price)),
                                                                                 q = N(x.Qty), u = x.HasPriceLines ? "0" : N(x.UnitPrice) });
            var now = Lines.Select(l => l.ToDto()).Where(i => i.Description.Length > 0 || i.Qty > 0).ToList();
            bool same = list.Count == now.Count && list.Zip(now).All(p => Key(p.First) == Key(p.Second));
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

    // ------------------------------------------------------------------ v0.6: the assistant knows the customer

    /// <summary>
    /// The registered customer's phone and address only. v0.6.10: earlier quotations and orders are no longer sent, so the
    /// assistant never brings old items or prices into a new quotation.
    /// </summary>
    private Task<object?> CustomerContextAsync(string name)
    {
        name = name.Trim();
        if (name.Length < 2) return Task.FromResult<object?>(null);
        var reg = CustomerStore.Find(name);
        return Task.FromResult<object?>(reg == null ? null : new { name = reg.Name, phone = reg.Phone, address = reg.Address, registered = true });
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
