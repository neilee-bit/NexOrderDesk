using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.6.9 the designer of an order (Order Progress, order history): Isuru, Nadeeja, "From the customer" (the customer's own
/// design) or a designer added later. The list is the company setting "designers"; the Admin, the Order Clerk, the Owners
/// and the Design section choose the designer and add designers (also checked online).
/// </summary>
public static class DesignerMenu
{
    public static readonly string[] Defaults = { "Isuru", "Nadeeja", "From the customer" };
    private static List<string>? _names;
    private static DateTime _loaded;

    /// <summary>Raised after the designer of an order changed (order id, new designer).</summary>
    public static event Action<string, string>? Changed;

    /// <summary>v0.7.1 the list as last read (the defaults before that).</summary>
    public static IReadOnlyList<string> Names => _names ?? (IReadOnlyList<string>)Defaults;

    public static bool CanSet => AppSession.User is { Active: true } u &&
        (u.IsAdmin || u.Department is "admin" or "order_clerk" or "design" or Workflow.OwnerDept || u.StagePermissions.Contains("design") || u.CanUseClerk);

    /// <summary>The company list (read again after 5 minutes, so a designer added on another PC appears).</summary>
    public static async Task<IReadOnlyList<string>> NamesAsync()
    {
        if (_names != null && DateTime.UtcNow - _loaded < TimeSpan.FromMinutes(5)) return _names;
        try
        {
            var list = await PromoApi.Instance.SettingAsync<List<string>>("designers");
            _names = Clean(list is { Count: > 0 } ? list : Defaults.ToList());
            _loaded = DateTime.UtcNow;
        }
        catch (CloudException) { _names ??= Defaults.ToList(); }
        return _names;
    }

    private static List<string> Clean(IEnumerable<string> names) =>
        names.Select(n => (n ?? "").Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Opens the designer menu under <paramref name="anchor"/> for this order.</summary>
    public static async Task ShowAsync(FrameworkElement anchor, OrderRow row)
    {
        if (!CanSet) return;
        var names = await NamesAsync();
        var m = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        m.Items.Add(new MenuItem { Header = $"Designer of #{(row.OrderNumber.Length > 0 ? row.OrderNumber : "—")}", IsEnabled = false, FontWeight = FontWeights.Bold });
        foreach (var n in names)
        {
            var name = n;
            var i = new MenuItem { Header = name, IsCheckable = true, IsChecked = string.Equals(row.Designer, name, StringComparison.OrdinalIgnoreCase),
                ToolTip = name == "From the customer" ? "The customer gave the finished design" : $"{name} designs this order" };
            i.Click += async (_, _) => await SetAsync(row, name);
            m.Items.Add(i);
        }
        // a designer chosen before but no longer on the list still shows (ticked)
        if (row.Designer.Length > 0 && !names.Contains(row.Designer, StringComparer.OrdinalIgnoreCase))
            m.Items.Add(new MenuItem { Header = row.Designer, IsCheckable = true, IsChecked = true, IsEnabled = false });
        m.Items.Add(new Separator());
        var add = new MenuItem { Header = "Add designer…", ToolTip = "Add a new designer to the list (for every PC)",
            Icon = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12 } };
        add.Click += async (_, _) => await AddAsync(row);
        m.Items.Add(add);
        if (row.Designer.Length > 0)
        {
            var clear = new MenuItem { Header = "No designer" };
            clear.Click += async (_, _) => await SetAsync(row, "");
            m.Items.Add(clear);
        }
        m.IsOpen = true;
    }

    private static async Task AddAsync(OrderRow row)
    {
        string added = "";
        FormDialog(row, async v =>
        {
            var name = (v.TryGetValue("name", out var n) ? n : "").Trim();
            if (name.Length == 0) return "Type the designer's name.";
            if (name.Length > 60) return "The name is too long (60 letters at most).";
            try
            {
                _names = Clean(await PromoApi.Instance.AddDesignerAsync(name));
                _loaded = DateTime.UtcNow;
                added = _names.FirstOrDefault(x => x.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;
                return null;
            }
            catch (CloudException ex) { return ex.Message; }
        });
        if (added.Length > 0) await SetAsync(row, added);
    }

    private static void FormDialog(OrderRow row, Func<IReadOnlyDictionary<string, string>, Task<string?>> save) =>
        Views.FormDialog.Show(Application.Current.MainWindow, "Add designer",
            $"The new designer is added to the list on every PC and chosen for order #{(row.OrderNumber.Length > 0 ? row.OrderNumber : "—")}.",
            new[] { new Views.FormField("name", "Designer's name", Hint: "e.g. Kasun") }, "Add designer", save);

    public static async Task SetAsync(OrderRow row, string designer)
    {
        try
        {
            await PromoApi.Instance.SetOrderDesignerAsync(row.Id, designer);
            row.Designer = designer;
            Changed?.Invoke(row.Id, designer);
        }
        catch (CloudException ex)
        {
            MessageBox.Show(Application.Current.MainWindow, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
