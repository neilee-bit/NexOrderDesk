using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NexOrderDesk.Cloud;
using NexOrderDesk.Services;
namespace NexOrderDesk.Views;

/// <summary>v0.7.3 the order preview card opened from a notification (closes with Esc, a click elsewhere or a button).</summary>
public partial class OrderPreviewWindow : Window
{
    private readonly Action? _progress, _sheet, _details;
    private bool _closing;

    public OrderPreviewWindow(OrderRow row, ImageSource? picture, Action? progress, Action? sheet, Action? details)
    {
        InitializeComponent();
        _progress = progress; _sheet = sheet; _details = details;
        NumberRun.Text = row.OrderNumber.Length > 0 ? "#" + row.OrderNumber : "No number yet";
        NameRun.Text = row.OrderName.Length > 0 ? row.OrderName : row.OrderTypeName;
        SubText.Text = string.Join("  ·  ", new[] { row.Customer, row.OrderTypeName, row.DeliveryDate is { } d ? "Delivery " + d.ToString("dd MMM") : "" }.Where(x => x.Length > 0));
        WhereText.Text = Where(row);
        StateText.Text = State(row);
        ProgressButton.Visibility = progress != null ? Visibility.Visible : Visibility.Collapsed;
        SheetButton.Visibility = sheet != null ? Visibility.Visible : Visibility.Collapsed;
        DetailsButton.Visibility = details != null ? Visibility.Visible : Visibility.Collapsed;
        if (progress == null && sheet != null) SheetButton.Style = (Style)FindResource("BrandButton");
        if (picture != null) UsePicture(picture);
        else if (row.Preview.Length > 0) _ = LoadAsync(row.Preview);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Shut(); };
        Deactivated += (_, _) => Shut();
    }

    /// <summary>For the self-test: the card's texts.</summary>
    internal string Summary => $"{NumberRun.Text} {NameRun.Text} | {SubText.Text} | {WhereText.Text} | {StateText.Text}";

    private static string State(OrderRow r) => r.Status switch
    {
        "submitted" => r.FinanceStatus == "pending" ? "At Finance" : "Waiting for the Order Clerk",
        "declined" => "Declined",
        "draft" => "Draft",
        "approved" when r.FinanceHold => "Waiting for approval",
        "approved" when r.IsCompleted => "Completed",
        "approved" => "In production",
        _ => r.Status,
    };

    private static string Where(OrderRow r)
    {
        if (r.Status != "approved" || r.FinanceHold) return r.Coordinator.Length > 0 ? "Coordinator " + r.Coordinator : "";
        if (r.IsCompleted) return r.CompletedAt is { } c ? "Completed " + c.LocalDateTime.ToString("dd MMM, h:mm tt") : "Completed";
        var now = r.CurrentStage is { Length: > 0 } st ? "Now at " + Workflow.NameOf(st) : "In production";
        return now + (r.Designer.Length > 0 ? "  ·  Designer " + r.Designer : "");
    }

    private async Task LoadAsync(string hash)
    {
        try { var imgs = await AssetStore.LoadThumbsAsync(new[] { hash }, 520); if (imgs.TryGetValue(hash, out var img)) UsePicture(img); }
        catch { /* the placeholder stays */ }
    }

    private void UsePicture(ImageSource img) => Picture.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };

    /// <summary>Opens beside the bell (top right of the window), fading up into place.</summary>
    public void ShowNear(Window? owner)
    {
        if (owner != null && owner.IsVisible)
        {
            Owner = owner;
            var right = owner.WindowState == WindowState.Maximized ? SystemParameters.WorkArea.Right : owner.Left + owner.ActualWidth;
            var top = owner.WindowState == WindowState.Maximized ? SystemParameters.WorkArea.Top : owner.Top;
            Left = right - Width - 60; Top = top + 58;
        }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Show();
        Activate();
        if (Core.Motion.Off) return;
        Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        Lift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void Shut() { if (_closing) return; _closing = true; try { Close(); } catch (InvalidOperationException) { } }
    private void OnClose(object sender, RoutedEventArgs e) => Shut();
    private void OnProgress(object sender, RoutedEventArgs e) { Shut(); _progress?.Invoke(); }
    private void OnSheet(object sender, RoutedEventArgs e) { Shut(); _sheet?.Invoke(); }
    private void OnDetails(object sender, RoutedEventArgs e) { Shut(); _details?.Invoke(); }
}
