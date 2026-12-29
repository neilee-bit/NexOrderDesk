using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views;

/// <summary>
/// 1.0 the Home clock (like the new design): big digital hours and minutes with AM / PM - no seconds - a thin bar showing how
/// much of the day has gone, and the date ("FRI, DECEMBER 25, 2026"). It wakes once a minute, exactly when the minute changes,
/// so it costs nothing. The digits are drawn as seven-segment shapes (no extra font needed), with a soft glow at night.
/// </summary>
public sealed class HomeClock : Border
{
    private readonly SegmentDigits _digits = new();
    private readonly TextBlock _ampm = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 4) };
    private readonly Border _fill = new() { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Grid _bar = new() { Height = 6, Margin = new Thickness(0, 14, 0, 0), MaxWidth = 280 };
    private readonly TextBlock _date = new() { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0), FontFamily = new FontFamily("Cascadia Mono, Consolas") };
    private readonly DispatcherTimer _timer = new();

    /// <summary>1.0.3 Home: smaller digits, no day bar and no date line (the calendar header shows the date).</summary>
    public bool Small
    {
        get => _small;
        set
        {
            _small = value;
            _digits.DigitHeight = value ? 34 : 58;
            _ampm.FontSize = value ? 14 : 20; _ampm.Margin = new Thickness(6, 0, 0, value ? 2 : 4);
            _bar.Visibility = _date.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            Padding = value ? new Thickness(18, 12, 18, 12) : new Thickness(20, 22, 20, 18);
            _digits.InvalidateMeasure(); _digits.InvalidateVisual();
        }
    }
    private bool _small;

    public HomeClock()
    {
        CornerRadius = new CornerRadius(18); BorderThickness = new Thickness(1); Padding = new Thickness(20, 22, 20, 18);
        SetResourceReference(BackgroundProperty, "ShellPanel");
        SetResourceReference(BorderBrushProperty, "ShellLine");
        _ampm.SetResourceReference(TextBlock.ForegroundProperty, "ClockInk");
        _date.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        _digits.SetResourceReference(SegmentDigits.InkProperty, "ClockInk");
        _digits.SetResourceReference(SegmentDigits.GlowProperty, "Brand");
        var track = new Border { CornerRadius = new CornerRadius(3) };
        track.SetResourceReference(BackgroundProperty, "ClockTrack");
        _fill.SetResourceReference(BackgroundProperty, "Brand");
        _bar.Children.Add(track); _bar.Children.Add(_fill);
        var top = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        top.Children.Add(_digits); top.Children.Add(_ampm);
        var stack = new StackPanel();
        stack.Children.Add(top); stack.Children.Add(_bar); stack.Children.Add(_date);
        Child = stack;
        System.Windows.Automation.AutomationProperties.SetName(this, "Clock");
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => Tick();
        Unloaded += (_, _) => _timer.Stop();
        _bar.SizeChanged += (_, _) => Show(DateTime.Now);
    }

    /// <summary>"08:39" and "PM" (12-hour, leading zero, no seconds).</summary>
    public static (string Time, string AmPm) Format(DateTime t) => (t.ToString("hh:mm", CultureInfo.InvariantCulture), t.Hour < 12 ? "AM" : "PM");

    /// <summary>"FRI, DECEMBER 25, 2026".</summary>
    public static string DateLine(DateTime t) => t.ToString("ddd, MMMM d, yyyy", CultureInfo.InvariantCulture).ToUpperInvariant();

    /// <summary>How much of the day has gone (0 … 1).</summary>
    public static double DayGone(DateTime t) => t.TimeOfDay.TotalMinutes / (24 * 60);

    /// <summary>For the self-test: what is on screen now.</summary>
    internal string ShownTime => _digits.Text + " " + _ampm.Text;
    internal string ShownDate => _date.Text;

    private void Tick()
    {
        var now = DateTime.Now;
        Show(now);
        // wake again just after the next minute starts
        _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(200, 60_000 - now.Second * 1000 - now.Millisecond + 30));
        _timer.Start();
    }

    internal void Show(DateTime now)
    {
        var (time, ampm) = Format(now);
        _digits.Text = time;
        _ampm.Text = ampm;
        _date.Text = DateLine(now);
        double w = _bar.ActualWidth > 0 ? _bar.ActualWidth : 280;
        _fill.Width = Math.Max(6, w * DayGone(now));
        _bar.ToolTip = $"{Math.Round(DayGone(now) * 100)} % of the day has gone";
    }
}

/// <summary>Seven-segment digits and a colon, drawn as slanted shapes.</summary>
public sealed class SegmentDigits : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(SegmentDigits),
        new FrameworkPropertyMetadata("00:00", FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(SegmentDigits),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GlowProperty = DependencyProperty.Register(nameof(Glow), typeof(Brush), typeof(SegmentDigits),
        new FrameworkPropertyMetadata(null, (d, _) => ((SegmentDigits)d).UpdateGlow()));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public Brush? Glow { get => (Brush?)GetValue(GlowProperty); set => SetValue(GlowProperty, value); }

    public double DigitHeight { get; set; } = 58;
    private double DW => DigitHeight * 0.52;      // digit width
    private double T => DigitHeight * 0.1;        // segment thickness (1.0.1 a little finer)
    private double Gap => DigitHeight * 0.16;     // space between digits

    public SegmentDigits()
    {
        ShellTheme.Changed += UpdateGlow;
        Unloaded += (_, _) => ShellTheme.Changed -= UpdateGlow;
        Loaded += (_, _) => { ShellTheme.Changed -= UpdateGlow; ShellTheme.Changed += UpdateGlow; UpdateGlow(); };
    }

    private void UpdateGlow()
    {
        if (LiteMode.On || !ShellTheme.IsDark || Glow is not SolidColorBrush g) { Effect = null; return; }
        Effect = new DropShadowEffect { Color = g.Color, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.55, RenderingBias = RenderingBias.Performance };
    }

    private double CharWidth(char c) => c == ':' ? T * 2.6 : DW;

    protected override Size MeasureOverride(Size available)
    {
        double w = 0;
        foreach (char c in Text) w += CharWidth(c) + Gap;
        return new Size(Math.Max(0, w - Gap) + DigitHeight * 0.1, DigitHeight);
    }

    // segments: a top, b upper right, c lower right, d bottom, e lower left, f upper left, g middle
    private static readonly Dictionary<char, string> On = new()
    {
        ['0'] = "abcdef", ['1'] = "bc", ['2'] = "abged", ['3'] = "abgcd", ['4'] = "fgbc", ['5'] = "afgcd",
        ['6'] = "afgedc", ['7'] = "abc", ['8'] = "abcdefg", ['9'] = "abcdfg", ['-'] = "g", [' '] = "",
    };

    protected override void OnRender(DrawingContext dc)
    {
        double x = DigitHeight * 0.06, h = DigitHeight, t = T, slant = 0.08;
        var ink = Ink;
        var faint = ink.Clone(); faint.Opacity = 0.045; faint.Freeze();
        foreach (char c in Text)
        {
            if (c == ':')
            {
                double cx = x + t * 1.3;
                foreach (double cy in new[] { h * 0.34, h * 0.68 })
                    dc.DrawRectangle(ink, null, new Rect(cx - t / 2 + (h - cy) * slant, cy - t / 2, t, t));
                x += CharWidth(c) + Gap;
                continue;
            }
            var lit = On.TryGetValue(c, out var l) ? l : "";
            foreach (char seg in "abcdefg")
            {
                var geo = Segment(seg, x, h, DW, t, slant);
                dc.DrawGeometry(lit.Contains(seg) ? ink : faint, null, geo);
            }
            x += DW + Gap;
        }
    }

    /// <summary>One segment as a hexagon with pointed ends, leaning slightly forward.</summary>
    private static Geometry Segment(char s, double x0, double h, double w, double t, double slant)
    {
        double half = h / 2, g = t * 0.18;   // g: the small gap between segments
        Point P(double x, double y) => new(x0 + x + (h - y) * slant, y);
        (Point A, Point B, bool Horizontal) line = s switch
        {
            'a' => (new Point(0, t / 2), new Point(w, t / 2), true),
            'g' => (new Point(0, half), new Point(w, half), true),
            'd' => (new Point(0, h - t / 2), new Point(w, h - t / 2), true),
            'f' => (new Point(t / 2, 0), new Point(t / 2, half), false),
            'b' => (new Point(w - t / 2, 0), new Point(w - t / 2, half), false),
            'e' => (new Point(t / 2, half), new Point(t / 2, h), false),
            _ => (new Point(w - t / 2, half), new Point(w - t / 2, h), false),
        };
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            double r = t / 2;
            if (line.Horizontal)
            {
                double y = line.A.Y, xa = line.A.X + g + r * 0.2, xb = line.B.X - g - r * 0.2;
                ctx.BeginFigure(P(xa, y), true, true);
                ctx.PolyLineTo(new[] { P(xa + r, y - r), P(xb - r, y - r), P(xb, y), P(xb - r, y + r), P(xa + r, y + r) }, true, false);
            }
            else
            {
                double xx = line.A.X, ya = line.A.Y + g + r * 0.2, yb = line.B.Y - g - r * 0.2;
                ctx.BeginFigure(P(xx, ya), true, true);
                ctx.PolyLineTo(new[] { P(xx + r, ya + r), P(xx + r, yb - r), P(xx, yb), P(xx - r, yb - r), P(xx - r, ya + r) }, true, false);
            }
        }
        geo.Freeze();
        return geo;
    }
}
