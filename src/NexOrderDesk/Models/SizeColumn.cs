using System.ComponentModel;
using System.Windows.Input;
using NexOrderDesk.Core;
namespace NexOrderDesk.Models;

/// <summary>
/// One column of the size table (header + its filtered size rows).
/// The two adult columns have a selectable garment category (Adults / Unisex / Gents / Ladies) and sleeve type (S/S / L/S):
/// the header reads e.g. "Gents (L/S)" and every size row of the column is tagged with the chosen sleeve.
/// </summary>
public class SizeColumn : ObservableObject
{
    private readonly string _header;
    private string _category = "", _sleeve = "";

    public SizeColumn(string header, ICollectionView view, ICommand? addRowCommand = null)
    { _header = header; View = view; AddRowCommand = addRowCommand; }

    /// <summary>Adult column with a selectable category and sleeve type (sleeve = "" : category only, e.g. bottoms).</summary>
    public static SizeColumn Adult(string category, string sleeve, ICollectionView view)
    {
        var c = new SizeColumn("", view) { IsAdult = true, HasSleeve = sleeve.Length > 0 };
        c._category = category; c._sleeve = sleeve;
        c.ApplySleeve();
        return c;
    }

    public bool IsAdult { get; private init; }
    /// <summary>Choices for the adult header drop-downs.</summary>
    public IReadOnlyList<string> Categories => NexOrderDesk.Data.DefaultOptions.GarmentCategories;
    public IReadOnlyList<string> Sleeves => NexOrderDesk.Data.DefaultOptions.GarmentSleeves;
    public bool IsFixed => !IsAdult;
    /// <summary>False for bottoms: the header is just the category ("Adults", "Gents" …).</summary>
    public bool HasSleeve { get; private init; } = true;
    public string Header => !IsAdult ? _header : HasSleeve ? $"{_category} ({_sleeve})" : _category;

    public string Category
    {
        get => _category;
        // v0.7 "Lads" is now "Ladies" (orders saved before keep working)
        set { if (value == "Lads") value = "Ladies"; if (IsAdult && value != null && Set(ref _category, value)) OnPropertyChanged(nameof(Header)); }
    }

    public string Sleeve
    {
        get => _sleeve;
        set { if (IsAdult && HasSleeve && value != null && Set(ref _sleeve, value)) { ApplySleeve(); OnPropertyChanged(nameof(Header)); } }
    }

    private void ApplySleeve()
    {
        foreach (var e in Entries) e.SleeveTag = _sleeve;
    }

    public ICollectionView View { get; }
    /// <summary>All size rows of this column (also the hidden ones).</summary>
    public IEnumerable<SizeEntry> Entries => EntriesSource?.Invoke() ?? View.SourceCollection.OfType<SizeEntry>();
    /// <summary>v0.6.11 the rows that count for this column when its view holds more (the Kids column with KIDS (L/S) under it).</summary>
    public Func<IEnumerable<SizeEntry>>? EntriesSource { get; init; }
    /// <summary>True when at least one size of this column has a quantity (empty columns are left off the submitted sheet).</summary>
    public bool HasData => Entries.Any(e => e.IsActive && e.HasQuantity);

    /// <summary>Set for the "Optional sizes" column: the small + in its header adds another row.</summary>
    public ICommand? AddRowCommand { get; }
    public bool CanAddRows => AddRowCommand != null;
    /// <summary>v0.6.16 the small × in the "Other sizes" header takes the column away again.</summary>
    public ICommand? RemoveCommand { get; init; }
    public bool CanRemove => RemoveCommand != null;
}

/// <summary>v0.6.11 a sub-heading row inside a size column ("KIDS (L/S)" under the KIDS (S/S) sizes).</summary>
public sealed class SizeSubHeader
{
    public SizeSubHeader(string text) { Text = text; }
    public string Text { get; }
}
