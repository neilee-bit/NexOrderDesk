using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views;

/// <summary>
/// 1.0.5 the Liquid glass look picker: one compact card per look with a small picture drawn by the real glass renderer, its
/// name, a one-line description and, on the chosen one, a lit border with a frosted check.
/// </summary>
public sealed class GlassModePicker : UserControl
{
    private readonly UniformGrid _grid;
    private readonly Dictionary<GlassMode, (Border Card, Border Tile, Border Pane, Grid Check)> _cards = new();
    public event Action<GlassMode>? ModeChosen;
    public GlassMode Selected { get; private set; }

    public GlassModePicker(bool compact)
    {
        _grid = new UniformGrid { Columns = compact ? 3 : 6 };
        foreach (var info in GlassStyle.Modes) _grid.Children.Add(Card(info, compact));
        Content = _grid;
        System.Windows.Automation.AutomationProperties.SetName(this, "Glass look");
    }

    private UIElement Card(GlassStyle.ModeInfo info, bool compact)
    {
        var pane = new Border { CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Margin = new Thickness(compact ? 12 : 14, 9, compact ? 12 : 14, 9) };
        pane.Child = new StackPanel
        {
            Margin = new Thickness(7, 6, 7, 0),
            Children =
            {
                new Border { Height = 4, Width = 30, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Left },
                new Border { Height = 3, Width = 44, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) }
            }
        };
        var tile = new Border { Height = compact ? 50 : 58, CornerRadius = new CornerRadius(9), ClipToBounds = true, Child = pane };

        // the frosted check: a small glass bead (sheen and a bright rim) over a restrained blue, with a crisp white tick
        var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF), 0));
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.55));
        var check = new Grid
        {
            Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0),
            Visibility = Visibility.Collapsed,
            Children =
            {
                new System.Windows.Shapes.Ellipse { Fill = new SolidColorBrush(Color.FromRgb(0x2F, 0x7B, 0xEA)) },
                new System.Windows.Shapes.Ellipse { Fill = sheen, Stroke = new SolidColorBrush(Color.FromArgb(0xD9, 0xFF, 0xFF, 0xFF)), StrokeThickness = 1 },
                new TextBlock { Text = "\uE73E", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10.5, FontWeight = FontWeights.Bold,
                                Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            }
        };
        var top = new Grid { Children = { tile, check } };

        var name = new TextBlock { Text = info.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 8, 2, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        var line = new TextBlock { Text = info.Line, FontSize = 11, Margin = new Thickness(2, 2, 2, 0), TextWrapping = TextWrapping.Wrap, MaxHeight = 30, TextTrimming = TextTrimming.CharacterEllipsis };
        line.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");

        var card = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(6), Margin = new Thickness(0, 0, 8, 8), BorderThickness = new Thickness(1),
                                Child = new StackPanel { Children = { top, name, line } } };
        card.SetResourceReference(Border.BackgroundProperty, "ShellCard");
        card.SetResourceReference(Border.BorderBrushProperty, "ShellLine");

        var button = new Button { Content = card, Cursor = Cursors.Hand, ToolTip = info.Line, Template = Plain(), FocusVisualStyle = null };
        System.Windows.Automation.AutomationProperties.SetName(button, info.Name);
        button.Click += (_, _) => ModeChosen?.Invoke(info.Mode);
        button.MouseEnter += (_, _) => { if (Selected != info.Mode) card.SetResourceReference(Border.BackgroundProperty, "ShellCardHover"); };
        button.MouseLeave += (_, _) => card.SetResourceReference(Border.BackgroundProperty, "ShellCard");
        button.GotKeyboardFocus += (_, _) => card.SetResourceReference(Border.BorderBrushProperty, "ShellFocus");
        button.LostKeyboardFocus += (_, _) => Mark();
        _cards[info.Mode] = (card, tile, pane, check);
        return button;
    }

    private static ControlTemplate Plain()
    {
        var t = new ControlTemplate(typeof(Button));
        t.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        return t;
    }

    /// <summary>Draws each card's picture with that look's own settings and marks the chosen look.</summary>
    public void Refresh(GlassConfig cfg, bool dark)
    {
        Selected = cfg.Mode;
        var brand = Application.Current?.TryFindResource("Brand") is SolidColorBrush b ? b.Color : Colors.Gold;
        foreach (var (mode, parts) in _cards)
        {
            var d = GlassRenderer.Build(mode, cfg.For(mode), dark, brand, quality: false, reduceTransparency: false);
            parts.Tile.Background = d["ShellBg"] as Brush;
            parts.Pane.Background = d["ShellPanel"] as Brush;
            parts.Pane.BorderBrush = d["ShellLine"] as Brush;
        }
        Mark();
    }

    private void Mark()
    {
        foreach (var (mode, parts) in _cards)
        {
            bool on = mode == Selected;
            parts.Check.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on)
            {
                parts.Card.SetResourceReference(Border.BorderBrushProperty, "Brand");
                parts.Card.BorderThickness = new Thickness(1.5);
                var glow = Application.Current?.TryFindResource("Brand") is SolidColorBrush b ? b.Color : Colors.Gold;
                parts.Card.Effect = LiteMode.On ? null : new DropShadowEffect { Color = glow, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.45 };
            }
            else
            {
                parts.Card.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
                parts.Card.BorderThickness = new Thickness(1);
                parts.Card.Effect = null;
            }
        }
    }

    /// <summary>For the self-test: the card of a look.</summary>
    internal Border CardOf(GlassMode m) => _cards[m].Card;
    internal bool CheckShown(GlassMode m) => _cards[m].Check.Visibility == Visibility.Visible;
}
