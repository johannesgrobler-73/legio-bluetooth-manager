using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using BtFlick.Core.Model;

namespace BtFlick.App.Views;

/// <summary>Device state to the colour of the row's status dot.</summary>
public sealed class StateToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Connected = Freeze("#4ADE80");
    private static readonly SolidColorBrush Connecting = Freeze("#FBBF24");
    private static readonly SolidColorBrush Disconnected = Freeze("#64748B");
    private static readonly SolidColorBrush Asleep = Freeze("#475569");
    private static readonly SolidColorBrush OutOfRange = Freeze("#3F3F46");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is DeviceState state
            ? state switch
            {
                DeviceState.Connected => Connected,
                DeviceState.Connecting => Connecting,
                DeviceState.Asleep => Asleep,
                DeviceState.OutOfRange => OutOfRange,
                _ => Disconnected
            }
            : Disconnected;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static SolidColorBrush Freeze(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)!);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Dims the whole row for devices that cannot be acted on, so an out-of-range
/// device reads as unavailable before the user tries to click it.
/// </summary>
public sealed class StateToOpacityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is DeviceState.OutOfRange ? 0.45 : 1.0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Bool to Visibility, with "Invert" as the converter parameter.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (string.Equals(parameter as string, "Invert", StringComparison.OrdinalIgnoreCase))
            flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility.Visible;
}

/// <summary>Expander chevron for the collapsed "other paired devices" section.</summary>
public sealed class BoolToChevronConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? "▾" : "▸";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
