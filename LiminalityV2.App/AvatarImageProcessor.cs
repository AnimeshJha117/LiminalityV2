using System.Security.Cryptography;
using LiminalityV2.Core;
using SkiaSharp;

namespace LiminalityV2.App;

public static class AvatarImageProcessor
{
    private const long MaxSourcePixels = 50_000_000L;

    private static readonly HashSet<SKEncodedImageFormat> AllowedFormats = new()
    {
        SKEncodedImageFormat.Jpeg,
        SKEncodedImageFormat.Png,
        SKEncodedImageFormat.Webp,
        SKEncodedImageFormat.Bmp
    };

    // Center-crops to square, scales to at most 256x256, strips metadata, encodes WebP (<= 256 KB).
    public static (byte[] Bytes, string Sha256) NormalizeFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("Unsupported or corrupt image.");

        if (!AllowedFormats.Contains(codec.EncodedFormat))
            throw new InvalidDataException("Unsupported image format.");
        if (codec.FrameCount > 1)
            throw new InvalidDataException("Animated images are not supported for avatars.");

        var src = codec.Info;
        if (src.Width <= 0 || src.Height <= 0 || (long)src.Width * src.Height > MaxSourcePixels)
            throw new InvalidDataException("Image dimensions are too large.");

        var decodeInfo = new SKImageInfo(src.Width, src.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul, SKColorSpace.CreateSrgb());
        using var decoded = new SKBitmap(decodeInfo);
        var result = codec.GetPixels(decodeInfo, decoded.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            throw new InvalidDataException("Could not decode image.");

        using var oriented = ApplyOrientation(decoded, codec.EncodedOrigin);

        var side = Math.Min(oriented.Width, oriented.Height);
        var left = (oriented.Width - side) / 2;
        var top = (oriented.Height - side) / 2;
        var cropRect = new SKRectI(left, top, left + side, top + side);

        var targetEdge = Math.Min(side, AvatarInfo.MaxEdge);
        using var square = new SKBitmap(new SKImageInfo(targetEdge, targetEdge, SKColorType.Rgba8888, SKAlphaType.Unpremul, SKColorSpace.CreateSrgb()));
        using (var canvas = new SKCanvas(square))
        {
            canvas.Clear(SKColors.Transparent);
            using var image = SKImage.FromBitmap(oriented);
            canvas.DrawImage(image, cropRect, new SKRect(0, 0, targetEdge, targetEdge), new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        using var pixmap = square.PeekPixels() ?? throw new InvalidDataException("Failed to read image pixels.");

        // Step down quality only if needed to stay under the 256 KB frame cap.
        foreach (var quality in new[] { 85f, 75f, 60f, 45f })
        {
            using var encoded = pixmap.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, quality));
            if (encoded is not null && encoded.Size <= AvatarInfo.MaxBytes)
            {
                var bytes = encoded.ToArray();
                var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                return (bytes, hash);
            }
        }

        throw new InvalidDataException("Avatar could not be compressed under 256 KB.");
    }

    // Header check for untrusted avatar bytes received from a peer.
    public static bool IsValidAvatarWebp(byte[] bytes)
    {
        if (bytes.Length < 1 || bytes.Length > AvatarInfo.MaxBytes) return false;

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var codec = SKCodec.Create(stream);
            if (codec is null) return false;
            if (codec.EncodedFormat != SKEncodedImageFormat.Webp) return false;
            if (codec.FrameCount != 1) return false;

            var info = codec.Info;
            return info.Width is >= 1 and <= 512 && info.Height is >= 1 and <= 512;
        }
        catch
        {
            return false;
        }
    }

    private static SKBitmap ApplyOrientation(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return source.Copy();

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(new SKImageInfo(
            swap ? source.Height : source.Width,
            swap ? source.Width : source.Height,
            source.ColorType, source.AlphaType, source.ColorSpace));

        using var canvas = new SKCanvas(result);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Scale(-1, 1); canvas.Translate(-source.Width, 0); break;
            case SKEncodedOrigin.BottomRight: canvas.RotateDegrees(180); canvas.Translate(-source.Width, -source.Height); break;
            case SKEncodedOrigin.BottomLeft: canvas.Scale(1, -1); canvas.Translate(0, -source.Height); break;
            case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(source.Height, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(source.Height, source.Width); canvas.RotateDegrees(90); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, source.Width); canvas.RotateDegrees(270); break;
        }

        canvas.DrawBitmap(source, 0, 0);
        return result;
    }
}