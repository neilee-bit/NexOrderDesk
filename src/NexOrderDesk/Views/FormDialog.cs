using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views;

/// <summary>A field of a <see cref="FormDialog"/>: text, money, a whole number, a date or a choice.</summary>
public sealed record FormField(string Key, string Label, FormKind Kind = FormKind.Text, string Value = "", IReadOnlyList<KeyValuePair<string, string>>? Choices = null,
                               string Hint = "", bool Half = false);
public enum FormKind { Text, Money, Number, Date, Choice, Note }

/// <summary>
/// v0.6.9 a small form window for Finance (receive a payment, correct an invoice, a customer's payment terms): labelled
/// fields, a check before closing, the answers by key. Built in code, in the app's look (day and night).
/// </summary>
public sealed class FormDialog : Window
{
    private readonly Dictionary<string, FrameworkElement> _inputs = new();
    private readonly IReadOnlyList<FormField> _fields;
    private readonly Func<IReadOnlyDictionary<string, string>, Task<string?>> _save;
    private readonly TextBlock _error = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _ok = new() { MinWidth = 110, Height = 32, Margin = new Thickness(8, 0, 0, 0), IsDefault = true };

    private FormDialog(string title, string subtitle, IReadOnlyList<FormField> fields, string okText, Func<IReadOnlyDictionary<string, string>, Task<string?>> save, string note)
    {
        _fields = fields; _save = save;
        Title = title;
        Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "ShellPanel");
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");

        var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        var head = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
        head.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        root.Children.Add(head);
        if (subtitle.Length > 0)
        {
            var sub = new TextBlock { Text = subtitle, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 12) };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
            root.Children.Add(sub);
        }
        WrapPanel? row = null;
        foreach (var f in fields)
        {
            var box = Input(f);
            _inputs[f.Key] = box;
            var sp = new StackPanel { Margin = new Thickness(0, 0, f.Half ? 12 : 0, 10), Width = f.Half ? 202 : 420 };
            var l = new TextBlock { Text = f.Label.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) };
            l.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
            sp.Children.Add(l);
            sp.Children.Add(box);
            if (f.Hint.Length > 0)
            {
                var h = new TextBlock { Text = f.Hint, FontSize = 10.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
                h.SetResourceReference(TextBlock.ForegroundProperty, "ShellFaint");
                sp.Children.Add(h);
            }
            if (row == null || !f.Half || row.Children.Count >= 2) { row = new WrapPanel(); root.Children.Add(row); }
            row.Children.Add(sp);
            if (!f.Half) row = null;
        }
        if (note.Length > 0)
        {
            var n = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 2, 0, 4) };
            n.SetResourceReference(Border.BackgroundProperty, "ShellCard");
            var t = new TextBlock { Text = note, FontSize = 11, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
            n.Child = t;
            root.Children.Add(n);
        }
        _error.SetResourceReference(TextBlock.ForegroundProperty, "ShellRed");
        root.Children.Add(_error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancel = new Button { Content = "Cancel", MinWidth = 84, Height = 32, IsCancel = true, Style = (Style)FindResource("ShellButton") };
        _ok.Content = okText; _ok.Style = (Style)FindResource("BrandButton");
        _ok.Click += async (_, _) => await OkAsync();
        buttons.Children.Add(cancel); buttons.Children.Add(_ok);
        root.Children.Add(buttons);
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        WindowFrame.Attach(this);
        Loaded += (_, _) => { if (_inputs.Values.FirstOrDefault() is { } first) { first.Focus(); (first as TextBox)?.SelectAll(); } };
    }

    private FrameworkElement Input(FormField f)
    {
        switch (f.Kind)
        {
            case FormKind.Date:
                var d = new DatePicker { Height = 32 };
                if (DateTime.TryParse(f.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) d.SelectedDate = dt;
                return d;
            case FormKind.Choice:
                var c = new ComboBox { Height = 32, Style = (Style)FindResource("ShellCombo"), ItemsSource = f.Choices, DisplayMemberPath = "Value", SelectedValuePath = "Key" };
                c.SelectedValue = f.Value;
                if (c.SelectedIndex < 0) c.SelectedIndex = 0;
                return c;
            default:
                var t = new TextBox { Text = f.Value, Style = (Style)FindResource("ShellTextBox") };
                if (f.Kind == FormKind.Note) { t.Height = 56; t.TextWrapping = TextWrapping.Wrap; t.AcceptsReturn = true; t.VerticalContentAlignment = VerticalAlignment.Top; }
                else t.Height = 32;
                if (f.Kind is FormKind.Money or FormKind.Number) t.HorizontalContentAlignment = HorizontalAlignment.Right;
                return t;
        }
    }

    private Dictionary<string, string> Values()
    {
        var r = new Dictionary<string, string>();
        foreach (var f in _fields)
            r[f.Key] = _inputs[f.Key] switch
            {
                DatePicker d => d.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
                ComboBox c => c.SelectedValue as string ?? "",
                TextBox t => t.Text.Trim(),
                _ => ""
            };
        return r;
    }

    private async Task OkAsync()
    {
        _error.Text = "";
        var values = Values();
        foreach (var f in _fields.Where(f => f.Kind == FormKind.Money && values[f.Key].Length > 0))
            if (Money.Parse(values[f.Key]) is null) { _error.Text = $"Check {f.Label.ToLowerInvariant()}."; _inputs[f.Key].Focus(); return; }
        foreach (var f in _fields.Where(f => f.Kind == FormKind.Number && values[f.Key].Length > 0))
            if (!int.TryParse(values[f.Key], out _)) { _error.Text = $"{f.Label}: a whole number."; _inputs[f.Key].Focus(); return; }
        _ok.IsEnabled = false;
        try
        {
            var problem = await _save(values);
            if (problem == null) { DialogResult = true; return; }
            _error.Text = problem;
        }
        catch (CloudException ex) { _error.Text = ex.Message; }
        finally { _ok.IsEnabled = true; }
    }

    /// <summary>
    /// Shows the form; <paramref name="save"/> gets the answers and returns null when done (the form closes) or a message
    /// to show. True when saved.
    /// </summary>
    public static bool Show(Window? owner, string title, string subtitle, IReadOnlyList<FormField> fields, string okText,
                            Func<IReadOnlyDictionary<string, string>, Task<string?>> save, string note = "")
        => new FormDialog(title, subtitle, fields, okText, save, note) { Owner = owner }.ShowDialog() == true;
}
