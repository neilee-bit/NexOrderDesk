using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.7.4 keyboard shortcuts everywhere, the command palette (Ctrl+K), the profile menu (click the profile picture) and the bell's
/// pause menu. Every command is listed once (Commands) and shared by the palette and the menu, so they never disagree.
/// </summary>
public partial class MainWindow
{
    private CommandPaletteWindow? _palette;

    /// <summary>The sections in side-bar order that this person can open (Ctrl+1 … Ctrl+9).</summary>
    internal IReadOnlyList<(AppSection Section, string Name, string Glyph)> VisibleSections()
    {
        var all = new (AppSection, string, string, bool)[]
        {
            (AppSection.Home, "Home", "\uE80F", _vm.CanSeeHome), (AppSection.Sheets, "Orders", "\uE7BF", _vm.CanSeeSheets),
            (AppSection.Progress, "Active orders", "\uE916", _vm.CanSeeProgress), (AppSection.Quotes, "Quotations", "\uE8A5", _vm.CanSeeQuotes),
            (AppSection.Customers, "Customers", "\uE716", _vm.CanSeeCustomers), (AppSection.Products, "Products", "\uE7B8", _vm.CanSeeProducts),
            (AppSection.Payments, "Payments", "\uE8C7", _vm.CanSeePayments), (AppSection.Finance, "Finance check", "\uE9D5", _vm.CanSeeFinance),
            (AppSection.Reports, "Reports", "\uE9F9", _vm.CanSeeReports), (AppSection.Tasks, "Tasks", "\uE73A", _vm.CanSeeTasks),
            (AppSection.BuildBrain, _vm.BuildBrainNavText, "\uE9D9", _vm.CanSeeBuildBrain),
        };
        return all.Where(a => a.Item4).Select(a => (a.Item1, a.Item2, a.Item3)).ToList();
    }

    /// <summary>Everything the palette (and the profile menu) can do for this person.</summary>
    internal List<PaletteCommand> Commands()
    {
        var list = new List<PaletteCommand>();
        int i = 0;
        foreach (var (sec, name, glyph) in VisibleSections())
        {
            var s = sec; i++;
            list.Add(new PaletteCommand("Go to " + name, glyph, "Go to", i <= 9 ? $"Ctrl+{i}" : "", () => _vm.Section = s, name));
        }
        if (_vm.CanSeeSheets) list.Add(new PaletteCommand("New order", "\uE710", "Orders", "Ctrl+N", () => { _vm.Section = AppSection.Sheets; Dispatcher.BeginInvoke(new Action(() => SheetsPane.OpenNewOrderMenu()), System.Windows.Threading.DispatcherPriority.Background); }, "sheet create add"));
        if (_vm.CanSeeQuotes) list.Add(new PaletteCommand("New quotation", "\uE8A5", "Quotations", "Ctrl+Shift+Q", () => { if (_vm.NewQuoteCommand.CanExecute(null)) _vm.NewQuoteCommand.Execute(null); }, "quote create add"));
        if (_vm.CanSeeTasks) list.Add(new PaletteCommand("New task", "\uE73A", "Tasks", "Ctrl+Shift+K", NewTask, "todo create add"));
        if (_vm.CanUseCustomers) list.Add(new PaletteCommand("Customers list", "\uE716", "Customers", "", () => { if (_vm.CustomersCommand.CanExecute(null)) _vm.CustomersCommand.Execute(null); }, "clients register"));
        list.Add(new PaletteCommand("Notifications", "\uEA8F", "Notifications", "Alt+N", () => _vm.NoticesOpen = true, "bell messages alerts"));
        list.Add(new PaletteCommand("Mark all notifications read", "\uE73E", "Notifications", "", () => { if (_vm.MarkAllReadCommand.CanExecute(null)) _vm.MarkAllReadCommand.Execute(null); }, "bell clear"));
        if (_vm.IsPaused) list.Add(new PaletteCommand("Resume pop-ups", "\uEA8F", "Notifications", "", () => _vm.PauseNoticesCommand.Execute("0"), "do not disturb unpause"));
        else
        {
            list.Add(new PaletteCommand("Pause pop-ups for 1 hour", "\uE708", "Notifications", "", () => _vm.PauseNoticesCommand.Execute("60"), "do not disturb quiet mute"));
            list.Add(new PaletteCommand("Pause pop-ups until tomorrow", "\uE708", "Notifications", "", () => _vm.PauseNoticesCommand.Execute("tomorrow"), "do not disturb quiet mute"));
        }
        list.Add(new PaletteCommand(_vm.IsNight ? "Day mode" : "Night mode", _vm.IsNight ? "\uE706" : "\uE708", "Look", "Ctrl+Shift+L", () => _vm.ToggleThemeCommand.Execute(null), "theme dark light"));
        list.Add(new PaletteCommand("Show / hide the menu names", "\uE700", "Look", "Ctrl+B", () => _vm.ToggleSideCommand.Execute(null), "sidebar collapse"));
        list.Add(new PaletteCommand("Refresh now", "\uE72C", "PromoSys", "F5", () => _vm.RefreshCommand.Execute(null), "sync reload"));
        list.Add(new PaletteCommand("My profile", "\uE77B", "PromoSys", "Ctrl+,", () => OnProfileWindow(), "settings account password picture"));
        if (_vm.CanManageUsers) list.Add(new PaletteCommand(_vm.AdminButtonText, "\uE713", "PromoSys", "", () => OnAdmin(this, new RoutedEventArgs()), "users permissions settings"));
        list.Add(new PaletteCommand("Keyboard shortcuts", "\uE765", "Help", "F1", () => ShortcutsWindow.Open(this), "keys help"));
        list.Add(new PaletteCommand("Report a problem or request a feature", "\uEBE8", "Help", "", () => OnFeedback(this, new RoutedEventArgs()), "bug feedback idea"));
        if (AppInfo.UpdatesConfigured) list.Add(new PaletteCommand(UpdateNotice.Available ? "Update to " + UpdateNotice.Version : "Check for updates", "\uE896", "Help", "", () => UpdateWindow.Open(UpdateNotice.Latest), "version new update"));
        list.Add(new PaletteCommand("Sign out", "\uE7E8", "PromoSys", "", () => SignOut(null, ask: true), "log out exit"));
        return list;
    }

    internal void OpenPalette()
    {
        if (_palette is { IsVisible: true }) { _palette.Activate(); return; }
        _vm.NoticesOpen = false; _vm.SearchOpen = false;
        _palette = CommandPaletteWindow.Open(this, Commands(), q =>
        {
            SearchBox.Focus();
            _vm.SearchText = q;
            SearchBox.CaretIndex = SearchBox.Text.Length;
        });
    }

    private void NewTask()
    {
        _vm.Section = AppSection.Tasks;
        Dispatcher.BeginInvoke(new Action(() => { if (_vm.Tasks.NewTaskCommand.CanExecute(null)) _vm.Tasks.NewTaskCommand.Execute(null); }),
                               System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Shortcuts that work in every section (the order-sheet keys come after these).</summary>
    private bool GlobalKey(KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0, alt = (mods & ModifierKeys.Alt) != 0;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (alt && !ctrl && key == Key.N) { _vm.NoticesOpen = !_vm.NoticesOpen; return true; }
        if (key == Key.F1 || (ctrl && key == Key.Oem2)) { ShortcutsWindow.Open(this); return true; }
        if (key == Key.F5 && mods == ModifierKeys.None) { _vm.RefreshCommand.Execute(null); return true; }
        if (!ctrl || alt) return false;
        if (key == Key.K && !shift) { OpenPalette(); return true; }
        if (key == Key.K && shift) { if (_vm.CanSeeTasks) NewTask(); return true; }
        if (key == Key.L && shift) { _vm.ToggleThemeCommand.Execute(null); return true; }
        if (key == Key.Q && shift) { if (_vm.NewQuoteCommand.CanExecute(null)) _vm.NewQuoteCommand.Execute(null); return true; }
        if (key == Key.B && !shift && Keyboard.FocusedElement is not TextBox) { _vm.ToggleSideCommand.Execute(null); return true; }
        if (key == Key.OemComma && !shift) { OnProfileWindow(); return true; }
        if (!shift && key is >= Key.D1 and <= Key.D9 or >= Key.NumPad1 and <= Key.NumPad9)
        {
            int n = key >= Key.NumPad1 ? key - Key.NumPad1 : key - Key.D1;
            var secs = VisibleSections();
            if (n < secs.Count) _vm.Section = secs[n].Section;
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- the profile menu (click the profile picture)
    private void OnProfileMenu(object sender, RoutedEventArgs e)
    {
        var menu = BuildProfileMenu();
        menu.PlacementTarget = sender as UIElement;
        menu.Placement = PlacementMode.Bottom;
        menu.HorizontalOffset = -150;
        menu.IsOpen = true;
    }

    internal ContextMenu BuildProfileMenu()
    {
        var menu = new ContextMenu { MinWidth = 260 };
        // who and how connected
        var head = new StackPanel { Margin = new Thickness(12, 6, 12, 8) };
        var name = new TextBlock { Text = _vm.UserName, FontSize = 13, FontWeight = FontWeights.SemiBold };
        name.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        var sub = new TextBlock { Text = _vm.DepartmentName + "  ·  " + _vm.ConnTip.Split('\n')[0].Trim(), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        head.Children.Add(name); head.Children.Add(sub);
        menu.Items.Add(new MenuItem { Header = head, IsHitTestVisible = false, Focusable = false });
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("My profile", "\uE77B", "Ctrl+,", OnProfileWindow));
        menu.Items.Add(Item(_vm.IsNight ? "Day mode" : "Night mode", _vm.IsNight ? "\uE706" : "\uE708", "Ctrl+Shift+L", () => _vm.ToggleThemeCommand.Execute(null)));
        menu.Items.Add(Item("Notifications", "\uEA8F", "Alt+N", () => _vm.NoticesOpen = true));
        var pause = Item(_vm.IsPaused ? _vm.PausedText : "Pause pop-ups", "\uE708", "", null);
        foreach (var (label, arg) in PauseChoices()) pause.Items.Add(Item(label, "", "", () => _vm.PauseNoticesCommand.Execute(arg)));
        menu.Items.Add(pause);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Command palette", "\uE721", "Ctrl+K", OpenPalette));
        menu.Items.Add(Item("Keyboard shortcuts", "\uE765", "F1", () => ShortcutsWindow.Open(this)));
        menu.Items.Add(Item("Show / hide the menu names", "\uE700", "Ctrl+B", () => _vm.ToggleSideCommand.Execute(null)));
        menu.Items.Add(Item("Refresh now", "\uE72C", "F5", () => _vm.RefreshCommand.Execute(null)));
        if (AppInfo.UpdatesConfigured) menu.Items.Add(UpdateItem());
        menu.Items.Add(Item("Report a problem", "\uEBE8", "", () => OnFeedback(this, new RoutedEventArgs())));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Sign out", "\uE7E8", "", () => SignOut(null, ask: true)));
        return menu;
    }

    /// <summary>1.0 "Check for updates" - highlighted in the accent colour, with the new version, when one is waiting.</summary>
    internal static MenuItem UpdateItem()
    {
        if (!UpdateNotice.Available) return Item("Check for updates", "\uE896", "", () => UpdateWindow.Open());
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var t = new TextBlock { Text = "Update to " + UpdateNotice.Version, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "BrandText");
        var pill = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        pill.SetResourceReference(Border.BackgroundProperty, "Brand");
        var nt = new TextBlock { Text = "New", FontSize = 10, FontWeight = FontWeights.Bold };
        nt.SetResourceReference(TextBlock.ForegroundProperty, "OnBrand");
        pill.Child = nt;
        row.Children.Add(t); row.Children.Add(pill);
        var m = Item("", "\uE896", "", () => UpdateWindow.Open(UpdateNotice.Latest));
        m.Header = row;
        m.Tag = "update-ready";
        if (m.Icon is TextBlock ic) ic.SetResourceReference(TextBlock.ForegroundProperty, "BrandText");
        m.SetResourceReference(Control.BackgroundProperty, "BrandTint");
        return m;
    }

    private IEnumerable<(string Label, string Arg)> PauseChoices()
    {
        if (_vm.IsPaused) yield return ("Resume pop-ups now", "0");
        yield return ("For 30 minutes", "30");
        yield return ("For 1 hour", "60");
        yield return ("For 2 hours", "120");
        yield return ("Until tomorrow morning", "tomorrow");
    }

    private static MenuItem Item(string header, string glyph, string keys, Action? run)
    {
        var m = new MenuItem { Header = header, InputGestureText = keys };
        if (glyph.Length > 0)
        {
            var icon = new TextBlock { Text = glyph, FontFamily = Ui.IconFont, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            icon.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
            m.Icon = icon;
        }
        if (run != null) m.Click += (_, _) => run();
        return m;
    }

    private void OnProfileWindow() => OnProfile(this, new RoutedEventArgs());

    // ---------------------------------------------------------------- the bell
    private void OnPauseMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = sender as UIElement, Placement = PlacementMode.Top };
        foreach (var (label, arg) in PauseChoices()) menu.Items.Add(Item(label, arg == "0" ? "\uEA8F" : "\uE708", "", () => _vm.PauseNoticesCommand.Execute(arg)));
        menu.IsOpen = true;
    }

    private void OnNoticesKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (_vm.NoticeSettingsOpen) _vm.NoticeSettingsOpen = false; else _vm.NoticesOpen = false;
    }

    // ---------------------------------------------------------------- in-app messages wait while the mouse is on them
    private void OnToastEnter(object sender, MouseEventArgs e) { if ((sender as FrameworkElement)?.DataContext is ToastItem t) t.Hovered = true; }
    private void OnToastLeave(object sender, MouseEventArgs e) { if ((sender as FrameworkElement)?.DataContext is ToastItem t) t.Hovered = false; }
}
