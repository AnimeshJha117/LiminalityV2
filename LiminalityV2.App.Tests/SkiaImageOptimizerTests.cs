using System.Buffers.Binary;
using System.Text;
using LiminalityV2.App;
using SkiaSharp;

namespace LiminalityV2.App.Tests;

public sealed class SkiaImageOptimizerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"lim-opt-{Guid.NewGuid():N}");
    private readonly SkiaImageOptimizer _optimizer = new();

    public SkiaImageOptimizerTests() => Directory.CreateDirectory(_dir);

    private string SaveBitmap(SKBitmap bitmap, string name, SKEncodedImageFormat format, int quality = 95)
    {
        var path = Path.Combine(_dir, name);
        using var pixmap = bitmap.PeekPixels();
        using var data = pixmap.Encode(format, quality);
        using var fs = File.Create(path);
        data.SaveTo(fs);
        return path;
    }

    private static SKBitmap MakeGradient(int w, int h, bool withAlpha = false)
    {
        var bmp = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                bmp.SetPixel(x, y, new SKColor((byte)(x * 255 / w), (byte)(y * 255 / h), 128, withAlpha && x < w / 2 ? (byte)100 : (byte)255));
        return bmp;
    }

    [Fact]
    public async Task Large_jpeg_shrinks_and_caps_long_edge_without_touching_source()
    {
        using var bmp = MakeGradient(3000, 1500);
        var path = SaveBitmap(bmp, "big photo.jpg", SKEncodedImageFormat.Jpeg, 95);
        var originalBytes = File.ReadAllBytes(path);

        var result = await _optimizer.TryOptimizeAsync(path, new ImageOptions(MaxEdge: 1024, WebpQuality: 80));
        Assert.NotNull(result);
        try
        {
            Assert.Equal("big photo.webp", result.FileName);
            Assert.True(result.NewSize < result.OriginalSize);
            Assert.True(result.WasMeaningfullySmaller);
            Assert.Equal(originalBytes, File.ReadAllBytes(path));

            using var outBmp = SKBitmap.Decode(result.TempFilePath);
            Assert.True(Math.Max(outBmp.Width, outBmp.Height) <= 1024);
        }
        finally
        {
            if (File.Exists(result.TempFilePath)) File.Delete(result.TempFilePath);
        }
    }

    [Fact]
    public async Task Small_image_is_not_upscaled_and_fullsize_preserves_dimensions()
    {
        using var bmp = MakeGradient(200, 120);
        var path = SaveBitmap(bmp, "small.png", SKEncodedImageFormat.Png);

        var opt = await _optimizer.TryOptimizeAsync(path, new ImageOptions(ImageSendMode.Optimized, MaxEdge: 2048));
        Assert.NotNull(opt);
        try
        {
            using var outBmp = SKBitmap.Decode(opt.TempFilePath);
            Assert.Equal(200, outBmp.Width);
            Assert.Equal(120, outBmp.Height);
        }
        finally { if (File.Exists(opt.TempFilePath)) File.Delete(opt.TempFilePath); }

        using var big = MakeGradient(1200, 800);
        var bigPath = SaveBitmap(big, "full.jpg", SKEncodedImageFormat.Jpeg, 90);
        var full = await _optimizer.TryOptimizeAsync(bigPath, new ImageOptions(ImageSendMode.FullSize, MaxEdge: 512));
        Assert.NotNull(full);
        try
        {
            using var outBmp = SKBitmap.Decode(full.TempFilePath);
            Assert.Equal(1200, outBmp.Width);
            Assert.Equal(800, outBmp.Height);
        }
        finally { if (File.Exists(full.TempFilePath)) File.Delete(full.TempFilePath); }
    }

    [Fact]
    public async Task Transparent_png_preserves_alpha()
    {
        using var bmp = MakeGradient(128, 128, withAlpha: true);
        var path = SaveBitmap(bmp, "alpha.png", SKEncodedImageFormat.Png);

        var result = await _optimizer.TryOptimizeAsync(path, new ImageOptions());
        Assert.NotNull(result);
        try
        {
            using var outBmp = SKBitmap.Decode(result.TempFilePath);
            Assert.True(outBmp.GetPixel(10, 10).Alpha < 255);
            Assert.Equal(255, outBmp.GetPixel(100, 10).Alpha);
        }
        finally { if (File.Exists(result.TempFilePath)) File.Delete(result.TempFilePath); }
    }

    [Fact]
    public async Task Unsupported_and_corrupt_files_return_null()
    {
        var txt = Path.Combine(_dir, "note.txt");
        File.WriteAllText(txt, "hello");
        var gif = Path.Combine(_dir, "anim.gif");
        File.WriteAllBytes(gif, Encoding.ASCII.GetBytes("GIF89a"));
        var bad = Path.Combine(_dir, "corrupt.jpg");
        File.WriteAllBytes(bad, new byte[] { 1, 2, 3, 4, 5 });

        Assert.Null(await _optimizer.TryOptimizeAsync(txt, new ImageOptions()));
        Assert.Null(await _optimizer.TryOptimizeAsync(gif, new ImageOptions()));
        Assert.Null(await _optimizer.TryOptimizeAsync(bad, new ImageOptions()));
    }

    [Fact]
    public async Task Oversized_png_header_is_refused_without_allocating()
    {
        // Minimal PNG signature + IHDR claiming 20000x20000 (400 MP).
        var png = new List<byte> { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' };
        var dim = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(dim, 20000);
        png.AddRange(dim);
        png.AddRange(dim);
        png.AddRange(new byte[] { 8, 6, 0, 0, 0 }); // bit depth, RGBA, compression, filter, interlace
        png.AddRange(new byte[] { 0, 0, 0, 0 });    // CRC placeholder (sufficient for header check)

        var path = Path.Combine(_dir, "bomb.png");
        File.WriteAllBytes(path, png.ToArray());

        Assert.Null(await _optimizer.TryOptimizeAsync(path, new ImageOptions(MaxPixels: 50_000_000L)));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
        catch { }
    }
}