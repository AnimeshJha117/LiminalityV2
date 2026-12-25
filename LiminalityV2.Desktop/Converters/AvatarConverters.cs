using System;
using System.Globalization;
using System.IO;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace LiminalityV2.Desktop.Converters;

public sealed class InitialsConverter : IValueConverter
{
    public static readonly InitialsConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = (value as string)?.Trim();
        if (string.IsNullOrEmpty(text)) return "?";

        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}"
            : text.Length >= 2 ? text[..2].ToUpperInvariant() : text[..1].ToUpperInvariant();
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class UserColorConverter : IValueConverter
{
    public static readonly UserColorConverter Instance = new();

    private static readonly SolidColorBrush[] Palette =
    [
        new(Color.Parse("#5865F2")),
        new(Color.Parse("#3BA55D")),
        new(Color.Parse("#EB459E")),
        new(Color.Parse("#FAA61A")),
        new(Color.Parse("#ED4245")),
        new(Color.Parse("#1ABC9C")),
        new(Color.Parse("#9B59B6")),
        new(Color.Parse("#E67E22")),
    ];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var id = value as string;
        if (string.IsNullOrEmpty(id)) return Palette[0];

        var hash = 0;
        foreach (var ch in id)
            hash = unchecked(hash * 31 + ch);

        return Palette[Math.Abs(hash) % Palette.Length];
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class FileBitmapConverter : IValueConverter
{
    public static readonly FileBitmapConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var path = value as string;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;

        try
        { return new Bitmap(path); }
        catch (Exception)
        { return null; }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}