using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NexOrderDesk.Services;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.6.2 animations. The Admin picks one style for everyone (Admin → Company server &amp; backups):
/// <list type="bullet">
/// <item><b>simple</b> (default) - like v0.6.0: a section fades in and rises a little.</item>
/// <item><b>flow</b> - smooth view changes: the section slides in, cards follow softly and lift a little under the mouse.</item>
/// <item><b>showcase</b> - a short shimmer skeleton, then the cards rise in one after the other, bars grow, cards lift under the mouse,
/// and a short logo reveal after the sign-in.</item>
/// </list>
/// Everyone can still switch animations off for their own PC (My profile → Animations).
/// Timings use 100 / 150 / 200 / 300 ms with ease-out, and only opacity and transforms move (cheap to draw).
/// </summary>
public static class Motion
{
    public const string Simple = "simple", Flow = "flow", Showcase = "showcase";
    public static readonly string[] Styles = { Simple, Flow, Showcase };

    public static event Action? Changed;

    /// <summary>The company style (from the Admin; remembered on this PC so it applies from the start).</summary>
    public static string Style
    {
        get => Styles.Contains(UiPrefs.Instance.AnimStyle) ? UiPrefs.Instance.AnimStyle : Simple;
        set
        {
            var v = Styles.Contains(value) ? value : Simple;
            if (UiPrefs.Instance.AnimStyle == v) return;
            UiPrefs.Instance.AnimStyle = v; UiPrefs.Instance.Save();
            Changed?.Invoke();
        }
    }

    /// <summary>This person on this PC: animations on (default) or off.</summary>
    public static bool Enabled
    {
        get => UiPrefs.Instance.Animations != "off";
        set
        {
            var v = value ? "on" : "off";
            if (UiPrefs.Instance.Animations == v) return;
            UiPrefs.Instance.Animations = v; UiPrefs.Instance.Save();
            Changed?.Invoke();
        }
    }

    public static bool Off => !Enabled;

    /// <summary>
    /// v0.6.4 Lite mode (on by default, My profile): the simple style whatever the Admin picked, no shadows under cards and
    /// buttons, and animations drawn at 30 frames a second - for older office PCs (4 GB, Core i3 / i5 4th gen).
    /// </summary>
    public static bool Lite => UiPrefs.Instance.LiteMode;

    /// <summary>The style that is actually used on this PC (Simple in Lite mode).</summary>
    public static string Effective => Lite ? Simple : Style;
    /// <summary>The style in use right now ("off" when switched off).</summary>
    public static string Current => Enabled ? Effective : "off";

    public static string StyleName(string s) => s switch { Flow => "Flow", Showcase => "Showcase", _ => "Simple" };

    private static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static Duration D(int ms) => TimeSpan.FromMilliseconds(ms);
    private static TimeSpan T(int ms) => TimeSpan.FromMilliseconds(ms);

    /// <summary>The element's move transform (null when it already has another transform, which is left alone).</summary>
    private static TranslateTransform? Translate(UIElement e)
    {
        if (e.RenderTransform is TranslateTransform t && !t.IsFrozen) return t;
        if (e.RenderTransform != null && e.RenderTransform != Transform.Identity) return null;
        t = new TranslateTransform(); e.RenderTransform = t; return t;
    }

    /// <summary>Fades from 0 (hidden while it waits for its turn) and leaves the element fully visible afterwards.</summary>
    private static void FadeFromZero(UIElement e, int delay, int ms)
    {
        var fade = new DoubleAnimation(0, 1, D(ms)) { BeginTime = T(delay), EasingFunction = Out };
        fade.Completed += (_, _) => { e.Opacity = 1; e.BeginAnimation(UIElement.OpacityProperty, null); };
        e.Opacity = 0;
        e.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Fade + rise (or slide) of one element.</summary>
    public static void Rise(UIElement e, int delay = 0, double dy = 10, int ms = 300, double dx = 0)
    {
        if (Off) return;
        FadeFromZero(e, delay, Math.Min(ms, 200));
        if (Translate(e) is not { } t) return;
        if (dy != 0) t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, D(ms)) { BeginTime = T(delay), EasingFunction = Out });
        if (dx != 0) t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, D(ms)) { BeginTime = T(delay), EasingFunction = Out });
    }

    /// <summary>Slide in from the left (side bar icons after the sign-in, Flow and Showcase).</summary>
    public static void SlideIn(UIElement e, int delay)
    {
        if (Off || Effective == Simple) return;
        FadeFromZero(e, delay, 200);
        Translate(e)?.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-12, 0, D(300)) { BeginTime = T(delay), EasingFunction = Out });
    }

    // ------------------------------------------------------------------ a section becomes visible
    /// <summary>Set by the main window: the shimmer skeleton shown over the sections (Showcase).</summary>
    public static FrameworkElement? Skeleton { get; set; }

    public static void Enter(FrameworkElement section)
    {
        switch (Current)
        {
            case "off": return;
            case Simple:     // like v0.6.0 (Lite mode: shorter, 150 ms)
                if (Lite) Rise(section, 0, 6, 150); else Rise(section, 0, 10, 240);
                return;
            case Flow:
                Rise(section, 0, 0, 300, dx: 18);
                section.Dispatcher.BeginInvoke(new Action(() => Stagger(section, baseDelay: 60, step: 25, dy: 6, max: 14)), System.Windows.Threading.DispatcherPriority.Loaded);
                return;
            case Showcase:
                ShowSkeleton(300);
                section.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, D(150)) { BeginTime = T(280) });
                section.Dispatcher.BeginInvoke(new Action(() => Stagger(section, baseDelay: 300, step: 40, dy: 14, max: 24)), System.Windows.Threading.DispatcherPriority.Loaded);
                return;
        }
    }

    /// <summary>The cards (ShellCard surfaces) of a view, in reading order, come in one after the other and lift under the mouse.</summary>
    public static void Stagger(FrameworkElement root, int baseDelay = 40, int step = 40, double dy = 14, int max = 24)
    {
        if (Off || Effective == Simple || !root.IsVisible) return;
        if (Application.Current?.TryFindResource("ShellCard") is not SolidColorBrush card) return;
        var cards = new List<FrameworkElement>();
        void Walk(DependencyObject d, int depth)
        {
            if (cards.Count >= max * 2 || depth > 30) return;
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is FrameworkElement { IsVisible: false }) continue;
                if (c is Border b && b.Background is SolidColorBrush sb && sb.Color == card.Color && b.ActualWidth > 40 && b.ActualHeight > 24)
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
        for (int i = 0; i < ordered.Count; i++)
        {
            Rise(ordered[i].c, baseDelay + i * step, dy, 300);
            Hover(ordered[i].c);
        }
    }

    // ------------------------------------------------------------------ cards lift under the mouse (Flow: 2 px, Showcase: 5 px)
    private static readonly DependencyProperty HoverOnProperty = DependencyProperty.RegisterAttached("HoverOn", typeof(bool), typeof(Motion), new PropertyMetadata(false));

    private static void Hover(FrameworkElement e)
    {
        if ((bool)e.GetValue(HoverOnProperty)) return;
        e.SetValue(HoverOnProperty, true);
        e.MouseEnter += (_, _) => Lift(e, Effective == Showcase ? -5 : -2);
        e.MouseLeave += (_, _) => Lift(e, 0);
    }

    private static void Lift(FrameworkElement e, double y)
    {
        if (Off || Effective == Simple) y = 0;
        if (Translate(e) is not { } t) return;
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, D(y == 0 ? 150 : 200)) { EasingFunction = Out });
    }

    // ------------------------------------------------------------------ shimmer skeleton (Showcase)
    private static void ShowSkeleton(int holdMs)
    {
        if (Skeleton is not { } sk) return;
        sk.Visibility = Visibility.Visible;
        var shimmer = sk.Tag as TranslateTransform;
        shimmer?.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-1, 1, D(900)) { RepeatBehavior = RepeatBehavior.Forever });
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, T(0)));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(1, T(100), Out));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, T(holdMs)));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, T(holdMs + 150), Out));
        fade.Completed += (_, _) =>
        {
            sk.Visibility = Visibility.Collapsed;
            shimmer?.BeginAnimation(TranslateTransform.XProperty, null);     // no work while hidden
        };
        sk.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    // ------------------------------------------------------------------ bars that grow (Reports; Flow and Showcase)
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
        if (Off || Effective == Simple || !fe.IsVisible) return;
        if (fe.RenderTransform is not ScaleTransform s || s.IsFrozen) { s = new ScaleTransform(1, 1); fe.RenderTransform = s; }
        fe.RenderTransformOrigin = new Point(0, 0.5);
        s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, D(300)) { BeginTime = T(Effective == Showcase ? 300 : 100), EasingFunction = Out });
    }

    // ------------------------------------------------------------------ logo reveal after the sign-in (Showcase only, about one second)
    public static void Reveal(Grid overlay, FrameworkElement logo, FrameworkElement target, Action done)
    {
        void Finish() { overlay.Visibility = Visibility.Collapsed; overlay.Clip = null; done(); }
        if (Off || Effective != Showcase) { Finish(); return; }
        overlay.Visibility = Visibility.Visible;
        overlay.UpdateLayout();
        var group = new TransformGroup();
        var ls = new ScaleTransform(0.85, 0.85); var lm = new TranslateTransform();
        group.Children.Add(ls); group.Children.Add(lm);
        logo.RenderTransformOrigin = new Point(0.5, 0.5);
        logo.RenderTransform = group;
        logo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, D(200)) { EasingFunction = Out });
        ls.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.85, 1, D(300)) { EasingFunction = Out });
        ls.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.85, 1, D(300)) { EasingFunction = Out });

        Point from, to;
        try
        {
            from = logo.TranslatePoint(new Point(logo.ActualWidth / 2, logo.ActualHeight / 2), overlay);
            to = target.TranslatePoint(new Point(target.ActualWidth / 2, target.ActualHeight / 2), overlay);
        }
        catch { Finish(); return; }
        double scale = logo.ActualWidth > 0 ? Math.Max(0.2, target.ActualWidth / logo.ActualWidth) : 0.4;
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var move = T(450);
        lm.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, to.X - from.X, D(300)) { BeginTime = move, EasingFunction = ease });
        lm.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, to.Y - from.Y, D(300)) { BeginTime = move, EasingFunction = ease });
        ls.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, scale, D(300)) { BeginTime = move, EasingFunction = ease });
        ls.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, scale, D(300)) { BeginTime = move, EasingFunction = ease });

        var hole = new EllipseGeometry(to, 0, 0);
        var all = new RectangleGeometry(new Rect(0, 0, Math.Max(1, overlay.ActualWidth), Math.Max(1, overlay.ActualHeight)));
        overlay.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, all, hole);
        double radius = Math.Sqrt(Math.Pow(Math.Max(to.X, overlay.ActualWidth - to.X), 2) + Math.Pow(Math.Max(to.Y, overlay.ActualHeight - to.Y), 2)) + 20;
        var open = T(750);
        var grow = new DoubleAnimation(0, radius, D(300)) { BeginTime = open, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        grow.Completed += (_, _) => Finish();
        hole.BeginAnimation(EllipseGeometry.RadiusXProperty, grow);
        hole.BeginAnimation(EllipseGeometry.RadiusYProperty, new DoubleAnimation(0, radius, D(300)) { BeginTime = open, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } });
        logo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, D(150)) { BeginTime = open });
    }
}
