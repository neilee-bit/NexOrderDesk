using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views;

/// <summary>
/// 1.0.5 the small dark bar that pops up over selected text in a Special note (and on a right-click), like the mini toolbar
/// in Word: Bold, Italic, Underline, Strikethrough, a highlighter with its colours and a text colour with its colours.
/// It only shows while the sheet is being edited; the bar never takes the keyboard focus, so the selection stays.
/// </summary>
public sealed class NoteFormatBar
{
    private readonly RichTextBox _box;
    private readonly Func<bool> _canEdit;
    private readonly Action _changed;
    private readonly Popup _popup;
    private readonly StackPanel _markRow, _colourRow;
    private readonly Border _markSwatch, _colourSwatch;
    private readonly ToggleButton _bold, _italic, _under, _strike;
    private string _markCode = "", _colourCode = "u";
    private bool _updating;
    private Window? _window;

    public Popup Popup => _popup;
    public bool IsOpen => _popup.IsOpen;
    /// <summary>The palette rows (for the self-test).</summary>
    public bool MarkPaletteOpen => _markRow.Visibility == Visibility.Visible;
    public bool ColourPaletteOpen => _colourRow.Visibility == Visibility.Visible;

    private static readonly Brush BarBg = Frozen(Color.FromRgb(0x24, 0x27, 0x2D)), BarLine = Frozen(Color.FromRgb(0x3C, 0x41, 0x4A)),
                                  Hover = Frozen(Color.FromRgb(0x3A, 0x3F, 0x48)), On = Frozen(Color.FromRgb(0x2F, 0x4F, 0x86)),
                                  Ink = Frozen(Color.FromRgb(0xF2, 0xF4, 0xF7)), Faint = Frozen(Color.FromRgb(0x9A, 0xA3, 0xB0));

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public NoteFormatBar(RichTextBox box, Func<bool> canEdit, Action changed)
    {
        _box = box; _canEdit = canEdit; _changed = changed;

        _bold = Toggle(new TextBlock { Text = "B", FontWeight = FontWeights.Bold, FontSize = 14 }, "Bold (Ctrl+B)", () => Toggle(TextElement.FontWeightProperty));
        _italic = Toggle(new TextBlock { Text = "I", FontStyle = FontStyles.Italic, FontFamily = new FontFamily("Georgia"), FontSize = 15 }, "Italic (Ctrl+I)",
                         () => Toggle(TextElement.FontStyleProperty));
        _under = Toggle(new TextBlock { Text = "U", TextDecorations = TextDecorations.Underline, FontSize = 14 }, "Underline (Ctrl+U)",
                        () => ToggleDecoration(TextDecorationLocation.Underline));
        _strike = Toggle(new TextBlock { Text = "ab", TextDecorations = TextDecorations.Strikethrough, FontSize = 13 }, "Strikethrough",
                         () => ToggleDecoration(TextDecorationLocation.Strikethrough));

        // highlighter: the pen applies the last colour, the arrow opens the colours
        _markSwatch = new Border { Width = 16, Height = 4, CornerRadius = new CornerRadius(1), Background = new SolidColorBrush(RichNote.Marker), Margin = new Thickness(0, 1, 0, 0) };
        var pen = new StackPanel { Children = { new TextBlock { Text = "\uE7E6", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center }, _markSwatch } };
        var markMain = Button(pen, "Highlight", () => SetMark(_markCode));
        var markMore = Arrow("Highlight colours", () => OpenRow(_markRow));

        // text colour: the A applies the last colour, the arrow opens the colours
        _colourSwatch = new Border { Width = 16, Height = 4, CornerRadius = new CornerRadius(1), Background = new SolidColorBrush(RichNote.ColourOf(_colourCode)), Margin = new Thickness(0, 1, 0, 0) };
        var a = new StackPanel { Children = { new TextBlock { Text = "A", FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -2, 0, -2) }, _colourSwatch } };
        var colourMain = Button(a, "Text colour", () => SetColour(_colourCode));
        var colourMore = Arrow("Text colours", () => OpenRow(_colourRow));

        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var e in new UIElement[] { _bold, _italic, _under, _strike, Divider(), markMain, markMore, Divider(), colourMain, colourMore }) tools.Children.Add(e);

        _markRow = Palette("Highlight", RichNote.MarkColours.Select(m => (m.Name, m.Colour, (Action)(() => { _markCode = m.Code; SetMark(m.Code); }))), "No highlight", () => SetMark(null));
        _colourRow = Palette("Text colour", RichNote.TextColours.Select(t => (t.Name, t.Colour, (Action)(() => { _colourCode = t.Code; SetColour(t.Code); }))), null, null);

        var bar = new Border
        {
            Background = BarBg, BorderBrush = BarLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(4),
            Margin = new Thickness(8, 4, 8, 10),
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.35, Direction = 270 },
            Child = new StackPanel { Children = { tools, _markRow, _colourRow } }
        };
        TextElement.SetForeground(bar, Ink);
        AutomationHelp(bar, "Note formatting");

        _popup = new Popup
        {
            Child = bar, AllowsTransparency = true, StaysOpen = true, Focusable = false, PlacementTarget = box,
            Placement = PlacementMode.Top, PopupAnimation = PopupAnimation.Fade
        };

        box.SelectionChanged += (_, _) => { if (_updating) return; if (_box.Selection.IsEmpty) Close(); else if (IsOpen) Sync(); };
        box.PreviewMouseLeftButtonUp += (_, _) => box.Dispatcher.BeginInvoke(() => { if (!_box.Selection.IsEmpty) Open(); });
        box.PreviewKeyUp += (_, e) => { if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && !_box.Selection.IsEmpty) Open(); else if (e.Key == Key.Escape) Close(); };
        box.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (!_canEdit()) return;
            e.Handled = true;                                     // the bar instead of the usual menu
            if (_box.Selection.IsEmpty && _box.GetPositionFromPoint(e.GetPosition(_box), true) is { } at) _box.CaretPosition = at;
            Open(force: true);
        };
        box.ContextMenuOpening += (_, e) => { if (_canEdit()) e.Handled = true; };
        box.LostKeyboardFocus += (_, _) => Close();
        box.Unloaded += (_, _) => { Close(); Unhook(); };
        box.IsVisibleChanged += (_, _) => { if (!_box.IsVisible) Close(); };
    }

    // ---------------------------------------------------------------- open / close
    /// <summary>Shows the bar over the selection (or the caret after a right-click).</summary>
    public void Open(bool force = false)
    {
        if (!_canEdit() || !_box.IsVisible || (!force && _box.Selection.IsEmpty)) { Close(); return; }
        var start = _box.Selection.Start.GetCharacterRect(LogicalDirection.Forward);
        var end = _box.Selection.End.GetCharacterRect(LogicalDirection.Backward);
        if (start.IsEmpty) start = new Rect(0, 0, 1, 16);
        var r = end.IsEmpty || end.Top > start.Top + 2 ? start : Rect.Union(start, end);   // over the first line of the selection
        _popup.PlacementRectangle = r;
        _markRow.Visibility = _colourRow.Visibility = Visibility.Collapsed;
        Sync();
        Hook();
        if (_popup.IsOpen) { _popup.HorizontalOffset += 0.01; _popup.HorizontalOffset = 0; }   // move with a new selection
        else _popup.IsOpen = true;
    }

    public void Close()
    {
        if (_popup.IsOpen) _popup.IsOpen = false;
    }

    private void Hook()
    {
        var w = Window.GetWindow(_box);
        if (w == _window) return;
        Unhook();
        _window = w;
        if (_window != null) { _window.LocationChanged += OnWindowMoved; _window.Deactivated += OnWindowMoved; _window.SizeChanged += OnWindowMoved; }
        for (DependencyObject? d = VisualTreeHelper.GetParent(_box); d != null; d = VisualTreeHelper.GetParent(d))
            if (d is ScrollViewer sv) { sv.ScrollChanged -= OnScroll; sv.ScrollChanged += OnScroll; }
    }

    private void Unhook()
    {
        if (_window != null) { _window.LocationChanged -= OnWindowMoved; _window.Deactivated -= OnWindowMoved; _window.SizeChanged -= OnWindowMoved; }
        _window = null;
    }

    private void OnWindowMoved(object? sender, EventArgs e) => Close();
    private void OnScroll(object? sender, ScrollChangedEventArgs e) { if (e.VerticalChange != 0 || e.HorizontalChange != 0) Close(); }

    private void OpenRow(StackPanel row)
    {
        var show = row.Visibility != Visibility.Visible;
        _markRow.Visibility = _colourRow.Visibility = Visibility.Collapsed;
        row.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The toggles show what the selection already has.</summary>
    private void Sync()
    {
        _updating = true;
        try
        {
            var sel = _box.Selection;
            _bold.IsChecked = sel.GetPropertyValue(TextElement.FontWeightProperty) is FontWeight w && w.ToOpenTypeWeight() >= FontWeights.Bold.ToOpenTypeWeight();
            _italic.IsChecked = sel.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle st && st == FontStyles.Italic;
            var deco = sel.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
            _under.IsChecked = deco?.Any(d => d.Location == TextDecorationLocation.Underline) == true;
            _strike.IsChecked = deco?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true;
            _markSwatch.Background = new SolidColorBrush(RichNote.MarkOf(_markCode));
            _colourSwatch.Background = new SolidColorBrush(RichNote.ColourOf(_colourCode));
        }
        finally { _updating = false; }
    }

    // ---------------------------------------------------------------- the formatting (applies to the selection, or to what is typed next)
    private void Apply(DependencyProperty p, object? value)
    {
        if (!_canEdit()) return;
        _updating = true;
        try { _box.Selection.ApplyPropertyValue(p, value); }
        finally { _updating = false; }
        _changed();
        Sync();
        if (!_box.IsKeyboardFocusWithin) _box.Focus();
    }

    private void Toggle(DependencyProperty p)
    {
        var sel = _box.Selection;
        if (p == TextElement.FontWeightProperty)
            Apply(p, sel.GetPropertyValue(p) is FontWeight w && w.ToOpenTypeWeight() >= FontWeights.Bold.ToOpenTypeWeight() ? FontWeights.SemiBold : FontWeights.Bold);
        else
            Apply(p, sel.GetPropertyValue(p) is FontStyle s && s == FontStyles.Italic ? FontStyles.Normal : FontStyles.Italic);
    }

    private void ToggleDecoration(TextDecorationLocation where)
    {
        var now = _box.Selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        bool under = now?.Any(d => d.Location == TextDecorationLocation.Underline) == true;
        bool strike = now?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true;
        if (where == TextDecorationLocation.Underline) under = !under; else strike = !strike;
        Apply(Inline.TextDecorationsProperty, RichNote.Decorations(under, strike) ?? new TextDecorationCollection());
    }

    /// <summary>Highlights the selection in a colour (null: takes the highlight off).</summary>
    public void SetMark(string? code)
    {
        Apply(TextElement.BackgroundProperty, code == null ? null : new SolidColorBrush(RichNote.MarkOf(code)));
        _markRow.Visibility = Visibility.Collapsed;
    }

    public void SetColour(string code)
    {
        Apply(TextElement.ForegroundProperty, new SolidColorBrush(RichNote.ColourOf(code)));
        _colourRow.Visibility = Visibility.Collapsed;
    }

    public void Bold() => Toggle(TextElement.FontWeightProperty);
    public void Italic() => Toggle(TextElement.FontStyleProperty);
    public void Underline() => ToggleDecoration(TextDecorationLocation.Underline);
    public void Strike() => ToggleDecoration(TextDecorationLocation.Strikethrough);
    public void ShowMarkColours() => OpenRow(_markRow);

    // ---------------------------------------------------------------- the parts of the bar
    private static ControlTemplate ButtonTemplate(Type t)
    {
        var tpl = new ControlTemplate(t);
        var bd = new FrameworkElementFactory(typeof(Border), "Bd");
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        tpl.VisualTree = bd;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, Hover, "Bd"));
        tpl.Triggers.Add(hover);
        if (t == typeof(ToggleButton))
        {
            var on = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            on.Setters.Add(new Setter(Border.BackgroundProperty, On, "Bd"));
            tpl.Triggers.Add(on);
        }
        return tpl;
    }

    private static readonly ControlTemplate PlainTpl = ButtonTemplate(typeof(Button)), ToggleTpl = ButtonTemplate(typeof(ToggleButton));

    private static void Common(Control c, string tip)
    {
        c.Focusable = false; c.Cursor = Cursors.Hand; c.ToolTip = tip; c.Foreground = Ink;
        c.MinWidth = 30; c.Height = 30; c.Padding = new Thickness(6, 0, 6, 0); c.Margin = new Thickness(1, 0, 1, 0);
        AutomationHelp(c, tip);
    }

    private ToggleButton Toggle(object content, string tip, Action click)
    {
        var b = new ToggleButton { Content = content, Template = ToggleTpl };
        Common(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    private static Button Button(object content, string tip, Action click)
    {
        var b = new Button { Content = content, Template = PlainTpl };
        Common(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    private static Button Arrow(string tip, Action click)
    {
        var b = Button(new TextBlock { Text = "\uE70D", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 9, Foreground = Faint }, tip, click);
        b.MinWidth = 16; b.Padding = new Thickness(2, 0, 2, 0); b.Margin = new Thickness(-1, 0, 1, 0);
        return b;
    }

    private static Border Divider() => new() { Width = 1, Margin = new Thickness(4, 6, 4, 6), Background = BarLine };

    private static StackPanel Palette(string title, IEnumerable<(string Name, Color Colour, Action Pick)> items, string? noneText, Action? none)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 6, 4, 2), Visibility = Visibility.Collapsed };
        row.Children.Add(new TextBlock { Text = title, Foreground = Faint, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        foreach (var (name, colour, pick) in items)
        {
            var dot = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(colour), BorderBrush = BarLine, BorderThickness = new Thickness(1) };
            var b = Button(dot, name, pick);
            b.MinWidth = 26; b.Height = 26; b.Padding = new Thickness(2);
            row.Children.Add(b);
        }
        if (noneText != null && none != null)
        {
            var b = Button(new TextBlock { Text = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, Foreground = Faint }, noneText, none);
            b.MinWidth = 26; b.Height = 26;
            row.Children.Add(b);
        }
        return row;
    }

    private static void AutomationHelp(DependencyObject d, string name) => System.Windows.Automation.AutomationProperties.SetName(d, name);
}
