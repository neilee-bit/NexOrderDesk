using System.Windows;
using System.Windows.Input;
namespace NexOrderDesk.Views;

public sealed record ShortcutLine(string What, string Keys)
{
    /// <summary>"Ctrl+Shift+N" → Ctrl · Shift · N (each drawn as a key).</summary>
    public IReadOnlyList<string> KeyParts => Keys.Split(" or ").SelectMany((k, i) => (i > 0 ? new[] { "or" } : Array.Empty<string>()).Concat(k.Split('+'))).ToList();
}
public sealed record ShortcutGroup(string Title, IReadOnlyList<ShortcutLine> Items);

/// <summary>v0.7.4 every keyboard shortcut on one page (F1).</summary>
public partial class ShortcutsWindow : Window
{
    public static readonly IReadOnlyList<ShortcutGroup> All = new[]
    {
        new ShortcutGroup("EVERYWHERE", new[]
        {
            new ShortcutLine("Command palette - type what you want", "Ctrl+K"),
            new ShortcutLine("Search orders, quotations, customers, tasks", "Ctrl+F"),
            new ShortcutLine("Notifications", "Alt+N"),
            new ShortcutLine("Day / night mode", "Ctrl+Shift+L"),
            new ShortcutLine("Show / hide the menu names", "Ctrl+B"),
            new ShortcutLine("Refresh now", "F5"),
            new ShortcutLine("My profile", "Ctrl+,"),
            new ShortcutLine("Keyboard shortcuts (this page)", "F1 or Ctrl+/"),
            new ShortcutLine("Close a menu, list or card", "Esc"),
        }),
        new ShortcutGroup("GO TO", new[]
        {
            new ShortcutLine("The sections in the side bar, from the top", "Ctrl+1 to 9"),
            new ShortcutLine("New quotation", "Ctrl+Shift+Q"),
            new ShortcutLine("New task", "Ctrl+Shift+K"),
        }),
        new ShortcutGroup("ORDER SHEETS", new[]
        {
            new ShortcutLine("New order (choose the type)", "Ctrl+N"),
            new ShortcutLine("New order of the same type", "Ctrl+Shift+N"),
            new ShortcutLine("Next / previous open order", "Ctrl+Tab or Ctrl+Shift+Tab"),
            new ShortcutLine("Print / PDF", "Ctrl+P"),
            new ShortcutLine("Paste a picture or text on the sheet", "Ctrl+V"),
            new ShortcutLine("Copy the selected picture", "Ctrl+C"),
        }),
        new ShortcutGroup("QUOTATIONS", new[]
        {
            new ShortcutLine("Save the quotation", "Ctrl+S"),
            new ShortcutLine("New quotation", "Ctrl+N"),
            new ShortcutLine("Print (saved)", "Ctrl+P"),
            new ShortcutLine("Quotation History", "Ctrl+H"),
            new ShortcutLine("Send to the assistant (new line: Shift+Enter)", "Enter"),
        }),
    };

    public ShortcutsWindow()
    {
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        Groups.ItemsSource = All;
        PreviewKeyDown += (_, e) => { if (e.Key is Key.Escape or Key.F1) { e.Handled = true; Close(); } };
    }

    public static void Open(Window? owner)
    {
        var w = new ShortcutsWindow();
        if (owner is { IsVisible: true }) w.Owner = owner;
        w.Show();
    }
}
