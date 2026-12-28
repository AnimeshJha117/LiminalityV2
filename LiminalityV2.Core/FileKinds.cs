namespace LiminalityV2.Core;

public enum FileKind { Other, Image, Video, Audio }

public static class FileKinds
{
    private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp" };
    private static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mkv", ".mov", ".avi", ".webm", ".m4v" };
    private static readonly HashSet<string> Audio = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".ogg", ".flac", ".m4a", ".aac", ".opus" };

    public static FileKind Of(string name)
    {
        var extension = FileNames.ExtensionOf(name);
        if (Images.Contains(extension)) return FileKind.Image;
        if (Videos.Contains(extension)) return FileKind.Video;
        if (Audio.Contains(extension)) return FileKind.Audio;
        return FileKind.Other;
    }
}