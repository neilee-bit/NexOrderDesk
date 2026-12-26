using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.6 progress bar of an order as pills (like the "Progress UI" picture): finished sections are amber, the section that
/// holds the order is a bright yellow pill with its name, sections still to come are grey. A completed
/// order is one green connected bar. v0.6.2: no glow (it made long lists slow) and pills keep a fixed, round shape
/// however few sections an order has.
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

    // v0.7.1 the colours come from the theme (StageDone, StageCurrent, StageComplete, SegPending), so they suit day and night

    /// <summary>Widest a pill may get, so an order with only two or three sections does not get long bars.</summary>
    private const double PillMax = 42, CurrentMax = 118;

    private void Build()
    {
        Children.Clear(); ColumnDefinitions.Clear();
        var segs = Segments;
        if (segs == null || segs.Count == 0) return;
        double h = PillHeight, small = Math.Round(h * 0.55);
        bool completed = Completed || segs.All(s => s.Done);
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            bool current = !completed && s.Current;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(current ? 2.6 : 1, GridUnitType.Star), MaxWidth = current ? CurrentMax : PillMax });
            Border pill;
            if (current)
            {
                var name = new TextBlock
                {
                    Text = s.Name, FontSize = Math.Max(9, h * 0.5), FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(7, 0, 7, 0),
                };
                bool final = s.Name.Contains("Final", StringComparison.OrdinalIgnoreCase);     // 1.0.1 waiting for the final OK: amber
                name.SetResourceReference(TextBlock.ForegroundProperty, final ? "StageFinalInk" : "StageCurrentInk");
                pill = new Border { CornerRadius = new CornerRadius(h / 2), Height = h, Margin = new Thickness(2, 0, 2, 0), Child = name, BorderThickness = new Thickness(1) };
                pill.SetResourceReference(Border.BackgroundProperty, final ? "StageFinalBg" : "StageCurrentBg");
                pill.SetResourceReference(Border.BorderBrushProperty, final ? "StageFinalLine" : "StageCurrentLine");
            }
            else
            {
                pill = new Border { CornerRadius = new CornerRadius(small / 2), Height = small, Margin = new Thickness(2, 0, 2, 0), SnapsToDevicePixels = true };
                pill.SetResourceReference(Border.BackgroundProperty, completed ? "StageComplete" : s.Done ? "StageDone" : "SegPending");
            }
            pill.ToolTip = s.Name + (s.Done ? " - done" : s.Current ? " - now here" : "");
            SetColumn(pill, i);
            Children.Add(pill);
        }
        // the free space stays on the right
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.0001, GridUnitType.Star) });
    }
}
