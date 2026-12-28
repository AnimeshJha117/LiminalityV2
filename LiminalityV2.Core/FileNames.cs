using System.Text;

namespace LiminalityV2.Core;

// File names come from other people: treat them as untrusted text.
public static class FileNames
{
    private const string InvalidChars = "<>:\"/\\|?*";

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly HashSet<string> Dangerous = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".bat", ".cmd", ".com", ".scr", ".pif", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".jar", ".lnk", ".reg", ".dll", ".cpl", ".msc", ".appx", ".msix", ".chm", ".apk"
    };

    // A name that is safe to show and to save under: no folders, no control or direction characters, no characters Windows forbids, no reserved device names.
    public static string Sanitize(string name, int maxLength = 120)
    {
        var cut = name.LastIndexOfAny(new[] { '/', '\\' });
        var last = cut >= 0 ? name[(cut + 1)..] : name; // only the last path segment counts

        var sb = new StringBuilder(last.Length);
        foreach (var ch in last)
        {
            if (char.IsControl(ch) || TextSafety.IsDirectionControl(ch)) continue;
            sb.Append(InvalidChars.Contains(ch) ? '_' : ch);
        }

        // Windows silently drops trailing dots and spaces, which can hide the real extension.
        var clean = sb.ToString().Trim().TrimEnd('.', ' ');
        if (clean.Length == 0) return "file";

        if (Reserved.Contains(clean.Split('.')[0])) clean = "_" + clean; // "CON.txt" is a device name

        return clean.Length > maxLength ? Truncate(clean, maxLength) : clean;
    }

    // True for file types that can run code
    public static bool IsDangerous(string name)
    {
        var extension = ExtensionOf(Sanitize(name));
        return extension.Length > 0 && Dangerous.Contains(extension);
    }

    // For small spaces such as a popup: keeps the extension, shortens the middle.
    public static string Shorten(string name, int maxLength)
    {
        if (name.Length <= maxLength) return name;

        var extension = ExtensionOf(name);
        if (extension.Length > 10) extension = "";

        var keep = maxLength - extension.Length - 3;
        if (keep < 1) return name[..maxLength];
        if (char.IsHighSurrogate(name[keep - 1])) keep--;
        return name[..keep] + "..." + extension;
    }

    public static string ExtensionOf(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1 ? name[dot..] : "";
    }

    private static string Truncate(string name, int maxLength)
    {
        var extension = ExtensionOf(name);
        if (extension.Length > 16 || extension.Length >= maxLength) extension = "";

        var keep = maxLength - extension.Length;
        if (keep > 0 && char.IsHighSurrogate(name[keep - 1])) keep--;
        return name[..keep] + extension;
    }
}