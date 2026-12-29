using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0 a message in the middle of the main window over a blurred, dimmed picture of the app (the update prompt, the New Year
/// greeting). The blur is one small still picture of the window - nothing live is blurred - so it costs nothing on older PCs.
/// Enter = the main button, Esc = the other one. Only one prompt at a time; a second one waits for the first.
/// </summary>
public static class CenterPrompt
{
    public sealed record Choice(string Text, string Key, bool Main = false, string Icon = "");

    private static Task _queue = Task.CompletedTask;
    /// <summary>For the self-test: the prompt layer now on screen (null when none).</summary>
    internal static Grid? Current { get; private set; }

    /// <summary>Shows the card and waits for a choice; returns its key ("" when the window closed).</summary>
    public static Task<string> ShowAsync(Window owner, string glyph, string title, string message, UIElement? extra, params Choice[] choices)
        => ShowLockedAsync(owner, glyph, title, message, extra, 0, choices);

    /// <summary>
    /// 1.0.3 the same card, but it cannot be closed or answered for <paramref name="lockSeconds"/> seconds (the buttons count down,
    /// Esc does nothing) and nothing behind it can be clicked. Used for "Ask for edit", so the request is really read.
    /// </summary>
    public static Task<string> ShowLockedAsync(Window owner, string glyph, string title, string message, UIElement? extra, int lockSeconds, params Choice[] choices)
    {
        var tcs = new TaskCompletionSource<string>();
        var before = _queue;
        _queue = tcs.Task;
        before.ContinueWith(_ => owner.Dispatcher.BeginInvoke(() => Show(owner, glyph, title, message, extra, choices, tcs, lockSeconds)), TaskScheduler.Default);
        return tcs.Task;
    }

    /// <summary>For the self-test: seconds left before the open card can be answered (0 = it can).</summary>
    internal static int LockLeft { get; private set; }

    private static void Show(Window owner, string glyph, string title, string message, UIElement? extra, Choice[] choices, TaskCompletionSource<string> tcs, int lockSeconds = 0)
    {
        if (owner.Content is not Grid root || !owner.IsLoaded) { tcs.TrySetResult(""); return; }
        double w = Math.Max(1, root.ActualWidth), h = Math.Max(1, root.ActualHeight);
        var layer = new Grid { Focusable = true };
        Grid.SetRowSpan(layer, Math.Max(1, root.RowDefinitions.Count));
        Grid.SetColumnSpan(layer, Math.Max(1, root.ColumnDefinitions.Count));
        Panel.SetZIndex(layer, 900);
        KeyboardNavigation.SetTabNavigation(layer, KeyboardNavigationMode.Cycle);

        // the blurred picture: rendered at a quarter of the size and blurred once (cheap), stretched back over the window
        try
        {
            const double scale = 0.25;
            var shot = new RenderTargetBitmap(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            shot.Render(root);
            shot.Freeze();
            var img = new Image { Source = shot, Stretch = Stretch.Fill, Margin = new Thickness(-24) };
            if (!LiteMode.On) img.Effect = new BlurEffect { Radius = 9, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Linear);
            layer.Children.Add(img);
        }
        catch { }
        var shade = new Border();
        shade.SetResourceReference(Border.BackgroundProperty, "ShellShade");
        layer.Children.Add(shade);

        // the card
        var card = new Border { Width = 440, CornerRadius = new CornerRadius(16), Padding = new Thickness(26, 24, 26, 20), BorderThickness = new Thickness(1),
                                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.96, 0.96) };
        card.SetResourceReference(Border.BackgroundProperty, "ShellPanel");
        card.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        if (!LiteMode.On) card.Effect = new DropShadowEffect { BlurRadius = 32, ShadowDepth = 8, Opacity = 0.28, Direction = 270 };
        var stack = new StackPanel();
        var badge = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) };
        badge.SetResourceReference(Border.BackgroundProperty, "BrandTint");
        var ic = new TextBlock { Text = glyph, FontFamily = Ui.IconFont, FontSize = 24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ic.SetResourceReference(TextBlock.ForegroundProperty, "BrandText");
        badge.Child = ic;
        stack.Children.Add(badge);
        var t = new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        stack.Children.Add(t);
        if (message.Length > 0)
        {
            var m = new TextBlock { Text = message, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), LineHeight = 19 };
            m.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
            stack.Children.Add(m);
        }
        if (extra != null) { if (extra is FrameworkElement fe) fe.Margin = new Thickness(0, 14, 0, 0); stack.Children.Add(extra); }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        Button? main = null, other = null;
        bool done = false;
        void Finish(string key)
        {
            if (done) return;
            done = true;
            Current = null;
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Motion.Off ? 1 : 150)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            fade.Completed += (_, _) => root.Children.Remove(layer);
            layer.BeginAnimation(UIElement.OpacityProperty, fade);
            tcs.TrySetResult(key);
        }
        foreach (var c in choices)
        {
            var b = new Button { Content = c.Text, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(16, 7, 16, 7) };
            b.SetResourceReference(FrameworkElement.StyleProperty, c.Main ? "BrandButton" : "ShellButton");
            if (c.Icon.Length > 0) Ui.SetIcon(b, c.Icon);
            b.Click += (_, _) => Finish(c.Key);
            AutomationPropertiesName(b, c.Text);
            buttons.Children.Add(b);
            if (c.Main) { main = b; b.IsDefault = true; } else other ??= b;
        }
        stack.Children.Add(buttons);
        card.Child = stack;
        layer.Children.Add(card);
        // 1.0.3 locked: the buttons wait (with a countdown) and Esc / Enter do nothing until the time is up
        LockLeft = Math.Max(0, lockSeconds);
        if (LockLeft > 0)
        {
            var texts = buttons.Children.OfType<Button>().Select(b => (b, text: b.Content as string ?? "")).ToList();
            void Paint() { foreach (var (b, text) in texts) { b.IsEnabled = LockLeft == 0; b.Content = LockLeft == 0 ? text : $"{text} ({LockLeft})"; } }
            Paint();
            var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            tick.Tick += (_, _) =>
            {
                LockLeft = Math.Max(0, LockLeft - 1);
                Paint();
                if (LockLeft == 0) { tick.Stop(); if (!done) (main ?? other)?.Focus(); }
            };
            tick.Start();
        }
        layer.PreviewKeyDown += (_, e) =>
        {
            if (LockLeft > 0) { if (e.Key is Key.Escape or Key.Enter or Key.Space or Key.Tab) e.Handled = true; return; }
            if (e.Key == Key.Escape) { Finish(other != null ? choices.First(c => !c.Main).Key : ""); e.Handled = true; }
        };
        layer.PreviewMouseDown += (_, e) => { if (LockLeft > 0 && CopyGuard.VisualOf(e.OriginalSource) is { } d && !card.IsAncestorOf(d)) e.Handled = true; };
        owner.Closed += (_, _) => tcs.TrySetResult("");
        root.Children.Add(layer);
        Current = layer;

        // in: the layer fades and the card settles (opacity and scale only, 200 ms)
        layer.Opacity = 0;
        var dur = TimeSpan.FromMilliseconds(Motion.Off ? 1 : 200);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        layer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, dur) { EasingFunction = ease });
        card.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, dur) { EasingFunction = ease });
        card.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, dur) { EasingFunction = ease });
        layer.Dispatcher.BeginInvoke(() => { if (LockLeft == 0) (main ?? other)?.Focus(); else layer.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private static void AutomationPropertiesName(DependencyObject d, string name) => System.Windows.Automation.AutomationProperties.SetName(d, name);
}
