using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
namespace NexOrderDesk.Core;

/// <summary>One choice in an Explorer-style "Sort ▾" / "View ▾" menu (Icon = a Segoe Fluent glyph, "" for none; Key "-" = separator).</summary>
public sealed record MenuChoice(string Key, string Name, string Icon = "");

/// <summary>
/// v0.6.11 Explorer-style drop-down menus ("Sort ▾", "View ▾"): an icon per choice and a dot on the current one,
/// opened under the button that was clicked.
/// </summary>
public static class OptionsMenu
{
    public static ContextMenu Show(FrameworkElement anchor, IEnumerable<MenuChoice> choices, string current, Action<string> pick,
                                   IEnumerable<(string Name, bool On, Action<bool> Toggle)>? toggles = null)
    {
        var m = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom, VerticalOffset = 4, MinWidth = Math.Max(180, anchor.ActualWidth) };
        foreach (var c in choices)
        {
            if (c.Key == "-") { m.Items.Add(new Separator()); continue; }
            var key = c.Key;
            var item = new MenuItem
            {
                Header = c.Name, Tag = key,
                Icon = Glyph(c.Icon),
                InputGestureText = key == current ? "●" : "",
                FontWeight = key == current ? FontWeights.SemiBold : FontWeights.Normal,
            };
            System.Windows.Automation.AutomationProperties.SetName(item, c.Name + (key == current ? " (selected)" : ""));
            item.Click += (_, _) => pick(key);
            m.Items.Add(item);
        }
        if (toggles != null)
        {
            m.Items.Add(new Separator());
            foreach (var (name, on, toggle) in toggles)
            {
                var t = new MenuItem { Header = name, IsCheckable = true, IsChecked = on };
                t.Click += (_, _) => toggle(t.IsChecked);
                m.Items.Add(t);
            }
        }
        m.IsOpen = true;
        return m;
    }

    private static TextBlock? Glyph(string icon) => icon.Length == 0 ? null : new TextBlock
    {
        Text = icon, FontFamily = Ui.IconFont, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };
}
