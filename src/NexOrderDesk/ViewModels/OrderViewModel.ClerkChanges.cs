using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.ViewModels;

/// <summary>
/// v0.7.3 the Order Clerk's changes to a Marketing order. When she approves it, every field she changed is recorded (before → after).
/// Marketing (who sent it), the approver and the Admin see a small card on the sheet that steps through the changes one by one,
/// each with the old value struck through in red and the new one in green.
/// </summary>
public partial class OrderViewModel
{
    private List<ClerkChange> _changes = new();
    private int _changeIndex;
    private bool _changesClosed;

    /// <summary>The sheet as Marketing sent it (set when the Order Clerk opens a Marketing order to review).</summary>
    public SheetDto? ReviewBaseline { get; set; }

    public List<ClerkChange> ClerkChanges
    {
        get => _changes;
        set { _changes = value ?? new(); _changeIndex = 0; RaiseChanges(); }
    }

    /// <summary>Shown to the person who sent the order, the approver and the Admin.</summary>
    public bool ShowClerkChanges => _changes.Count > 0 && !_changesClosed && !IsEditable &&
        (IsMarketingSheet || PrintApproval.CanApproveNow || AppSession.IsAdmin || (CloudCreatedBy != null && CloudCreatedBy == AppSession.User?.Id));
    public ClerkChange? CurrentChange => _changes.Count == 0 ? null : _changes[Math.Clamp(_changeIndex, 0, _changes.Count - 1)];
    public string ChangeField => CurrentChange?.Field ?? "";
    public string ChangeBefore => CurrentChange?.Before ?? "";
    public string ChangeAfter => CurrentChange?.After ?? "";
    public string ChangePosText => _changes.Count == 0 ? "" : $"{_changeIndex + 1} of {_changes.Count}";
    public string ChangesTitle => _changes.Count == 1 ? "The Order Clerk changed 1 thing" : $"The Order Clerk changed {_changes.Count} things";

    public ICommand NextChangeCommand => _nextChange ??= new RelayCommand(_ => { _changeIndex = (_changeIndex + 1) % Math.Max(1, _changes.Count); RaiseChanges(); }, _ => _changes.Count > 1);
    public ICommand PrevChangeCommand => _prevChange ??= new RelayCommand(_ => { _changeIndex = (_changeIndex - 1 + _changes.Count) % Math.Max(1, _changes.Count); RaiseChanges(); }, _ => _changes.Count > 1);
    public ICommand CloseChangesCommand => _closeChanges ??= new RelayCommand(_ => { _changesClosed = true; RaiseChanges(); });
    private ICommand? _nextChange, _prevChange, _closeChanges;

    private void RaiseChanges()
    {
        foreach (var n in new[] { nameof(ShowClerkChanges), nameof(CurrentChange), nameof(ChangeField), nameof(ChangeBefore), nameof(ChangeAfter),
                                  nameof(ChangePosText), nameof(ChangesTitle) })
            OnPropertyChanged(n);
    }

    /// <summary>The Order Clerk's changes against the sheet Marketing sent (empty when nothing to compare).</summary>
    public List<ClerkChange> ComputeClerkChanges(SheetDto approved) =>
        ReviewBaseline == null ? new() : Services.ClerkDiff.Compute(ReviewBaseline, approved);
}
