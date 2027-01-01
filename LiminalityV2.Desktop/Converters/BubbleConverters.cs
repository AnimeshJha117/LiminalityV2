using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using LiminalityV2.Desktop.Models;

namespace LiminalityV2.Desktop.Converters;

public sealed class BubbleAlignmentConverter : IMultiValueConverter
{
    public static readonly BubbleAlignmentConverter Instance = new();

    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3 || values[0] is not bool isMine) return HorizontalAlignment.Left;
        var chosen = isMine ? values[1] : values[2];
        return chosen is BubbleAlignment.Right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    }
}

public sealed class BubbleSenderNameConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3 || values[0] is not bool isMine)
            return "";

        var name = isMine ? values[1] as string : values[2] as string;
        return string.IsNullOrWhiteSpace(name) ? (isMine ? "You" : "Contact") : name;
    }
}

public sealed class BubbleCopyColumnConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3 || values[0] is not bool isMine)
            return parameter?.ToString() == "Copy" ? 1 : 0;

        var alignment = isMine ? values[1] : values[2];
        var isRightAligned = alignment is BubbleAlignment.Right;

        return parameter?.ToString() == "Copy" ? (isRightAligned ? 3 : 1) : (isRightAligned ? 4 : 0);
    }
}

public sealed class BubbleBrushConverter : IMultiValueConverter
{
    public static readonly BubbleBrushConverter Instance = new();

    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 5 || values[0] is not bool isMine) return Brushes.Transparent;
        var hex = (isMine ? values[1] : values[3]) as string;
        var opacity = (isMine ? values[2] : values[4]) is double d ? Math.Clamp(d, 0.0, 1.0) : 1.0;

        if (string.IsNullOrWhiteSpace(hex) || !Color.TryParse(hex.Trim(), out var color))
            return Brushes.Transparent;

        var alpha = (byte)Math.Round(color.A * opacity);
        return new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
    }
}

public sealed class BubbleBorderBrushConverter : IMultiValueConverter
{
    public static readonly BubbleBorderBrushConverter Instance = new();

    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3 || values[0] is not bool isMine) return Brushes.Transparent;
        var hex = (isMine ? values[1] : values[2]) as string;
        if (!string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex.Trim(), out var color))
            return new SolidColorBrush(color);

        return Brushes.Transparent;
    }
}

public sealed class BubbleUsernameBrushConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3 || values[0] is not bool isMine)
            return Brushes.Transparent;

        var hex = (isMine ? values[1] : values[2]) as string;

        return !string.IsNullOrWhiteSpace(hex)
               && Color.TryParse(hex.Trim(), out var color) ? new SolidColorBrush(color) : Brushes.Transparent;
    }
}

public sealed class BubbleBorderThicknessConverter : IMultiValueConverter
{
    public static readonly BubbleBorderThicknessConverter Instance = new();

    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3 || values[0] is not bool isMine) return new Thickness(0);
        var width = (isMine ? values[1] : values[2]) is double d ? Math.Max(0.0, d) : 0.0;
        return new Thickness(width);
    }
}

public sealed class BubbleCornerRadiusConverter : IMultiValueConverter
{
    public static readonly BubbleCornerRadiusConverter Instance = new();

    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3 || values[0] is not bool isMine) return new CornerRadius(8);
        var radius = (isMine ? values[1] : values[2]) is double d ? Math.Max(0.0, d) : 8.0;
        return new CornerRadius(radius);
    }
}

public sealed class BubbleBoxShadowConverter : IMultiValueConverter
{
    public static readonly BubbleBoxShadowConverter Instance = new();

    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 15 || values[0] is not bool isMine) return default(BoxShadows);
        var offset = isMine ? 1 : 8;

        if (values[offset] is not true) return default(BoxShadows);

        var hex = values[offset + 1] as string;
        var blur = values[offset + 2] is double b ? Math.Max(0.0, b) : 12.0;
        var spread = values[offset + 3] is double s ? s : 0.0;
        var offsetX = values[offset + 4] is double x ? x : 0.0;
        var offsetY = values[offset + 5] is double y ? y : 2.0;
        var opacity = values[offset + 6] is double o ? Math.Clamp(o, 0.0, 1.0) : 0.35;

        var baseColor = !string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex.Trim(), out var parsed) ? parsed : Colors.Black;

        return new BoxShadows(new BoxShadow
        {
            OffsetX = offsetX,
            OffsetY = offsetY,
            Blur = blur,
            Spread = spread,
            Color = Color.FromArgb((byte)Math.Round(baseColor.A * opacity), baseColor.R, baseColor.G, baseColor.B)
        });
    }
}

public sealed class BubbleBlurEffectConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3 || values[0] is not bool isMine)
            return null;

        var radius = (isMine ? values[1] : values[2]) is double value ? Math.Clamp(value, 0.0, 30.0) : 0.0;
        return radius > 0.1 ? new BlurEffect { Radius = radius } : null;
    }
}

public sealed class BubbleHeaderColumnConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3 || values[0] is not bool isMine)
            return 0;

        var alignment = isMine ? values[1] : values[2];
        var bubbleIsRightAligned = alignment is BubbleAlignment.Right;
        var element = parameter?.ToString();
        var placeOnRight = element == "Name" ? bubbleIsRightAligned : !bubbleIsRightAligned;

        return placeOnRight ? 2 : 0;
    }
}