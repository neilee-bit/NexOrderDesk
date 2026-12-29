using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NexOrderDesk.Core;
using NexOrderDesk.Cloud;
using NexOrderDesk.Services;
namespace NexOrderDesk.Views.Sections;

/// <summary>
/// Customer field with suggestions (2.8). Clicking the field shows the customer list; typing filters it (partial match).
/// Up / Down choose, Enter or a click fills the field, Esc closes. Any other name can simply be typed.
/// </summary>
public partial class CustomerBox : UserControl
{
    private bool _filling;

    public CustomerBox() { InitializeComponent(); }

    /// <summary>One suggestion: a registered customer (with phone) or a name used on this PC before.</summary>
    public sealed record Suggestion(string Name, string Phone, bool IsRegistered) { public override string ToString() => Name; }

    /// <summary>v0.4: registered customers (online) first, then the names used on this PC.</summary>
    private static IEnumerable<string> Names =>
        CustomerStore.All.Select(c => c.Name).Concat(SettingsService.Instance.Customers).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Current suggestions (also used by the self-test).</summary>
    public IReadOnlyList<string> Suggestions => List.Items.Cast<Suggestion>().Select(s => s.Name).ToList();
    public bool IsDropDownOpen => DropPopup.IsOpen;

    private ViewModels.OrderViewModel? Order => DataContext as ViewModels.OrderViewModel;

    /// <summary>Shows the names matching the text in the box. Returns how many there are.</summary>
    public int ShowSuggestions(string? typed)
    {
        var matches = NameSuggest.Match(Names, typed);
        // the exact name already in the box is not worth suggesting on its own
        if (matches.Count == 1 && string.Equals(matches[0], (typed ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) matches.Clear();
        List.ItemsSource = matches.Select(n => CustomerStore.Find(n) is { } c ? new Suggestion(c.Name, c.Phone, true) : new Suggestion(n, "", false)).ToList();
        List.SelectedIndex = -1;
        var t = (typed ?? "").Trim();
        bool canRegister = AppSession.IsOnline && t.Length > 1 && CustomerStore.Find(t) == null && Order is { IsEditable: true };
        RegisterRow.Visibility = canRegister ? Visibility.Visible : Visibility.Collapsed;
        RegisterButton.Content = $"+ Register \"{t}\" as a customer" + (Order?.CustomerNumber.Trim() is { Length: > 0 } ph ? $" ({ph})" : "");
        DropPopup.IsOpen = (matches.Count > 0 || canRegister) && Box.IsKeyboardFocusWithin && Box.IsEnabled && IsHitTestVisibleChain();
        return matches.Count;
    }

    private async void OnRegister(object sender, RoutedEventArgs e)
    {
        var name = Box.Text.Trim();
        if (name.Length == 0) return;
        DropPopup.IsOpen = false;
        try
        {
            var c = await CustomerStore.RegisterAsync(name, Order?.CustomerNumber ?? "");
            Accept(c.Name);
            Order?.ShowStatus($"✔  {c.Name} registered - everyone gets it suggested now", 6);
        }
        catch (Cloud.CloudException ex) { Order?.ShowStatus("⚠  " + ex.Message, 8); }
    }

    private bool IsHitTestVisibleChain()
    {
        for (DependencyObject? d = this; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (d is UIElement u && !u.IsHitTestVisible) return false;
        return true;
    }

    public void Accept(string name)
    {
        _filling = true;
        Box.Text = name;
        Box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        Box.CaretIndex = Box.Text.Length;
        _filling = false;
        DropPopup.IsOpen = false;
        // v0.4: a registered customer brings the phone number (Customer No.) along
        if (CustomerStore.Find(name) is { Phone.Length: > 0 } c && Order is { } o && o.IsEditable
            && (o.CustomerNumber.Trim().Length == 0 || CustomerStore.All.Any(x => x.Phone == o.CustomerNumber.Trim())))
            o.CustomerNumber = c.Phone;
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_filling || !Box.IsKeyboardFocusWithin) return;
        ShowSuggestions(Box.Text);
    }

    private void OnGotFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowSuggestions(Box.Text);

    private void OnBoxClick(object sender, MouseButtonEventArgs e)
    {
        if (!DropPopup.IsOpen) ShowSuggestions(Box.Text);
    }

    private void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // a click on a suggestion is handled before the pop-up closes
        Dispatcher.BeginInvoke(new Action(() => { if (!Box.IsKeyboardFocusWithin) DropPopup.IsOpen = false; }), DispatcherPriority.Input);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                if (!DropPopup.IsOpen) { ShowSuggestions(Box.Text); if (!DropPopup.IsOpen) ShowSuggestions(""); }
                if (List.Items.Count > 0) { List.SelectedIndex = Math.Min(List.SelectedIndex + 1, List.Items.Count - 1); List.ScrollIntoView(List.SelectedItem); }
                e.Handled = true;
                break;
            case Key.Up:
                if (DropPopup.IsOpen && List.Items.Count > 0)
                {
                    List.SelectedIndex = Math.Max(List.SelectedIndex - 1, 0);
                    List.ScrollIntoView(List.SelectedItem);
                    e.Handled = true;
                }
                break;
            case Key.Enter:
            case Key.Tab:
                if (DropPopup.IsOpen && List.SelectedItem is Suggestion pick) { Accept(pick.Name); e.Handled = e.Key == Key.Enter; }
                else DropPopup.IsOpen = false;
                break;
            case Key.Escape:
                if (DropPopup.IsOpen) { DropPopup.IsOpen = false; e.Handled = true; }
                break;
        }
    }

    private void OnPick(object sender, MouseButtonEventArgs e)
    {
        var item = ItemsControl.ContainerFromElement(List, NexOrderDesk.Core.CopyGuard.VisualOf(e.OriginalSource)) as ListBoxItem;
        if (item?.Content is Suggestion s) { Accept(s.Name); Box.Focus(); }
    }

    private void OnManage(object sender, RoutedEventArgs e)
    {
        DropPopup.IsOpen = false;
        // v0.5: the shared customer register (name, phone, address lines); "Use for this order" fills the order
        var typed = Box.Text.Trim();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!AppSession.IsOnline) { OptionsManager.Show("customers"); return; }   // offline: the names on this PC
            CustomersWindow.Show(Window.GetWindow(this), Order is { IsEditable: true } ? c =>
            {
                Accept(c.Name);
                if (c.Phone.Length > 0 && Order is { } o) o.CustomerNumber = c.Phone;
            } : null, typed);
        }), DispatcherPriority.Background);
    }
}
