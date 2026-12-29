using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using LiminalityV2.Desktop.Services;
using ImageSharp = SixLabors.ImageSharp.Image;

namespace LiminalityV2.Desktop.Controls;

public sealed class AttachmentThumbnail : Image
{
    public static readonly StyledProperty<string?> FilePathProperty = AvaloniaProperty.Register<AttachmentThumbnail, string?>(nameof(FilePath));
    private const long MaxPreviewPixels = 100_000_000;
    private ThumbnailBitmapCache.Lease? _lease;
    private bool _attached;

    public string? FilePath
    {
        get => GetValue(FilePathProperty);
        set => SetValue(FilePathProperty, value);
    }

    public AttachmentThumbnail()
    {
        AttachedToVisualTree += (_, _) =>
        {
            _attached = true;
            LoadIfVisible();
        };

        DetachedFromVisualTree += (_, _) =>
        {
            _attached = false;
            ReleaseBitmap();
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property != FilePathProperty && change.Property != Visual.IsVisibleProperty)
            return;

        if (_attached && IsVisible)
            LoadIfVisible();
        else
            ReleaseBitmap();
    }

    private void LoadIfVisible()
    {
        ReleaseBitmap();

        if (!_attached || !IsVisible || string.IsNullOrWhiteSpace(FilePath) || !File.Exists(FilePath))
            return;

        try
        {
            using (var headerStream = File.OpenRead(FilePath))
            {
                var info = ImageSharp.Identify(headerStream);
                if (info is null || info.Width < 1 || info.Height < 1 || (long)info.Width * info.Height > MaxPreviewPixels)
                    return;

                _lease = ThumbnailBitmapCache.Shared.Acquire(FilePath, () => DecodeThumbnail(FilePath, info.Width, info.Height));
            }

            Source = _lease.Bitmap;
        }
        catch
        {
            ReleaseBitmap();
        }
    }

    private static Bitmap DecodeThumbnail(string path, int width, int height)
    {
        using var stream = File.OpenRead(path);

        // Choose the decode dimension that keeps the result within 320 × 240.
        return (double)width / height > 4.0 / 3.0
            ? Bitmap.DecodeToWidth(stream, 320) : Bitmap.DecodeToHeight(stream, 240);
    }

    private void ReleaseBitmap()
    {
        Source = null;
        _lease?.Dispose();
        _lease = null;
    }
}