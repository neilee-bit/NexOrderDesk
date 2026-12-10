using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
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
        _dragged = false;
    }

    private void OnCardMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressed == null || _dragged || sender is not FrameworkElement card) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _downAt.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - _downAt.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        if (!_pressed.CanMove) return;
        _dragged = true;
        var item = _pressed;
        item.IsDragging = true;
        try { DragDrop.DoDragDrop(card, new DataObject(typeof(TaskItem), item), DragDropEffects.Move); }
        finally
        {
            item.IsDragging = false;
            if (Vm is { } vm) foreach (var c in vm.Columns) c.IsDropTarget = false;
            _pressed = null;
        }
    }

    private void OnCardUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragged && (sender as FrameworkElement)?.Tag is TaskItem t && _pressed == t) Vm?.OpenCommand.Execute(t);
        _pressed = null;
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
        var choices = vm.Columns.Select(c => new MenuChoice(c.Key, "Move to " + c.Name, c.Key == t.Status ? "" : "")).ToList();
        OptionsMenu.Show(anchor, choices, t.Status, async k => { if (k != t.Status) await vm.MoveAsync(t, k, null, ask: false); });
    }

    // ------------------------------------------------------------------ columns: drop
    private static TaskColumn? ColumnOf(object sender) => (sender as FrameworkElement)?.Tag as TaskColumn;

    private void OnColumnDragOver(object sender, DragEventArgs e)
    {
        var col = ColumnOf(sender);
        var item = e.Data.GetData(typeof(TaskItem)) as TaskItem;
        e.Effects = col != null && item != null ? DragDropEffects.Move : DragDropEffects.None;
        if (Vm is { } vm) foreach (var c in vm.Columns) c.IsDropTarget = c == col && item != null && c.Key != item.Status;
        e.Handled = true;
    }

    private void OnColumnDragLeave(object sender, DragEventArgs e)
    {
        if (ColumnOf(sender) is { } col && sender is FrameworkElement fe)
        {
            var p = e.GetPosition(fe);
            if (p.X < 0 || p.Y < 0 || p.X > fe.ActualWidth || p.Y > fe.ActualHeight) col.IsDropTarget = false;
        }
    }

    private async void OnColumnDrop(object sender, DragEventArgs e)
    {
        if (Vm is not { } vm || ColumnOf(sender) is not { } col || e.Data.GetData(typeof(TaskItem)) is not TaskItem item) return;
        foreach (var c in vm.Columns) c.IsDropTarget = false;
        e.Handled = true;
        int index = DropIndex(sender as FrameworkElement, col, e);
        await vm.MoveAsync(item, col.Key, index);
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
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "CSV (Excel)|*.csv", FileName = $"PromoSys tasks {DateTime.Now:yyyy-MM-dd}.csv" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dlg.FileName, vm.ExportCsv(), new System.Text.UTF8Encoding(true));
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
