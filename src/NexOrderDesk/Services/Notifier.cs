using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6.5 desktop notifications: small PromoSys cards in a corner of the screen, also while PromoSys is in the tray.
/// My profile: on / off, the corner (top left, top right, bottom left, bottom right), how many at once (1-5) and for how long.
/// The same message is not shown twice; Windows "do not disturb" / presentation / full-screen games are respected; a card never
/// takes the keyboard from the program you are working in. Clicking a card opens PromoSys at the right place.
/// </summary>
public static class Notifier
{
    public static event Action? Changed;

    public static bool Enabled
    {
        get => UiPrefs.Instance.NotifyEnabled;
        set { if (UiPrefs.Instance.NotifyEnabled == value) return; UiPrefs.Instance.NotifyEnabled = value; UiPrefs.Instance.Save(); if (!value) CloseAll(); Changed?.Invoke(); }
    }

    /// <summary>tl, tr, bl, br.</summary>
    public static string Corner
    {
        get => UiPrefs.Instance.NotifyCorner is "tl" or "tr" or "bl" or "br" ? UiPrefs.Instance.NotifyCorner : "br";
        set { UiPrefs.Instance.NotifyCorner = value; UiPrefs.Instance.Save(); Arrange(); Changed?.Invoke(); }
    }

    /// <summary>How many cards at once (1-5); more wait for their turn.</summary>
    public static int MaxShown
    {
        get => Math.Clamp(UiPrefs.Instance.NotifyMax, 1, 5);
        set { UiPrefs.Instance.NotifyMax = Math.Clamp(value, 1, 5); UiPrefs.Instance.Save(); Arrange(); Changed?.Invoke(); }
    }

    /// <summary>Seconds a card stays (it stays while the mouse is on it).</summary>
    public static int Seconds
    {
        get => Math.Clamp(UiPrefs.Instance.NotifySeconds, 3, 30);
        set { UiPrefs.Instance.NotifySeconds = Math.Clamp(value, 3, 30); UiPrefs.Instance.Save(); Changed?.Invoke(); }
    }

    private static readonly List<Window> Shown = new();
    private static readonly Queue<(string Title, string Text, Brush Accent, Action? Click)> Waiting = new();
    private static readonly Dictionary<string, DateTime> Recent = new();

    /// <summary>Shows a card (unless switched off, the same one was shown in the last 10 minutes, or Windows asks for quiet).</summary>
    public static bool Show(string title, string text, Brush? accent = null, Action? click = null, string? key = null, bool test = false)
    {
        if (!test && (!Enabled || !WindowsAllows())) return false;
        key ??= title + "|" + text;
        var now = DateTime.UtcNow;
        foreach (var k in Recent.Where(r => now - r.Value > TimeSpan.FromMinutes(10)).Select(r => r.Key).ToList()) Recent.Remove(k);
        if (!test && Recent.ContainsKey(key)) return false;
        Recent[key] = now;
        var item = (title, text, accent ?? NexOrderDesk.ViewModels.StatusBrushes.Green, click);
        if (Shown.Count >= MaxShown) { Waiting.Enqueue(item); if (Waiting.Count > 20) Waiting.Dequeue(); return true; }
        Open(item);
        return true;
    }

    public static void CloseAll()
    {
        Waiting.Clear();
        foreach (var w in Shown.ToList()) w.Close();
    }

    // ------------------------------------------------------------------ the card
    private static void Open((string Title, string Text, Brush Accent, Action? Click) n)
    {
        var w = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, ShowActivated = false,
            Width = 340, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), Title = "PromoSys notification",
        };
        w.SetResourceReference(Window.BackgroundProperty, "ShellCard");
        var close = new Button
        {
            Content = "", FontFamily = Core.Ui.IconFont, FontSize = 9, Width = 24, Height = 24, Padding = new Thickness(0),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, ToolTip = "Close", VerticalAlignment = VerticalAlignment.Top,
        };
        close.SetResourceReference(Control.ForegroundProperty, "ShellFaint");
        close.Click += (_, e) => { e.Handled = true; w.Close(); };

        var logo = new Grid { Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 11, 0) };
        logo.Children.Add(new Ellipse { Fill = n.Accent, Opacity = 0.16 });
        var fox = new Viewbox { Margin = new Thickness(7), Child = new Canvas { Width = 1024, Height = 1024 } };
        var path = new Path { Data = Application.Current.TryFindResource("FoxLogo") as Geometry };
        path.SetResourceReference(Shape.FillProperty, "LogoFill");
        ((Canvas)fox.Child).Children.Add(path);
        logo.Children.Add(fox);

        var title = new TextBlock { Text = n.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        var body = new TextBlock { Text = n.Text, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxHeight = 52, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        body.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        var when = new TextBlock { Text = "PromoSys · " + DateTime.Now.ToString("h:mm tt"), FontSize = 10.5, Margin = new Thickness(0, 5, 0, 0) };
        when.SetResourceReference(TextBlock.ForegroundProperty, "ShellFaint");
        var texts = new StackPanel(); texts.Children.Add(title); texts.Children.Add(body); texts.Children.Add(when);

        var dock = new DockPanel { Margin = new Thickness(14, 12, 6, 12) };
        DockPanel.SetDock(logo, Dock.Left); DockPanel.SetDock(close, Dock.Right);
        dock.Children.Add(logo); dock.Children.Add(close); dock.Children.Add(texts);
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Background = n.Accent, Margin = new Thickness(0, 10, 0, 10), HorizontalAlignment = HorizontalAlignment.Left };
        var root = new Grid { Cursor = n.Click != null ? Cursors.Hand : Cursors.Arrow };
        root.Children.Add(dock); root.Children.Add(bar);
        var frame = new Border { BorderThickness = new Thickness(1), Child = root };
        frame.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        w.Content = frame;
        root.MouseLeftButtonUp += (_, _) => { w.Close(); n.Click?.Invoke(); };

        // it closes by itself, but not while the mouse is on it
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Seconds) };
        timer.Tick += (_, _) => { if (!w.IsMouseOver) { timer.Stop(); FadeOut(w); } };
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            // never takes the keyboard, not in Alt+Tab
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x00000080);
            int round = 2; try { DwmSetWindowAttribute(h, 33, ref round, 4); } catch { }
        };
        w.Closed += (_, _) =>
        {
            timer.Stop();
            Shown.Remove(w);
            if (Waiting.Count > 0 && Shown.Count < MaxShown) Open(Waiting.Dequeue());
            Arrange();
        };
        Shown.Add(w);
        w.Opacity = 0;
        w.Show();
        Arrange();
        if (Core.Motion.Off) w.Opacity = 1;
        else w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        timer.Start();
    }

    private static void FadeOut(Window w)
    {
        if (Core.Motion.Off) { w.Close(); return; }
        var a = new DoubleAnimation(w.Opacity, 0, TimeSpan.FromMilliseconds(150));
        a.Completed += (_, _) => w.Close();
        w.BeginAnimation(UIElement.OpacityProperty, a);
    }

    /// <summary>Stacks the cards in the chosen corner of the screen PromoSys is on (newest nearest the corner).</summary>
    private static void Arrange()
    {
        if (Shown.Count == 0) return;
        var owner = Application.Current?.MainWindow;
        var work = owner != null ? Core.WindowFrame.WorkArea(owner, new WindowInteropHelper(owner).Handle) : SystemParameters.WorkArea;
        const double gap = 10, margin = 14;
        bool top = Corner[0] == 't', left = Corner[1] == 'l';
        double y = top ? work.Top + margin : work.Bottom - margin;
        foreach (var w in Enumerable.Reverse(Shown))
        {
            w.UpdateLayout();
            double h = w.ActualHeight > 0 ? w.ActualHeight : 90;
            w.Left = left ? work.Left + margin : work.Right - margin - w.Width;
            if (top) { w.Top = y; y += h + gap; }
            else { y -= h; w.Top = y; y -= gap; }
        }
    }

    /// <summary>Windows says notifications are welcome (not "do not disturb", a presentation or a full-screen game / video).</summary>
    public static bool WindowsAllows()
    {
        try { return SHQueryUserNotificationState(out int state) != 0 || state is 5 or 0; }
        catch { return true; }
    }

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
