using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views;

/// <summary>v0.7.4 one thing PromoSys can do from the command palette (Ctrl+K) and the profile menu.</summary>
public sealed class PaletteCommand
{
    public PaletteCommand(string name, string glyph, string group, string keys, Action run, string words = "")
    { Name = name; Glyph = glyph; Group = group; Keys = keys; Run = run; Words = words; }
    public string Name { get; }
    public string Glyph { get; }
    public string Group { get; }
    public string Keys { get; }
    public bool HasKeys => Keys.Length > 0;
    public Action Run { get; }
    /// <summary>Other words it is found by (e.g. "dark" finds Day / night mode).</summary>
    public string Words { get; }

    /// <summary>Every word typed is somewhere in the name, group or other words.</summary>
    public bool Matches(string query)
    {
        var hay = (Name + " " + Group + " " + Words).ToLowerInvariant();
        return query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).All(hay.Contains);
    }
}

/// <summary>
/// v0.7.4 the command palette (Ctrl+K): a box at the top of PromoSys. Type to find a command; Enter runs it; with no
/// matching command, Enter searches orders, quotations, customers and tasks for what was typed. Esc or a click outside closes it.
/// </summary>
public partial class CommandPaletteWindow : Window
{
    private readonly IReadOnlyList<PaletteCommand> _all;
    private readonly Action<string> _search;
    private bool _closing;

    public CommandPaletteWindow(IReadOnlyList<PaletteCommand> commands, Action<string> search)
    {
        InitializeComponent();
        _all = commands; _search = search;
        Fill("");
        Loaded += (_, _) =>
        {
            Query.Focus();
            if (!Motion.Off)
            {
                Card.Opacity = 0;
                Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
                Lift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                    new DoubleAnimation(-8, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
        };
        Deactivated += (_, _) => SafeClose();
    }

    /// <summary>Opens over the main window, a little below its top.</summary>
    public static CommandPaletteWindow Open(Window owner, IReadOnlyList<PaletteCommand> commands, Action<string> search)
    {
        var w = new CommandPaletteWindow(commands, search) { Owner = owner, WindowStartupLocation = WindowStartupLocation.Manual };
        double left = owner.WindowState == WindowState.Maximized ? 0 : owner.Left, top = owner.WindowState == WindowState.Maximized ? 0 : owner.Top;
        w.Left = left + Math.Max(0, (owner.ActualWidth - w.Width) / 2);
        w.Top = top + 70;
        w.Show();
        return w;
    }

    /// <summary>For the self-test: the names shown now.</summary>
    internal IReadOnlyList<string> Shown => List.Items.Cast<PaletteCommand>().Select(c => c.Name).ToList();
    internal void Type(string text) => Query.Text = text;

    private void Fill(string q)
    {
        q = q.Trim();
        var hits = q.Length == 0 ? _all.ToList() : _all.Where(c => c.Matches(q)).ToList();
        if (q.Length > 0)
            hits.Add(new PaletteCommand($"Search for \u201C{q}\u201D", "\uE721", "Orders, quotations, customers, tasks", "", () => _search(q)));
        List.ItemsSource = hits;
        if (hits.Count > 0) List.SelectedIndex = 0;
        QueryHint.Visibility = q.Length == 0 && Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnQuery(object sender, TextChangedEventArgs e) => Fill(Query.Text);

    private void OnQueryKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: e.Handled = true; SafeClose(); break;
            case Key.Down: e.Handled = true; Move(1); break;
            case Key.Up: e.Handled = true; Move(-1); break;
            case Key.PageDown: e.Handled = true; Move(6); break;
            case Key.PageUp: e.Handled = true; Move(-6); break;
            case Key.Enter: e.Handled = true; RunSelected(); break;
        }
    }

    private void Move(int by)
    {
        if (List.Items.Count == 0) return;
        List.SelectedIndex = Math.Clamp(List.SelectedIndex + by, 0, List.Items.Count - 1);
        List.ScrollIntoView(List.SelectedItem);
    }

    private void OnListClick(object sender, MouseButtonEventArgs e)
    {
        if (NexOrderDesk.Core.CopyGuard.VisualOf(e.OriginalSource) is { } d && ItemsControl.ContainerFromElement(List, d) is ListBoxItem { DataContext: PaletteCommand }) RunSelected();
    }

    private void RunSelected()
    {
        if (List.SelectedItem is not PaletteCommand c) return;
        SafeClose();
        // after the palette has gone, so a window it opens gets the focus
        Dispatcher.BeginInvoke(new Action(() => c.Run()), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void SafeClose()
    {
        if (_closing) return;
        _closing = true;
        try { Close(); } catch (InvalidOperationException) { }
    }
}
