using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.Views;

/// <summary>v0.6.15 Customers → Merge: a duplicate customer's orders and quotations move to the kept customer (Finance / Admin).</summary>
public partial class MergeCustomersWindow : Window
{
    private readonly CustomerRow _keep;
    private readonly List<CustomerRow> _all;
    public string? Result { get; private set; }

    private MergeCustomersWindow(CustomerRow keep) : this(keep, CustomerStore.All) { }

    private MergeCustomersWindow(CustomerRow keep, IEnumerable<CustomerRow> customers)
    {
        InitializeComponent();
        WindowFrame.Attach(this);
        _keep = keep;
        _all = customers.Where(c => c.Id != keep.Id).OrderBy(c => c.Name).ToList();
        Intro.Text = $"Keep \"{keep.Name}\"{(keep.Phone.Length > 0 ? " (" + keep.Phone + ")" : "")}. Pick the duplicate below: its orders and quotations move to {keep.Name}, " +
                     "and the duplicate is removed from the list. Payments stay with their orders.";
        // the most likely duplicates first: same phone or similar name
        var key = Key(keep.Name);
        SearchBox.Text = "";
        List.ItemsSource = _all.OrderByDescending(c => (keep.Phone.Length > 0 && c.Phone == keep.Phone) || Key(c.Name).Contains(key) || key.Contains(Key(c.Name)))
                               .ThenBy(c => c.Name).ToList();
        Loaded += (_, _) => SearchBox.Focus();
    }

    /// <summary>Self-test: the window with a given customer list.</summary>
    internal static MergeCustomersWindow ForTest(CustomerRow keep, IEnumerable<CustomerRow> customers) => new(keep, customers);
    internal ListBox ListForTest => List;
    internal string SummaryForTest => SummaryText.Text;

    private static string Key(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    public static string? Show(Window? owner, CustomerRow keep)
    {
        var w = new MergeCustomersWindow(keep) { Owner = owner };
        w.ShowDialog();
        return w.Result;
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        var words = SearchBox.Text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        List.ItemsSource = _all.Where(c => words.All(w => $"{c.Name} {c.Phone} {c.Address}".ToLowerInvariant().Contains(w))).ToList();
    }

    private void OnPick(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is not CustomerRow m) { Summary.Visibility = Visibility.Collapsed; MergeButton.IsEnabled = false; return; }
        SummaryText.Text = $"\"{m.Name}\"{(m.Phone.Length > 0 ? " (" + m.Phone + ")" : "")} will be merged into \"{_keep.Name}\"." +
                           (_keep.Phone.Length == 0 && m.Phone.Length > 0 ? $" {_keep.Name} takes the phone {m.Phone}." : "") + " This cannot be undone.";
        Summary.Visibility = Visibility.Visible;
        MergeButton.IsEnabled = true;
    }

    private async void OnMerge(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not CustomerRow m) return;
        MergeButton.IsEnabled = false;
        try
        {
            var r = await PromoApi.Instance.MergeCustomersAsync(_keep.Id, m.Id);
            await CustomerStore.LoadAsync(force: true);
            Result = $"✔ \"{m.Name}\" merged into \"{_keep.Name}\" - {r.Orders} order{(r.Orders == 1 ? "" : "s")} moved";
            DialogResult = true;
        }
        catch (CloudException ex) { MessageBox.Show(this, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); MergeButton.IsEnabled = true; }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
