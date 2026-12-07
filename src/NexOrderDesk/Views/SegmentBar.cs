using System.Globalization;
using System.Windows;
using System.Windows.Media;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.6.10 Order Progress cards: ONE progress bar made of the order's sections - done sections filled (gold; amber when due
/// soon, red when delayed, green when completed), the current one half filled, the rest grey. No names under the bar: the
/// current section is written once above it, and the tooltip lists every section.
/// </summary>
public sealed class SegmentBar : FrameworkElement
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(nameof(Segments), typeof(IReadOnlyList<StageSegment>), typeof(SegmentBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SegmentBar)d).UpdateTip()));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(SegmentBar),
        new FrameworkPropertyMetadata(Brushes.Goldenrod, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(SegmentBar),
        new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CompletedProperty = DependencyProperty.Register(nameof(Completed), typeof(bool), typeof(SegmentBar),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SegmentBar)d).UpdateTip()));

    public IReadOnlyList<StageSegment>? Segments { get => (IReadOnlyList<StageSegment>?)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public bool Completed { get => (bool)GetValue(CompletedProperty); set => SetValue(CompletedProperty, value); }

    public const double BarHeight = 6, Gap = 3;

    public SegmentBar() { Height = BarHeight; SnapsToDevicePixels = true; SetResourceReference(TrackProperty, "SegPending"); }

    /// <summary>How many sections are drawn filled / half filled (self-test).</summary>
    public (int Done, int Current, int Total) Counts
    {
        get
        {
            var s = Segments ?? Array.Empty<StageSegment>();
            bool all = Completed || s.Count > 0 && s.All(x => x.Done);
            return all ? (s.Count, 0, s.Count) : (s.Count(x => x.Done), s.Count(x => x.Current && !x.Done), s.Count);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var s = Segments;
        if (s == null || s.Count == 0 || ActualWidth <= 0) return;
        bool all = Completed || s.All(x => x.Done);
        double w = (ActualWidth - Gap * (s.Count - 1)) / s.Count, h = ActualHeight > 0 ? ActualHeight : BarHeight, r = h / 2;
        for (int i = 0; i < s.Count; i++)
        {
            var rect = new Rect(i * (w + Gap), 0, Math.Max(1, w), h);
            dc.DrawRoundedRectangle(Track, null, rect, r, r);
            if (all || s[i].Done) dc.DrawRoundedRectangle(Fill, null, rect, r, r);
            else if (s[i].Current)
            {
                dc.PushOpacity(0.45);
                dc.DrawRoundedRectangle(Fill, null, rect, r, r);
                dc.Pop();
                dc.DrawRoundedRectangle(Fill, null, new Rect(rect.X, rect.Y, Math.Max(h, rect.Width / 2), h), r, r);
            }
        }
    }

    private void UpdateTip()
    {
        var s = Segments;
        if (s == null || s.Count == 0) { ToolTip = null; return; }
        bool all = Completed || s.All(x => x.Done);
        ToolTip = string.Join("\n", s.Select((x, i) => $"{(all || x.Done ? "✓" : x.Current ? "●" : "○")}  {i + 1}. {x.Name}"
                                                        + (x.Current && !all && !x.Done ? "  - now here" : "")));
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 120 : availableSize.Width, BarHeight);
}
