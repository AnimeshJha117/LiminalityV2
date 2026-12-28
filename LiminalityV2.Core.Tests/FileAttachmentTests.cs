using LiminalityV2.Core;

namespace LiminalityV2.Core.Tests;

public class FileAttachmentTests
{
    private static readonly string Hash = new('a', 64);

    [Fact]
    public void A_manifest_survives_a_round_trip()
    {
        var original = FileAttachment.Create("фото 📷.jpg", 1234, Hash, "image/jpeg");

        Assert.True(FileAttachment.TryParse(original.ToText(), out var parsed));
        Assert.Equal(original, parsed);
        Assert.Equal(FileKind.Image, parsed!.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("liminality-file:1 not json")]
    [InlineData("liminality-file:1 {}")]
    [InlineData("liminality-file:1 [1,2,3]")]
    [InlineData("liminality-file:1 {\"name\":\"a.jpg\",\"size\":\"big\",\"sha256\":\"x\"}")]
    public void Ordinary_or_malformed_text_is_not_a_file_message(string text)
    {
        Assert.False(FileAttachment.TryParse(text, out _));
    }

    [Fact]
    public void An_uppercase_hash_is_normalised()
    {
        var attachment = FileAttachment.Create("a.txt", 5, new string('A', 64));

        Assert.Equal(Hash, attachment.Sha256);
    }

    [Theory]
    [InlineData("", 10, 64)]       // no name
    [InlineData("a.txt", 0, 64)]   // empty file
    [InlineData("a.txt", -5, 64)]
    [InlineData("a.txt", 10, 63)]  // hash too short
    [InlineData("a.txt", 10, 65)]
    public void Invalid_values_are_refused(string name, long size, int hashLength)
    {
        Assert.Throws<ArgumentException>(() => FileAttachment.Create(name, size, new string('a', hashLength)));
        Assert.False(FileAttachment.TryParse($"liminality-file:1 {{\"name\":\"{name}\",\"size\":{size},\"sha256\":\"{new string('a', hashLength)}\"}}", out _));
    }

    [Fact]
    public void Size_and_name_limits_are_enforced()
    {
        Assert.Throws<ArgumentException>(() => FileAttachment.Create("a.bin", FileAttachment.MaxSize + 1, Hash));
        Assert.Throws<ArgumentException>(() => FileAttachment.Create(new string('x', 256), 10, Hash));
        Assert.NotNull(FileAttachment.Create("a.bin", FileAttachment.MaxSize, Hash));
    }

    [Fact]
    public void A_hash_with_a_trailing_newline_is_refused()
    {
        Assert.False(FileAttachment.TryParse(
            "liminality-file:1 {\"name\":\"a.txt\",\"size\":5,\"sha256\":\"" + Hash + "\\n\"}", out _));
    }

    [Fact]
    public void A_hostile_type_is_dropped_but_the_file_is_kept()
    {
        var attachment = FileAttachment.Create("a.txt", 5, Hash, "text/plain; <script>");

        Assert.Null(attachment.Mime);
    }

    [Fact]
    public void An_oversized_manifest_is_refused()
    {
        Assert.False(FileAttachment.TryParse(FileAttachment.Marker + new string(' ', 5000) + "{}", out _));
    }
}