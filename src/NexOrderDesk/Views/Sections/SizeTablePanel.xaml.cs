using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
namespace NexOrderDesk.Views.Sections;

/// <summary>The size table. v0.6: the arrow keys (and Enter) move between the quantity cells like a spreadsheet.</summary>
public partial class SizeTablePanel : UserControl
{
    public SizeTablePanel()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not TextBox { Tag: "qty" } box || Keyboard.Modifiers != ModifierKeys.None) return;
        // left / right only leave the cell when the caret is already at that end (or everything is selected)
        bool all = box.SelectionLength == box.Text.Length && box.Text.Length > 0;
        var dir = e.Key switch
        {
            Key.Up => new Vector(0, -1),
            Key.Down or Key.Enter => new Vector(0, 1),
            Key.Left when all || box.CaretIndex == 0 => new Vector(-1, 0),
            Key.Right when all || box.CaretIndex == box.Text.Length => new Vector(1, 0),
            _ => default
        };
        if (dir == default) return;
        var next = Neighbour(box, dir);
        if (next == null) return;
        e.Handled = true;
        next.Focus();
        next.SelectAll();
    }

    /// <summary>The nearest visible quantity cell in the direction (same column / row first).</summary>
    internal TextBox? Neighbour(TextBox from, Vector dir)
    {
        var origin = Centre(from);
        TextBox? best = null; double bestScore = double.MaxValue;
        foreach (var t in Cells(this))
        {
            if (t == from || !t.IsVisible || !t.IsEnabled || t.IsReadOnly) continue;
            var d = Centre(t) - origin;
            double along = d.X * dir.X + d.Y * dir.Y;              // distance in the direction
            double across = Math.Abs(d.X * dir.Y) + Math.Abs(d.Y * dir.X);
            if (along < 2) continue;
            double score = along + across * 4;                     // stay in the same column / row
            if (score < bestScore) { bestScore = score; best = t; }
        }
        return best;
    }

    private Point Centre(FrameworkElement fe) =>
        fe.TransformToAncestor(this).Transform(new Point(fe.ActualWidth / 2, fe.ActualHeight / 2));

    internal static IEnumerable<TextBox> Cells(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is TextBox { Tag: "qty" } t) yield return t;
            else foreach (var x in Cells(c)) yield return x;
        }
    }
}

/// <summary>v0.6.11 size rows and the "KIDS (L/S)" heading row in the same column.</summary>
public sealed class SizeRowSelector : DataTemplateSelector
{
    public DataTemplate? Row { get; set; }
    public DataTemplate? Header { get; set; }
    public override DataTemplate? SelectTemplate(object item, DependencyObject container) =>
        item is NexOrderDesk.Models.SizeSubHeader ? Header : Row;
}
