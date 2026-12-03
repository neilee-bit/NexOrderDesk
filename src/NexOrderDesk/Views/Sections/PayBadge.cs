using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace NexOrderDesk.Views.Sections;

/// <summary>
/// v0.4 payment indicator, the same everywhere: ADV (purple) for an advance, FULL (green) for a full payment.
/// Verified = filled with a tick; waiting for Finance = light with a clock; rejected = grey, crossed out.
/// </summary>
public sealed class PayBadge : Border
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(PayBadge),
        new PropertyMetadata("advance", (d, _) => ((PayBadge)d).Build()));
    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(nameof(Status), typeof(string), typeof(PayBadge),
        new PropertyMetadata("approved", (d, _) => ((PayBadge)d).Build()));

    private static readonly Color Purple = Color.FromRgb(0x7C, 0x3A, 0xED), Green = Color.FromRgb(0x16, 0xA3, 0x4A), Grey = Color.FromRgb(0x9C, 0xA3, 0xAF);
    private readonly TextBlock _text = new() { FontSize = 9, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };

    public PayBadge()
    {
        CornerRadius = new CornerRadius(4); Padding = new Thickness(5, 1, 6, 1); BorderThickness = new Thickness(1);
        VerticalAlignment = VerticalAlignment.Center; Child = _text; SnapsToDevicePixels = true;
        Build();
    }

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public string Status { get => (string)GetValue(StatusProperty); set => SetValue(StatusProperty, value); }

    private void Build()
    {
        bool full = Kind == "full";
        var c = Status == "rejected" ? Grey : full ? Green : Purple;
        var name = full ? "FULL" : "ADV";
        switch (Status)
        {
            case "pending":
                Background = new SolidColorBrush(Color.FromArgb(0x22, c.R, c.G, c.B)); BorderBrush = new SolidColorBrush(c);
                _text.Foreground = new SolidColorBrush(c); _text.Text = "◷ " + name; _text.TextDecorations = null;
                ToolTip = (full ? "Full payment" : "Advance payment") + " - waiting for Finance to verify";
                break;
            case "rejected":
                Background = Brushes.Transparent; BorderBrush = new SolidColorBrush(c);
                _text.Foreground = new SolidColorBrush(c); _text.Text = name; _text.TextDecorations = TextDecorations.Strikethrough;
                ToolTip = "Rejected by Finance";
                break;
            default:
                Background = new SolidColorBrush(c); BorderBrush = new SolidColorBrush(c);
                _text.Foreground = Brushes.White; _text.Text = (full ? "+ " : "✓ ") + name; _text.TextDecorations = null;
                ToolTip = (full ? "Full payment" : "Advance payment") + " - verified by Finance";
                break;
        }
    }
}
