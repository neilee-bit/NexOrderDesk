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

    /// <summary>While editing every field shows; afterwards only the filled ones.</summary>
    public bool ShowDtfMaterial => IsEditable || _dtfMaterial.Trim().Length > 0;
    public bool ShowDtfQty => IsEditable || _dtfQty.Trim().Length > 0;
    public bool ShowSpecialNote => IsEditable || _specialNote.Trim().Length > 0;
    public bool ShowDtfSide => ShowDtfMaterial || ShowDtfQty || ShowSpecialNote;

    /// <summary>The company's material list, with an empty choice first.</summary>
    public IEnumerable<string> DtfMaterialChoices => new[] { "" }.Concat(_s.Materials);

    private void DtfShown()
    {
        OnPropertyChanged(nameof(ShowDtfMaterial)); OnPropertyChanged(nameof(ShowDtfQty));
        OnPropertyChanged(nameof(ShowSpecialNote)); OnPropertyChanged(nameof(ShowDtfSide));
    }
}
