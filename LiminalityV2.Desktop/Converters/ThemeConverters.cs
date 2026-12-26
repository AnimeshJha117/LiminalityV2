using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using LiminalityV2.Desktop.Models;

namespace LiminalityV2.Desktop.Converters;

public sealed class BackgroundFitModeConverter : IValueConverter
{
    public static readonly BackgroundFitModeConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        BackgroundFitMode.None => Stretch.None,
        BackgroundFitMode.Fill => Stretch.Fill,
        BackgroundFitMode.Uniform => Stretch.Uniform,
        BackgroundFitMode.UniformToFill => Stretch.UniformToFill, _ => Stretch.UniformToFill
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class ColorBrushConverter : IValueConverter
{
    public static readonly ColorBrushConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = (value as string)?.Trim();
        if (!string.IsNullOrEmpty(text) && Color.TryParse(text, out var color))
            return new SolidColorBrush(color);

        return Brushes.Transparent;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class BlurEffectConverter : IValueConverter
{
    public static readonly BlurEffectConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var radius = value is double d ? d : 0.0;
        // Return null at 0 so Skia skips the offscreen blur pass.
        return radius > 0.1 ? new BlurEffect { Radius = radius } : null;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class RelayDotBrushConverter : IValueConverter
{
    public static readonly RelayDotBrushConverter Instance = new();

    private static readonly SolidColorBrush Connected = new(Color.Parse("#23A55A"));
    private static readonly SolidColorBrush Disconnected = new(Color.Parse("#80848E"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true ? Connected : Disconnected;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}