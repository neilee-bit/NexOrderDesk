using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.5 UI polish: <c>h:Ui.Icon="&amp;#xE749;"</c> puts a Windows icon (Segoe Fluent Icons / Segoe MDL2 Assets) in front of a
/// button's text. Emoji in button labels were drawn by the colour emoji font with their own size and baseline, which made
/// labels sit off-centre; these icons line up with the text in every button style. Works with bound labels too
/// (it uses the ContentTemplate, so a Content binding is never replaced).
/// </summary>
public static class Ui
{
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(string), typeof(Ui), new PropertyMetadata(null, OnIconChanged));
    public static string? GetIcon(DependencyObject d) => (string?)d.GetValue(IconProperty);
    public static void SetIcon(DependencyObject d, string? value) => d.SetValue(IconProperty, value);

    /// <summary>Icon size; by default it follows the button's font size.</summary>
    public static readonly DependencyProperty IconSizeProperty = DependencyProperty.RegisterAttached(
        "IconSize", typeof(double), typeof(Ui), new PropertyMetadata(double.NaN, OnIconChanged));
    public static double GetIconSize(DependencyObject d) => (double)d.GetValue(IconSizeProperty);
    public static void SetIconSize(DependencyObject d, double value) => d.SetValue(IconSizeProperty, value);

    private static readonly DependencyProperty WiredProperty = DependencyProperty.RegisterAttached(
        "Wired", typeof(bool), typeof(Ui), new PropertyMetadata(false));

    private static void OnIconChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ContentControl c) return;
        Apply(c);
        if ((bool)c.GetValue(WiredProperty)) return;
        c.SetValue(WiredProperty, true);
        // an empty label (icon only) or a label that appears later: rebuild so the gap after the icon is right
        DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ContentControl))?.AddValueChanged(c, (_, _) => Apply(c));
    }

    private static void Apply(ContentControl c)
    {
        var glyph = GetIcon(c);
        if (string.IsNullOrEmpty(glyph)) { c.ClearValue(ContentControl.ContentTemplateProperty); return; }
        if (c.Content is not (null or string)) return;      // custom content: leave it alone
        bool hasText = c.Content is string s && s.Trim().Length > 0;

        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

        var icon = new FrameworkElementFactory(typeof(TextBlock));
        icon.SetValue(TextBlock.TextProperty, glyph);
        icon.SetValue(TextBlock.FontFamilyProperty, IconFont);
        icon.SetValue(TextBlock.FontWeightProperty, FontWeights.Normal);
        var size = GetIconSize(c);
        icon.SetValue(TextBlock.FontSizeProperty, double.IsNaN(size) ? Math.Max(10, c.FontSize + 1) : size);
        icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        if (hasText) icon.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        // the icons have no descent: nudge them one pixel down so they sit on the text's centre line
        icon.SetValue(UIElement.RenderTransformProperty, new TranslateTransform(0, 0.5));
        panel.AppendChild(icon);

        if (hasText)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            panel.AppendChild(text);
        }
        c.ContentTemplate = new DataTemplate { VisualTree = panel };
    }

    /// <summary>v0.6: a soft fade + rise every time the element becomes visible (sections, toasts).</summary>
    public static readonly DependencyProperty FadeInProperty = DependencyProperty.RegisterAttached(
        "FadeIn", typeof(bool), typeof(Ui), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not FrameworkElement fe || e.NewValue is not true) return;
            fe.IsVisibleChanged += (_, a) => { if (a.NewValue is true) Animate(fe); };
            if (fe.IsVisible) Animate(fe);
        }));
    public static bool GetFadeIn(DependencyObject d) => (bool)d.GetValue(FadeInProperty);
    public static void SetFadeIn(DependencyObject d, bool v) => d.SetValue(FadeInProperty, v);

    private static void Animate(FrameworkElement fe)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        if (fe.RenderTransform is not TranslateTransform t || t.IsFrozen) { t = new TranslateTransform(); fe.RenderTransform = t; }
        fe.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        t.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
    }

    /// <summary>Common icons (Segoe MDL2 Assets code points).</summary>
    public static class Glyph
    {
        public const string Print = "", Document = "", Save = "", Check = "", Edit = "", Close = "",
            Delete = "", Refresh = "", Search = "", Card = "", Picture = "", Crop = "", Rotate = "",
            Settings = "", View = "", Download = "", List = "", Home = "", People = "", Contact = "",
            Chat = "", Link = "", Globe = "", Add = "", Copy = "", Share = "", OpenExternal = "",
            ZoomIn = "", ZoomOut = "", Fit = "", Back = "", Forward = "", Upload = "", Phone = "",
            Calendar = "", Clock = "", Warning = "", Info = "", Send = "", Money = "", Grid = "",
            Quote = "", Robot = "", Letter = "";
    }
}
