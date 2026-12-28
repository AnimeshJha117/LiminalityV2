using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LiminalityV2.Core;

// What a file message carries in its (signed) text: enough to find, verify and show the file.
// Everything in here comes from the sender, so every field is validated on the way in.
public sealed record FileAttachment(string Name, long Size, string Sha256, string? Mime)
{
    public const string Marker = "liminality-file:1 ";
    public const long MaxSize = 64L * 1024 * 1024; // 64 MiB
    public const int MaxNameLength = 255;
    private const int MaxTextLength = 2048;

    private static readonly JsonSerializerOptions Options = new() { MaxDepth = 4 };
    private static readonly Regex HashPattern = new("^[0-9a-f]{64}\\z", RegexOptions.Compiled);
    private static readonly Regex MimePattern = new("^[a-z0-9][a-z0-9.+-]*/[a-z0-9][a-z0-9.+-]*\\z", RegexOptions.Compiled);

    public FileKind Kind => FileKinds.Of(Name);

    // For the sender: validates and normalises (hash to lower case, bad type dropped).
    public static FileAttachment Create(string name, long size, string sha256, string? mime = null)
    {
        if (!TryNormalize(name, size, sha256, mime, out var attachment))
            throw new ArgumentException("Not a valid file attachment.");
        
        return attachment;
    }

    public string ToText() => Marker + JsonSerializer.Serialize(new Dto { Name = Name, Size = Size, Sha256 = Sha256, Mime = Mime }, Options);

    // For the receiver: false for ordinary text and for anything malformed. Never throws.
    public static bool TryParse(string text, [NotNullWhen(true)] out FileAttachment? attachment)
    {
        attachment = null;
        if (text.Length > MaxTextLength || !text.StartsWith(Marker, StringComparison.Ordinal)) return false;

        try
        {
            var dto = JsonSerializer.Deserialize<Dto>(text.AsSpan(Marker.Length), Options);
            return dto is not null && TryNormalize(dto.Name, dto.Size, dto.Sha256, dto.Mime, out attachment);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryNormalize(string? name, long size, string? sha256, string? mime, [NotNullWhen(true)] out FileAttachment? attachment)
    {
        attachment = null;

        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength) return false;
        if (size < 1 || size > MaxSize) return false;

        var hash = sha256?.ToLowerInvariant();
        if (hash is null || !HashPattern.IsMatch(hash)) return false;

        var type = mime?.ToLowerInvariant();
        if (type is not null && (type.Length > 100 || !MimePattern.IsMatch(type))) type = null;

        attachment = new FileAttachment(name, size, hash, type);
        return true;
    }

    private sealed class Dto
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("size")] public long Size { get; set; }
        [JsonPropertyName("sha256")] public string? Sha256 { get; set; }
        [JsonPropertyName("mime")] public string? Mime { get; set; }
    }
}