using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.6.9 Order Progress cards: the sections as a parcel tracker (like an online order) - a dot per section joined by a
/// line, done sections filled (gold, all green when the order is completed), the current one a larger ring, the short
/// section names under the dots.
/// </summary>
public sealed class StageTracker : Grid
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(nameof(Segments), typeof(IReadOnlyList<StageSegment>), typeof(StageTracker),
        new PropertyMetadata(null, (d, _) => ((StageTracker)d).Build()));
    public static readonly DependencyProperty CompletedProperty = DependencyProperty.Register(nameof(Completed), typeof(bool), typeof(StageTracker),
        new PropertyMetadata(false, (d, _) => ((StageTracker)d).Build()));
    public static readonly DependencyProperty ShowNamesProperty = DependencyProperty.Register(nameof(ShowNames), typeof(bool), typeof(StageTracker),
        new PropertyMetadata(true, (d, _) => ((StageTracker)d).Build()));

    public IReadOnlyList<StageSegment>? Segments { get => (IReadOnlyList<StageSegment>?)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public bool Completed { get => (bool)GetValue(CompletedProperty); set => SetValue(CompletedProperty, value); }
    public bool ShowNames { get => (bool)GetValue(ShowNamesProperty); set => SetValue(ShowNamesProperty, value); }

    private static readonly Brush Done = Frozen(Color.FromRgb(0xC9, 0x9A, 0x06));
    private static readonly Brush Current = Frozen(Color.FromRgb(0xFF, 0xD0, 0x0D));
    private static readonly Brush Green = Frozen(Color.FromRgb(0x22, 0xC5, 0x5E));
    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private const double Dot = 12, CurrentDot = 18;

    private void Build()
    {
        Children.Clear(); ColumnDefinitions.Clear(); RowDefinitions.Clear();
        var segs = Segments;
        if (segs == null || segs.Count == 0) return;
        bool completed = Completed || segs.All(s => s.Done);
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(CurrentDot) });
        if (ShowNames) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            bool current = !completed && s.Current;
            bool filled = completed || s.Done;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // the line to the previous / next section (left half and right half of the column)
            if (i > 0) Children.Add(Line(i, HorizontalAlignment.Left, completed || s.Done || current, completed));
            if (i < segs.Count - 1) Children.Add(Line(i, HorizontalAlignment.Right, completed || (s.Done && (segs[i + 1].Done || segs[i + 1].Current)), completed));

            FrameworkElement dot;
            if (current)
            {
                var ring = new Grid { Width = CurrentDot, Height = CurrentDot };
                ring.Children.Add(new Ellipse { Fill = Current, Opacity = 0.35 });
                ring.Children.Add(new Ellipse { Fill = Current, Width = 10, Height = 10 });
                dot = ring;
            }
            else
            {
                var e = new Ellipse { Width = Dot, Height = Dot, StrokeThickness = filled ? 0 : 2 };
                if (filled) e.Fill = completed ? Green : Done;
                else { e.SetResourceReference(Shape.StrokeProperty, "SegPending"); e.SetResourceReference(Shape.FillProperty, "ShellCard"); }
                var g = new Grid { Width = Dot, Height = Dot };
                g.Children.Add(e);
                if (filled)
                    g.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 7.5,
                        Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                dot = g;
            }
            dot.HorizontalAlignment = HorizontalAlignment.Center; dot.VerticalAlignment = VerticalAlignment.Center;
            dot.ToolTip = s.Name + (completed || s.Done ? " - done" : current ? " - now here" : " - to do");
            SetColumn(dot, i);
            Children.Add(dot);

            if (ShowNames)
            {
                var t = new TextBlock
                {
                    Text = s.Name, FontSize = 8.5, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(1, 3, 1, 0), FontWeight = current ? FontWeights.Bold : FontWeights.Normal,
                };
                t.SetResourceReference(TextBlock.ForegroundProperty, current ? "ShellText" : filled ? "ShellMuted" : "ShellFaint");
                SetRow(t, 1); SetColumn(t, i);
                Children.Add(t);
            }
        }
    }

    /// <summary>Half of a column (left or right of the dot) with a 2 px line: done = gold (green when the order is completed).</summary>
    private static Grid Line(int column, HorizontalAlignment side, bool done, bool completed)
    {
        var g = new Grid { VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true };
        g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition());
        var part = new Border { Height = 2 };
        if (done) part.Background = completed ? Green : Done; else part.SetResourceReference(Border.BackgroundProperty, "SegPending");
        SetColumn(part, side == HorizontalAlignment.Left ? 0 : 1);
        g.Children.Add(part);
        SetColumn(g, column);
        return g;
    }
}
