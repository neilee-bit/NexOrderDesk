using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0.1 a list for big screens: <see cref="SyncTo"/> changes only what changed (items that stay keep their cards on screen),
/// and a big change is one "reset" instead of one notice per row. Before, Order progress cleared and re-added every order on
/// each refresh: with picture cards that rebuilt every card each time (seconds on older PCs).
/// </summary>
public sealed class BulkCollection<T> : ObservableCollection<T> where T : class
{
    private bool _quiet;

    /// <summary>Makes this list equal to <paramref name="want"/> with as few changes as possible.</summary>
    public void SyncTo(IList<T> want)
    {
        // many changes (or the first fill): one reset is far cheaper than hundreds of single notices
        int same = 0;
        for (int i = 0; i < Math.Min(Count, want.Count); i++) if (ReferenceEquals(this[i], want[i])) same++;
        if (Count == 0 || want.Count == 0 || same < Math.Min(Count, want.Count) / 2) { ReplaceAll(want); return; }
        var keep = new HashSet<T>(want, ReferenceEqualityComparer.Instance);
        for (int i = Count - 1; i >= 0; i--) if (!keep.Contains(this[i])) RemoveAt(i);
        for (int i = 0; i < want.Count; i++)
        {
            if (i < Count && ReferenceEquals(this[i], want[i])) continue;
            int j = -1;
            for (int k = i + 1; k < Count; k++) if (ReferenceEquals(this[k], want[i])) { j = k; break; }
            if (j >= 0) Move(j, i); else Insert(i, want[i]);
        }
        while (Count > want.Count) RemoveAt(Count - 1);
    }

    /// <summary>Everything at once (one notice).</summary>
    public void ReplaceAll(IEnumerable<T> items)
    {
        _quiet = true;
        try { Items.Clear(); foreach (var x in items) Items.Add(x); }
        finally { _quiet = false; }
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e) { if (!_quiet) base.OnCollectionChanged(e); }
}
