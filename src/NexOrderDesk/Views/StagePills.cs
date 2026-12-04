using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.6 progress bar of an order as pills (like the "Progress UI" picture): finished sections are amber, the section that
/// holds the order is a bright yellow pill with its name and a soft glow, sections still to come are grey. A completed
/// order is one green connected bar.
/// </summary>
public sealed class StagePills : Grid
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(nameof(Segments), typeof(IReadOnlyList<StageSegment>), typeof(StagePills),
        new PropertyMetadata(null, (d, _) => ((StagePills)d).Build()));
    public static readonly DependencyProperty CompletedProperty = DependencyProperty.Register(nameof(Completed), typeof(bool), typeof(StagePills),
        new PropertyMetadata(false, (d, _) => ((StagePills)d).Build()));
    public static readonly DependencyProperty PillHeightProperty = DependencyProperty.Register(nameof(PillHeight), typeof(double), typeof(StagePills),
        new PropertyMetadata(20.0, (d, _) => ((StagePills)d).Build()));

    public IReadOnlyList<StageSegment>? Segments { get => (IReadOnlyList<StageSegment>?)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public bool Completed { get => (bool)GetValue(CompletedProperty); set => SetValue(CompletedProperty, value); }
    public double PillHeight { get => (double)GetValue(PillHeightProperty); set => SetValue(PillHeightProperty, value); }

    private static readonly Brush Done = Frozen(Color.FromRgb(0xC9, 0x9A, 0x06));
    private static readonly Brush Current = Frozen(Color.FromRgb(0xFF, 0xD0, 0x0D));
    private static readonly Brush Green = Frozen(Color.FromRgb(0x3F, 0xD8, 0x4A));
    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private void Build()
    {
        Children.Clear(); ColumnDefinitions.Clear();
        var segs = Segments;
        if (segs == null || segs.Count == 0) return;
        double h = PillHeight;
        bool completed = Completed || segs.All(s => s.Done);
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            // the current section gets more room for its name
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(!completed && s.Current ? 2.4 : 1, GridUnitType.Star) });
            Border pill;
            if (completed)
            {
                pill = new Border { Background = Green, CornerRadius = new CornerRadius(h / 2), Height = h * 0.62, Margin = new Thickness(i == 0 ? 0 : -1, 0, i == segs.Count - 1 ? 0 : -1, 0) };
                if (i < segs.Count - 1)
                {
                    var link = new Border { Background = Green, Height = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Width = 8 };
                    SetColumn(link, i); Children.Add(link);
                }
                pill.Margin = new Thickness(2, 0, 2, 0);
            }
            else if (s.Current)
            {
                pill = new Border
                {
                    Background = Current, CornerRadius = new CornerRadius(h / 2), Height = h, Margin = new Thickness(2, 0, 2, 0),
                    Effect = new DropShadowEffect { Color = Color.FromRgb(0xFF, 0xD0, 0x0D), BlurRadius = 12, ShadowDepth = 0, Opacity = 0.55 },
                    Child = new TextBlock
                    {
                        Text = s.Name, FontSize = Math.Max(9, h * 0.52), FontWeight = FontWeights.Bold, Foreground = Brushes.Black,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(6, 0, 6, 0),
                    },
                };
            }
            else
            {
                pill = new Border { CornerRadius = new CornerRadius(h / 2), Height = h * 0.62, Margin = new Thickness(2, 0, 2, 0) };
                if (s.Done) pill.Background = Done; else pill.SetResourceReference(Border.BackgroundProperty, "SegPending");
            }
            pill.ToolTip = s.Name + (s.Done ? " - done" : s.Current ? " - now here" : "");
            SetColumn(pill, i);
            Children.Add(pill);
        }
    }
}
