using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.6.15 drag and drop with motion: holding a card lifts it (it grows a little, tilts and casts a shadow) and it follows
/// the pointer; the column under it lights up and a line shows where it will land; on drop it glides into its new place,
/// and if the drag is cancelled it glides back. With Windows animations turned off everything happens at once.
/// v0.6.12 Tasks board. A card is dragged to another column (or to another place in its column); a click opens its
/// details; right-click moves it with the keyboard-friendly menu. The view opens the New task / Edit task window and
/// saves the export.
/// </summary>
public partial class TasksView : UserControl
{
    private Point _downAt;
    private TaskItem? _pressed;
    private bool _dragged;
    private TasksViewModel? _vm;
    private Point _grab;                 // where on the card it was held
    private FrameworkElement? _pressedCard;
    private DragGhost? _ghost;
    private DropSlot? _slot;
    private bool _dropped;

    public TasksView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as TasksViewModel);
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => Attach(DataContext as TasksViewModel);
    }

    private void Attach(TasksViewModel? vm)
    {
        if (_vm == vm) return;
        if (_vm != null) { _vm.EditRequested -= OnEdit; _vm.ExportRequested -= OnExport; }
        _vm = vm;
        if (_vm != null) { _vm.EditRequested += OnEdit; _vm.ExportRequested += OnExport; }
    }

    private TasksViewModel? Vm => DataContext as TasksViewModel;

    // ------------------------------------------------------------------ cards: click or drag
    private void OnCardDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindUp<Button>(d) != null) return;    // the Approve button
        _downAt = e.GetPosition(this);
        _pressed = (sender as FrameworkElement)?.Tag as TaskItem;
        _pressedCard = sender as FrameworkElement;
        if (_pressedCard != null) _grab = e.GetPosition(_pressedCard);
        _dragged = false;
        if (_pressedCard != null) Press(_pressedCard, true);
    }

    private void OnCardMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressed == null || _dragged || sender is not FrameworkElement card) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _downAt.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - _downAt.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        if (!_pressed.CanMove) return;
        _dragged = true;
        var item = _pressed;
        Press(card, false);
        StartGhost(card, e.GetPosition(Root));
        item.IsDragging = true;
        _dropped = false;
        card.GiveFeedback += OnGiveFeedback;
        try { DragDrop.DoDragDrop(card, new DataObject(typeof(TaskItem), item), DragDropEffects.Move); }
        finally
        {
            card.GiveFeedback -= OnGiveFeedback;
            if (Vm is { } vm) foreach (var c in vm.Columns) c.IsDropTarget = false;
            HideSlot();
            if (!_dropped) SnapBack(item, card);                 // cancelled (Esc or dropped outside a column): glide back
            _pressed = null; _pressedCard = null;
        }
    }

    private void OnCardUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressedCard != null) Press(_pressedCard, false);
        if (!_dragged && (sender as FrameworkElement)?.Tag is TaskItem t && _pressed == t) Vm?.OpenCommand.Execute(t);
        _pressed = null; _pressedCard = null;
    }

    private static void OnGiveFeedback(object sender, GiveFeedbackEventArgs e)
    {
        e.UseDefaultCursors = false;
        Mouse.SetCursor(e.Effects.HasFlag(DragDropEffects.Move) ? Cursors.Hand : Cursors.No);
        e.Handled = true;
    }

    private void OnCardMenu(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is TaskItem t) { ShowMoveMenu(sender as FrameworkElement, t); e.Handled = true; }
    }

    private void OnRowMenu(object sender, MouseButtonEventArgs e) => OnCardMenu(sender, e);

    private void OnMoveMenu(object sender, RoutedEventArgs e)
    {
        if (Vm?.Selected is { } t) ShowMoveMenu(sender as FrameworkElement, t);
    }

    private void ShowMoveMenu(FrameworkElement? anchor, TaskItem t)
    {
        if (anchor == null || Vm is not { } vm || !t.CanMove) return;
        var choices = vm.Columns.Select(c => new MenuChoice(c.Key, "Move to " + c.Name, c.Key == t.Status ? "" : "")).ToList();
        OptionsMenu.Show(anchor, choices, t.Status, async k => { if (k != t.Status) await vm.MoveAsync(t, k, null, ask: false); });
    }

    // ------------------------------------------------------------------ the whole page: the ghost follows the pointer
    private void OnRootPreviewDragOver(object sender, DragEventArgs e)
    {
        _ghost?.MoveTo(e.GetPosition(Root));
    }

    private void OnRootDragOver(object sender, DragEventArgs e)
    {
        // not over a column: nothing to drop on
        e.Effects = DragDropEffects.None;
        if (Vm is { } vm) foreach (var c in vm.Columns) c.IsDropTarget = false;
        HideSlot();
        e.Handled = true;
    }

    private void OnRootDrop(object sender, DragEventArgs e) => e.Handled = true;

    // ------------------------------------------------------------------ columns: drop
    private static TaskColumn? ColumnOf(object sender) => (sender as FrameworkElement)?.Tag as TaskColumn;

    private void OnColumnDragOver(object sender, DragEventArgs e)
    {
        var col = ColumnOf(sender);
        var item = e.Data.GetData(typeof(TaskItem)) as TaskItem;
        e.Effects = col != null && item != null ? DragDropEffects.Move : DragDropEffects.None;
        if (Vm is { } vm) foreach (var c in vm.Columns) c.IsDropTarget = c == col && item != null;
        if (col != null && item != null && sender is FrameworkElement fe) ShowSlot(fe, col, DropIndex(fe, col, e));
        e.Handled = true;
    }

    private void OnColumnDragLeave(object sender, DragEventArgs e)
    {
        if (ColumnOf(sender) is { } col && sender is FrameworkElement fe)
        {
            var p = e.GetPosition(fe);
            if (p.X < 0 || p.Y < 0 || p.X > fe.ActualWidth || p.Y > fe.ActualHeight) { col.IsDropTarget = false; HideSlot(); }
        }
    }

    private async void OnColumnDrop(object sender, DragEventArgs e)
    {
        if (Vm is not { } vm || ColumnOf(sender) is not { } col || e.Data.GetData(typeof(TaskItem)) is not TaskItem item) return;
        foreach (var c in vm.Columns) c.IsDropTarget = false;
        e.Handled = true;
        _dropped = true;
        HideSlot();
        int index = DropIndex(sender as FrameworkElement, col, e);
        var ghost = _ghost;
        bool moved = false;
        try { moved = await vm.MoveAsync(item, col.Key, index); }
        finally
        {
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);   // the columns are laid out again
            var target = moved ? CardOf(item) : null;
            if (target != null) Land(ghost, item, target, true);
            else if (CardOf(item) is { } home) Land(ghost, item, home, false);
            else EndGhost(ghost, item);
        }
    }

    // ------------------------------------------------------------------ motion
    internal static bool Reduced => !SystemParameters.ClientAreaAnimation || SelfTest.IsRunning;
    private static Duration Ms(int ms) => new(TimeSpan.FromMilliseconds(Reduced ? 0 : ms));

    private static DoubleAnimation To(double to, int ms, bool easeIn = false)
        => new(to, Ms(ms)) { EasingFunction = new CubicEase { EasingMode = easeIn ? EasingMode.EaseIn : EasingMode.EaseOut } };

    /// <summary>Holding a card presses it in a little (the first touch of the lift).</summary>
    private static void Press(FrameworkElement card, bool down)
    {
        if (card.RenderTransform is not ScaleTransform st || st.IsFrozen) return;
        st.BeginAnimation(ScaleTransform.ScaleXProperty, To(down ? 0.98 : 1, 100));
        st.BeginAnimation(ScaleTransform.ScaleYProperty, To(down ? 0.98 : 1, 100));
    }

    private void StartGhost(FrameworkElement card, Point at)
    {
        EndGhost(_ghost, null);
        var layer = AdornerLayer.GetAdornerLayer(Root);
        if (layer == null) return;
        _ghost = new DragGhost(Root, card, _grab);
        layer.Add(_ghost);
        _ghost.MoveTo(at);
        _ghost.Lift();
    }

    /// <summary>The ghost glides onto the card in its new place (or back home), then the card shows again.</summary>
    private void Land(DragGhost? ghost, TaskItem item, FrameworkElement target, bool newPlace)
    {
        if (ghost == null) { item.IsDragging = false; return; }
        var p = target.TranslatePoint(new Point(), Root);
        ghost.Settle(p, 200, () =>
        {
            item.IsDragging = false;
            AdornerLayer.GetAdornerLayer(Root)?.Remove(ghost);
            if (_ghost == ghost) _ghost = null;
            if (newPlace && target.RenderTransform is ScaleTransform st && !st.IsFrozen)
            {
                // a small settle so the eye catches where it landed
                st.ScaleX = st.ScaleY = 1.03;
                st.BeginAnimation(ScaleTransform.ScaleXProperty, To(1, 150));
                st.BeginAnimation(ScaleTransform.ScaleYProperty, To(1, 150));
            }
        });
    }

    private void SnapBack(TaskItem item, FrameworkElement card)
    {
        var home = card.IsLoaded && PresentationSource.FromVisual(card) != null ? card : CardOf(item);
        if (home != null) Land(_ghost, item, home, false); else EndGhost(_ghost, item);
    }

    private void EndGhost(DragGhost? ghost, TaskItem? item)
    {
        if (item != null) item.IsDragging = false;
        if (ghost == null) return;
        ghost.FadeOut(150, () => { AdornerLayer.GetAdornerLayer(Root)?.Remove(ghost); });
        if (_ghost == ghost) _ghost = null;
    }

    private FrameworkElement? CardOf(TaskItem item)
    {
        Board.UpdateLayout();
        return FindAll<Border>(Board).FirstOrDefault(b => b.Tag == item && b.IsVisible && b.ActualHeight > 0);
    }

    /// <summary>A line between the cards where the dragged card will go.</summary>
    private void ShowSlot(FrameworkElement column, TaskColumn col, int index)
    {
        var layer = AdornerLayer.GetAdornerLayer(Root);
        if (layer == null) return;
        if (_slot == null) { _slot = new DropSlot(Root); layer.Add(_slot); }
        var cards = FindAll<Border>(column).Where(b => b.Tag is TaskItem t && col.Items.Contains(t) && !t.IsDragging && b.ActualHeight > 0).ToList();
        var colAt = column.TranslatePoint(new Point(), Root);
        double y;
        if (index < cards.Count) y = cards[index].TranslatePoint(new Point(), Root).Y - 5;
        else if (cards.Count > 0) { var last = cards[^1]; y = last.TranslatePoint(new Point(0, last.ActualHeight), Root).Y + 3; }
        else y = colAt.Y + 44;
        _slot.Place(new Rect(colAt.X + 12, y - 1.5, Math.Max(10, column.ActualWidth - 24), 3));
    }

    private void HideSlot()
    {
        if (_slot == null) return;
        AdornerLayer.GetAdornerLayer(Root)?.Remove(_slot);
        _slot = null;
    }

    /// <summary>Where in the column the card was dropped: before the first card whose middle is below the mouse.</summary>
    private static int DropIndex(FrameworkElement? column, TaskColumn col, DragEventArgs e)
    {
        if (column == null) return 0;
        var cards = FindAll<Border>(column).Where(b => b.Tag is TaskItem t && col.Items.Contains(t) && !t.IsDragging).ToList();
        int i = 0;
        foreach (var b in cards)
        {
            var p = e.GetPosition(b);
            if (p.Y < b.ActualHeight / 2) return i;
            i++;
        }
        return i;
    }

    // ------------------------------------------------------------------ toolbar menus
    private void OnCategoryMenu(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || sender is not FrameworkElement fe) return;
        var choices = new List<MenuChoice> { new("", "All categories", ""), new("-", "") };
        choices.AddRange(vm.Categories.OrderBy(c => c).Select(c => new MenuChoice(c, c, "")));
        OptionsMenu.Show(fe, choices, vm.Category, k => vm.Category = k);
    }

    private void OnPriorityMenu(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || sender is not FrameworkElement fe) return;
        var choices = new List<MenuChoice> { new("", "All priorities", ""), new("-", "") };
        choices.AddRange(TasksViewModel.Priorities.Select(p => new MenuChoice(p, TasksViewModel.PriorityName(p), "")));
        OptionsMenu.Show(fe, choices, vm.Priority, k => vm.Priority = k);
    }

    private void OnSortMenu(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || sender is not FrameworkElement fe) return;
        OptionsMenu.Show(fe, TasksViewModel.SortChoices, vm.SortKey, k => vm.SortKey = k,
            new (string, bool, Action<bool>)[] { ("Reverse order", vm.SortDescending, on => vm.SortDescending = on) });
    }

    private void OnMoreMenu(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || sender is not FrameworkElement fe) return;
        OptionsMenu.Show(fe, new[] { new MenuChoice("refresh", "Refresh", "") }, "", async _ => await vm.LoadAsync(),
            new (string, bool, Action<bool>)[] { ("Ask before moving a card", vm.ConfirmMoves, on => vm.ConfirmMoves = on) });
    }

    // ------------------------------------------------------------------ new / edit, export
    private void OnEdit(TaskItem? t)
    {
        if (Vm is not { } vm) return;
        TaskEditWindow.Show(Window.GetWindow(this), vm, t);
    }

    private void OnExport()
    {
        if (Vm is not { } vm) return;
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = $"PromoSys tasks {DateTime.Now:yyyy-MM-dd}.xlsx" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            vm.ExportExcel(dlg.FileName);
            vm.Status = $"✔  {vm.Items.Count} tasks saved to {Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex) { vm.Status = "⚠  " + ex.Message; }
    }

    // ------------------------------------------------------------------ helpers
    private static T? FindUp<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var stack = new Stack<DependencyObject>(); stack.Push(root);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            if (d is T t) yield return t;
            for (int i = VisualTreeHelper.GetChildrenCount(d) - 1; i >= 0; i--) stack.Push(VisualTreeHelper.GetChild(d, i));
        }
    }
}

/// <summary>v0.6.15 the lifted copy of a card that follows the pointer while it is dragged.</summary>
internal sealed class DragGhost : Adorner
{
    private readonly Border _box;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly RotateTransform _rotate = new(0);
    private readonly TranslateTransform _move = new();
    private readonly DropShadowEffect _shadow = new() { BlurRadius = 6, ShadowDepth = 1, Direction = 270, Opacity = 0.12, Color = Colors.Black };
    private readonly Point _grab;

    public DragGhost(UIElement root, FrameworkElement card, Point grab) : base(root)
    {
        IsHitTestVisible = false;
        _grab = grab;
        double w = Math.Max(1, card.ActualWidth), h = Math.Max(1, card.ActualHeight);
        // a picture of the card as it is now (before it fades in its column)
        var dpi = VisualTreeHelper.GetDpi(card);
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * dpi.DpiScaleX), (int)Math.Ceiling(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawRectangle(new VisualBrush(card) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
        bmp.Render(dv); bmp.Freeze();
        _box = new Border
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(10),
            Background = new ImageBrush(bmp) { Stretch = Stretch.Fill },
            Effect = _shadow,
            RenderTransformOrigin = new Point(Math.Clamp(grab.X / w, 0, 1), Math.Clamp(grab.Y / h, 0, 1)),
        };
        var g = new TransformGroup();
        g.Children.Add(_scale); g.Children.Add(_rotate); g.Children.Add(_move);
        _box.RenderTransform = g;
        AddVisualChild(_box);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _box;
    protected override Size MeasureOverride(Size constraint) { _box.Measure(new Size(_box.Width, _box.Height)); return new Size(0, 0); }
    protected override Size ArrangeOverride(Size finalSize) { _box.Arrange(new Rect(0, 0, _box.Width, _box.Height)); return finalSize; }

    public void MoveTo(Point p) { _move.X = p.X - _grab.X; _move.Y = p.Y - _grab.Y; }

    private static DoubleAnimation A(double to, int ms, bool easeIn = false)
        => new(to, new Duration(TimeSpan.FromMilliseconds(TasksView.Reduced ? 0 : ms))) { EasingFunction = new CubicEase { EasingMode = easeIn ? EasingMode.EaseIn : EasingMode.EaseOut } };

    /// <summary>Picked up: a little bigger, a slight tilt and a deeper shadow.</summary>
    public void Lift()
    {
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, A(1.04, 150));
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, A(1.04, 150));
        _rotate.BeginAnimation(RotateTransform.AngleProperty, A(2, 150));
        _shadow.BeginAnimation(DropShadowEffect.BlurRadiusProperty, A(24, 150));
        _shadow.BeginAnimation(DropShadowEffect.ShadowDepthProperty, A(8, 150));
        _shadow.BeginAnimation(DropShadowEffect.OpacityProperty, A(0.3, 150));
    }

    /// <summary>Put down: glide to the card's place and flatten out.</summary>
    public void Settle(Point topLeft, int ms, Action done)
    {
        var x = A(topLeft.X, ms);
        x.Completed += (_, _) => done();
        _move.BeginAnimation(TranslateTransform.XProperty, x);
        _move.BeginAnimation(TranslateTransform.YProperty, A(topLeft.Y, ms));
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, A(1, ms));
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, A(1, ms));
        _rotate.BeginAnimation(RotateTransform.AngleProperty, A(0, ms));
        _shadow.BeginAnimation(DropShadowEffect.BlurRadiusProperty, A(6, ms));
        _shadow.BeginAnimation(DropShadowEffect.ShadowDepthProperty, A(1, ms));
        _shadow.BeginAnimation(DropShadowEffect.OpacityProperty, A(0.12, ms));
    }

    public void FadeOut(int ms, Action done)
    {
        var a = A(0, ms, true);
        a.Completed += (_, _) => done();
        _box.BeginAnimation(OpacityProperty, a);
    }
}

/// <summary>v0.6.15 the line that shows where a dragged card will land.</summary>
internal sealed class DropSlot : Adorner
{
    private readonly Border _line;
    private readonly TranslateTransform _at = new();
    private bool _placed;

    public DropSlot(UIElement root) : base(root)
    {
        IsHitTestVisible = false;
        _line = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Opacity = 0, RenderTransform = _at };
        _line.SetResourceReference(Border.BackgroundProperty, "Brand");
        AddVisualChild(_line);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _line;
    protected override Size MeasureOverride(Size constraint) { _line.Measure(new Size(_line.Width is > 0 ? _line.Width : 0, 3)); return new Size(0, 0); }
    protected override Size ArrangeOverride(Size finalSize) { _line.Arrange(new Rect(0, 0, _line.Width is > 0 ? _line.Width : 0, 3)); return finalSize; }

    public void Place(Rect r)
    {
        if (Math.Abs(_line.Width - r.Width) > 0.5 || double.IsNaN(_line.Width)) { _line.Width = r.Width; InvalidateMeasure(); InvalidateArrange(); }
        if (!_placed)
        {
            _placed = true;
            _at.X = r.X; _at.Y = r.Y;
            _line.BeginAnimation(OpacityProperty, new DoubleAnimation(1, new Duration(TimeSpan.FromMilliseconds(TasksView.Reduced ? 0 : 100))));
            return;
        }
        if (Math.Abs(_at.Y - r.Y) < 0.5 && Math.Abs(_at.X - r.X) < 0.5) return;
        var ms = new Duration(TimeSpan.FromMilliseconds(TasksView.Reduced ? 0 : 100));
        _at.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(r.X, ms) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        _at.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(r.Y, ms) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
}
