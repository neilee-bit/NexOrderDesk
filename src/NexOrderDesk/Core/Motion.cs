using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NexOrderDesk.Services;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.6.1 animations of the app, by the level each person picks in My profile:
/// "off" (nothing moves), "subtle" (short fades) or "full" (start-up reveal, cards and lists flowing in, growing bars).
/// </summary>
public static class Motion
{
    public static event Action? LevelChanged;

    /// <summary>off / subtle / full (kept per PC in UiPrefs).</summary>
    public static string Level
    {
        get => UiPrefs.Instance.Animations is "off" or "subtle" ? UiPrefs.Instance.Animations : "full";
        set
        {
            var v = value is "off" or "subtle" ? value : "full";
            if (UiPrefs.Instance.Animations == v) return;
            UiPrefs.Instance.Animations = v; UiPrefs.Instance.Save();
            LevelChanged?.Invoke();
        }
    }
    public static bool Off => Level == "off";
    public static bool Full => Level == "full";

    /// <summary>Durations shrink in the subtle level.</summary>
    public static Duration Ms(double full) => TimeSpan.FromMilliseconds(Full ? full : full * 0.6);

    private static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction OutBack = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 };

    /// <summary>The element's move transform (null when it already has another transform, which is left alone).</summary>
    private static TranslateTransform? Translate(UIElement e)
    {
        if (e.RenderTransform is TranslateTransform t && !t.IsFrozen) return t;
        if (e.RenderTransform != null && e.RenderTransform != Transform.Identity && e.RenderTransform is not TranslateTransform) return null;
        t = new TranslateTransform(); e.RenderTransform = t; return t;
    }

    /// <summary>Fades from 0 (hidden while it waits for its turn) and leaves the element fully visible afterwards.</summary>
    private static void FadeFromZero(UIElement e, TimeSpan begin, Duration d)
    {
        var fade = new DoubleAnimation(0, 1, d) { BeginTime = begin, EasingFunction = Out };
        fade.Completed += (_, _) => { e.Opacity = 1; e.BeginAnimation(UIElement.OpacityProperty, null); };
        e.Opacity = 0;
        e.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Fade + rise of one element (after a delay).</summary>
    public static void Rise(UIElement e, double delayMs = 0, double distance = 12, double ms = 320)
    {
        if (Off) { e.BeginAnimation(UIElement.OpacityProperty, null); e.Opacity = 1; return; }
        var begin = TimeSpan.FromMilliseconds(delayMs);
        FadeFromZero(e, begin, Ms(ms * 0.8));
        if (distance != 0 && Translate(e) is { } t)
        {
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Full ? distance : distance / 2, 0, Ms(ms)) { BeginTime = begin, EasingFunction = Out });
        }
    }

    /// <summary>Slide in from the left (side bar icons).</summary>
    public static void SlideIn(UIElement e, double delayMs)
    {
        if (Off) return;
        var begin = TimeSpan.FromMilliseconds(delayMs);
        FadeFromZero(e, begin, Ms(260));
        Translate(e)?.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-16, 0, Ms(340)) { BeginTime = begin, EasingFunction = OutBack });
    }

    /// <summary>
    /// A section becomes visible: subtle = one soft fade; full = the cards inside flow in one after the other
    /// (like the dashboard video: cards fade in staggered, bars grow).
    /// </summary>
    public static void Enter(FrameworkElement section)
    {
        if (Off) return;
        if (!Full) { Rise(section, 0, 8, 220); return; }
        section.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1, Ms(160)));
        section.Dispatcher.BeginInvoke(new Action(() => Stagger(section)), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The cards (ShellCard surfaces) of a view, in reading order, fade and rise one after the other.</summary>
    public static void Stagger(FrameworkElement root, int max = 28)
    {
        if (!Full || !root.IsVisible) return;
        var card = Application.Current?.TryFindResource("ShellCard") as SolidColorBrush;
        var cards = new List<FrameworkElement>();
        void Walk(DependencyObject d, int depth)
        {
            if (cards.Count >= max * 2 || depth > 40) return;
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is FrameworkElement { IsVisible: false }) continue;
                if (c is Border b && card != null && b.Background is SolidColorBrush sb && sb.Color == card.Color && b.ActualWidth > 40 && b.ActualHeight > 24)
                { cards.Add(b); continue; }          // a card moves as a whole
                Walk(c, depth + 1);
            }
        }
        Walk(root, 0);
        var ordered = cards.Select(c =>
        {
            Point p;
            try { p = c.TranslatePoint(new Point(0, 0), root); } catch { p = new Point(); }
            return (c, p);
        }).Where(x => x.p.Y < root.ActualHeight + 40).OrderBy(x => Math.Round(x.p.Y / 30)).ThenBy(x => x.p.X).Take(max).ToList();
        for (int i = 0; i < ordered.Count; i++) Rise(ordered[i].c, 40 + i * 45, 14, 380);
    }

    // ------------------------------------------------------------------ bars that grow (Reports)
    /// <summary>Set on the bar panel: it grows from the left when it appears (full level).</summary>
    public static readonly DependencyProperty GrowProperty = DependencyProperty.RegisterAttached(
        "Grow", typeof(bool), typeof(Motion), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not FrameworkElement fe || e.NewValue is not true) return;
            fe.Loaded += (_, _) => Grow(fe);
            fe.IsVisibleChanged += (_, a) => { if (a.NewValue is true) Grow(fe); };
        }));
    public static bool GetGrow(DependencyObject d) => (bool)d.GetValue(GrowProperty);
    public static void SetGrow(DependencyObject d, bool v) => d.SetValue(GrowProperty, v);

    private static void Grow(FrameworkElement fe)
    {
        if (!Full || !fe.IsVisible) return;
        if (fe.RenderTransform is not ScaleTransform s || s.IsFrozen) { s = new ScaleTransform(1, 1); fe.RenderTransform = s; }
        fe.RenderTransformOrigin = new Point(0, 0.5);
        s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, Ms(700)) { BeginTime = TimeSpan.FromMilliseconds(180), EasingFunction = Out });
    }

    // ------------------------------------------------------------------ start-up reveal (main window)
    /// <summary>
    /// The splash after the sign-in: the logo on a dark green glow, it flies to its place at the top left and a circle opens the app from there.
    /// Calls done() when finished (also right away when animations are off).
    /// </summary>
    public static void Reveal(Grid overlay, FrameworkElement logo, FrameworkElement target, Action done)
    {
        void Finish() { overlay.Visibility = Visibility.Collapsed; overlay.Clip = null; done(); }
        if (Off) { Finish(); return; }
        if (!Full)
        {
            var f = new DoubleAnimation(1, 0, Ms(380)) { BeginTime = TimeSpan.FromMilliseconds(250) };
            f.Completed += (_, _) => Finish();
            overlay.BeginAnimation(UIElement.OpacityProperty, f);
            return;
        }
        overlay.Visibility = Visibility.Visible;
        overlay.UpdateLayout();
        // 1) logo breathes in
        var lt = new TransformGroup();
        var ls = new ScaleTransform(0.6, 0.6); var lm = new TranslateTransform();
        lt.Children.Add(ls); lt.Children.Add(lm);
        logo.RenderTransformOrigin = new Point(0.5, 0.5);
        logo.RenderTransform = lt;
        logo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)));
        ls.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(520)) { EasingFunction = OutBack });
        ls.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(520)) { EasingFunction = OutBack });

        // 2) it moves to the logo at the top left and shrinks to its size
        Point from, to;
        try
        {
            from = logo.TranslatePoint(new Point(logo.ActualWidth / 2, logo.ActualHeight / 2), overlay);
            to = target.TranslatePoint(new Point(target.ActualWidth / 2, target.ActualHeight / 2), overlay);
        }
        catch { Finish(); return; }
        double scale = logo.ActualWidth > 0 ? Math.Max(0.2, target.ActualWidth / logo.ActualWidth) : 0.4;
        var move = TimeSpan.FromMilliseconds(900);
        var dur = TimeSpan.FromMilliseconds(560);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        lm.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, to.X - from.X, dur) { BeginTime = move, EasingFunction = ease });
        lm.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, to.Y - from.Y, dur) { BeginTime = move, EasingFunction = ease });
        ls.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, scale, dur) { BeginTime = move, EasingFunction = ease });
        ls.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, scale, dur) { BeginTime = move, EasingFunction = ease });

        // 3) a circle opens the app from the logo
        var hole = new EllipseGeometry(to, 0, 0);
        var all = new RectangleGeometry(new Rect(0, 0, Math.Max(1, overlay.ActualWidth), Math.Max(1, overlay.ActualHeight)));
        overlay.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, all, hole);
        double radius = Math.Sqrt(Math.Pow(Math.Max(to.X, overlay.ActualWidth - to.X), 2) + Math.Pow(Math.Max(to.Y, overlay.ActualHeight - to.Y), 2)) + 20;
        var open = TimeSpan.FromMilliseconds(1380);
        var grow = new DoubleAnimation(0, radius, TimeSpan.FromMilliseconds(720)) { BeginTime = open, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        grow.Completed += (_, _) => Finish();
        hole.BeginAnimation(EllipseGeometry.RadiusXProperty, grow);
        hole.BeginAnimation(EllipseGeometry.RadiusYProperty, new DoubleAnimation(0, radius, TimeSpan.FromMilliseconds(720)) { BeginTime = open, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } });
        // the logo itself fades as the app appears (the real one is underneath)
        logo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(260)) { BeginTime = open + TimeSpan.FromMilliseconds(120) });
    }
}
