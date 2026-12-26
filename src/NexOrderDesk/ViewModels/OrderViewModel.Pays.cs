using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>One size group on PAYS: its quantity (from the size table), the unit price Marketing enters and the amount.</summary>
public class PriceLine : ObservableObject
{
    private int _qty;
    private string _unitText = "", _label;
    private List<SizeQty> _sizes = new();
    public PriceLine(string key, string label) { Key = key; _label = label; }
    public string Key { get; }
    /// <summary>v0.7 "adultShort:xs" → "adultShort" (a size group split by price).</summary>
    public string BaseKey => Key.Split(':')[0];
    /// <summary>v0.7 a kids line: the small split button (K2XL-K3XL priced apart) shows on it.</summary>
    public bool IsKids => BaseKey is "kids" or "kidsLong";
    public string Label { get => _label; set => Set(ref _label, value ?? ""); }
    /// <summary>"manual": an order without a size table - the quantity is typed on PAYS.</summary>
    public bool IsManual => Key == "manual" || IsItem;
    /// <summary>v0.6.5 an item added on PAYS (no sizes on the sheet, or something extra): own name and quantity.</summary>
    public bool IsItem => Key.StartsWith("item", StringComparison.Ordinal);
    public int Qty
    {
        get => _qty;
        set { if (Set(ref _qty, Math.Max(0, value))) { OnPropertyChanged(nameof(QtyText)); Changed(); } }
    }
    public string QtyText
    {
        get => _qty.ToString();
        set { if (IsManual) Qty = int.TryParse(new string((value ?? "").Where(char.IsDigit).ToArray()), out var n) ? n : 0; }
    }
    /// <summary>What the unit price box shows / edits ("1350", "1,350.00").</summary>
    public string UnitText
    {
        get => _unitText;
        set { if (Set(ref _unitText, value ?? "")) Changed(); }
    }
    public decimal Unit => Money.Parse(_unitText) ?? 0;
    public decimal Amount => Math.Round(_qty * Unit, 2);
    public string AmountText => Money.Text(Amount);
    public string UnitDisplay => Unit > 0 ? Money.Text(Unit) : "-";
    /// <summary>The sizes with a quantity (PAYS "Order items").</summary>
    public List<SizeQty> Sizes { get => _sizes; set => Set(ref _sizes, value); }
    // ---- 1.0 Manual mode: a size range ("XS to XL") or one size ("2XL") with its own unit price; the quantity is counted
    //      from the size table (the server counts the same)
    /// <summary>A range or single-size line (Manual mode).</summary>
    public bool IsRange => Key.StartsWith("range", StringComparison.Ordinal);
    private string _from = "", _to = "", _sleeve = "";
    private bool _single;
    // a size picker that loses its selection (its list changed) sends an empty value: keep the size
    public string From { get => _from; set { if (string.IsNullOrWhiteSpace(value)) return; if (Set(ref _from, value)) { if (_single) { _to = _from; OnPropertyChanged(nameof(To)); } RangeEdited(); } } }
    public string To { get => _to; set { if (string.IsNullOrWhiteSpace(value)) return; if (Set(ref _to, value)) RangeEdited(); } }
    /// <summary>"" every sleeve, "s" short sleeve (and the sizes without a sleeve), "l" long sleeve.</summary>
    public string Sleeve { get => _sleeve; set { if (Set(ref _sleeve, value ?? "")) { OnPropertyChanged(nameof(SleeveText)); RangeEdited(); } } }
    public string SleeveText => _sleeve switch { "s" => "S/S", "l" => "L/S", _ => "All" };
    /// <summary>One size only (the "Single" button): no "to" box.</summary>
    public bool IsSingle { get => _single; set { if (Set(ref _single, value)) { OnPropertyChanged(nameof(IsSpan)); if (value) To = From; } } }
    public bool IsSpan => IsRange && !_single;
    public string RangeText => !IsRange ? Label : _single || _from == _to ? _from : $"{_from} to {_to}";
    /// <summary>Range lines are saved as "range3:XS:XL" or "range3:XS:XL:s".</summary>
    public string SaveKey => !IsRange ? Key : $"{Key}:{_from}:{(_single ? _from : _to)}{(_sleeve.Length > 0 ? ":" + _sleeve : "")}";
    public event Action<PriceLine>? RangeChanged;
    private void RangeEdited()
    {
        OnPropertyChanged(nameof(RangeText)); OnPropertyChanged(nameof(SaveKey));
        Label = RangeText + (_sleeve.Length > 0 ? " " + SleeveText : "");
        RangeChanged?.Invoke(this);
    }
    /// <summary>Sets a range without counting it again for each part.</summary>
    internal void SetRange(string from, string to, string sleeve, bool single)
    {
        _from = from; _to = single ? from : to; _sleeve = sleeve; _single = single;
        foreach (var n in new[] { nameof(From), nameof(To), nameof(Sleeve), nameof(SleeveText), nameof(IsSingle), nameof(IsSpan) }) OnPropertyChanged(n);
        _rangeInput = null;
        OnPropertyChanged(nameof(RangeInput)); OnPropertyChanged(nameof(RangeInputOk));
        RangeEdited();
    }

    // 1.0.1 one box: type "xs-xl", "K3XS to KXL", "2xl" - the sizes are found as you type (no lists to search)
    private string? _rangeInput;
    /// <summary>What the size box shows: what is being typed, else "XS-XL" / "2XL".</summary>
    public string RangeInput
    {
        get => _rangeInput ?? (_single || _from == _to ? _from : _from + "-" + _to);
        set
        {
            _rangeInput = value ?? "";
            OnPropertyChanged(nameof(RangeInputOk));
            if (OrderViewModel.ParseRange(_rangeInput) is { } r)
            {
                bool single = r.From == r.To;
                if (r.From != _from || r.To != _to || single != _single)
                {
                    _from = r.From; _to = r.To; _single = single;
                    foreach (var n in new[] { nameof(From), nameof(To), nameof(IsSingle), nameof(IsSpan) }) OnPropertyChanged(n);
                    RangeEdited();
                }
            }
            OnPropertyChanged(nameof(RangeInputOk));
        }
    }
    /// <summary>False while the box holds something that is not a size or a range yet (shown in red).</summary>
    public bool RangeInputOk => _rangeInput == null || OrderViewModel.ParseRange(_rangeInput) != null;
    /// <summary>Leaving the box: it shows the size or range found.</summary>
    public void CommitRangeInput() { _rangeInput = null; OnPropertyChanged(nameof(RangeInput)); OnPropertyChanged(nameof(RangeInputOk)); }

    public event Action? AmountChanged;
    private void Changed() { OnPropertyChanged(nameof(Amount)); OnPropertyChanged(nameof(AmountText)); OnPropertyChanged(nameof(UnitDisplay)); AmountChanged?.Invoke(); }
}

public sealed record SizeQty(string Size, int Qty);

/// <summary>1.0 a size in the Manual-mode size pickers: its label and how many the order has (kept, only the count changes).</summary>
public sealed class SizeChoice : ObservableObject
{
    private int _qty;
    public SizeChoice(string label, int qty) { Label = label; _qty = qty; }
    public string Label { get; }
    public int Qty { get => _qty; set { if (Set(ref _qty, value)) { OnPropertyChanged(nameof(HasQty)); OnPropertyChanged(nameof(QtyText)); } } }
    public bool HasQty => _qty > 0;
    public string QtyText => _qty > 0 ? _qty.ToString() : "";
    public override string ToString() => Label;
}

public partial class OrderViewModel
{
    private readonly Dictionary<string, PriceLine> _priceLines = new();
    private bool _paysWired;
    private string _discountText = "", _extraText = "";
    private decimal _paid, _pendingPaid;
    private string _payStatus = "unpaid";
    private DateTimeOffset? _orderCreatedAt;
    private ICommand? _paymentsCmd, _saveDraftCmd, _addItemCmd, _removeItemCmd, _savePricesCmd;

    // ---- v0.6.5 added items and saving prices (Finance, the Order Clerk)
    /// <summary>Adds a priced item with its own name and quantity (when the sheet has no sizes, or for something extra).</summary>
    public ICommand AddItemCommand => _addItemCmd ??= new RelayCommand(_ =>
    {
        EnsurePays();
        int n = Enumerable.Range(1, 30).FirstOrDefault(i => !_priceLines.ContainsKey("item" + i));
        if (n == 0) return;
        var l = Line("item" + n, HasPriceLines ? "Extra item" : (OrderName.Trim().Length > 0 ? OrderName.Trim() : Type.Name));
        l.Qty = TotalQuantity > 0 && !_visibleLines.Any() ? TotalQuantity : 1;
        RefreshPriceLines();
    }, _ => FinanceEditable);
    public ICommand RemoveItemCommand => _removeItemCmd ??= new RelayCommand(p =>
    {
        if (p is not PriceLine { IsItem: true } l) return;
        l.AmountChanged -= RaiseTotals;
        _priceLines.Remove(l.Key);
        RefreshPriceLines();
    }, _ => FinanceEditable);
    /// <summary>Finance / the Order Clerk: save the unit prices of an order that is already online.</summary>
    public ICommand SavePricesCommand => _savePricesCmd ??= new RelayCommand(_ => { if (Cloud != null) _ = Cloud.SavePricesAsync(this); },
        _ => ShowSavePrices && !IsCloudBusy);
    public bool ShowSavePrices => FinanceEditable && CloudId != null && !IsMarketingSheet;
    public bool NoSizesToPrice => FinanceEditable && _visibleLines.Count == 0;

    /// <summary>The size groups with a quantity (and their prices) - only these show on PAYS.</summary>
    public ObservableCollection<PriceLine> PriceLines { get { EnsurePays(); return _visibleLines; } }
    private readonly ObservableCollection<PriceLine> _visibleLines = new();
    public bool HasPriceLines => PriceLines.Count > 0;

    private void EnsurePays()
    {
        if (_paysWired) return;
        _paysWired = true;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TotalQuantity) or nameof(FlagTotal) or nameof(SizeRowCount)) RefreshPriceLines();
            else if (e.PropertyName is nameof(DeliveryDate)) OnPropertyChanged(nameof(DeliveryShort));
        };
        foreach (var c in new[] { AdultShortColumn, AdultLongColumn, BottomAdultColumn })
            c.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SizeColumn.Header)) RefreshPriceLines(); };
        FlagSizes.CollectionChanged += (_, _) => RefreshPriceLines();
        Attachments.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasAttachments));
        foreach (var f in FlagSizes) f.PropertyChanged += (_, _) => RefreshPriceLines();
        RefreshPriceLines();
    }

    private PriceLine Line(string key, string label)
    {
        if (!_priceLines.TryGetValue(key, out var l))
        {
            l = new PriceLine(key, label);
            l.AmountChanged += RaiseTotals;
            l.RangeChanged += _ => RefreshPriceLines();
            _priceLines[key] = l;
        }
        else l.Label = label;
        return l;
    }

    /// <summary>v0.7 sizes priced apart: 4XS-2XS ("Extra Small") from XS-5XL, and - when switched on - K2XL-K3XL from K3XS-KXL.</summary>
    public static readonly string[] ExtraSmallSizes = { "4XS", "3XS", "2XS" };
    public static readonly string[] KidsBigSizes = { "K2XL", "K3XL" };
    private bool _splitKids;
    /// <summary>v0.7 the small check button on a kids line: K2XL-K3XL get their own unit price (default: one price K3XS-K3XL).</summary>
    public bool SplitKidsPrice
    {
        get => _splitKids;
        set
        {
            if (!Set(ref _splitKids, value)) return;
            RefreshPriceLines();
        }
    }
    private ICommand? _splitKidsCmd;
    public ICommand ToggleKidsSplitCommand => _splitKidsCmd ??= new RelayCommand(_ => SplitKidsPrice = !SplitKidsPrice, _ => FinanceEditable);


    // ================================================================ 1.0 PAYS Manual mode: size ranges and single sizes
    /// <summary>Every size in order, smallest to biggest: pre-schools, kids, adults (a range counts the sizes between its two ends).</summary>
    /// <summary>
    /// 1.0.1 reads a typed size or range: "xs-xl", "XS to XL", "k3xs–kxl", "2xl", "xxl" (= 2XL), "3B" (a size of the order's own).
    /// Null while it is not complete ("xs-", "x to").
    /// </summary>
    public static (string From, string To)? ParseRange(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return null;
        var parts = System.Text.RegularExpressions.Regex.Split(t, @"\s*(?:-|–|—|\bto\b|,|\s)\s*", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                                                        .Where(p => p.Length > 0).ToList();
        if (parts.Count is 0 or > 2) return null;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"(-|–|—|\bto)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return null;    // "xs-" still typing
        var a = NormalizeSize(parts[0]); var b = parts.Count == 2 ? NormalizeSize(parts[1]) : a;
        if (a == null || b == null) return null;
        return (a, b);
    }

    /// <summary>"xs" → "XS", "xxl" → "2XL", "xxxl" → "3XL", "k-xs" → "KXS"; a size not in the list ("3B", "30") is kept as typed.</summary>
    public static string? NormalizeSize(string s)
    {
        var x = s.Trim().ToUpperInvariant().Replace(" ", "").Replace(".", "");
        if (x.Length == 0) return null;
        x = System.Text.RegularExpressions.Regex.Replace(x, "^([PK]?)-", "$1");
        x = System.Text.RegularExpressions.Regex.Replace(x, "^([PK]?)XXXXL$", "${1}4XL");
        x = System.Text.RegularExpressions.Regex.Replace(x, "^([PK]?)XXXL$", "${1}3XL");
        x = System.Text.RegularExpressions.Regex.Replace(x, "^([PK]?)XXL$", "${1}2XL");
        x = System.Text.RegularExpressions.Regex.Replace(x, "^([PK]?)XXXXS$", "${1}4XS");
        x = System.Text.RegularExpressions.Regex.Replace(x, "^([PK]?)XXXS$", "${1}3XS");
        x = System.Text.RegularExpressions.Regex.Replace(x, "^([PK]?)XXS$", "${1}2XS");
        if (SizeOrder.Contains(x)) return x;
        return System.Text.RegularExpressions.Regex.IsMatch(x, "^[A-Z0-9/]{1,8}$") && x.Any(char.IsDigit) ? s.Trim() : null;
    }

    public static readonly string[] SizeOrder =
    {
        "P4XS", "P3XS", "P2XS", "PXS", "PS", "PM", "PL", "PXL",
        "K3XS", "K2XS", "KXS", "KS", "KM", "KL", "KXL", "K2XL", "K3XL",
        "4XS", "3XS", "2XS", "XS", "S", "M", "L", "XL", "2XL", "3XL", "4XL", "5XL",
    };
    public static int SizeIndex(string label) => Array.FindIndex(SizeOrder, x => string.Equals(x, label.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>True when a size label is in a range (a size that is not in the list matches only a single size with its own name).</summary>
    public static bool InRange(string label, string from, string to)
    {
        int i = SizeIndex(label), a = SizeIndex(from), b = SizeIndex(to);
        if (i < 0 || a < 0 || b < 0) return string.Equals(label.Trim(), from.Trim(), StringComparison.OrdinalIgnoreCase) && string.Equals(from.Trim(), to.Trim(), StringComparison.OrdinalIgnoreCase);
        return i >= Math.Min(a, b) && i <= Math.Max(a, b);
    }

    private bool _paysManual;
    /// <summary>Auto: one line per size group (as before). Manual: the size ranges and single sizes typed on PAYS.</summary>
    public bool PaysManual
    {
        get => _paysManual;
        set
        {
            if (!Set(ref _paysManual, value)) return;
            if (value && IsGarment && !_priceLines.Values.Any(l => l.IsRange)) StartRangesFromGroups();
            OnPropertyChanged(nameof(PaysAuto));
            RefreshPriceLines();
        }
    }
    public bool PaysAuto { get => !_paysManual; set { if (value) PaysManual = false; } }
    /// <summary>Each open sheet has its own Auto / Manual switch.</summary>
    public string PaysModeGroup { get; } = "pays-" + Guid.NewGuid().ToString("N");
    /// <summary>1.0.1 every sheet format has the Auto / Manual switch (a toggle). Manual on a format without a size table = typed items only.</summary>
    public bool ShowPaysModeSwitch => true;
    public bool IsPaysManual => _paysManual;
    /// <summary>Range and Single need a size table (garment formats).</summary>
    public bool ShowRangeButtons => _paysManual && IsGarment;

    /// <summary>The sleeve groups a range can pick from: "s" short sleeve (plus kids S/S, pre-schools, bottoms, other sizes), "l" long sleeve.</summary>
    private IEnumerable<(string Key, ObservableCollection<SizeEntry> Rows)> RangeGroups(string sleeve) => SizeListsByKey()
        .Where(g => sleeve switch { "s" => g.Item1 is not ("adultLong" or "kidsLong"), "l" => g.Item1 is "adultLong" or "kidsLong", _ => true })
        .Select(g => (g.Item1, g.Item2));

    /// <summary>The sizes of a range with their quantities (the same count the server makes).</summary>
    public List<SizeQty> RangeSizes(string from, string to, string sleeve)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, rows) in RangeGroups(sleeve))
            foreach (var r in rows.Where(r => r.IsActive && (r.Quantity ?? 0) > 0 && r.Label.Trim().Length > 0 && InRange(r.Label, from, to)))
                map[r.Label.Trim()] = (map.TryGetValue(r.Label.Trim(), out var q) ? q : 0) + r.Quantity!.Value;
        return map.OrderBy(kv => SizeIndex(kv.Key) is var i && i >= 0 ? i : 999).ThenBy(kv => kv.Key).Select(kv => new SizeQty(kv.Key, kv.Value)).ToList();
    }

    /// <summary>The sizes this order has (biggest list first: the ones with a quantity), for the size pickers.</summary>
    public ObservableCollection<SizeChoice> SizeChoices { get; } = new();
    /// <summary>The order has both short and long sleeves, so a range can be for one of them.</summary>
    public bool HasSleeveChoice =>
        (Has(AdultShort) && Has(AdultLong)) || (Has(Kids) && Has(KidsLong));
    private static bool Has(IEnumerable<SizeEntry> rows) => rows.Any(r => r.IsActive && (r.Quantity ?? 0) > 0);
    public string[] SleeveChoices { get; } = { "", "s", "l" };

    private void RefreshSizeChoices()
    {
        var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, rows) in SizeListsByKey())
            foreach (var r in rows.Where(r => r.IsActive && r.Label.Trim().Length > 0))
                totals[r.Label.Trim()] = (totals.TryGetValue(r.Label.Trim(), out var q) ? q : 0) + (r.Quantity ?? 0);
        // the list sizes stay the same objects (a picker keeps its selection); typed sizes come and go at the end
        if (SizeChoices.Count == 0) foreach (var x in SizeOrder) SizeChoices.Add(new SizeChoice(x, 0));
        foreach (var c in SizeChoices) c.Qty = totals.TryGetValue(c.Label, out var q) ? q : 0;
        var extra = totals.Where(kv => SizeIndex(kv.Key) < 0 && kv.Value > 0).Select(kv => kv.Key).ToList();
        foreach (var c in SizeChoices.Where(c => SizeIndex(c.Label) < 0 && !extra.Contains(c.Label, StringComparer.OrdinalIgnoreCase)).ToList()) SizeChoices.Remove(c);
        foreach (var x in extra.Where(x => !SizeChoices.Any(c => string.Equals(c.Label, x, StringComparison.OrdinalIgnoreCase)))) SizeChoices.Add(new SizeChoice(x, totals[x]));
    }

    /// <summary>Not counted by any range (Manual mode): e.g. "2XL 3 · 3XL 1".</summary>
    public string UncoveredText { get; private set; } = "";
    /// <summary>Counted by two ranges (Manual mode): the amount would be counted twice.</summary>
    public string OverlapText { get; private set; } = "";
    public bool HasUncovered => UncoveredText.Length > 0;
    public bool HasOverlap => OverlapText.Length > 0;

    private void CheckCoverage(List<PriceLine> ranges)
    {
        string unc = "", ovl = "";
        if (IsPaysManual)
        {
            var count = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var missing = new List<string>();
            var twice = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool adultsBoth = Has(AdultShort) && Has(AdultLong), kidsBoth = Has(Kids) && Has(KidsLong);
            foreach (var (key, rows) in SizeListsByKey())
                foreach (var r in rows.Where(r => r.IsActive && (r.Quantity ?? 0) > 0 && r.Label.Trim().Length > 0))
                {
                    bool longSleeve = key is "adultLong" or "kidsLong";
                    int hits = ranges.Count(l => (l.Sleeve == "" || (l.Sleeve == "l") == longSleeve) && InRange(r.Label, l.From, l.IsSingle ? l.From : l.To));
                    bool both = key is "adultShort" or "adultLong" ? adultsBoth : key is "kids" or "kidsLong" ? kidsBoth : false;
                    if (hits == 0) missing.Add($"{r.Label.Trim()}{(both ? (longSleeve ? " L/S" : " S/S") : "")} {r.Quantity}");
                    else if (hits > 1) twice.Add(r.Label.Trim());
                }
            unc = string.Join("  ·  ", missing);
            ovl = string.Join(", ", twice.OrderBy(x => SizeIndex(x)));
        }
        if (unc != UncoveredText) { UncoveredText = unc; OnPropertyChanged(nameof(UncoveredText)); OnPropertyChanged(nameof(HasUncovered)); }
        if (ovl != OverlapText) { OverlapText = ovl; OnPropertyChanged(nameof(OverlapText)); OnPropertyChanged(nameof(HasOverlap)); }
    }

    private PriceLine NewRange(string from, string to, string sleeve, bool single, string unit = "")
    {
        int n = Enumerable.Range(1, 40).FirstOrDefault(i => !_priceLines.ContainsKey("range" + i));
        if (n == 0) n = 40;
        var l = Line("range" + n, "");
        l.SetRange(from, to, sleeve, single);
        if (unit.Length > 0) l.UnitText = unit;
        return l;
    }

    /// <summary>Switching to Manual the first time: one range per size group that has quantities (its smallest to biggest size, its price).</summary>
    private void StartRangesFromGroups()
    {
        void From(ObservableCollection<SizeEntry> rows, string sleeve, string baseKey)
        {
            var have = rows.Where(r => r.IsActive && (r.Quantity ?? 0) > 0 && SizeIndex(r.Label) >= 0).Select(r => r.Label.Trim()).ToList();
            if (have.Count == 0) return;
            var a = have.OrderBy(SizeIndex).First(); var b = have.OrderBy(SizeIndex).Last();
            var unit = _priceLines.Values.FirstOrDefault(l => l.BaseKey == baseKey && l.UnitText.Length > 0)?.UnitText ?? "";
            NewRange(a, b, sleeve, a == b, unit);
        }
        bool both = HasSleeveChoice;
        if (IsBottoms) From(BottomSizes, "", "bottom");
        else { From(AdultShort, both ? "s" : "", "adultShort"); From(AdultLong, both ? "l" : "", "adultLong"); }
        From(Kids, both && Has(KidsLong) ? "s" : "", "kids");
        From(KidsLong, both ? "l" : "", "kidsLong");
        From(Preschool, "", "ps");
        if (!_priceLines.Values.Any(l => l.IsRange)) NewRange("XS", "XL", "", false);
    }

    private ICommand? _addRangeCmd, _addSingleCmd, _removeRangeCmd, _cycleSleeveCmd;
    /// <summary>Adds a size range ("XS to XL"), starting after the last range.</summary>
    public ICommand AddRangeCommand => _addRangeCmd ??= new RelayCommand(_ =>
    {
        var (a, b) = NextFreeSpan();
        NewRange(a, b, "", false);
        RefreshPriceLines();
    }, _ => FinanceEditable && IsPaysManual);
    /// <summary>Adds one size with its own price ("2XL").</summary>
    public ICommand AddSingleCommand => _addSingleCmd ??= new RelayCommand(_ =>
    {
        var (a, _) = NextFreeSpan();
        NewRange(a, a, "", true);
        RefreshPriceLines();
    }, _ => FinanceEditable && IsPaysManual);
    public ICommand RemoveRangeCommand => _removeRangeCmd ??= new RelayCommand(p =>
    {
        if (p is not PriceLine l || !(l.IsRange || l.IsItem)) return;
        l.AmountChanged -= RaiseTotals;
        _priceLines.Remove(l.Key);
        RefreshPriceLines();
    }, _ => FinanceEditable);
    /// <summary>All → S/S → L/S on a range.</summary>
    public ICommand CycleSleeveCommand => _cycleSleeveCmd ??= new RelayCommand(p =>
    {
        if (p is PriceLine { IsRange: true } l) l.Sleeve = l.Sleeve switch { "" => "s", "s" => "l", _ => "" };
    }, _ => FinanceEditable);

    /// <summary>The first sizes (with a quantity) no range counts yet, for a new range.</summary>
    private (string, string) NextFreeSpan()
    {
        var ranges = _priceLines.Values.Where(l => l.IsRange).ToList();
        var free = SizeChoices.Where(c => c.HasQty && !ranges.Any(r => InRange(c.Label, r.From, r.IsSingle ? r.From : r.To))).Select(c => c.Label).ToList();
        if (free.Count == 0) return ("XS", "XL");
        var canon = free.Where(f => SizeIndex(f) >= 0).ToList();
        if (canon.Count == 0) return (free[0], free[0]);
        // the free sizes next to each other in the size order, from the first one
        int start = SizeIndex(canon[0]), end = start;
        foreach (var f in canon.Skip(1)) { int i = SizeIndex(f); if (SizeChoices.Where(c => c.HasQty && SizeIndex(c.Label) > end && SizeIndex(c.Label) < i).Any()) break; end = i; }
        return (SizeOrder[start], SizeOrder[end]);
    }

    private void RefreshRanges(List<PriceLine> wanted)
    {
        var ranges = _priceLines.Values.Where(l => l.IsRange).OrderBy(l => int.TryParse(l.Key[5..], out var n) ? n : 99).ToList();
        foreach (var r in ranges)
        {
            var sizes = RangeSizes(r.From, r.IsSingle ? r.From : r.To, r.Sleeve);
            r.Sizes = sizes;
            r.Qty = sizes.Sum(x => x.Qty);
            wanted.Add(r);
        }
        CheckCoverage(ranges);
    }

    /// <summary>Quantities per size group, straight from the size table (the server computes the same).</summary>
    public void RefreshPriceLines()
    {
        var wanted = new List<PriceLine>();
        void Group(string key, string label, IEnumerable<SizeEntry> rows)
        {
            var list = rows.Where(r => r.IsActive && (r.Quantity ?? 0) > 0).Select(r => new SizeQty(r.Label, r.Quantity!.Value)).ToList();
            var l = Line(key, label);
            l.Qty = list.Sum(x => x.Qty);
            l.Sizes = list;
            if (l.Qty > 0) wanted.Add(l);
        }
        static bool In(SizeEntry r, string[] set) => set.Contains(r.Label.Trim(), StringComparer.OrdinalIgnoreCase);
        static string Sleeve(string header) { int i = header.IndexOf('('); return i >= 0 ? " " + header[i..] : ""; }
        // adults: 4XS-2XS priced apart from XS-5XL as soon as the order has any of them
        void Adults(string key, string header, ObservableCollection<SizeEntry> rows)
        {
            if (rows.Any(r => r.IsActive && (r.Quantity ?? 0) > 0 && In(r, ExtraSmallSizes)))
            {
                Group(key + ":main", header, rows.Where(r => !In(r, ExtraSmallSizes)));
                Group(key + ":xs", "Extra Small" + Sleeve(header), rows.Where(r => In(r, ExtraSmallSizes)));
            }
            else Group(key, header, rows);
        }
        // kids: one price K3XS-K3XL, or (split button) K2XL-K3XL apart
        void KidsGroup(string key, string label, ObservableCollection<SizeEntry> rows)
        {
            if (_splitKids && rows.Any(r => r.IsActive && (r.Quantity ?? 0) > 0 && In(r, KidsBigSizes)))
            {
                Group(key + ":small", label + " K3XS-KXL", rows.Where(r => !In(r, KidsBigSizes)));
                Group(key + ":big", label + " K2XL-K3XL", rows.Where(r => In(r, KidsBigSizes)));
            }
            else Group(key, label, rows);
        }
        RefreshSizeChoices();
        if (_paysManual) { if (IsGarment) RefreshRanges(wanted); }        // 1.0 Manual mode: size ranges and single sizes (1.0.1 other formats: items only)
        else if (IsGarment)
        {
            if (IsBottoms)
            {
                Adults("bottom", BottomAdultColumn.Category.Length > 0 ? BottomAdultColumn.Category : "Adults", BottomSizes);
                Group("optional", "Other sizes", OptionalSizes);
            }
            else
            {
                Adults("adultShort", AdultShortColumn.Header, AdultShort);
                Adults("adultLong", AdultLongColumn.Header, AdultLong);
            }
            KidsGroup("kids", IncludeKidsLong ? "Kids (S/S)" : "Kids", Kids);
            KidsGroup("kidsLong", "Kids (L/S)", KidsLong);          // v0.6.11
            Group("ps", "Pre-Schools", Preschool);
            if (!IsBottoms) Group("optional", "Other sizes", OptionalSizes);      // v0.6.16 typed sizes (3B to 18B ...)
            // a newly split / joined line starts with the price of the line it came from
            foreach (var l in wanted.Where(l => l.UnitText.Length == 0))
            {
                var from = _priceLines.Values.FirstOrDefault(o => o != l && o.BaseKey == l.BaseKey && o.UnitText.Length > 0 && !wanted.Contains(o)
                                                                  && (o.Key == l.BaseKey || l.Key == l.BaseKey || o.Key.EndsWith(":main") || o.Key.EndsWith(":small")));
                if (from != null) l.UnitText = from.UnitText;
            }
        }
        else if (IsFlags)
        {
            var l = Line("flags", "Flags");
            l.Qty = FlagTotal;
            l.Sizes = FlagSizes.Where(f => (f.Quantity ?? 0) > 0).Select(f => new SizeQty($"{f.WidthText} x {f.HeightText}".Trim(' ', 'x'), f.Quantity!.Value)).ToList();
            if (l.Qty > 0) wanted.Add(l);
        }
        else
        {
            var l = Line("manual", "Order");                          // DTF and other free layouts: quantity typed on PAYS
            if (IsDtf && l.Qty == 0 && int.TryParse(DtfQty.Trim(), out var dq) && dq > 0) l.Qty = dq;     // 1.0.1 the Qty on the DTF sheet
            wanted.Add(l);
        }
        // v0.6.5 items added on PAYS (e.g. no sizes on the sheet), in the order they were added
        foreach (var it in _priceLines.Values.Where(l => l.IsItem).OrderBy(l => int.TryParse(l.Key[4..], out var n) ? n : 99)) wanted.Add(it);

        if (!wanted.SequenceEqual(_visibleLines))
        {
            _visibleLines.Clear();
            foreach (var l in wanted) _visibleLines.Add(l);
            OnPropertyChanged(nameof(HasPriceLines)); OnPropertyChanged(nameof(NoSizesToPrice));
        }
        if (!(IsGarment && _paysManual)) CheckCoverage(new());
        OnPropertyChanged(nameof(HasSleeveChoice)); OnPropertyChanged(nameof(IsPaysManual)); OnPropertyChanged(nameof(ShowPaysModeSwitch)); OnPropertyChanged(nameof(ShowRangeButtons));
        RaiseTotals();
    }

    public string DiscountText { get => _discountText; set { if (Set(ref _discountText, value ?? "")) RaiseTotals(); } }
    public string ExtraText { get => _extraText; set { if (Set(ref _extraText, value ?? "")) RaiseTotals(); } }
    public decimal Subtotal => PriceLines.Sum(l => l.Amount);
    public decimal Discount => Money.Parse(_discountText) ?? 0;
    public decimal Extra => Money.Parse(_extraText) ?? 0;
    public decimal OrderTotal => Math.Max(0, Subtotal - Discount + Extra);
    public int PaysQuantity => PriceLines.Sum(l => l.Qty);
    /// <summary>Payments verified by Finance / waiting for Finance (from the server).</summary>
    public decimal Paid { get => _paid; set { if (Set(ref _paid, value)) RaiseTotals(); } }
    public decimal PendingPaid { get => _pendingPaid; set { if (Set(ref _pendingPaid, value)) RaiseTotals(); } }
    /// <summary>
    /// v0.6.16 payments added on PAYS before the order is submitted: kept with the sheet, sent to Finance (with their slips)
    /// once the order is online. They count as "waiting for Finance" straight away.
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<QueuedPayment> QueuedPayments { get; } = new();
    public bool HasQueuedPayments => QueuedPayments.Count > 0;
    public decimal QueuedPaid => QueuedPayments.Where(q => !q.Row.IsSample).Sum(q => q.Row.Amount);
    /// <summary>Waiting for Finance: sent and not yet checked, plus the ones still on this sheet.</summary>
    public decimal WaitingPaid => _pendingPaid + QueuedPaid;
    /// <summary>Everything paid so far (verified + waiting) - the balance is calculated from it as soon as a payment is added.</summary>
    public decimal Covered => _paid + WaitingPaid;

    public void QueuePayment(QueuedPayment q) { QueuedPayments.Add(q); AfterQueueChange(); }
    public void UnqueuePayment(QueuedPayment q) { if (QueuedPayments.Remove(q)) AfterQueueChange(); }
    private void AfterQueueChange()
    {
        RaiseTotals();
        foreach (var n in new[] { nameof(HasQueuedPayments), nameof(QueuedPaid), nameof(HasAdvPayment), nameof(HasFullPayment), nameof(PaymentsButtonText) }) OnPropertyChanged(n);
    }

    public decimal Balance => Math.Max(0, OrderTotal - Covered);
    /// <summary>v0.6.14 what the balance bar says (no price yet, fully paid, paid more than the total).</summary>
    public string BalanceLabel => OrderTotal <= 0 ? (Covered > 0 ? "Paid - add the unit prices" : "No price yet")
                                : Covered > OrderTotal + 0.004m ? "Paid more than the total" : IsFullyPaid ? "Fully paid"
                                : Balance <= 0.004m ? "Paid - waiting for Finance" : "Balance";
    public string SubtotalText => Money.Text(Subtotal);
    public string TotalText => Money.Text(OrderTotal);
    public string PaidText => Money.Text(_paid);
    public string PendingPaidText => Money.Text(WaitingPaid);
    public string BalanceText => OrderTotal <= 0 ? (Covered > 0 ? Money.Text(Covered) : "—") : Covered > OrderTotal + 0.004m ? "+ " + Money.Text(Covered - OrderTotal) : Money.Text(Balance);
    /// <summary>v0.6.14 the old Payments button shows only before the order is online (afterwards: the Payment section on PAYS).</summary>
    public bool ShowPaysPaymentsButton => CanUsePayments && CloudId == null;
    public bool HasPendingPaid => WaitingPaid > 0;
    /// <summary>unpaid, partial, full.</summary>
    public string PayStatus { get => _payStatus; set { if (Set(ref _payStatus, value ?? "unpaid")) RaiseTotals(); } }
    public bool IsFullyPaid => _payStatus == "full" || (OrderTotal > 0 && _paid >= OrderTotal);
    public string PayStatusText => IsFullyPaid ? "FULL PAYMENT COMPLETED" : WaitingPaid > 0 ? "PAYMENT WAITING FOR FINANCE"
                                   : _paid > 0 ? "PAY. PENDING - balance due" : OrderTotal > 0 ? "PAY. PENDING" : "No price yet";

    private void RaiseTotals()
    {
        foreach (var n in new[] { nameof(Subtotal), nameof(SubtotalText), nameof(OrderTotal), nameof(TotalText), nameof(Balance), nameof(BalanceText),
                     nameof(PaidText), nameof(PendingPaidText), nameof(HasPendingPaid), nameof(IsFullyPaid), nameof(PayStatusText),
                     nameof(PaysQuantity), nameof(Discount), nameof(Extra), nameof(BalanceLabel), nameof(ShowPaysPaymentsButton), nameof(Covered), nameof(WaitingPaid) })
            OnPropertyChanged(n);
    }

    // ---- dates on PAYS ("02-Dec-26"); the order placed date is set by the server when the order is first saved
    public DateTimeOffset? OrderCreatedAt { get => _orderCreatedAt; set { if (Set(ref _orderCreatedAt, value)) OnPropertyChanged(nameof(PlacedShort)); } }
    public string PlacedShort => _orderCreatedAt == null ? Money.ShortDate(DateTime.Today) : Money.ShortDate(_orderCreatedAt);
    public string DeliveryShort => Money.ShortDate(DeliveryDate);

    // ---- v0.5: PAYS is one page (the "Payment Sheet" back side was removed; slips live in Payments)
    public bool IsPaysBack => false;
    public bool IsPaysFront => true;
    public bool HasAttachments { get { EnsurePays(); return Attachments.Count > 0; } }

    // ---- payments (ADV purple / FULL green), loaded with the order
    public ObservableCollection<PaymentRow> Payments { get; } = new();
    public bool HasAdvPayment => Payments.Any(p => !p.IsFull && !p.IsRejected) || QueuedPayments.Any(q => !q.Row.IsFull);
    public bool HasFullPayment => Payments.Any(p => p.IsFull && !p.IsRejected) || QueuedPayments.Any(q => q.Row.IsFull);
    /// <summary>Indicator state: "approved" once Finance verified one, else "pending" (a submission is not a verified payment).</summary>
    public string AdvBadgeStatus => Payments.Any(p => !p.IsFull && p.IsApproved) ? "approved" : "pending";
    public string FullBadgeStatus => Payments.Any(p => p.IsFull && p.IsApproved) ? "approved" : "pending";
    public int PaymentsWaiting => Payments.Count(p => p.IsPending);
    public string PaymentsButtonText => Payments.Count == 0 ? "Payments" : $"Payments ({Payments.Count})";
    /// <summary>Payments can be added once the order is saved online (Marketing for own orders, the Order Clerk, the Admin).</summary>
    public bool CanUsePayments => Cloud != null && (IsMarketingSheet || IsClerkReview || IsFinanceReview || AppSession.IsAdmin);
    public ICommand PaymentsCommand => _paymentsCmd ??= new RelayCommand(_ => { if (Cloud != null) _ = Cloud.OpenPaymentsAsync(this); },
        _ => CanUsePayments && !IsCloudBusy);

    public void SetPayments(IEnumerable<PaymentRow> list)
    {
        Payments.Clear();
        foreach (var p in list) Payments.Add(p);
        foreach (var n in new[] { nameof(HasAdvPayment), nameof(HasFullPayment), nameof(PaymentsWaiting), nameof(PaymentsButtonText),
                     nameof(AdvBadgeStatus), nameof(FullBadgeStatus) }) OnPropertyChanged(n);
    }

    /// <summary>Marketing: save the order online without sending it (Draft Orders).</summary>
    private ICommand? _duplicateCmd;
    /// <summary>v0.6.1: Duplicate - the same order details as a new sheet, with the size quantities cleared.</summary>
    public ICommand DuplicateCommand => _duplicateCmd ??= new RelayCommand(_ => Cloud?.Duplicate(this), _ => Cloud != null && (AppSession.CanUseMarketing || AppSession.CanUseClerk || AppSession.IsAdmin));
    public bool ShowDuplicate => Cloud != null && (AppSession.CanUseMarketing || AppSession.CanUseClerk || AppSession.IsAdmin);

    public ICommand SaveDraftCommand => _saveDraftCmd ??= new RelayCommand(_ => { if (Cloud != null) _ = Cloud.SaveDraftAsync(this, quiet: false); },
        _ => IsMarketingSheet && IsEditable && !IsCloudBusy && Cloud != null);
    public bool ShowSaveDraft => IsMarketingSheet && IsEditable;

    // ---- snapshot
    public PricingDto CapturePricing()
    {
        EnsurePays();
        return new PricingDto
        {
            // v0.7 a hidden line is kept for its price only when no shown line covers the same sizes (a split line and the
            // whole group never both count)
            // 1.0 Manual mode saves only its ranges, single sizes and items; Auto mode never saves a range
            Lines = (IsPaysManual ? _visibleLines.ToList()
                     : _priceLines.Values.Where(l => !l.IsRange && (_visibleLines.Contains(l) || (l.Unit > 0 && !_visibleLines.Any(v => v.BaseKey == l.BaseKey)))).ToList())
                .Select(l => new PriceLineDto { Key = l.SaveKey, Label = l.Label, Unit = l.Unit, Qty = l.Qty }).ToList(),
            Discount = Discount, Extra = Extra,
        };
    }

    /// <summary>Fills PAYS from the server (prices, payments summary). Old orders without lines keep their price text.</summary>
    public void ApplyPricing(PricingDto p, OrderFinance? f)
    {
        EnsurePays();
        if (p.Lines.Any(l => l.Key.EndsWith(":big", StringComparison.Ordinal))) _splitKids = true;      // v0.7 saved with K2XL-K3XL apart
        bool manual = false;
        foreach (var d in p.Lines)
        {
            if (d.Key.StartsWith("range", StringComparison.Ordinal))
            {
                // 1.0 "range3:XS:XL[:s]"
                var parts = d.Key.Split(':');
                var r = Line(parts[0], d.Label);
                string a = parts.Length > 1 ? parts[1] : "", b = parts.Length > 2 ? parts[2] : a, sl = parts.Length > 3 ? parts[3] : "";
                r.SetRange(a, b, sl, string.Equals(a, b, StringComparison.OrdinalIgnoreCase));
                r.UnitText = d.Unit > 0 ? Money.Text(d.Unit) : "";
                manual = true;
                continue;
            }
            var l = Line(d.Key, d.Label);
            l.UnitText = d.Unit > 0 ? Money.Text(d.Unit) : "";
            if (l.IsManual) l.Qty = d.Qty;
        }
        // 1.0.1 a format without sizes saved in Manual mode has only typed items (no "Order" / "Flags" line)
        if (!IsGarment && p.Lines.Count > 0 && p.Lines.All(x => x.Key.StartsWith("item"))) manual = true;
        if (manual != _paysManual) { _paysManual = manual; OnPropertyChanged(nameof(PaysManual)); OnPropertyChanged(nameof(PaysAuto)); }
        DiscountText = p.Discount > 0 ? Money.Text(p.Discount) : "";
        ExtraText = p.Extra > 0 ? Money.Text(p.Extra) : "";
        if (f != null) { Paid = f.Paid; PendingPaid = f.Pending; PayStatus = f.PayStatus; }
        RefreshPriceLines();
        OnPropertyChanged(nameof(OldPriceText)); OnPropertyChanged(nameof(HasOldPrice));
    }

    /// <summary>The old price text (orders from v0.3) when no unit prices were entered.</summary>
    public string OldPriceText => !_priceLines.Values.Any(l => l.Unit > 0) && Price.Trim().Length > 0 ? Price.Trim() : "";
    public bool HasOldPrice => OldPriceText.Length > 0;
}
