namespace LiminalityV2.App;

public enum ImageSendMode
{
    Optimized,
    FullSize
}

public enum ImageSendChoice
{
    SendOptimized,
    SendOriginal,
    Cancel
}

public sealed record ImageOptions(
    ImageSendMode Mode = ImageSendMode.Optimized,
    int MaxEdge = 2048,
    int WebpQuality = 80,
    long MaxPixels = 50_000_000L,
    double MinSavingsFraction = 0.10);

public sealed record OptimizedImage(string TempFilePath, string FileName, long OriginalSize, long NewSize, bool WasMeaningfullySmaller);

public interface IImageOptimizer
{
    // Returns null when the file should be skipped (unsupported, animated, oversized header, or error).
    Task<OptimizedImage?> TryOptimizeAsync(string path, ImageOptions options, CancellationToken ct = default);
}