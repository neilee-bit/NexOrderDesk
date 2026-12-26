using System.Collections.ObjectModel;
using System.Windows.Input;
namespace NexOrderDesk.Core;

/// <summary>A page number (or a "…" gap) on the floating page bar.</summary>
public sealed record PageButton(int Number, bool IsCurrent, bool IsGap)
{
    public string Label => IsGap ? "…" : Number.ToString();
    public string Tip => IsGap ? "" : $"Page {Number}";
}

/// <summary>
/// 1.0.2 pages of 30 for long lists (Order progress, Payments): only one page is drawn at a time, which keeps the lists quick.
/// Changing the search, filter, sort or view goes back to page 1; a refresh keeps the page you are on.
/// </summary>
public sealed class Pager : ObservableObject
{
    public const int DefaultSize = 30;
    private int _page = 1, _total;

    public Pager(int size = DefaultSize)
    {
        PageSize = Math.Max(1, size);
        PrevCommand = new RelayCommand(_ => Page--, _ => CanPrev);
        NextCommand = new RelayCommand(_ => Page++, _ => CanNext);
        GoCommand = new RelayCommand(p => { if (p is PageButton { IsGap: false } b) Page = b.Number; else if (p is int n) Page = n; });
        BuildButtons();
    }

    public int PageSize { get; }
    public ObservableCollection<PageButton> Buttons { get; } = new();
    public ICommand PrevCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand GoCommand { get; }
    /// <summary>The page changed by the user (the list redraws and scrolls to the top).</summary>
    public event Action? PageChanged;

    public int Page
    {
        get => _page;
        set
        {
            var p = Math.Clamp(value, 1, PageCount);
            if (!Set(ref _page, p)) return;
            Changed();
            PageChanged?.Invoke();
        }
    }

    /// <summary>How many rows the whole list has (set on every rebuild; the page is kept when it still exists).</summary>
    public int Total
    {
        get => _total;
        set
        {
            var t = Math.Max(0, value);
            if (t == _total) return;
            _total = t;
            if (_page > PageCount) _page = PageCount;
            OnPropertyChanged();
            Changed();
        }
    }

    public int PageCount => Math.Max(1, (_total + PageSize - 1) / PageSize);
    public bool HasPages => PageCount > 1;
    public bool CanPrev => _page > 1;
    public bool CanNext => _page < PageCount;
    public string RangeText => _total == 0 ? "" : $"{(_page - 1) * PageSize + 1}–{Math.Min(_total, _page * PageSize)} of {_total}";

    /// <summary>Back to page 1 without a redraw of its own (the caller rebuilds the list anyway).</summary>
    public void Reset() { if (_page == 1) return; _page = 1; Changed(); }

    public List<T> Slice<T>(IEnumerable<T> all) => all.Skip((_page - 1) * PageSize).Take(PageSize).ToList();

    private void Changed()
    {
        foreach (var n in new[] { nameof(Page), nameof(PageCount), nameof(HasPages), nameof(CanPrev), nameof(CanNext), nameof(RangeText) }) OnPropertyChanged(n);
        BuildButtons();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>1 … 4 5 6 … 20: the first, the last and the pages around the current one (at most 7 places).</summary>
    private void BuildButtons()
    {
        var want = new List<PageButton>();
        int n = PageCount;
        if (n <= 7) for (int i = 1; i <= n; i++) want.Add(new(i, i == _page, false));
        else
        {
            int from = Math.Max(2, _page - 1), to = Math.Min(n - 1, _page + 1);
            if (_page <= 3) { from = 2; to = 5; }
            else if (_page >= n - 2) { from = n - 4; to = n - 1; }
            want.Add(new(1, _page == 1, false));
            if (from > 2) want.Add(new(0, false, true));
            for (int i = from; i <= to; i++) want.Add(new(i, i == _page, false));
            if (to < n - 1) want.Add(new(0, false, true));
            want.Add(new(n, _page == n, false));
        }
        if (want.SequenceEqual(Buttons)) return;
        Buttons.Clear();
        foreach (var b in want) Buttons.Add(b);
    }
}
