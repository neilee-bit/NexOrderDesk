using System.Globalization;
using System.Windows;
using System.Windows.Data;
namespace NexOrderDesk.Core;

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is bool b ? !b : true;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => value is bool b ? !b : false;
}

/// <summary>True when the bound number is at least <see cref="Min"/> (e.g. 3 or more material rows).</summary>
public sealed class AtLeastConverter : IValueConverter
{
    public int Min { get; set; }
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        => value is int n && n >= Min;
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>v0.6: a number above 0 → Visible (badges).</summary>
public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) =>
        value is int n && n > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => Binding.DoNothing;
}

/// <summary>1.0 null → Collapsed (a panel shown only when something is selected).</summary>
public sealed class NullToCollapsedConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) =>
        value == null ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => Binding.DoNothing;
}

/// <summary>v0.6: 0 → Visible ("nothing found" texts).</summary>
public sealed class ZeroToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) =>
        value is int n && n == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => Binding.DoNothing;
}

/// <summary>v0.6: 0..1 → a width out of the parameter (or 100) - simple bars.</summary>
public sealed class RatioToWidthConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c)
    {
        double max = p is string s && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : 100;
        return value is double d ? Math.Max(0, Math.Min(1, d)) * max : 0.0;
    }
    public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => Binding.DoNothing;
}
