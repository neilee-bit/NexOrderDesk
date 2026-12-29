using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0.3 "Copy from sheets" (Admin > Users): on a sheet that is only being looked at (not edited), the text can be selected and
/// copied (Ctrl+C) and a picture can be copied or saved (right-click) - but nothing can be changed: typing, pasting, buttons,
/// lists and tick boxes do nothing. Attached to the root of the order sheet.
/// </summary>
public static class CopyGuard
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached(
        "IsOn", typeof(bool), typeof(CopyGuard), new PropertyMetadata(false, OnChanged));
    public static bool GetIsOn(DependencyObject d) => (bool)d.GetValue(IsOnProperty);
    public static void SetIsOn(DependencyObject d, bool v) => d.SetValue(IsOnProperty, v);

    /// <summary>The text boxes made read-only here (given back when the sheet is edited again).</summary>
    private static readonly List<WeakReference<TextBoxBase>> Made = new();

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || e.NewValue is not true) return;
        fe.PreviewMouseDown += OnMouseDown;
        fe.PreviewMouseRightButtonUp += OnRightUp;
        fe.PreviewKeyDown += OnKeyDown;
        fe.PreviewTextInput += (_, a) => { if (Active(fe)) a.Handled = true; };
        fe.PreviewDragOver += (_, a) => { if (Active(fe)) { a.Effects = DragDropEffects.None; a.Handled = true; } };
        fe.PreviewDrop += (_, a) => { if (Active(fe)) a.Handled = true; };
        DataObject.AddPastingHandler(fe, (_, a) => { if (Active(fe)) a.CancelCommand(); });
        fe.DataContextChanged += (_, a) =>
        {
            if (a.OldValue is OrderViewModel o) o.PropertyChanged -= OnVm;
            if (a.NewValue is OrderViewModel n) n.PropertyChanged += OnVm;
        };
        if (fe.DataContext is OrderViewModel vm) vm.PropertyChanged += OnVm;
    }

    /// <summary>True while the sheet is only looked at and this user may copy from it.</summary>
    internal static bool Active(FrameworkElement fe) => fe.DataContext is OrderViewModel { IsEditable: false, CopyAllowed: true };

    private static void OnVm(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OrderViewModel.IsEditable) || sender is not OrderViewModel { IsEditable: true }) return;
        foreach (var w in Made.ToList())
        {
            Made.Remove(w);
            if (w.TryGetTarget(out var tb) && BindingOperations.GetBindingExpression(tb, TextBoxBase.IsReadOnlyProperty) == null)
                tb.ClearValue(TextBoxBase.IsReadOnlyProperty);
        }
    }

    private static void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || !Active(fe) || e.OriginalSource is not DependencyObject src) return;
        if (Up<TextBoxBase>(src) is { } tb)
        {
            // a text: it can be selected (and copied), never typed in
            if (!tb.IsReadOnly) { tb.SetCurrentValue(TextBoxBase.IsReadOnlyProperty, true); Made.Add(new WeakReference<TextBoxBase>(tb)); }
            return;
        }
        if (e.ChangedButton == MouseButton.Right && PictureAt(src) != null) return;      // the picture menu comes on release
        if (Up<ScrollBar>(src) != null) return;                                          // scrolling stays
        e.Handled = true;                                                                // buttons, lists, tick boxes: nothing
    }

    private static void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not FrameworkElement fe || !Active(fe)) return;
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool allowed = ctrl && key is Key.C or Key.A or Key.Insert
                       || key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown
                              or Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.Tab or Key.Escape;
        if (!allowed) e.Handled = true;
    }

    private static void OnRightUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || !Active(fe) || e.OriginalSource is not DependencyObject src) return;
        if (PictureAt(src) is not { } pic) return;
        e.Handled = true;
        var menu = new ContextMenu();
        var copy = new MenuItem { Header = "Copy picture" };
        copy.Click += (_, _) => { try { Clipboard.SetImage(pic); } catch (Exception ex) { MessageBox.Show(ex.Message, "Copy picture"); } };
        var save = new MenuItem { Header = "Save picture…" };
        save.Click += (_, _) => Save(pic);
        menu.Items.Add(copy); menu.Items.Add(save);
        menu.PlacementTarget = fe; menu.IsOpen = true;
    }

    /// <summary>The whole picture under the mouse (an artwork or photo on the sheet), or null.</summary>
    internal static BitmapSource? PictureAt(DependencyObject? d)
    {
        for (; d != null; d = Parent(d))
        {
            var brush = d switch
            {
                Image img => img.Source,
                Border b when b.Background is ImageBrush ib => ib.ImageSource,
                Shape s when s.Fill is ImageBrush ib => ib.ImageSource,
                Panel p when p.Background is ImageBrush ib => ib.ImageSource,
                _ => null
            };
            if (brush is BitmapSource bs) return bs;
        }
        return null;
    }

    private static void Save(BitmapSource pic)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "PNG picture|*.png|JPEG picture|*.jpg", FileName = "picture.png", Title = "Save picture" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            BitmapEncoder enc = dlg.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? new JpegBitmapEncoder { QualityLevel = 95 } : new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(pic));
            using var f = System.IO.File.Create(dlg.FileName);
            enc.Save(f);
        }
        catch (Exception ex) { MessageBox.Show("The picture could not be saved: " + ex.Message, "Save picture"); }
    }

    private static T? Up<T>(DependencyObject? d) where T : DependencyObject
    {
        for (; d != null; d = Parent(d)) if (d is T t) return t;
        return null;
    }

    /// <summary>1.0.3 the nearest Visual (a Run or other text piece gives its TextBlock) - safe for IsAncestorOf / ContainerFromElement.</summary>
    public static DependencyObject? VisualOf(object? o)
    {
        var d = o as DependencyObject;
        while (d != null && d is not (Visual or System.Windows.Media.Media3D.Visual3D)) d = Parent(d);
        return d;
    }

    /// <summary>1.0.3 a safe walk up: text pieces (Run, Hyperlink) are not in the visual tree.</summary>
    internal static DependencyObject? Parent(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d)
        : d is FrameworkContentElement fce ? fce.Parent
        : LogicalTreeHelper.GetParent(d);
}
