using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace NexOrderDesk.Views.Sections;

/// <summary>Special notes. No scroll bars: when the text gets long the font shrinks step by step so it all stays visible.</summary>
public partial class NotesPanel : UserControl
{
    private const double MaxFont = 13, MinFont = 7.5;
    private bool _queued;

    public NotesPanel() { InitializeComponent(); }

    private void OnTextChanged(object sender, TextChangedEventArgs e) => Queue();
    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Queue();

    // Fit after layout (also runs during the off-screen print / PDF render, which processes Loaded-priority work).
    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(new Action(Fit), DispatcherPriority.Loaded);
    }

    private void Fit()
    {
        _queued = false;
        if (Box.ActualHeight <= 0 || Box.ActualWidth <= 0) return;
        // v0.6.4: start from the size it has now (typing used to reset to 13 and shrink again step by step - up to 11 layouts
        // for every key); usually the text still fits and nothing needs to be measured again
        double fs = Box.FontSize;
        Box.UpdateLayout();
        bool Over() => Box.ExtentHeight > Box.ViewportHeight + 0.5;
        if (Over())
        {
            while (Over() && fs > MinFont) { fs -= 0.5; Box.FontSize = fs; Box.UpdateLayout(); }
        }
        else
        {
            // text was removed: grow back while it still fits
            while (fs < MaxFont)
            {
                Box.FontSize = fs + 0.5; Box.UpdateLayout();
                if (Over()) { Box.FontSize = fs; Box.UpdateLayout(); break; }
                fs += 0.5;
            }
        }
        if (!Box.IsKeyboardFocused) Box.ScrollToHome();
    }
}
