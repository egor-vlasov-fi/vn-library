using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace VNLibrary.Controls;

/// <summary>bool → Visibility. Any ConverterParameter inverts the result.</summary>
public sealed class BoolToVisibility : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool b = value is true;
        if (parameter is not null) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Non-null, non-empty → Visible.</summary>
public sealed class NotNullToVisibility : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is null || value is string { Length: 0 } ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>v1.19: a reading status as its colour; ConverterParameter = alpha as two hex digits (e.g. "A0").</summary>
public sealed class StatusBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        var c = StatusIcon.ColorOf(value as VNLibrary.Core.Models.ReadingStatus?);
        byte a = parameter is string s && byte.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : (byte)0xFF;
        var b = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(a, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
}

/// <summary>v1.19: Visible when a number (e.g. the cover width) is at least ConverterParameter.</summary>
public sealed class AtLeastToVisibility : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        value is double d && double.TryParse(parameter as string, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var min) && d >= min
            ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
}

/// <summary>v1.34 a number plus the ConverterParameter (a backing sized from the text it sits behind).</summary>
public sealed class AddConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double d && double.TryParse(parameter as string, NumberStyles.Float, CultureInfo.InvariantCulture, out double add) ? Math.Max(0, d + add) : DependencyProperty.UnsetValue;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
