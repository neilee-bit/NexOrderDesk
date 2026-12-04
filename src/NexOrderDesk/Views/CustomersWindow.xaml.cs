using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.5 customer register: name, phone and address lines. Everyone who works with orders can register customers;
/// the Admin, or the person who registered a customer, can change it; only the Admin deletes.
/// Opened from a customer box, "Use for this order" fills the customer and phone into the order.
/// </summary>
public partial class CustomersWindow : Window
{
    private readonly Action<CustomerRow>? _use;
    private CustomerRow? _selected;
    private bool _busy;

    private CustomersWindow(Action<CustomerRow>? use, string? startName)
    {
        _use = use;
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        UseButton.Visibility = use != null ? Visibility.Visible : Visibility.Collapsed;
        Loaded += async (_, _) =>
        {
            Fill();
            await CustomerStore.LoadAsync(force: true);
            Fill();
            if (startName is { Length: > 0 } n)
            {
                if (CustomerStore.Find(n) is { } c) List.SelectedItem = List.Items.Cast<CustomerRow>().FirstOrDefault(x => x.Id == c.Id);
                else { New(); NameBox.Text = n.Trim(); PhoneBox.Focus(); }
            }
            else { New(); NameBox.Focus(); }
            if (!AppSession.IsOnline) Status("Offline: customers can be registered after signing in.");
        };
    }

    /// <summary>Opens the register. <paramref name="use"/>: called with the customer picked for the order (optional).</summary>
    public static void Show(Window? owner, Action<CustomerRow>? use = null, string? startName = null)
    {
        var w = new CustomersWindow(use, startName);
        if (owner != null && owner.IsVisible) w.Owner = owner; else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.ShowDialog();
    }

    private void Fill()
    {
        var f = SearchBox.Text.Trim();
        SearchHint.Visibility = f.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var words = f.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var list = CustomerStore.All.Where(c => words.All(w => $"{c.Name} {c.Phone} {c.Address}".ToLowerInvariant().Contains(w))).ToList();
        var keep = _selected?.Id;
        List.ItemsSource = list;
        if (keep != null) List.SelectedItem = list.FirstOrDefault(c => c.Id == keep);
        CountText.Text = f.Length == 0 ? $"{CustomerStore.All.Count} registered customers" : $"{list.Count} of {CustomerStore.All.Count} customers";
    }

    private void OnSearch(object sender, TextChangedEventArgs e) => Fill();

    private void OnSelect(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is not CustomerRow c) return;
        _selected = c;
        NameBox.Text = c.Name; PhoneBox.Text = c.Phone; AddressBox.Text = c.Address.Replace("\n", Environment.NewLine);
        bool canEdit = CustomerStore.CanEdit(c);
        FormTitle.Text = c.Name;
        FormNote.Text = (c.CreatedByName.Length > 0 ? $"Registered by {c.CreatedByName}. " : "")
                        + (canEdit ? "" : "Only the Admin or the person who registered this customer can change it.");
        foreach (var b in new[] { NameBox, PhoneBox, AddressBox }) b.IsReadOnly = !canEdit;
        SaveButton.Content = "Save changes";
        SaveButton.IsEnabled = canEdit;
        DeleteButton.Visibility = AppSession.IsAdmin ? Visibility.Visible : Visibility.Collapsed;
        Status("");
    }

    private void OnNew(object sender, RoutedEventArgs e) { New(); NameBox.Focus(); }

    private void New()
    {
        _selected = null;
        List.SelectedItem = null;
        NameBox.Text = PhoneBox.Text = AddressBox.Text = "";
        foreach (var b in new[] { NameBox, PhoneBox, AddressBox }) b.IsReadOnly = false;
        FormTitle.Text = "New customer";
        FormNote.Text = "Type the name, phone and address, then Register.";
        SaveButton.Content = "Register";
        SaveButton.IsEnabled = true;
        DeleteButton.Visibility = Visibility.Collapsed;
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var name = NameBox.Text.Trim();
        if (name.Length < 2) { Status("Type the customer name."); NameBox.Focus(); return; }
        if (_selected == null && CustomerStore.Find(name) is { } known)
        {
            // already registered: show it (Register only fills what it is missing)
            List.SelectedItem = List.Items.Cast<CustomerRow>().FirstOrDefault(x => x.Id == known.Id);
            if (known.Phone.Length > 0 && known.HasAddress) { Status($"\"{known.Name}\" is registered already."); return; }
        }
        _busy = true; SaveButton.IsEnabled = false;
        try
        {
            var c = await CustomerStore.SaveAsync(_selected?.Id, name, PhoneBox.Text, AddressBox.Text);
            _selected = c;
            Fill();
            List.SelectedItem = List.Items.Cast<CustomerRow>().FirstOrDefault(x => x.Id == c.Id);
            Status($"✔  {c.Name} saved - everyone gets it suggested now.");
        }
        catch (CloudException ex) { Status("⚠  " + ex.Message); }
        finally { _busy = false; SaveButton.IsEnabled = _selected == null || CustomerStore.CanEdit(_selected); }
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } c || !AppSession.IsAdmin) return;
        if (MessageBox.Show(this, $"Delete the customer \"{c.Name}\"? Orders keep the name they have.", AppInfo.ProductName,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            await PromoApi.Instance.AdminDeleteCustomerAsync(c.Id);
            CustomerStore.Replace(CustomerStore.All.Where(x => x.Id != c.Id));
            New(); Fill();
            Status($"✔  {c.Name} deleted.");
        }
        catch (CloudException ex) { Status("⚠  " + ex.Message); }
    }

    private async void OnUse(object sender, RoutedEventArgs e)
    {
        var c = _selected;
        if (c == null)
        {
            // a new name typed: register it first, then use it
            if (NameBox.Text.Trim().Length < 2) { Status("Pick a customer or type a new one."); return; }
            try { c = await CustomerStore.SaveAsync(null, NameBox.Text, PhoneBox.Text, AddressBox.Text); }
            catch (CloudException ex) { Status("⚠  " + ex.Message); return; }
        }
        _use?.Invoke(c);
        Close();
    }

    private void Status(string text) => StatusText.Text = text;
}
