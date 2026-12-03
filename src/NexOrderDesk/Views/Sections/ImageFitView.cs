using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexOrderDesk.Models;
namespace NexOrderDesk.Views.Sections;

/// <summary>
/// v0.4: shows everything in a picture area scaled to fill the available space with its proportions kept (never stretched).
/// Used when only one of the two picture areas of a submitted sheet has pictures: that one spreads over both.
/// </summary>
public sealed class ImageFitView : Border
{
    public static readonly DependencyProperty DocProperty = DependencyProperty.Register(
        nameof(Doc), typeof(CanvasDoc), typeof(ImageFitView), new PropertyMetadata(null, (d, e) => ((ImageFitView)d).OnDocChanged(e)));

    private readonly Viewbox _box = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };

    public ImageFitView() { Child = _box; Background = Brushes.Transparent; ClipToBounds = true; }

    public CanvasDoc? Doc { get => (CanvasDoc?)GetValue(DocProperty); set => SetValue(DocProperty, value); }

    private void OnDocChanged(DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is CanvasDoc o) o.Items.CollectionChanged -= OnItems;
        if (e.NewValue is CanvasDoc n) n.Items.CollectionChanged += OnItems;
        Build();
    }

    private void OnItems(object? s, NotifyCollectionChangedEventArgs e) => Build();

    private void Build()
    {
        var items = Doc?.Items.Where(i => i.HasContent).ToList() ?? new();
        if (items.Count == 0) { _box.Child = null; return; }
        double minX = items.Min(i => i.X), minY = items.Min(i => i.Y);
        double maxX = items.Max(i => i.X + i.W), maxY = items.Max(i => i.Y + i.H);
        var canvas = new Canvas { Width = Math.Max(1, maxX - minX), Height = Math.Max(1, maxY - minY) };
        foreach (var it in items)
        {
            FrameworkElement el;
            if (it.IsText)
                el = new TextBlock { Text = it.Text, FontSize = it.FontSize, TextWrapping = TextWrapping.Wrap,
                    FontWeight = it.IsBold ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = new BrushConverter().ConvertFromString(it.ColorHex) as Brush ?? Brushes.Black };
            else
                el = new Border { Background = new ImageBrush(it.Image) { Viewbox = it.Crop, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill } };
            el.Width = Math.Max(1, it.W); el.Height = Math.Max(1, it.H);
            if (it.Rotation != 0) { el.RenderTransformOrigin = new Point(0.5, 0.5); el.RenderTransform = new RotateTransform(it.Rotation); }
            Canvas.SetLeft(el, it.X - minX); Canvas.SetTop(el, it.Y - minY);
            canvas.Children.Add(el);
        }
        _box.Child = canvas;
    }
}
