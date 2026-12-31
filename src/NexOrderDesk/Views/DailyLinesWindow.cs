using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views;

/// <summary>
/// 1.0.2 Admin → Users &amp; Permissions → right-click a user → Add Daily Lines: a compact window to write the lines one person sees,
/// one per day on Home (in this order, then again from the top). Lines are added, edited and deleted here and saved to the
/// database under that person's account. On Home the person sees only the line, not who wrote it (1.0.5).
/// </summary>
public sealed class DailyLinesWindow : Window
{
    private readonly Profile _user;
    private readonly List<DailyLineDto> _lines = new();
    private readonly StackPanel _list = new();
    private readonly TextBox _draft = new();
    private readonly Button _addButton, _saveButton;
    private readonly TextBlock _status = new(), _count = new();
    private int _editing = -1;
    private bool _dirty;

    /// <summary>For the self-test.</summary>
    internal IReadOnlyList<DailyLineDto> Lines => _lines;
    internal string Status => _status.Text;
    internal Func<string, IEnumerable<DailyLineDto>, Task<int>> SaveLines { get; set; } = (id, l) => PromoApi.Instance.AdminSetDailyLinesAsync(id, l);
    /// <summary>Asks before closing with unsaved lines (off in the self-test).</summary>
    internal bool AskOnClose { get; set; } = true;
    internal Func<string, Task<List<DailyLineDto>>> LoadLines { get; set; } = id => PromoApi.Instance.AdminDailyLinesAsync(id);

    public DailyLinesWindow(Profile user)
    {
        _user = user;
        Title = "Daily lines - " + user.DisplayName;
        Width = 520; Height = 600; MinWidth = 440; MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; ResizeMode = ResizeMode.CanResizeWithGrip;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI"); UseLayoutRounding = true;
        SetResourceReference(BackgroundProperty, "ShellPanel");
        System.Windows.Media.TextOptions.SetTextFormattingMode(this, System.Windows.Media.TextFormattingMode.Ideal);

        var root = new DockPanel { Margin = new Thickness(0) };
        root.SetResourceReference(Panel.BackgroundProperty, "ShellPanel");
        // head
        var head = new StackPanel { Margin = new Thickness(20, 16, 20, 12) };
        DockPanel.SetDock(head, Dock.Top);
        head.Children.Add(T($"Daily lines for {user.DisplayName}", 16, "ShellText", FontWeights.SemiBold));
        var hint = T($"{FirstName(user.DisplayName)} sees one line a day on Home, in this order; after the last one it starts again. They see only the line, not who wrote it.", 11.5, "ShellMuted");
        hint.Margin = new Thickness(0, 4, 0, 0);
        head.Children.Add(hint);
        root.Children.Add(head);

        // write a line
        var editor = new StackPanel { Margin = new Thickness(20, 0, 20, 10) };
        DockPanel.SetDock(editor, Dock.Top);
        _draft.SetResourceReference(StyleProperty, "ShellMultiBox");
        _draft.AcceptsReturn = true; _draft.TextWrapping = TextWrapping.Wrap; _draft.Height = 76; _draft.MaxLength = 4000;
        _draft.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Ui.SetHint(_draft, "Write a line… (several at once: one per line, or a list like [\"line one\" \"line two\"])");
        System.Windows.Automation.AutomationProperties.SetName(_draft, "Daily line");
        _draft.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { AddOrUpdate(); e.Handled = true; } };
        editor.Children.Add(_draft);
        var addRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        _addButton = Btn("Add line", "BrandButton", () => AddOrUpdate(), "\uE710");
        _addButton.ToolTip = "Add (Ctrl+Enter)";
        DockPanel.SetDock(_addButton, Dock.Right);
        addRow.Children.Add(_addButton);
        _count.FontSize = 11; _count.VerticalAlignment = VerticalAlignment.Center; _count.SetResourceReference(TextBlock.ForegroundProperty, "ShellFaint");
        addRow.Children.Add(_count);
        editor.Children.Add(addRow);
        root.Children.Add(editor);

        // buttons
        var foot = new DockPanel { Margin = new Thickness(20, 12, 20, 16) };
        DockPanel.SetDock(foot, Dock.Bottom);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(right, Dock.Right);
        var cancel = Btn("Cancel", "ShellButton", Close); cancel.IsCancel = true;
        _saveButton = Btn("Save", "BrandButton", () => _ = SaveAsync(), "\uE74E");
        right.Children.Add(cancel); right.Children.Add(_saveButton);
        foot.Children.Add(right);
        _status.FontSize = 11.5; _status.TextWrapping = TextWrapping.Wrap; _status.VerticalAlignment = VerticalAlignment.Center;
        _status.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        foot.Children.Add(_status);
        root.Children.Add(foot);

        // the list
        var box = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(6), Margin = new Thickness(20, 0, 20, 0) };
        box.SetResourceReference(Border.BackgroundProperty, "ShellBg"); box.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        box.Child = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        root.Children.Add(box);

        Content = root;
        WindowFrame.Attach(this);
        Closing += (_, e) =>
        {
            if (!_dirty || !AskOnClose) return;
            if (MessageBox.Show(this, "Close without saving the daily lines?", "Daily lines", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) e.Cancel = true;
        };
        Loaded += async (_, _) => { _draft.Focus(); await LoadAsync(); };
        Render();
    }

    public static void Open(Window? owner, Profile user)
    {
        var w = new DailyLinesWindow(user);
        if (owner is { IsLoaded: true }) w.Owner = owner;
        w.ShowDialog();
    }

    private static string FirstName(string n) => n.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "This person";

    private static TextBlock T(string text, double size, string brush, FontWeight? weight = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private static Button Btn(string text, string style, Action click, string? icon = null)
    {
        var b = new Button { Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0), MinWidth = 84 };
        b.SetResourceReference(StyleProperty, style);
        if (icon != null) Ui.SetIcon(b, icon);
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        return b;
    }

    private static Button IconBtn(string glyph, string tip, Action click)
    {
        var b = new Button { Content = glyph, FontFamily = Ui.IconFont, FontSize = 12, Width = 28, Height = 28, ToolTip = tip, VerticalAlignment = VerticalAlignment.Top };
        b.SetResourceReference(StyleProperty, "TopIconButton");
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        return b;
    }

    // ------------------------------------------------------------------ load / save
    private async Task LoadAsync()
    {
        if (!AppSession.IsOnline) { _status.Text = "Daily lines need the internet connection."; return; }
        _status.Text = "Loading…";
        try
        {
            var lines = await LoadLines(_user.Id);
            _lines.Clear(); _lines.AddRange(lines.OrderBy(l => l.Position));
            _dirty = false; _status.Text = "";
            Render();
        }
        catch (Exception ex) { _status.Text = Friendly(ex); }
    }

    internal async Task<bool> SaveAsync()
    {
        if (_draft.Text.Trim().Length > 0 && _editing < 0) AddOrUpdate();          // a written line is not lost
        _saveButton.IsEnabled = false; _status.Text = "Saving…";
        try
        {
            int n = await SaveLines(_user.Id, _lines.ToList());
            _dirty = false;
            _status.Text = $"✔ Saved - {n} line{(n == 1 ? "" : "s")}";
            try { _lines.Clear(); _lines.AddRange((await LoadLines(_user.Id)).OrderBy(l => l.Position)); Render(); } catch { }
            return true;
        }
        catch (Exception ex) { _status.Text = Friendly(ex); return false; }
        finally { _saveButton.IsEnabled = true; }
    }

    private static string Friendly(Exception ex) =>
        ex.Message.Contains("admin_daily_lines") || ex.Message.Contains("admin_set_daily_lines") || ex.Message.Contains("PGRST202")
            ? "The database is not updated for daily lines yet (it needs the 1.0.2 update)." : "⚠ " + ex.Message;

    // ------------------------------------------------------------------ add / edit / delete
    /// <summary>Adds the written text (an empty line between parts makes several lines), or saves the line being edited.</summary>
    internal void AddOrUpdate(string? text = null)
    {
        if (text != null) _draft.Text = text;
        var t = _draft.Text.Replace("\r\n", "\n").Trim();
        if (t.Length == 0) { _draft.Focus(); return; }
        if (_editing >= 0 && _editing < _lines.Count)
        {
            _lines[_editing].Body = Clip(System.Text.RegularExpressions.Regex.Replace(t, @"\s*\n\s*", " "));
            _editing = -1;
        }
        else
            foreach (var part in SplitLines(t)) _lines.Add(new DailyLineDto { Body = part });
        _draft.Text = ""; _dirty = true;
        Render();
        _draft.Focus();
    }

    private static string Clip(string s) => s.Length > 500 ? s[..500] : s;

    /// <summary>
    /// 1.0.3 several lines at once: every line (Enter) is its own daily line, and a pasted list of quoted lines -
    /// ["Have a nice day" "See you soon", "Good luck"] - is split into one line per quote. Bullets and numbers are removed.
    /// </summary>
    internal static List<string> SplitLines(string text)
    {
        var t = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        var quoted = System.Text.RegularExpressions.Regex.Matches(t, "[\"\u201C\u201D]([^\"\u201C\u201D]+)[\"\u201C\u201D]")
            .Select(m => m.Groups[1].Value.Trim()).Where(q => q.Length > 0).ToList();
        // quotes are used as a list when they hold (nearly) all the text: what is left are only brackets, commas and spaces
        var rest = System.Text.RegularExpressions.Regex.Replace(t, "[\"\u201C\u201D][^\"\u201C\u201D]*[\"\u201C\u201D]", "");
        IEnumerable<string> parts = quoted.Count >= 2 && System.Text.RegularExpressions.Regex.IsMatch(rest, @"^[\s\[\](){},;]*$")
            ? quoted
            : t.Split('\n');
        return parts.Select(p => System.Text.RegularExpressions.Regex.Replace(p.Trim(), @"^([-*\u2022]|\d+[.)])\s+", ""))
                    .Select(p => Clip(System.Text.RegularExpressions.Regex.Replace(p, @"\s+", " ").Trim()))
                    .Where(p => p.Length > 0).ToList();
    }

    internal void Edit(int index)
    {
        if (index < 0 || index >= _lines.Count) return;
        _editing = index;
        _draft.Text = _lines[index].Body;
        _draft.Focus(); _draft.CaretIndex = _draft.Text.Length;
        Render();
    }

    internal void Delete(int index)
    {
        if (index < 0 || index >= _lines.Count) return;
        _lines.RemoveAt(index);
        if (_editing == index) { _editing = -1; _draft.Text = ""; } else if (_editing > index) _editing--;
        _dirty = true;
        Render();
    }

    private void Move(int index, int by)
    {
        int to = index + by;
        if (index < 0 || to < 0 || to >= _lines.Count) return;
        (_lines[index], _lines[to]) = (_lines[to], _lines[index]);
        if (_editing == index) _editing = to; else if (_editing == to) _editing = index;
        _dirty = true;
        Render();
    }

    private void Render()
    {
        _addButton.Content = _editing >= 0 ? "Update line" : "Add line";
        Ui.SetIcon(_addButton, _editing >= 0 ? "\uE73E" : "\uE710");
        _count.Text = _lines.Count == 0 ? "No lines yet" : $"{_lines.Count} line{(_lines.Count == 1 ? "" : "s")} · about {_lines.Count} day{(_lines.Count == 1 ? "" : "s")} before they repeat";
        _list.Children.Clear();
        if (_lines.Count == 0)
        {
            var e = T("No daily lines for this person yet. Write one above and press Add line.", 11.5, "ShellFaint");
            e.TextAlignment = TextAlignment.Center; e.Margin = new Thickness(10, 24, 10, 24);
            _list.Children.Add(e);
            return;
        }
        for (int i = 0; i < _lines.Count; i++)
        {
            int idx = i;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var num = T((i + 1).ToString(), 11, "ShellFaint", FontWeights.Bold); num.Width = 22; num.Margin = new Thickness(4, 2, 4, 0);
            DockPanel.SetDock(num, Dock.Left); row.Children.Add(num);
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(tools, Dock.Right);
            tools.Children.Add(IconBtn("\uE70E", "Move up", () => Move(idx, -1)));
            tools.Children.Add(IconBtn("\uE70D", "Move down", () => Move(idx, 1)));
            tools.Children.Add(IconBtn("\uE70F", "Edit", () => Edit(idx)));
            var del = IconBtn("\uE74D", "Delete", () => Delete(idx)); del.SetResourceReference(ForegroundProperty, "ShellRed");
            tools.Children.Add(del);
            row.Children.Add(tools);
            var body = new StackPanel();
            body.Children.Add(T(_lines[i].Body, 12.5, "ShellText"));
            if (_lines[i].By.Length > 0) { var by = T("by " + _lines[i].By, 10.5, "ShellFaint"); by.Margin = new Thickness(0, 2, 0, 0); body.Children.Add(by); }
            row.Children.Add(body);
            var card = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(6, 6, 4, 6), Child = row };
            card.SetResourceReference(Border.BackgroundProperty, _editing == i ? "BrandTint" : "ShellCard");
            card.SetResourceReference(Border.BorderBrushProperty, _editing == i ? "Brand" : "ShellLineSoft");
            _list.Children.Add(card);
        }
    }
}
