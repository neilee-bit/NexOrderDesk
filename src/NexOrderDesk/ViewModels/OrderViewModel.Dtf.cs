namespace NexOrderDesk.ViewModels;

/// <summary>
/// 1.0.1 the DTF workspace sheet has a side column: Material (empty by default), Qty below it, and a Special note below that.
/// On a submitted / printed sheet an empty field is not shown.
/// </summary>
public partial class OrderViewModel
{
    private string _dtfMaterial = "", _dtfQty = "", _specialNote = "";

    public string DtfMaterial { get => _dtfMaterial; set { if (Set(ref _dtfMaterial, value ?? "")) DtfShown(); } }
    public string DtfQty { get => _dtfQty; set { if (Set(ref _dtfQty, value ?? "")) DtfShown(); } }
    public string SpecialNote { get => _specialNote; set { if (Set(ref _specialNote, value ?? "")) DtfShown(); } }
    private string _specialNoteFmt = "";
    /// <summary>1.0.4 the formatting of the Special note (bold, highlight, red / blue / black); "" = plain red text.</summary>
    public string SpecialNoteFmt { get => _specialNoteFmt; set => Set(ref _specialNoteFmt, value ?? ""); }

    /// <summary>While editing every field shows; afterwards only the filled ones.</summary>
    public bool ShowDtfMaterial => IsEditable || _dtfMaterial.Trim().Length > 0;
    public bool ShowDtfQty => IsEditable || _dtfQty.Trim().Length > 0;
    public bool ShowSpecialNote => IsEditable || _specialNote.Trim().Length > 0;
    public bool ShowDtfSide => ShowDtfMaterial || ShowDtfQty || ShowSpecialNote;

    /// <summary>The company's material list, with an empty choice first.</summary>
    public IEnumerable<string> DtfMaterialChoices => new[] { "" }.Concat(_s.Materials);

    /// <summary>1.0.2 the DTF and Flags workspaces have the side column (Flags: the Special note only).</summary>
    public bool HasSideColumn => IsDtf || IsFlags;

    /// <summary>1.0.2 the workspace still has typed notes that could go to the side column.</summary>
    public bool CanFillFromWorkspace => IsEditable && HasSideColumn && Workspace.Items.Any(i => i.IsText && !string.IsNullOrWhiteSpace(i.Text));

    private bool _sideFilledOnce;

    /// <summary>
    /// 1.0.2 an older sheet (typed Qty / material / notes on the workspace, side column empty) is filled the first time it is
    /// opened for editing; whoever edits it checks the result and submits. The "Fill from workspace" link does it on demand.
    /// </summary>
    private void AutoFillSide()
    {
        if (_sideFilledOnce || !IsEditable || !HasSideColumn || string.IsNullOrWhiteSpace(OrderNumber)) return;
        _sideFilledOnce = true;
        if (_specialNote.Trim().Length > 0 || (IsDtf && (_dtfQty.Trim().Length > 0 && _dtfMaterial.Trim().Length > 0))) return;
        FillSideFromWorkspace();
    }

    /// <summary>Moves the workspace notes into Qty / Material / Special note. Returns false when there was nothing to move.</summary>
    public bool FillSideFromWorkspace()
    {
        if (!HasSideColumn) return false;
        var texts = Workspace.Items.Where(i => i.IsText && !string.IsNullOrWhiteSpace(i.Text)).OrderBy(i => i.Y).ThenBy(i => i.X).ToList();
        if (texts.Count == 0) return false;
        var r = Core.WorkspaceNotes.Detect(texts.Select(t => t.Text).ToList(), _s.Materials, IsFlags);
        if (r.Used.Count == 0) return false;
        if (IsDtf)
        {
            if (_dtfQty.Trim().Length == 0 && r.Qty.Length > 0) DtfQty = r.Qty;
            if (_dtfMaterial.Trim().Length == 0 && r.Material.Length > 0) DtfMaterial = r.Material;
        }
        if (r.Note.Length > 0) SpecialNote = _specialNote.Trim().Length == 0 ? r.Note : _specialNote.TrimEnd() + "\n" + r.Note;
        foreach (var i in r.Used) Workspace.Items.Remove(texts[i]);
        if (IsDtf)   // nothing may hide behind the side column
            foreach (var it in Workspace.Items.Where(it => it.X + it.W > WorkspaceVisibleWidth))
                it.X = Math.Max(0, WorkspaceVisibleWidth - it.W);
        OnPropertyChanged(nameof(CanFillFromWorkspace));
        return true;
    }

    /// <summary>The part of the DTF workspace left of the side column, in sheet units.</summary>
    public const double WorkspaceVisibleWidth = 640;

    private void DtfShown()
    {
        OnPropertyChanged(nameof(ShowDtfMaterial)); OnPropertyChanged(nameof(ShowDtfQty));
        OnPropertyChanged(nameof(ShowSpecialNote)); OnPropertyChanged(nameof(ShowDtfSide)); OnPropertyChanged(nameof(CanFillFromWorkspace));
    }
}
