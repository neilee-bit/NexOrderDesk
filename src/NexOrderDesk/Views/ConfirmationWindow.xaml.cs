using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>Share Order Confirmation: the message (already on the clipboard) and the same confirmation as a picture card.</summary>
public partial class ConfirmationWindow : Window
{
    private readonly string _text;
    private readonly string _number;

    private ConfirmationWindow(ConfirmationInfo info, string fallbackName)
    {
        InitializeComponent();
        _text = OrderConfirmation.Text(info);
        _number = info.OrderNumber.Trim().TrimStart('#');
        MessageTextBox.Text = _text.Replace("\n", Environment.NewLine);
        CardNumber.Text = "#" + _number;
        CardName.Text = info.OrderName.Trim().Length > 0 ? info.OrderName.Trim() : fallbackName;
        CardDelivery.Text = OrderConfirmation.Date(info.DeliveryDate);
    }

    public static void Show(OrderViewModel o) => Show(o.ConfirmationInfo(), o.Type.Name);

    /// <summary>v0.5: also for Marketing's approved orders (from the list, without opening the sheet).</summary>
    public static void Show(ConfirmationInfo info, string fallbackName = "Order")
    {
        var w = new ConfirmationWindow(info, fallbackName);
        var owner = Application.Current?.MainWindow;
        if (owner != null && owner.IsVisible) w.Owner = owner; else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.ShowDialog();
    }

    private BitmapSource Picture()
    {
        Card.Measure(new Size(Card.Width, Card.Height));
        Card.Arrange(new Rect(0, 0, Card.Width, Card.Height));
        const double scale = 3;                                          // 1020 x 1320 px: sharp on phones
        var bmp = new RenderTargetBitmap((int)(Card.Width * scale), (int)(Card.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(Card);
        bmp.Freeze();
        return bmp;
    }

    private void OnCopyText(object sender, RoutedEventArgs e) =>
        CopiedText.Text = OrderConfirmation.CopyText(_text) ? "✔  The message is copied again." : "The clipboard is busy - try again.";

    private void OnCopyPicture(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetImage(Picture()); CopiedText.Text = "✔  The picture is copied - paste it in WhatsApp or e-mail."; }
        catch (Exception ex) { CopiedText.Text = "Could not copy the picture: " + ex.Message; }
    }

    private void OnSavePicture(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.SaveFileDialog { Filter = "PNG picture|*.png", FileName = $"Order_{_number}_Confirmation.png" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(Picture()));
            using var fs = File.Create(d.FileName);
            enc.Save(fs);
            CopiedText.Text = "✔  Saved: " + Path.GetFileName(d.FileName);
        }
        catch (Exception ex) { CopiedText.Text = "Could not save the picture: " + ex.Message; }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
