using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.6.4 a section that is built the first time it is shown, then kept (switching back is instant and nothing loads again).
/// Sections nobody opens cost no start-up time or memory.
/// </summary>
public class LazyHost : ContentControl
{
    /// <summary>The section's view (built on the first show, with the window's data).</summary>
    public DataTemplate? View { get; set; }

    public bool IsRealized => ContentTemplate != null;

    public LazyHost()
    {
        Focusable = false;
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) Realize(); };
    }

    /// <summary>Builds the view now (also used when something needs it before it is shown).</summary>
    public void Realize()
    {
        if (IsRealized || View == null) return;
        SetBinding(ContentProperty, new Binding());      // the view gets the window's data (the same as before)
        ContentTemplate = View;
    }
}
