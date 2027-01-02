using LiminalityV2.Core;
using SkiaSharp;

namespace LiminalityV2.App;

public sealed class SkiaImageOptimizer : IImageOptimizer
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp"
    };

    private static readonly HashSet<SKEncodedImageFormat> SupportedFormats = new()
    {
        SKEncodedImageFormat.Jpeg,
        SKEncodedImageFormat.Png,
        SKEncodedImageFormat.Webp,
        SKEncodedImageFormat.Bmp
    };

    public Task<OptimizedImage?> TryOptimizeAsync(string path, ImageOptions options, CancellationToken ct = default) =>
        Task.Run(() => TryOptimizeCore(path, options, ct), ct);

    private static OptimizedImage? TryOptimizeCore(string path, ImageOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var extension = Path.GetExtension(path);
        if (!SupportedExtensions.Contains(extension)) return null;

        var info = new FileInfo(path);
        if (!info.Exists || info.Length < 1) return null;

        string? tempPath = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var codec = SKCodec.Create(stream);
            if (codec is null) return null;

            if (!SupportedFormats.Contains(codec.EncodedFormat)) return null;
            if (codec.FrameCount > 1) return null; // animated WebP / APNG

            var srcInfo = codec.Info;
            var pixels = (long)srcInfo.Width * srcInfo.Height;
            if (srcInfo.Width <= 0 || srcInfo.Height <= 0 || pixels > options.MaxPixels)
                return null;

            ct.ThrowIfCancellationRequested();

            // Sub-scale during decode when possible (e.g. JPEG) to reduce RAM usage.
            var decodeSize = new SKSizeI(srcInfo.Width, srcInfo.Height);
            if (options.Mode == ImageSendMode.Optimized && options.MaxEdge > 0)
            {
                var longEdge = Math.Max(srcInfo.Width, srcInfo.Height);
                if (longEdge > options.MaxEdge)
                {
                    var scale = (float)options.MaxEdge / longEdge;
                    decodeSize = codec.GetScaledDimensions(scale);
                }
            }

            var targetInfo = new SKImageInfo(
                decodeSize.Width,
                decodeSize.Height,
                SKColorType.Rgba8888,
                SKAlphaType.Unpremul,
                SKColorSpace.CreateSrgb());

            using var decoded = new SKBitmap(targetInfo);
            var decodeResult = codec.GetPixels(targetInfo, decoded.GetPixels());
            if (decodeResult is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                return null;

            ct.ThrowIfCancellationRequested();

            using var oriented = ApplyOrientation(decoded, codec.EncodedOrigin);
            using var finalBitmap = ResizeIfNeeded(oriented, options);

            var hasAlpha = HasTransparency(finalBitmap);
            var keepAsJpeg = options.Mode == ImageSendMode.FullSize && codec.EncodedFormat == SKEncodedImageFormat.Jpeg && !hasAlpha;

            using var pixmap = finalBitmap.PeekPixels();
            if (pixmap is null) return null;

            using var encoded = keepAsJpeg ? pixmap.Encode(SKEncodedImageFormat.Jpeg, 95)
                : pixmap.Encode(options.Mode == ImageSendMode.FullSize || hasAlpha
                    ? new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 75f)
                    : new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, Math.Clamp(options.WebpQuality, 1, 100)));
            if (encoded is null) return null;

            ct.ThrowIfCancellationRequested();

            var outputExtension = keepAsJpeg ? ".jpg" : ".webp";
            tempPath = Path.Combine(Path.GetTempPath(), $"liminality-opt-{Guid.NewGuid():N}{outputExtension}");
            using (var outStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                encoded.SaveTo(outStream);

            var newSize = encoded.Size;
            var meaningful = newSize <= info.Length * (1.0 - Math.Clamp(options.MinSavingsFraction, 0.0, 1.0));
            var safeName = BuildOutputName(info.Name, outputExtension);

            return new OptimizedImage(tempPath, safeName, info.Length, newSize, meaningful);
        }
        catch (OperationCanceledException)
        {
            TryDelete(tempPath);
            throw;
        }
        catch (Exception)
        {
            TryDelete(tempPath);
            return null;
        }
    }

    private static SKBitmap ApplyOrientation(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft)
            return source.Copy();

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = swap ? source.Height : source.Width;
        var height = swap ? source.Width : source.Height;

        var result = new SKBitmap(new SKImageInfo(width, height, source.ColorType, source.AlphaType, source.ColorSpace));
        using var canvas = new SKCanvas(result);

        switch (origin)
        {
            case SKEncodedOrigin.TopRight:
                canvas.Scale(-1, 1);
                canvas.Translate(-source.Width, 0);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.RotateDegrees(180);
                canvas.Translate(-source.Width, -source.Height);
                break;
            case SKEncodedOrigin.BottomLeft:
                canvas.Scale(1, -1);
                canvas.Translate(0, -source.Height);
                break;
            case SKEncodedOrigin.LeftTop:
                canvas.RotateDegrees(90);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.RightTop:
                canvas.Translate(source.Height, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom:
                canvas.Translate(source.Height, source.Width);
                canvas.RotateDegrees(90);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.LeftBottom:
                canvas.Translate(0, source.Width);
                canvas.RotateDegrees(270);
                break;
        }

        canvas.DrawBitmap(source, 0, 0);
        return result;
    }

    private static SKBitmap ResizeIfNeeded(SKBitmap source, ImageOptions options)
    {
        if (options.Mode != ImageSendMode.Optimized || options.MaxEdge <= 0)
            return source.Copy();

        var longEdge = Math.Max(source.Width, source.Height);
        if (longEdge <= options.MaxEdge)
            return source.Copy();

        var scale = (double)options.MaxEdge / longEdge;
        var targetWidth = Math.Max(1, (int)Math.Round(source.Width * scale));
        var targetHeight = Math.Max(1, (int)Math.Round(source.Height * scale));

        var info = new SKImageInfo(targetWidth, targetHeight, source.ColorType, source.AlphaType, source.ColorSpace);
        return source.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell)) ?? source.Copy();
    }

    private static bool HasTransparency(SKBitmap bitmap)
    {
        var span = bitmap.GetPixelSpan(); // Rgba8888: alpha is byte index 3 of every 4 bytes
        for (var i = 3; i < span.Length; i += 4)
        {
            if (span[i] < 255) return true;
        }

        return false;
    }

    private static string BuildOutputName(string originalFileName, string extension)
    {
        var sanitized = FileNames.Sanitize(originalFileName);
        var stem = Path.GetFileNameWithoutExtension(sanitized);
        if (string.IsNullOrWhiteSpace(stem)) stem = "image";
        return stem + extension;
    }

    private static void TryDelete(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* never mask the real error */ }
    }
}