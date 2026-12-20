using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.7.3 the day / night button's icon, drawn (not a font glyph) so it can change shape: the sun's rays fold in and turn
/// while its disc grows and a shadow slides over it into a crescent moon, and back. About half a second, transforms and
/// geometry only; instant when animations are off.
/// </summary>
public sealed class SunMoonIcon : UserControl
{
    public static readonly DependencyProperty IsSunProperty = DependencyProperty.Register(nameof(IsSun), typeof(bool), typeof(SunMoonIcon),
        new PropertyMetadata(false, (d, e) => ((SunMoonIcon)d).Morph((bool)e.NewValue, animate: true)));

    /// <summary>True: a sun (shown in night mode - click for day); false: a crescent moon.</summary>
    public bool IsSun { get => (bool)GetValue(IsSunProperty); set => SetValue(IsSunProperty, value); }

    public const double Size = 18, MorphMs = 520;
    private const double C = Size / 2;
    private readonly EllipseGeometry _body = new(new Point(C, C), 4.3, 4.3);
    private readonly EllipseGeometry _bite = new(new Point(C + 16, C - 16), 5.6, 5.6);
    private readonly Canvas _rays = new() { Width = Size, Height = Size };
    private readonly RotateTransform _turn = new(0, C, C);
    private readonly ScaleTransform _grow = new(1, 1, C, C);
    private readonly RotateTransform _spin = new(0, C, C);

    public SunMoonIcon()
    {
        Width = Size; Height = Size; Focusable = false; IsHitTestVisible = false;
        var body = new Path { Data = new CombinedGeometry(GeometryCombineMode.Exclude, _body, _bite) };
        body.SetBinding(Shape.FillProperty, new Binding(nameof(Foreground)) { Source = this });
        for (int i = 0; i < 8; i++)
        {
            double a = i * Math.PI / 4, r1 = 6.4, r2 = 8.6;
            var l = new Line { X1 = C + r1 * Math.Cos(a), Y1 = C + r1 * Math.Sin(a), X2 = C + r2 * Math.Cos(a), Y2 = C + r2 * Math.Sin(a),
                               StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            l.SetBinding(Shape.StrokeProperty, new Binding(nameof(Foreground)) { Source = this });
            _rays.Children.Add(l);
        }
        var tg = new TransformGroup(); tg.Children.Add(_grow); tg.Children.Add(_turn);
        _rays.RenderTransform = tg;
        var g = new Grid { Width = Size, Height = Size, RenderTransform = _spin };
        g.Children.Add(_rays); g.Children.Add(body);
        Content = g;
        Morph(IsSun, animate: false);
    }

    /// <summary>For the self-test: the shape now (body radius, bite centre, rays visible).</summary>
    internal (double Radius, Point Bite, double Rays) Shape3 => (_body.RadiusX, _bite.Center, _rays.Opacity);

    private void Morph(bool sun, bool animate)
    {
        double radius = sun ? 4.3 : 7.0;
        var bite = sun ? new Point(C + 16, C - 16) : new Point(C + 3.8, C - 3.6);
        double rays = sun ? 1 : 0, scale = sun ? 1 : 0.4, turn = sun ? 0 : -60;
        bool now = !animate || Core.Motion.Off || !IsLoaded;
        var d = TimeSpan.FromMilliseconds(now ? 0 : MorphMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        void To(Animatable target, DependencyProperty p, double v, double delay = 0)
        {
            if (now) { target.BeginAnimation(p, null); target.SetValue(p, v); return; }
            target.BeginAnimation(p, new DoubleAnimation(v, d) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(delay) }, HandoffBehavior.SnapshotAndReplace);
        }
        To(_body, EllipseGeometry.RadiusXProperty, radius); To(_body, EllipseGeometry.RadiusYProperty, radius);
        if (now) { _bite.BeginAnimation(EllipseGeometry.CenterProperty, null); _bite.Center = bite; }
        else _bite.BeginAnimation(EllipseGeometry.CenterProperty, new PointAnimation(bite, d) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        To(_grow, ScaleTransform.ScaleXProperty, scale); To(_grow, ScaleTransform.ScaleYProperty, scale);
        To(_turn, RotateTransform.AngleProperty, turn);
        if (now) { _rays.BeginAnimation(OpacityProperty, null); _rays.Opacity = rays; }
        else _rays.BeginAnimation(OpacityProperty, new DoubleAnimation(rays, TimeSpan.FromMilliseconds(MorphMs * (sun ? 1 : 0.6))) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        // a small half turn of the whole icon as it changes
        if (!now)
            _spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(sun ? -90 : 90, 0, d) { EasingFunction = ease });
    }
}
