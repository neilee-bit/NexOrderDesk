using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
namespace NexOrderDesk.Views;

/// <summary>Add / edit / reorder / delete the order types of the New Order menu, with live theme-colour preview.</summary>
public partial class OrderTypesWindow : Window
{
    private readonly SettingsService _s = SettingsService.Instance;
    private bool _loading = true;
    private readonly List<RadioButton> _iconButtons = new();
    private Dictionary<string, string> _before = new();
    // 1.0.3 the window edits copies; nothing changes on the sheets until Save
    private readonly System.Collections.ObjectModel.ObservableCollection<OrderTypeDef> _work;
    private bool _dirty, _saved, _closingAsked;

    public OrderTypesWindow()
    {
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        _work = new(_s.OrderTypes.Select(t => t.Copy()));
        Palette.ItemsSource = ColorMath.Presets;
        foreach (var key in OrderIcons.Keys)
        {
            var rb = new RadioButton
            {
                Style = (Style)Resources["ChoiceToggle"], GroupName = "Icon", Tag = key, Width = 38, Height = 34, Padding = new Thickness(0),
                ToolTip = OrderIcons.Title(key), Margin = new Thickness(0, 0, 5, 5),
                Content = new Viewbox { Width = 20, Height = 20, Child = IconPath(key) }
            };
            rb.Checked += (s, e) => { if (!_loading && Current is { } t) IconUpload.Clear(t, keepOld: true); OnFieldChanged(s, e); };   // built-in icon chosen
            _iconButtons.Add(rb); IconRow.Children.Add(rb);
        }
        TypeList.ItemsSource = _work;
        _before = Services.CentralSync.Snapshot();          // 1.0.1 only what changes here is shared
        _loading = false;
        TypeList.SelectedIndex = _work.Count > 0 ? 0 : -1;
        if (_work.Count == 0) Editor.IsEnabled = false;
    }

    private OrderTypeDef? Current => TypeList.SelectedItem as OrderTypeDef;

    private void OnTypeSelected(object sender, SelectionChangedEventArgs e)
    {
        var t = Current;
        Editor.IsEnabled = t != null;
        if (t == null) return;
        _loading = true;
        NameBox.Text = t.Name;
        TitleBox.Text = t.SheetTitle;
        LayoutTops.IsChecked = t.Layout == SheetLayout.Tops;
        LayoutBottoms.IsChecked = t.Layout == SheetLayout.Bottoms;
        LayoutFlags.IsChecked = t.Layout == SheetLayout.Flags;
        LayoutDtf.IsChecked = t.Layout == SheetLayout.Dtf;
        LayoutJacket.IsChecked = t.Layout == SheetLayout.Jacket;
        foreach (var rb in _iconButtons) if (t.HasIconImage) rb.IsChecked = false;
        foreach (var rb in _iconButtons) rb.IsChecked = (string)rb.Tag == t.IconKey;
        HexBox.Text = t.AccentHex;
        _loading = false;
        RefreshPreview();
    }

    /// <summary>Every field applies to the working copy of the selected type (Save puts it on the sheets).</summary>
    private void OnFieldChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || Current is not { } t) return;
        if (NameBox.Text.Trim().Length > 0) t.Name = NameBox.Text.Trim();
        if (TitleBox.Text.Trim().Length > 0) t.SheetTitle = TitleBox.Text.Trim();
        t.Layout = LayoutBottoms.IsChecked == true ? SheetLayout.Bottoms
                 : LayoutFlags.IsChecked == true ? SheetLayout.Flags
                 : LayoutDtf.IsChecked == true ? SheetLayout.Dtf
                 : LayoutJacket.IsChecked == true ? SheetLayout.Jacket
                 : SheetLayout.Tops;
        var icon = t.HasIconImage ? null : _iconButtons.FirstOrDefault(b => b.IsChecked == true);
        if (icon != null) t.IconKey = (string)icon.Tag;
        var hex = ColorMath.NormalizeHex(HexBox.Text);
        if (hex != null) t.AccentHex = hex;                // 1.0.3 the open sheets change only after Save
        RefreshPreview();
        MarkDirty();
    }

    private void RefreshPreview()
    {
        if (Current is not { } t) return;
        var hex = ColorMath.NormalizeHex(HexBox.Text) ?? t.AccentHex;
        Preview.Background = ColorMath.Brush(hex);
        Swatch.Background = ColorMath.Brush(hex);
        // the banner is the order sheet's colour: dark or white text, as on the sheet (not the app's day / night)
        var ink = ColorMath.Brush(ColorMath.TextOn(ColorMath.Parse(hex)));
        PreviewTitle.Foreground = ink; PreviewIcon.Fill = ink;
        PreviewTitle.Text = string.IsNullOrWhiteSpace(TitleBox.Text) ? t.SheetTitle : TitleBox.Text.Trim().ToUpperInvariant();
        PreviewIcon.Data = t.Icon;
        PreviewImage.Source = t.IconImage;
        PreviewIcon.Visibility = t.HasIconImage ? Visibility.Collapsed : Visibility.Visible;
        ClearIconBtn.IsEnabled = t.HasIconImage;
    }

    private void OnUploadIcon(object sender, RoutedEventArgs e)
    {
        if (Current is not { } t) return;
        if (!IconUpload.Choose(t, this, keepOld: true)) return;
        _loading = true; foreach (var rb in _iconButtons) rb.IsChecked = false; _loading = false;
        MarkDirty(); RefreshPreview();
    }

    private void OnClearIcon(object sender, RoutedEventArgs e)
    {
        if (Current is not { } t) return;
        IconUpload.Clear(t, keepOld: true);
        _loading = true; foreach (var rb in _iconButtons) rb.IsChecked = (string)rb.Tag == t.IconKey; _loading = false;
        MarkDirty(); RefreshPreview();
    }

    private void OnPaletteClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string hex) HexBox.Text = hex;
    }

    private void OnNew(object sender, RoutedEventArgs e)
    {
        var used = _work.Select(t => t.AccentHex).ToHashSet();
        var color = ColorMath.Presets.FirstOrDefault(p => !used.Contains(p)) ?? "#00A6A6";
        var t = new OrderTypeDef(Guid.NewGuid().ToString("N"), "New Order Type", "NEW ORDER SPECIFICATION SHEET", color, SheetLayout.Tops, "tshirt");
        _work.Add(t);
        MarkDirty();
        TypeList.SelectedItem = t;
        TypeList.ScrollIntoView(t);
        NameBox.Focus(); NameBox.SelectAll();
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (Current is not { } t) return;
        if (_work.Count <= 1) { MessageBox.Show(this, "At least one order type must stay in the list.", "Order types"); return; }
        if (MessageBox.Show(this, $"Delete the order type \"{t.Name}\"?\nOpen orders of this type stay open.", "Delete order type",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        int i = _work.IndexOf(t);
        _work.Remove(t);
        MarkDirty();
        TypeList.SelectedIndex = Math.Min(i, _work.Count - 1);
    }

    private void Move(int delta)
    {
        int i = TypeList.SelectedIndex, j = i + delta;
        if (i < 0 || j < 0 || j >= _work.Count) return;
        _work.Move(i, j);
        MarkDirty();
        TypeList.SelectedIndex = j;
    }
    private void OnUp(object sender, RoutedEventArgs e) => Move(-1);
    private void OnDown(object sender, RoutedEventArgs e) => Move(1);
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void MarkDirty()
    {
        _dirty = _work.Count != _s.OrderTypes.Count || _work.Where((t, i) => t.Id != _s.OrderTypes[i].Id || t.DiffersFrom(_s.OrderTypes[i])).Any();
        SaveButton.IsEnabled = _dirty;
        UnsavedText.Visibility = _dirty ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>1.0.3 Save: the edited copies become the order types (open sheets and every PC get them).</summary>
    internal void OnSave(object? sender, RoutedEventArgs? e)
    {
        var live = _s.OrderTypes;
        foreach (var w in _work)
        {
            var l = live.FirstOrDefault(x => x.Id == w.Id);
            if (l == null) live.Add(w.Copy()); else if (l.DiffersFrom(w)) l.CopyFrom(w);
        }
        foreach (var gone in live.Where(l => _work.All(w => w.Id != l.Id)).ToList()) live.Remove(gone);
        for (int i = 0; i < _work.Count; i++)
        {
            int at = live.IndexOf(live.First(x => x.Id == _work[i].Id));
            if (at != i) live.Move(at, i);
        }
        _s.Save();
        _saved = true;
        MarkDirty();
        if (Owner?.DataContext is ViewModels.MainViewModel { SelectedTab: { } open }) ThemeService.Apply(open.AccentHex);
    }

    /// <summary>1.0.3 closing with changes that are not saved asks first.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_dirty || _closingAsked) return;
        var r = MessageBox.Show(this, "Save the changes to the order types?\n\nYes: save them.  No: close without saving (nothing changes).",
                                "Order types & theme colours", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (r == MessageBoxResult.Cancel) { e.Cancel = true; return; }
        if (r == MessageBoxResult.Yes) OnSave(null, null);
        _closingAsked = true;
    }

    /// <summary>For the self-test: close without the question.</summary>
    internal void DiscardAndClose() { _closingAsked = true; Close(); }
    internal System.Collections.ObjectModel.ObservableCollection<OrderTypeDef> WorkTypes => _work;
    internal bool IsDirty => _dirty;

    /// <summary>
    /// v0.7.3 closing the window shares the order types with every PC. 1.0.1 only the ones added or changed here (name, sheet
    /// title, colour, layout, icon) - so an older copy on this PC never overwrites someone else's newer change - by anyone who
    /// can make order sheets.
    /// </summary>
    protected override void OnClosed(EventArgs e) { base.OnClosed(e); if (_saved) _ = Services.CentralSync.ShareOrderTypesAsync(_before); }

    /// <summary>v0.7.1 the icon in the text colour of the theme.</summary>
    private static System.Windows.Shapes.Path IconPath(string key)
    {
        var p = new System.Windows.Shapes.Path { Data = OrderIcons.Get(key) };
        p.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "ShellText");
        return p;
    }
}
