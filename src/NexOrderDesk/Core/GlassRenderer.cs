using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0.5 draws Liquid glass from a look (GlassMode) and its settings (GlassParams). It makes the brushes the whole app already
/// uses (ShellBg, ShellPanel, ShellCard, ShellLine ...), so every window, panel, menu and control changes at once.
///
///  * The colour field behind the glass: a base colour with soft light pools, warped by Distortion, lit from the Light
///    direction, softened by Blur. In the Quality profile it is drawn once into a picture with a real gaussian blur and frost
///    grain (cached, so nothing is drawn again while working); in the Performance profile it is a light gradient drawing.
///  * Each pane: the look's tint (Tint, Opacity, Frost), a thickness shade at the bottom (Depth), a soft light inside the top
///    edge (Inner highlight), lens light bent along its edges (Refraction) and a sheen streak across it (Specular), turned
///    towards the light. Lists, cards and inputs keep a calm, nearly solid surface (Surface contrast) so text stays readable.
///  * The rim: bright where the light hits, with prism colours (Dispersion); its width is Border thickness.
///  * The shadow under raised glass follows the light (Glass shadow, Depth).
/// </summary>
public static class GlassRenderer
{
    /// <summary>What makes each look different (not only its colours): its base, tint, rim, light pools and which optics it uses.</summary>
    public sealed record Recipe(string BaseDark, string BaseLight, string TintDark, string TintLight, string RimDark, string RimLight,
                                (string Colour, double Alpha, double X, double Y, double R)[] Pools, double PoolBoost, double LensBoost,
                                double MilkBoost, bool Grain, double ContentFloor);

    public static Recipe RecipeOf(GlassMode m) => m switch
    {
        GlassMode.ClearLiquid => new("#070A12", "#E7EEF8", "#0E131C", "#FFFFFF", "#FFFFFF", "#FFFFFF",
            new[] { ("brand", 0.55, 0.14, 0.10, 0.50), ("#3A7BFF", 0.50, 0.90, 0.28, 0.46), ("#2BD4B4", 0.42, 0.42, 1.00, 0.55), ("#FF6FA8", 0.30, 0.72, 0.78, 0.36) },
            1.25, 1.35, 0.4, false, 0.50),
        GlassMode.Frosted => new("#0C1019", "#EEF2F7", "#1C2331", "#F8FAFD", "#F2F6FF", "#FFFFFF",
            new[] { ("brand", 0.34, 0.18, 0.14, 0.62), ("#7FA8FF", 0.34, 0.86, 0.30, 0.58), ("#8EE6D2", 0.30, 0.48, 1.02, 0.66) },
            0.9, 0.5, 1.6, true, 0.62),
        GlassMode.Blur => new("#090C14", "#EDF1F7", "#121826", "#FFFFFF", "#E6EEFF", "#FFFFFF",
            new[] { ("brand", 0.46, 0.10, 0.20, 0.70), ("#3A7BFF", 0.44, 0.88, 0.42, 0.70), ("#2BD4B4", 0.30, 0.50, 1.05, 0.70) },
            1.0, 0.3, 0.6, false, 0.58),
        GlassMode.DarkCrystal => new("#040507", "#DADFE6", "#090B10", "#E9ECF1", "#A9BCD3", "#FFFFFF",
            new[] { ("#3A4A66", 0.55, 0.16, 0.12, 0.55), ("brand", 0.20, 0.88, 0.30, 0.42), ("#26344A", 0.50, 0.50, 1.00, 0.62) },
            0.7, 0.8, 0.3, false, 0.80),
        GlassMode.Minimal => new("#0A0D12", "#F1F3F6", "#10141A", "#FFFFFF", "#FFFFFF", "#FFFFFF",
            new[] { ("brand", 0.16, 0.15, 0.12, 0.60), ("#6E8AB8", 0.14, 0.88, 0.36, 0.60) },
            0.6, 0.3, 0.3, false, 0.66),
        _ /* Midnight Crystal */ => new("#05070D", "#E6ECF5", "#0B1322", "#F3F7FD", "#CDEBFF", "#FFFFFF",
            new[] { ("#5FB8FF", 0.46, 0.14, 0.08, 0.52), ("#4B5BFF", 0.40, 0.92, 0.32, 0.50), ("#2BD4B4", 0.30, 0.46, 1.02, 0.58), ("brand", 0.20, 0.70, 0.84, 0.34) },
            1.0, 1.0, 0.8, true, 0.60),
    };

    /// <summary>Quality on a PC with full graphics hardware, Performance otherwise (or when chosen).</summary>
    public static bool UseQuality(GlassQuality q) => q switch
    {
        GlassQuality.Quality => true,
        GlassQuality.Performance => false,
        _ => (RenderCapability.Tier >> 16) >= 2
    };

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static Color A(Color c, double a) => Color.FromArgb((byte)Math.Clamp(Math.Round(a * 255), 0, 255), c.R, c.G, c.B);
    private static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    private static double F(int v) => v / 100.0;
    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
    private static SolidColorBrush Solid(Color c) => Frozen(new SolidColorBrush(c));

    /// <summary>Points where the light enters and leaves a unit square (0° = from the top, clockwise).</summary>
    private static (Point From, Point To) LightAxis(int degrees)
    {
        var a = degrees * Math.PI / 180;
        double sx = Math.Sin(a), cy = Math.Cos(a);
        return (new Point(0.5 + 0.5 * sx, 0.5 - 0.5 * cy), new Point(0.5 - 0.5 * sx, 0.5 + 0.5 * cy));
    }

    /// <summary>The shadow falls away from the light (in WPF's DropShadow angle: 0 = right, counter-clockwise).</summary>
    public static double ShadowAngle(int lightDegrees)
    {
        var a = lightDegrees * Math.PI / 180;
        var phi = Math.Atan2(-Math.Cos(a), -Math.Sin(a)) * 180 / Math.PI;
        return (phi + 360) % 360;
    }

    // ================================================================ the whole set of brushes
    /// <summary>
    /// The glass brushes for a look, its settings and the day / night colours. <paramref name="backdrop"/> is the size of the
    /// picture behind the glass (smaller for previews).
    /// </summary>
    public static ResourceDictionary Build(GlassMode mode, GlassParams p, bool dark, Color brand, bool quality, bool reduceTransparency, Size? backdrop = null)
    {
        var r = RecipeOf(mode);
        var d = new ResourceDictionary();
        double strength = 0.35 + F(p.Strength) * 1.0;                  // 0.35 .. 1.35
        double light = 0.25 + F(p.LightIntensity) * 1.0;               // 0.25 .. 1.25

        // ---- the colour field behind
        d["ShellBg"] = quality ? FieldPicture(mode, p, dark, brand, backdrop ?? new Size(800, 500)) : FieldDrawing(mode, p, dark, brand);

        // ---- pane colours
        var neutral = C(dark ? "#10141B" : "#FFFFFF");
        var tint = C(dark ? r.TintDark : r.TintLight);
        var pane = Mix(neutral, tint, F(p.Tint));
        double milk = F(p.Frost) * r.MilkBoost;
        pane = Mix(pane, dark ? C("#AAB6C8") : Colors.White, Math.Min(0.35, milk * (dark ? 0.10 : 0.30)));

        double panelA = 0.16 + F(p.Opacity) * 0.80;
        if (reduceTransparency) panelA = Math.Max(panelA, 0.94);
        double contentA = Math.Clamp(Math.Max(r.ContentFloor, panelA + 0.30) + F(p.Contrast) * 0.30, 0.50, 0.985);
        if (reduceTransparency) contentA = Math.Max(contentA, 0.97);
        double raisedA = panelA + (0.97 - panelA) * 0.40;

        var content = Mix(pane, dark ? C("#0B0E13") : Colors.White, F(p.Contrast) * 0.35);
        var hover = Mix(content, dark ? Colors.White : C("#DCE3EC"), dark ? 0.07 : 0.35);

        d["ShellSide"] = Pane(pane, panelA * 0.96, p, r, dark, strength, light, quality, big: true);
        d["ShellBar"] = Pane(pane, panelA * 0.88, p, r, dark, strength, light, quality, big: true);
        d["ShellPanel"] = Pane(pane, panelA, p, r, dark, strength, light, quality, big: true);
        d["ShellRaised"] = Pane(Mix(pane, dark ? Colors.White : C("#F4F7FB"), dark ? 0.05 : 0.2), raisedA, p, r, dark, strength, light, quality, big: true);
        d["ShellGlass"] = Pane(pane, panelA + (0.95 - panelA) * 0.55, p, r, dark, strength, light, quality, big: true);
        d["ShellCard"] = Pane(content, contentA, p, r, dark, strength, light, quality, big: false);
        d["ShellRow"] = Pane(content, Math.Min(0.99, contentA + 0.03), p, r, dark, strength, light, quality, big: false);
        d["ShellCardHover"] = Pane(hover, Math.Min(0.99, contentA + 0.05), p, r, dark, strength, light, quality, big: false);
        d["ShellInput"] = Solid(A(Mix(content, dark ? Colors.Black : Colors.White, 0.25), Math.Min(0.98, contentA + 0.06)));
        d["ShellHover"] = Solid(dark ? A(Colors.White, 0.07) : A(C("#1E2A3A"), 0.05));

        // ---- the rim
        var rim = C(dark ? r.RimDark : r.RimLight);
        double edge = F(p.EdgeHighlight) * light * Math.Min(1.2, strength);
        d["ShellLine"] = Rim(rim, edge, p, dark, 1.0);
        d["ShellLineSoft"] = Rim(rim, edge, p, dark, 0.55);
        d["ShellInputLine"] = Rim(rim, Math.Max(edge, 0.55), p, dark, 1.0);
        d["GlassRim"] = new Thickness(p.Border / 10.0);

        // ---- the shadow under raised glass (follows the light)
        d["GlassShadow"] = Frozen(new DropShadowEffect
        {
            Color = dark ? Colors.Black : C("#0F172A"),
            BlurRadius = 4 + F(p.Shadow) * 22 + F(p.Depth) * 8,
            ShadowDepth = 0.5 + F(p.Depth) * 6,
            Opacity = Math.Min(0.75, F(p.Shadow) * (dark ? 0.70 : 0.40)),
            Direction = ShadowAngle(p.LightDirection),
            RenderingBias = quality ? RenderingBias.Quality : RenderingBias.Performance
        });

        // ---- frosted controls: a small glass element with a crisp mark in a restrained blue
        var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        double sh = Math.Min(0.55, (0.10 + F(p.Specular) * 0.30 + F(p.InnerHighlight) * 0.15) * light);
        sheen.GradientStops.Add(new GradientStop(A(Colors.White, sh * (dark ? 0.55 : 0.9)), 0));
        sheen.GradientStops.Add(new GradientStop(A(Colors.White, sh * 0.12), 0.5));
        sheen.GradientStops.Add(new GradientStop(A(Colors.White, 0), 0.52));
        d["CtlSheen"] = Frozen(sheen);
        d["CtlRim"] = Rim(rim, Math.Max(0.45, edge), p, dark, 0.9);
        var on = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        on.GradientStops.Add(new GradientStop(C(dark ? "#7CC0FF" : "#5AA3FF"), 0));
        on.GradientStops.Add(new GradientStop(C(dark ? "#2F7BEA" : "#1F66D1"), 1));
        d["CtlOnFill"] = Frozen(on);
        d["CtlOnInk"] = Solid(Colors.White);
        d["CtlBox"] = Solid(A(content, Math.Min(0.85, contentA)));
        return d;
    }

    // ================================================================ panes
    private static Brush Pane(Color c, double alpha, GlassParams p, Recipe r, bool dark, double strength, double light, bool quality, bool big)
    {
        alpha = Math.Clamp(alpha, 0, 1);
        double inner = F(p.InnerHighlight) * light * (dark ? 0.16 : 0.30);
        double depth = F(p.Depth) * (dark ? 0.30 : 0.10);
        var shade = dark ? Colors.Black : C("#334155");

        var (from, to) = LightAxis(p.LightDirection);
        double refr = F(p.Refraction) * r.LensBoost * strength * (dark ? 0.13 : 0.22);
        double spec = F(p.Specular) * light * strength * (dark ? 0.10 : 0.22);

        // Performance, big panes: one gradient along the light - lens light at the lit edge, the sheen, the depth shade at the far edge
        if (!quality && big)
        {
            var g = new LinearGradientBrush { StartPoint = from, EndPoint = to };
            g.GradientStops.Add(new GradientStop(A(Mix(c, Colors.White, Math.Min(0.6, inner + refr)), Math.Min(1, alpha + inner * 0.3 + refr * 0.4)), 0));
            g.GradientStops.Add(new GradientStop(A(c, alpha), 0.12));
            g.GradientStops.Add(new GradientStop(A(Mix(c, Colors.White, Math.Min(0.5, spec)), Math.Min(1, alpha + spec * 0.3)), 0.30));
            g.GradientStops.Add(new GradientStop(A(c, alpha), 0.46));
            g.GradientStops.Add(new GradientStop(A(c, alpha), 0.80));
            g.GradientStops.Add(new GradientStop(A(Mix(c, shade, Math.Min(0.5, depth + refr * 0.3)), Math.Min(1, alpha + depth * 0.2)), 1));
            return Frozen(g);
        }

        // lists, cards and fields (many of them): one light gradient each - the inner highlight at the top, the depth shade below
        if (!big)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop(A(Mix(c, Colors.White, Math.Min(0.6, inner)), Math.Min(1, alpha + inner * 0.3)), 0));
            g.GradientStops.Add(new GradientStop(A(c, alpha), big ? 0.10 : 0.22));
            g.GradientStops.Add(new GradientStop(A(c, alpha), 0.78));
            g.GradientStops.Add(new GradientStop(A(Mix(c, shade, Math.Min(0.5, depth)), Math.Min(1, alpha + depth * 0.2)), 1));
            return Frozen(g);
        }

        // big panes: base · thickness shade · inner highlight · lens light at the edges · sheen streak, drawn over a unit square
        var unit = new RectangleGeometry(new Rect(0, 0, 1, 1));
        unit.Freeze();
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Solid(A(c, alpha)), null, unit));

        var depthBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        depthBrush.GradientStops.Add(new GradientStop(A(shade, 0), 0.62));
        depthBrush.GradientStops.Add(new GradientStop(A(shade, depth), 1));
        group.Children.Add(new GeometryDrawing(Frozen(depthBrush), null, unit));

        var top = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        top.GradientStops.Add(new GradientStop(A(Colors.White, inner), 0));
        top.GradientStops.Add(new GradientStop(A(Colors.White, 0), 0.07));
        group.Children.Add(new GeometryDrawing(Frozen(top), null, unit));

        if (refr > 0.004)
        {
            var lens = new RadialGradientBrush
            {
                Center = new Point(0.5, 0.5), RadiusX = 0.72, RadiusY = 0.72,
                GradientOrigin = new Point(0.5 + (from.X - 0.5) * 0.5, 0.5 + (from.Y - 0.5) * 0.5)
            };
            lens.GradientStops.Add(new GradientStop(A(Colors.White, 0), 0.55));
            lens.GradientStops.Add(new GradientStop(A(Colors.White, refr * 0.45), 0.86));
            lens.GradientStops.Add(new GradientStop(A(Colors.White, refr), 1));
            group.Children.Add(new GeometryDrawing(Frozen(lens), null, unit));
        }

        if (spec > 0.004)
        {
            var streak = new LinearGradientBrush { StartPoint = from, EndPoint = to };
            streak.GradientStops.Add(new GradientStop(A(Colors.White, 0), 0.18));
            streak.GradientStops.Add(new GradientStop(A(Colors.White, spec), 0.30));
            streak.GradientStops.Add(new GradientStop(A(Colors.White, spec * 0.25), 0.40));
            streak.GradientStops.Add(new GradientStop(A(Colors.White, 0), 0.52));
            group.Children.Add(new GeometryDrawing(Frozen(streak), null, unit));
        }

        var brush = new DrawingBrush(Frozen(group)) { Stretch = Stretch.Fill };
        RenderOptions.SetCachingHint(brush, CachingHint.Cache);
        return Frozen(brush);
    }

    // ================================================================ the rim
    private static Brush Rim(Color rim, double edge, GlassParams p, bool dark, double scale)
    {
        var (from, to) = LightAxis(p.LightDirection);
        double hi = Math.Clamp(edge * (dark ? 0.85 : 1.0) * scale, 0, 1);
        double lo = Math.Clamp((dark ? 0.10 : 0.0) + edge * 0.12 * scale, 0, 1);
        var g = new LinearGradientBrush { StartPoint = from, EndPoint = to };
        double disp = F(p.Dispersion) * scale;
        g.GradientStops.Add(new GradientStop(A(rim, hi), 0));
        if (disp > 0.01) g.GradientStops.Add(new GradientStop(A(C("#5FE3FF"), Math.Min(1, disp * 0.75)), 0.08));
        g.GradientStops.Add(new GradientStop(A(rim, hi * 0.35 + lo), 0.26));
        g.GradientStops.Add(new GradientStop(A(dark ? rim : C("#475569"), dark ? lo : 0.16 * scale + edge * 0.06), 0.62));
        if (disp > 0.01) g.GradientStops.Add(new GradientStop(A(C("#FF8AD8"), Math.Min(1, disp * 0.55)), 0.90));
        g.GradientStops.Add(new GradientStop(A(dark ? rim : C("#475569"), dark ? lo + hi * 0.35 : 0.22 * scale), 1));
        return Frozen(g);
    }

    // ================================================================ the colour field behind the glass
    private record struct Pool(Color Colour, double Alpha, double X, double Y, double R);

    private static List<Pool> PoolsOf(GlassMode mode, GlassParams p, bool dark, Color brand)
    {
        var r = RecipeOf(mode);
        double strength = 0.45 + F(p.Strength) * 1.1;
        var list = r.Pools.Select(q => new Pool(q.Colour == "brand" ? brand : C(q.Colour), q.Alpha * strength * r.PoolBoost * (dark ? 1.0 : 0.85), q.X, q.Y, q.R)).ToList();
        // the light: a soft bright pool on the side the light comes from
        var (from, _) = LightAxis(p.LightDirection);
        double li = F(p.LightIntensity);
        list.Add(new Pool(dark ? C("#DDEBFF") : Colors.White, li * (dark ? 0.16 : 0.55), from.X, from.Y, 0.45));
        return list;
    }

    private static void DrawPools(DrawingContext dc, IEnumerable<Pool> pools, GlassParams p, double w, double h, double soft)
    {
        double dist = F(p.Distortion);
        int i = 0;
        foreach (var q in pools)
        {
            // distortion stretches, turns and shifts each pool a different way, like colour seen through moving liquid
            double aspect = 1.0 + dist * (0.9 + 0.35 * (i % 3));
            double turn = dist * (25 + 20 * i) * (i % 2 == 0 ? 1 : -1);
            double shift = dist * 0.06 * (i % 2 == 0 ? 1 : -1);
            double rx = q.R * w * (1 + soft * 0.35), ry = q.R * h * 1.25 * aspect * (1 + soft * 0.35);
            var g = new RadialGradientBrush();
            g.GradientStops.Add(new GradientStop(A(q.Colour, Math.Min(1, q.Alpha)), 0));
            g.GradientStops.Add(new GradientStop(A(q.Colour, Math.Min(1, q.Alpha) * (0.30 + soft * 0.25)), 0.40 + soft * 0.25));
            g.GradientStops.Add(new GradientStop(A(q.Colour, 0), 1));
            g.Freeze();
            var cx = (q.X + shift) * w; var cy = (q.Y - shift) * h;
            dc.PushTransform(new RotateTransform(turn, cx, cy));
            dc.DrawEllipse(g, null, new Point(cx, cy), rx, ry);
            dc.Pop();
            i++;
        }
        // liquid streaks: soft bands that bend more with distortion
        if (dist > 0.02)
        {
            var band = new StreamGeometry();
            using (var ctx = band.Open())
            {
                ctx.BeginFigure(new Point(-0.1 * w, h * (0.62 - dist * 0.10)), false, false);
                ctx.BezierTo(new Point(w * 0.30, h * (0.30 - dist * 0.25)), new Point(w * 0.62, h * (0.95 + dist * 0.15)), new Point(w * 1.1, h * (0.42 + dist * 0.12)), true, true);
            }
            band.Freeze();
            var pen = new Pen(Solid(A(Colors.White, 0.025 + dist * 0.05)), h * (0.05 + dist * 0.05)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, band);
        }
    }

    private static void DrawBase(DrawingContext dc, GlassMode mode, GlassParams p, bool dark, Rect area)
    {
        var r = RecipeOf(mode);
        var b = C(dark ? r.BaseDark : r.BaseLight);
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        g.GradientStops.Add(new GradientStop(Mix(b, dark ? C("#1A2333") : Colors.White, 0.25), 0));
        g.GradientStops.Add(new GradientStop(b, 0.55));
        g.GradientStops.Add(new GradientStop(Mix(b, dark ? Colors.Black : C("#D5DCE6"), 0.35), 1));
        g.Freeze();
        dc.DrawRectangle(g, null, area);
    }

    private static void DrawVignette(DrawingContext dc, GlassParams p, bool dark, double w, double h)
    {
        // surface contrast: the field is a little deeper at the edges, so panes stand out from it
        double v = F(p.Contrast) * (dark ? 0.45 : 0.10);
        if (v < 0.01) return;
        var g = new RadialGradientBrush { RadiusX = 0.75, RadiusY = 0.75 };
        g.GradientStops.Add(new GradientStop(A(dark ? Colors.Black : C("#64748B"), 0), 0.55));
        g.GradientStops.Add(new GradientStop(A(dark ? Colors.Black : C("#64748B"), v), 1));
        g.Freeze();
        dc.DrawRectangle(g, null, new Rect(0, 0, w, h));
    }

    /// <summary>Performance: the field as a drawing (no picture, no blur pass); Blur makes the pools wider and softer.</summary>
    private static Brush FieldDrawing(GlassMode mode, GlassParams p, bool dark, Color brand)
    {
        const double w = 1000, h = 625;
        var dv = new DrawingGroup();
        using (var dc = dv.Open())
        {
            DrawBase(dc, mode, p, dark, new Rect(0, 0, w, h));
            DrawPools(dc, PoolsOf(mode, p, dark, brand), p, w, h, F(p.Blur));
            DrawVignette(dc, p, dark, w, h);
        }
        dv.ClipGeometry = new RectangleGeometry(new Rect(0, 0, w, h));
        var brush = new DrawingBrush(Frozen(dv)) { Stretch = Stretch.Fill };
        RenderOptions.SetCachingHint(brush, CachingHint.Cache);
        return Frozen(brush);
    }

    private static readonly Dictionary<string, ImageBrush> Cache = new();
    private static readonly Queue<string> CacheOrder = new();
    private static BitmapSource? _grain;

    /// <summary>For the self-test: how many field pictures are kept.</summary>
    internal static int CachedFields => Cache.Count;

    /// <summary>Quality: the field drawn once into a picture with a real gaussian blur, then frost grain on top (kept for reuse).</summary>
    private static Brush FieldPicture(GlassMode mode, GlassParams p, bool dark, Color brand, Size size)
    {
        int w = Math.Max(64, (int)size.Width), h = Math.Max(40, (int)size.Height);
        var key = $"{mode}|{dark}|{brand}|{w}x{h}|{p.Strength}|{p.Distortion}|{p.Blur}|{p.Frost}|{p.LightDirection}|{p.LightIntensity}|{p.Contrast}|{p.Refraction}";
        if (Cache.TryGetValue(key, out var hit)) return hit;

        double blurPx = F(p.Blur) * 0.11 * w;              // up to ~11% of the width (a strong, soft blur)
        var field = new DrawingVisual();
        using (var dc = field.RenderOpen())
        {
            var pad = blurPx * 2 + 4;
            DrawBase(dc, mode, p, dark, new Rect(-pad, -pad, w + pad * 2, h + pad * 2));   // past the edges, so the blur keeps them full
            DrawPools(dc, PoolsOf(mode, p, dark, brand), p, w, h, 0);
            // refraction: thin caustic lines of light in the field (softened by the blur)
            double refr = F(p.Refraction) * RecipeOf(mode).LensBoost;
            if (refr > 0.05)
            {
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(new Point(w * 0.05, h * 0.78), false, false);
                    ctx.BezierTo(new Point(w * 0.35, h * 0.55), new Point(w * 0.55, h * 0.98), new Point(w * 0.95, h * 0.70), true, true);
                    ctx.BeginFigure(new Point(w * 0.20, h * 0.15), false, false);
                    ctx.BezierTo(new Point(w * 0.45, h * 0.35), new Point(w * 0.70, h * 0.05), new Point(w * 0.98, h * 0.25), true, true);
                }
                g.Freeze();
                var pen = new Pen(Solid(A(dark ? C("#CFEAFF") : Colors.White, Math.Min(0.35, refr * 0.16))), Math.Max(1, w * 0.006));
                pen.Freeze();
                dc.DrawGeometry(null, pen, g);
            }
        }
        var blurred = new ContainerVisual();
        blurred.Children.Add(field);
        if (blurPx >= 0.5) blurred.Effect = new BlurEffect { Radius = blurPx, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality };

        var top = new DrawingVisual();
        using (var dc = top.RenderOpen())
        {
            DrawVignette(dc, p, dark, w, h);
            double frost = F(p.Frost) * (RecipeOf(mode).Grain ? 1.0 : 0.6);
            if (frost > 0.01)
            {
                var grain = new ImageBrush(Grain()) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 96, 96), ViewportUnits = BrushMappingMode.Absolute, Opacity = Math.Min(0.30, frost * 0.28) };
                grain.Freeze();
                dc.DrawRectangle(grain, null, new Rect(0, 0, w, h));
                dc.DrawRectangle(Solid(A(dark ? C("#B8C4D6") : Colors.White, frost * (dark ? 0.06 : 0.18))), null, new Rect(0, 0, w, h));
            }
        }
        var root = new ContainerVisual();
        root.Children.Add(blurred);
        root.Children.Add(top);
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);
        rtb.Freeze();

        var brush = new ImageBrush(rtb) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.Linear);
        RenderOptions.SetCachingHint(brush, CachingHint.Cache);
        brush.Freeze();
        Cache[key] = brush; CacheOrder.Enqueue(key);
        while (CacheOrder.Count > 10) Cache.Remove(CacheOrder.Dequeue());
        return brush;
    }

    /// <summary>A small tile of fine grain (made once).</summary>
    private static BitmapSource Grain()
    {
        if (_grain != null) return _grain;
        const int n = 96;
        var px = new byte[n * n * 4];
        var rnd = new Random(1090);
        for (int i = 0; i < n * n; i++)
        {
            byte v = (byte)rnd.Next(0, 256), a = (byte)rnd.Next(10, 70);
            byte pv = (byte)(v * a / 255);                       // premultiplied
            px[i * 4] = pv; px[i * 4 + 1] = pv; px[i * 4 + 2] = pv; px[i * 4 + 3] = a;
        }
        var bmp = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
        bmp.Freeze();
        return _grain = bmp;
    }
}
