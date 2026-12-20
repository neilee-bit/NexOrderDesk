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
/// <summary>v0.6.11 an order notification: a round preview picture, the order number, the order name and the customer - nothing more to read.</summary>
public sealed record OrderNotice(string Title, string Number, string Name, string Customer, string Preview, Brush Accent, string? OrderId = null, string Text = "")
{
    public string NumberText => Number.Length == 0 ? "" : Number.StartsWith('#') ? Number : "#" + Number;
}

/// <summary>
/// v0.7.4 the kind of a message, from its title: it picks the filter chip in the bell and whether it may pop up
/// (each kind can be muted for pop-ups; muted messages are still kept under the bell).
/// </summary>
public static class NoticeKinds
{
    public const string Orders = "orders", Approvals = "approvals", Payments = "payments", Tasks = "tasks", Other = "other";
    public static readonly (string Key, string Name, string Glyph)[] All =
    {
        (Orders, "Orders", "\uE7B8"), (Approvals, "Approvals", "\uE73E"), (Payments, "Payments", "\uE8C7"), (Tasks, "Tasks", "\uE73A"), (Other, "Other", "\uEA8F"),
    };

    public static string Of(string title, string text = "")
    {
        var t = (title + " " + text).ToLowerInvariant();
        if (t.Contains("payment") || t.Contains("paid") || t.Contains("slip") || t.Contains("invoice") || t.Contains("balance")) return Payments;
        if (t.Contains("task")) return Tasks;
        if (t.Contains("approv") || t.Contains("declin") || t.Contains("reject") || t.Contains("correct") || t.Contains("fin. ok") || t.Contains("verified")) return Approvals;
        if (t.Contains("order") || t.Contains("print") || t.Contains("sublimation") || t.Contains("design") || t.Contains("production") || t.Contains("completed")
            || t.Contains("ongoing") || t.Contains("deliver")) return Orders;
        return Other;
    }

    public static string NameOf(string key) => All.FirstOrDefault(k => k.Key == key).Name ?? "Other";
}

public static class Notifier
{
    // ------------------------------------------------------------------ v0.7.4 do not disturb and muted kinds
    /// <summary>Pop-ups are paused (the bell still gets everything).</summary>
    public static bool Paused => UiPrefs.Instance.NotifyPausedUntil is { } t && t > DateTime.Now;
    public static DateTime? PausedUntil => Paused ? UiPrefs.Instance.NotifyPausedUntil : null;

    /// <summary>Pauses the pop-ups for a while (null or zero resumes them).</summary>
    public static void PauseFor(TimeSpan? span)
    {
        UiPrefs.Instance.NotifyPausedUntil = span is { } s && s > TimeSpan.Zero ? DateTime.Now + s : null;
        UiPrefs.Instance.Save();
        if (Paused) CloseAll();
        Changed?.Invoke();
    }

    /// <summary>Until tomorrow at 8 in the morning.</summary>
    public static TimeSpan UntilTomorrow() => DateTime.Today.AddDays(1).AddHours(8) - DateTime.Now;

    public static bool IsMuted(string kind) => UiPrefs.Instance.NotifyMuted.Contains(kind);
    public static void SetMuted(string kind, bool muted)
    {
        var list = UiPrefs.Instance.NotifyMuted;
        if (muted == list.Contains(kind)) return;
        if (muted) list.Add(kind); else list.Remove(kind);
        UiPrefs.Instance.Save();
        Changed?.Invoke();
    }

    /// <summary>A message of this title may pop up now (not paused, its kind not muted).</summary>
    public static bool MayPopUp(string title, string text = "") => !Paused && !IsMuted(NoticeKinds.Of(title, text));

    /// <summary>v0.6.11 the PromoSys notification sound (on by default).</summary>
    public static bool Sound
    {
        get => UiPrefs.Instance.NotifySound;
        set { if (UiPrefs.Instance.NotifySound == value) return; UiPrefs.Instance.NotifySound = value; UiPrefs.Instance.Save(); Changed?.Invoke(); }
    }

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
        get
        {
            var p = UiPrefs.Instance;
            if (!p.NotifySeconds10) { p.NotifySeconds10 = true; p.NotifySeconds = 10; p.Save(); }   // v0.7.3 the new default for everyone
            return Math.Clamp(p.NotifySeconds, 3, 30);
        }
        set { UiPrefs.Instance.NotifySeconds = Math.Clamp(value, 3, 30); UiPrefs.Instance.Save(); Changed?.Invoke(); }
    }

    private static readonly List<Window> Shown = new();
    private static readonly Queue<Action> Waiting = new();
    private static readonly Dictionary<string, DateTime> Recent = new();

    /// <summary>Shows a card (unless switched off, the same one was shown in the last 10 minutes, or Windows asks for quiet).</summary>
    public static bool Show(string title, string text, Brush? accent = null, Action? click = null, string? key = null, bool test = false)
    {
        if (!test && (!Enabled || !WindowsAllows() || !MayPopUp(title, text))) return false;
        key ??= title + "|" + text;
        var now = DateTime.UtcNow;
        foreach (var k in Recent.Where(r => now - r.Value > TimeSpan.FromMinutes(10)).Select(r => r.Key).ToList()) Recent.Remove(k);
        if (!test && Recent.ContainsKey(key)) return false;
        Recent[key] = now;
        var item = (title, text, accent ?? NexOrderDesk.ViewModels.StatusBrushes.Green, click);
        Queue(() => Open(item));
        return true;
    }

    /// <summary>v0.6.11 an order card: round picture, number, name, customer; a View button appears when the mouse comes near.</summary>
    public static bool ShowOrder(OrderNotice n, Action? view = null, string? key = null, bool test = false)
    {
        if (!test && (!Enabled || !WindowsAllows() || !MayPopUp(n.Title, n.Text))) return false;
        key ??= n.Title + "|" + n.Number + "|" + n.Name + "|" + n.Text;
        var now = DateTime.UtcNow;
        foreach (var k in Recent.Where(r => now - r.Value > TimeSpan.FromMinutes(10)).Select(r => r.Key).ToList()) Recent.Remove(k);
        if (!test && Recent.ContainsKey(key)) return false;
        Recent[key] = now;
        Queue(() => OpenOrder(n, view));
        return true;
    }

    private static void Queue(Action open)
    {
        PlaySound();
        if (Shown.Count >= MaxShown) { Waiting.Enqueue(open); if (Waiting.Count > 20) Waiting.Dequeue(); return; }
        open();
    }

    // ------------------------------------------------------------------ v0.6.11 the sound
    private static MediaPlayer? _player;
    private static DateTime _lastSound;
    /// <summary>For the self-test: how many times the sound started.</summary>
    public static int SoundsPlayed { get; private set; }
    /// <summary>For the self-test: the next notification plays the sound again at once.</summary>
    internal static void ResetSoundPause() => _lastSound = default;

    /// <summary>Plays notifications_sound once (not more than once a second when several arrive together).</summary>
    public static void PlaySound(bool force = false)
    {
        if (!force && (!Sound || DateTime.UtcNow - _lastSound < TimeSpan.FromSeconds(1))) return;
        _lastSound = DateTime.UtcNow;
        SoundsPlayed++;
        if (Core.SelfTest.IsRunning) return;
        try
        {
            var file = SoundFile();
            if (file == null) return;
            _player ??= new MediaPlayer { Volume = 0.8 };
            _player.Open(new Uri(file));
            _player.Play();
        }
        catch { /* no audio device - the card is enough */ }
    }

    /// <summary>MediaPlayer needs a file: the sound inside PromoSys is copied once to the local app folder.</summary>
    private static string? SoundFile()
    {
        var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromoSys");
        var file = System.IO.Path.Combine(dir, "notify.mp3");
        var res = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/notify.mp3"));
        if (res == null) return null;
        using var src = res.Stream;
        if (System.IO.File.Exists(file) && new System.IO.FileInfo(file).Length == src.Length) return file;
        System.IO.Directory.CreateDirectory(dir);
        using (var dst = System.IO.File.Create(file)) src.CopyTo(dst);
        return file;
    }

    public static void CloseAll()
    {
        Waiting.Clear();
        foreach (var w in Shown.ToList()) w.Close();
    }

    // ------------------------------------------------------------------ the card
    private static void Open((string Title, string Text, Brush Accent, Action? Click) n)
    {
        var w = NewCard(340);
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

        Present(w);
    }

    private static Window NewCard(double width)
    {
        var w = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, ShowActivated = false,
            Width = width, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), Title = "PromoSys notification",
        };
        w.SetResourceReference(Window.BackgroundProperty, "ShellCard");
        return w;
    }

    /// <summary>v0.6.11 the order card: 46 px round picture (accent ring) · kind · #number name · customer · ✕ and View on hover.</summary>
    private static void OpenOrder(OrderNotice n, Action? view)
    {
        var w = NewCard(330);
        // the round preview: the order's first picture, or the PromoSys fox until it arrives
        var circle = new Grid { Width = 46, Height = 46, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        circle.Children.Add(new Ellipse { Fill = n.Accent, Opacity = 0.14 });
        var fox = new Viewbox { Margin = new Thickness(11), Child = new Canvas { Width = 1024, Height = 1024 } };
        var path = new Path { Data = Application.Current.TryFindResource("FoxLogo") as Geometry };
        path.SetResourceReference(Shape.FillProperty, "LogoFill");
        ((Canvas)fox.Child).Children.Add(path);
        circle.Children.Add(fox);
        var picture = new Ellipse { Visibility = Visibility.Collapsed };
        circle.Children.Add(picture);
        circle.Children.Add(new Ellipse { Stroke = n.Accent, StrokeThickness = 2 });
        if (n.Preview.Length > 0) _ = LoadPictureAsync(n.Preview, picture, fox);

        var kind = new TextBlock { Text = n.Title.ToUpperInvariant(), FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = n.Accent, TextTrimming = TextTrimming.CharacterEllipsis };
        var line = new TextBlock { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        if (n.NumberText.Length > 0) line.Inlines.Add(new System.Windows.Documents.Run(n.NumberText + "  ") { FontWeight = FontWeights.Bold });
        line.Inlines.Add(new System.Windows.Documents.Run(n.Name.Length > 0 ? n.Name : n.Text) { FontWeight = FontWeights.SemiBold });
        line.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        var customer = new TextBlock { Text = n.Customer, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0),
                                       Visibility = n.Customer.Length > 0 ? Visibility.Visible : Visibility.Collapsed };
        customer.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(kind); texts.Children.Add(line); texts.Children.Add(customer);

        // ✕ and View: shown when the mouse comes near (the card stays open meanwhile)
        var close = new Button
        {
            Content = "\uE711", FontFamily = Core.Ui.IconFont, FontSize = 9, Width = 22, Height = 22, Padding = new Thickness(0), Cursor = Cursors.Hand,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), ToolTip = "Close", HorizontalAlignment = HorizontalAlignment.Right,
        };
        System.Windows.Automation.AutomationProperties.SetName(close, "Close notification");
        close.SetResourceReference(Control.ForegroundProperty, "ShellFaint");
        close.Click += (_, e) => { e.Handled = true; FadeOut(w); };
        var viewButton = new Button { Content = "View", MinWidth = 58, Height = 26, Margin = new Thickness(0, 4, 0, 0), Cursor = Cursors.Hand };
        if (Application.Current.TryFindResource("BrandButton") is Style bs) viewButton.Style = bs;
        System.Windows.Automation.AutomationProperties.SetName(viewButton, "View order");
        viewButton.Click += (_, e) => { e.Handled = true; w.Close(); view?.Invoke(); };
        var actions = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Opacity = 0, IsHitTestVisible = false };
        actions.Children.Add(close);
        if (view != null) actions.Children.Add(viewButton);

        var dock = new DockPanel { Margin = new Thickness(12, 11, 10, 11) };
        DockPanel.SetDock(circle, Dock.Left); DockPanel.SetDock(actions, Dock.Right);
        dock.Children.Add(circle); dock.Children.Add(actions); dock.Children.Add(texts);
        var root = new Grid { Cursor = view != null ? Cursors.Hand : Cursors.Arrow, Background = Brushes.Transparent };
        root.Children.Add(dock);
        var frame = new Border { BorderThickness = new Thickness(1), Child = root };
        frame.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        w.Content = frame;
        root.MouseLeftButtonUp += (_, _) => { w.Close(); view?.Invoke(); };
        void Reveal(bool on)
        {
            actions.IsHitTestVisible = on;
            if (Core.Motion.Off) { actions.Opacity = on ? 1 : 0; return; }
            actions.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 120 : 160)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }
        w.MouseEnter += (_, _) => Reveal(true);
        w.MouseLeave += (_, _) => Reveal(false);
        Present(w);
    }

    /// <summary>For the self-test: the open cards.</summary>
    public static IReadOnlyList<Window> Cards => Shown;

    // ------------------------------------------------------------------ v0.7.1 a question card (forgotten orders)
    /// <summary>
    /// v0.7.1 asks about an order: its picture, number, name, the question, and two answers (<b>Ongoing</b> / <b>Completed</b>).
    /// Stays <paramref name="seconds"/> (50) seconds, longer while the mouse is on it. <paramref name="completed"/> returns an error
    /// message or null; the card then says "Marked as completed" and closes. No answer: <paramref name="noAnswer"/>.
    /// Shown even when the usual notifications are off (only Windows' "do not disturb" holds it back).
    /// </summary>
    public static bool AskOrder(OrderNotice n, string question, Func<Task<string?>> completed, Action ongoing, Action? noAnswer = null,
                                Action? view = null, int seconds = 50, bool test = false)
    {
        if (!test && (!WindowsAllows() || Paused)) return false;          // v0.7.4 paused: asked again later
        Queue(() => OpenAsk(n, question, completed, ongoing, noAnswer, view, seconds));
        return true;
    }

    private static void OpenAsk(OrderNotice n, string question, Func<Task<string?>> completed, Action ongoing, Action? noAnswer, Action? view, int seconds)
    {
        var w = NewCard(360);
        bool answered = false;
        // the picture: a rounded square (the fox until it arrives)
        var pic = new Grid { Width = 56, Height = 56, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0) };
        var back = new Border { CornerRadius = new CornerRadius(10) };
        back.SetResourceReference(Border.BackgroundProperty, "ShellRaised");
        pic.Children.Add(back);
        var fox = new Viewbox { Margin = new Thickness(14), Child = new Canvas { Width = 1024, Height = 1024 } };
        var path = new Path { Data = Application.Current.TryFindResource("FoxLogo") as Geometry };
        path.SetResourceReference(Shape.FillProperty, "LogoFill");
        ((Canvas)fox.Child).Children.Add(path);
        pic.Children.Add(fox);
        var photo = new Border { CornerRadius = new CornerRadius(10), Visibility = Visibility.Collapsed };
        pic.Children.Add(photo);
        if (n.Preview.Length > 0) _ = LoadSquareAsync(n.Preview, photo, fox);

        var kind = new TextBlock { Text = n.Title.ToUpperInvariant(), FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = n.Accent, TextTrimming = TextTrimming.CharacterEllipsis };
        var line = new TextBlock { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        if (n.NumberText.Length > 0) line.Inlines.Add(new System.Windows.Documents.Run(n.NumberText + "  ") { FontWeight = FontWeights.Bold });
        line.Inlines.Add(new System.Windows.Documents.Run(n.Name) { FontWeight = FontWeights.SemiBold });
        line.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        var sub = new TextBlock { Text = string.Join("  ·  ", new[] { n.Customer, n.Text }.Where(x => x.Length > 0)), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        var ask = new TextBlock { Text = question, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        ask.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        var texts = new StackPanel();
        texts.Children.Add(kind); texts.Children.Add(line); texts.Children.Add(sub); texts.Children.Add(ask);

        var close = new Button
        {
            Content = "\uE711", FontFamily = Core.Ui.IconFont, FontSize = 9, Width = 22, Height = 22, Padding = new Thickness(0), Cursor = Cursors.Hand,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), ToolTip = "Ask me later", VerticalAlignment = VerticalAlignment.Top,
        };
        System.Windows.Automation.AutomationProperties.SetName(close, "Ask me later");
        close.SetResourceReference(Control.ForegroundProperty, "ShellFaint");

        var ongoingButton = new Button { Content = "Ongoing", MinWidth = 92, Height = 30, Cursor = Cursors.Hand, ToolTip = "Still being worked on - remind me tomorrow" };
        if (Application.Current.TryFindResource("ShellButton") is Style sb) ongoingButton.Style = sb;
        var doneButton = new Button { Content = "Completed", MinWidth = 104, Height = 30, Margin = new Thickness(8, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = "It is finished - mark it done" };
        if (Application.Current.TryFindResource("BrandButton") is Style bs) doneButton.Style = bs;
        System.Windows.Automation.AutomationProperties.SetName(ongoingButton, "Ongoing");
        System.Windows.Automation.AutomationProperties.SetName(doneButton, "Completed");
        var result = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(ongoingButton); buttons.Children.Add(doneButton);
        var answerRow = new Grid();
        answerRow.Children.Add(buttons); answerRow.Children.Add(result);

        // a thin line that runs out in the 50 seconds (scale only - cheap; none with reduced motion)
        var bar = new Border { Height = 2, HorizontalAlignment = HorizontalAlignment.Stretch, RenderTransformOrigin = new Point(0, 0.5), RenderTransform = new ScaleTransform(1, 1) };
        bar.SetResourceReference(Border.BackgroundProperty, "Brand");
        bar.Opacity = 0.55;

        var head = new DockPanel();
        DockPanel.SetDock(pic, Dock.Left); DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(pic); head.Children.Add(close); head.Children.Add(texts);
        var body = new StackPanel { Margin = new Thickness(12, 12, 10, 12) };
        body.Children.Add(head);
        var indent = new Border { Margin = new Thickness(68, 0, 0, 0), Child = answerRow };
        body.Children.Add(indent);
        var stack = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        stack.Children.Add(bar); stack.Children.Add(body);
        var frame = new Border { BorderThickness = new Thickness(1), Child = stack };
        frame.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        w.Content = frame;
        if (view != null) { pic.Cursor = Cursors.Hand; pic.ToolTip = "Open the order"; pic.MouseLeftButtonUp += (_, _) => view(); }

        void Say(string text, string brush)
        {
            buttons.Visibility = Visibility.Collapsed;
            result.Text = text; result.Visibility = Visibility.Visible;
            result.SetResourceReference(TextBlock.ForegroundProperty, brush);
        }
        close.Click += (_, e) => { e.Handled = true; if (!answered) { answered = true; noAnswer?.Invoke(); } FadeOut(w); };
        ongoingButton.Click += (_, e) =>
        {
            e.Handled = true; if (answered) return; answered = true;
            ongoing();
            Say("OK - I'll ask again tomorrow.", "ShellMuted");
            CloseSoon(w, 1400);
        };
        doneButton.Click += async (_, e) =>
        {
            e.Handled = true; if (answered) return; answered = true;
            ongoingButton.IsEnabled = doneButton.IsEnabled = false;
            doneButton.Content = "Saving…";
            string? error;
            try { error = await completed(); } catch (Exception ex) { error = ex.Message; }
            if (error == null) { Say("✓  Marked as completed", "ShellGreen"); CloseSoon(w, 1600); }
            else
            {
                answered = false;
                ongoingButton.IsEnabled = doneButton.IsEnabled = true; doneButton.Content = "Completed";
                result.Text = error; result.Visibility = Visibility.Visible; result.Margin = new Thickness(0, 46, 0, 0);
                result.SetResourceReference(TextBlock.ForegroundProperty, "ShellRed");
            }
        };
        Present(w, seconds, () => { if (!answered) { answered = true; noAnswer?.Invoke(); } });
        if (!Core.Motion.Off)
            bar.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0, TimeSpan.FromSeconds(seconds)));
    }

    private static void CloseSoon(Window w, int ms)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); FadeOut(w); };
        t.Start();
    }

    private static async Task LoadSquareAsync(string key, Border photo, UIElement placeholder)
    {
        try
        {
            var imgs = await AssetStore.LoadThumbsAsync(new[] { key }, 160);
            if (!imgs.TryGetValue(key, out var img)) return;
            photo.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
            photo.Visibility = Visibility.Visible;
            placeholder.Visibility = Visibility.Collapsed;
        }
        catch { /* the fox stays */ }
    }

    private static async Task LoadPictureAsync(string key, Ellipse picture, UIElement placeholder)
    {
        try
        {
            var imgs = await AssetStore.LoadThumbsAsync(new[] { key }, 160);
            if (!imgs.TryGetValue(key, out var img)) return;
            picture.Fill = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
            picture.Visibility = Visibility.Visible;
            placeholder.Visibility = Visibility.Collapsed;
        }
        catch { /* the fox stays */ }
    }

    /// <summary>Common to both cards: no keyboard focus, rounded corners, closes by itself (not while the mouse is on it), fades in.</summary>
    private static void Present(Window w, int seconds = 0, Action? timedOut = null)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds > 0 ? seconds : Seconds) };
        timer.Tick += (_, _) => { if (!w.IsMouseOver) { timer.Stop(); timedOut?.Invoke(); FadeOut(w); } };
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x00000080);
            int round = 2; try { DwmSetWindowAttribute(h, 33, ref round, 4); } catch { }
        };
        w.Closed += (_, _) =>
        {
            timer.Stop();
            Shown.Remove(w);
            if (Waiting.Count > 0 && Shown.Count < MaxShown) Waiting.Dequeue()();
            Arrange();
        };
        Shown.Add(w);
        w.Opacity = 0;
        w.Show();
        Arrange();
        if (Core.Motion.Off) w.Opacity = 1;
        else w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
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
