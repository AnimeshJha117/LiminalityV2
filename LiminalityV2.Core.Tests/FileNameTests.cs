using LiminalityV2.Core;

namespace LiminalityV2.Core.Tests;

public class FileNamesTests
{
    [Theory]
    [InlineData("photo.jpg", "photo.jpg")]
    [InlineData("C:\\Users\\bob\\Desktop\\..\\secret.txt", "secret.txt")]
    [InlineData("../../evil.exe", "evil.exe")]
    [InlineData("invoice\u202Efdp.exe", "invoicefdp.exe")]   // the direction trick is removed, so the real extension shows
    [InlineData("a<b>c:d\"e|f?g*.txt", "a_b_c_d_e_f_g_.txt")]
    [InlineData("report. ", "report")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("nul", "_nul")]
    [InlineData("COM1.log", "_COM1.log")]
    [InlineData("   ", "file")]
    [InlineData("..", "file")]
    [InlineData("", "file")]
    public void Names_are_made_safe(string input, string expected)
    {
        Assert.Equal(expected, FileNames.Sanitize(input));
    }

    [Fact]
    public void Long_names_are_shortened_but_keep_their_extension()
    {
        var result = FileNames.Sanitize(new string('a', 300) + ".mp4", maxLength: 50);

        Assert.Equal(50, result.Length);
        Assert.EndsWith(".mp4", result);
    }

    [Theory]
    [InlineData("setup.exe")]
    [InlineData("Run.BAT")]
    [InlineData("script.ps1")]
    [InlineData("photo.jpg.exe")]   // the last extension is the one that counts
    [InlineData("evil.exe ")]       // trailing space
    [InlineData("evil.exe.")]       // trailing dot
    [InlineData("shortcut.lnk")]
    public void Programs_are_flagged(string name) => Assert.True(FileNames.IsDangerous(name));

    [Theory]
    [InlineData("photo.jpg")]
    [InlineData("notes.txt")]
    [InlineData("archive.zip")]
    [InlineData("noextension")]
    public void Ordinary_files_are_not_flagged(string name) => Assert.False(FileNames.IsDangerous(name));

    [Fact]
    public void Shorten_keeps_the_extension()
    {
        var result = FileNames.Shorten("a_very_long_holiday_video_name_final_v2.mp4", 20);

        Assert.Equal(20, result.Length);
        Assert.EndsWith(".mp4", result);
        Assert.Contains("...", result);
        Assert.Equal("short.txt", FileNames.Shorten("short.txt", 20));
    }

    [Theory]
    [InlineData("x.JPG", FileKind.Image)]
    [InlineData("clip.mp4", FileKind.Video)]
    [InlineData("song.mp3", FileKind.Audio)]
    [InlineData("doc.pdf", FileKind.Other)]
    [InlineData("noext", FileKind.Other)]
    public void Kinds_come_from_the_extension(string name, FileKind expected)
    {
        Assert.Equal(expected, FileKinds.Of(name));
    }
}