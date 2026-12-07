using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.6.9 Finance (and the Admin; the person who added it while it waits) corrects a payment: amount, date, ADV / FULL /
/// SAMPLE, invoice number (Finance), note. The change is written into the order's history.
/// </summary>
public sealed class PaymentEditWindow : Window
{
    private readonly PaymentRow _row;
    private readonly TextBox _amount = new(), _invoice = new(), _note = new();
    private readonly DatePicker _date = new();
    private readonly RadioButton _adv = new() { Content = "ADV", GroupName = "EditKind" }, _full = new() { Content = "FULL", GroupName = "EditKind" },
                                 _sample = new() { Content = "SAMPLE", GroupName = "EditKind" };
    private readonly TextBlock _error = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _save = new() { Content = "Save changes", MinWidth = 110, Height = 32, Margin = new Thickness(8, 0, 0, 0), IsDefault = true };

    /// <summary>The saved payment (null = not changed).</summary>
    public PaymentRow? Result { get; private set; }

    private PaymentEditWindow(PaymentRow row)
    {
        _row = row;
        Title = $"Change payment #{row.PaymentNo}";
        Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "ShellPanel");
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");

        var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        var title = new TextBlock { Text = $"Payment #{row.PaymentNo}", FontSize = 17, FontWeight = FontWeights.Bold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        root.Children.Add(title);
        var sub = new TextBlock { Text = $"{(row.OrderNumber.Length > 0 ? "#" + row.OrderNumber + "  ·  " : "")}{row.OrderName}  ·  added by {row.CreatedByName}"
                                         + (row.IsApproved ? "  ·  verified" : row.IsRejected ? "  ·  rejected" : "  ·  waiting for Finance"),
                                  FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 12) };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        root.Children.Add(sub);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(Field("DATE", _date, 0));
        grid.Children.Add(Field("AMOUNT (LKR)", _amount, 2));
        root.Children.Add(grid);

        var kinds = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 10) };
        foreach (var r in new[] { _adv, _full, _sample })
        {
            r.Style = (Style)FindResource("ShellRadio");
            r.Margin = new Thickness(0, 0, 16, 0);
            kinds.Children.Add(r);
        }
        root.Children.Add(Label("TYPE"));
        root.Children.Add(kinds);
        root.Children.Add(Field("INVOICE NO.", _invoice, -1));
        root.Children.Add(Field("NOTE", _note, -1));
        _error.SetResourceReference(TextBlock.ForegroundProperty, "ShellRed");
        root.Children.Add(_error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = "Cancel", MinWidth = 84, Height = 32, IsCancel = true, Style = (Style)FindResource("ShellButton") };
        _save.Style = (Style)FindResource("BrandButton");
        _save.Click += async (_, _) => await SaveAsync();
        buttons.Children.Add(cancel); buttons.Children.Add(_save);
        root.Children.Add(buttons);
        Content = root;

        _date.SelectedDate = row.PaidOn ?? DateTime.Today;
        _amount.Text = row.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        _invoice.Text = row.Reference;
        _note.Text = row.Note;
        (row.IsSample ? _sample : row.IsFull ? _full : _adv).IsChecked = true;
        if (!PaymentsWindow.CanTypeInvoice) { _invoice.IsReadOnly = true; _invoice.Opacity = 0.7; _invoice.ToolTip = "Only Finance, the Owners and the Admin change invoice numbers."; }
        WindowFrame.Attach(this);
        Loaded += (_, _) => { _amount.Focus(); _amount.SelectAll(); };
    }

    private UIElement Field(string label, Control box, int column)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        sp.Children.Add(Label(label));
        if (box is TextBox t) { t.Style = (Style)FindResource("ShellTextBox"); t.Height = 32; }
        else box.Height = 32;
        sp.Children.Add(box);
        if (column >= 0) Grid.SetColumn(sp, column);
        return sp;
    }

    private static TextBlock Label(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        return t;
    }

    private async Task SaveAsync()
    {
        _error.Text = "";
        var kind = _sample.IsChecked == true ? "sample" : _full.IsChecked == true ? "full" : "advance";
        var amount = Money.Parse(_amount.Text);
        if (amount is null || amount < 0 || (amount == 0 && kind != "sample")) { _error.Text = "Enter the amount (Rs 0 only for a free SAMPLE)."; _amount.Focus(); return; }
        var date = _date.SelectedDate ?? DateTime.Today;
        _save.IsEnabled = false;
        try
        {
            Result = await PromoApi.Instance.UpdatePaymentAsync(_row.Id, amount.Value, date, kind, _invoice.Text.Trim(), _note.Text.Trim());
            DialogResult = true;
        }
        catch (CloudException ex) { _error.Text = ex.Message; }
        finally { _save.IsEnabled = true; }
    }

    /// <summary>Opens the dialog; the saved payment, or null.</summary>
    public static PaymentRow? Edit(Window? owner, PaymentRow row)
    {
        var w = new PaymentEditWindow(row) { Owner = owner };
        return w.ShowDialog() == true ? w.Result : null;
    }
}
