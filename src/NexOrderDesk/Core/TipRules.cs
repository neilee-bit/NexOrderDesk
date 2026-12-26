using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0.2 tooltips that do not get in the way:
/// open after 500 ms; moving on to the next button within 300 ms shows its tooltip at once; they close as the pointer leaves;
/// centred 7 px below the button with a small arrow, or above it when there is no room (never over the button);
/// large areas (rows, cards, calendar days) show the tooltip at the pointer instead.
/// </summary>
public static class TipRules
{
    public const int OpenDelay = 500, BetweenDelay = 300;
    private const double Gap = 1;          // + the 6 px arrow = 7 px from the button

    private static bool _installed;

    /// <summary>Runs once, before the first window is made.</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        Try(() => ToolTipService.InitialShowDelayProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(OpenDelay)));
        Try(() => ToolTipService.BetweenShowDelayProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(BetweenDelay)));
        Try(() => ToolTipService.ShowDurationProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(20000)));
        Try(() => ToolTipService.PlacementProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(PlacementMode.Custom)));
        Try(() => ToolTip.CustomPopupPlacementCallbackProperty.OverrideMetadata(typeof(ToolTip), new FrameworkPropertyMetadata(new CustomPopupPlacementCallback(Place))));
        EventManager.RegisterClassHandler(typeof(FrameworkElement), ToolTipService.ToolTipOpeningEvent, new ToolTipEventHandler(OnOpening));
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(OnOpened));
    }

    private static void Try(Action a) { try { a(); } catch { } }

    /// <summary>Below the button (centred), else above it.</summary>
    internal static CustomPopupPlacement[] Place(Size popup, Size target, Point offset)
    {
        double x = (target.Width - popup.Width) / 2;
        return new[]
        {
            new CustomPopupPlacement(new Point(x, target.Height + Gap), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(x, -popup.Height - Gap), PopupPrimaryAxis.Horizontal),
        };
    }

    /// <summary>A big area (a row, a card, a calendar day) gets the tooltip at the pointer, without the arrow.</summary>
    internal static bool IsLarge(FrameworkElement fe) => fe.ActualWidth > 300 || fe.ActualHeight > 90;

    private static void OnOpening(object sender, ToolTipEventArgs e)
    {
        if (sender is not FrameworkElement fe || !ReferenceEquals(e.Source, fe)) return;
        if (ToolTipService.GetPlacement(fe) == PlacementMode.Custom && IsLarge(fe)) ToolTipService.SetPlacement(fe, PlacementMode.Mouse);
    }

    /// <summary>Points the arrow at the button: up when the tooltip is below it, down when it had to go above.</summary>
    private static void OnOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ToolTip tip) return;
        try
        {
            if (tip.Placement != PlacementMode.Custom || tip.PlacementTarget is not FrameworkElement target) { tip.Tag = "mouse"; return; }
            var tipTop = tip.PointToScreen(new Point(0, 0)).Y;
            var targetTop = target.PointToScreen(new Point(0, 0)).Y;
            tip.Tag = tipTop >= targetTop ? "below" : "above";
        }
        catch { tip.Tag = "mouse"; }
    }
}
