using LiminalityV2.App;

namespace LiminalityV2.App.Tests;

public class NotificationTests
{
    [Theory]
    [InlineData(true, "bob", "bob", false)]    // looking right at that chat
    [InlineData(true, "bob", "carol", true)]   // another contact's chat is open
    [InlineData(false, "bob", "bob", true)]    // chat open, but the window isn't the active one
    [InlineData(false, null, "bob", true)]     // nothing selected, window in the background
    [InlineData(true, null, "bob", true)]      // nothing selected
    
    public void Only_a_message_you_are_looking_at_is_silent(bool windowIsActive, string? selected, string sender, bool expected)
    {
        Assert.Equal(expected, NotificationPolicy.ShouldNotify(windowIsActive, selected, sender));
    }

    [Fact]
    public void Ids_are_compared_ignoring_case()
    {
        Assert.False(NotificationPolicy.ShouldNotify(true, "ABC", "abc"));
    }

    [Fact]
    public void Short_text_is_unchanged_and_exactly_50_characters_is_not_cut()
    {
        Assert.Equal("hello", NotificationPreview.Of("hello"));
        Assert.Equal(new string('a', 50), NotificationPreview.Of(new string('a', 50)));
    }

    [Fact]
    public void Longer_text_is_cut_at_50_with_dots()
    {
        Assert.Equal(new string('a', 50) + "...", NotificationPreview.Of(new string('a', 51)));
    }

    [Fact]
    public void Whitespace_and_line_breaks_collapse_to_single_spaces()
    {
        Assert.Equal("hello world !", NotificationPreview.Of("  hello \n\n  world\t!  "));
    }

    [Fact]
    public void Control_and_direction_characters_are_removed()
    {
        Assert.Equal("abcd", NotificationPreview.Of("a\u202Eb\u0007c\u200Fd"));
    }

    [Fact]
    public void An_emoji_is_never_split_in_half()
    {
        var text = new string('a', 49) + "😀" + "tail";

        Assert.Equal(new string('a', 49) + "...", NotificationPreview.Of(text));
    }

    [Fact]
    public void A_huge_message_is_handled_quickly()
    {
        Assert.Equal(53, NotificationPreview.Of(new string('x', 1_000_000)).Length);
    }

    [Fact]
    public void Empty_or_blank_text_gives_an_empty_preview()
    {
        Assert.Equal("", NotificationPreview.Of("   \n "));
    }
    
    [Fact]
    public void Around_centers_snippet_around_matching_term()
    {
        var text = new string('a', 120) + " treasure " + new string('b', 120);

        var snippet = NotificationPreview.Around(text, "treasure", maxLength: 40);

        Assert.Contains("treasure", snippet);
        Assert.StartsWith("...", snippet);
        Assert.EndsWith("...", snippet);
    }

    [Fact]
    public void Around_hides_spoilers_and_strips_direction_controls()
    {
        var snippet = NotificationPreview.Around("before ||secret\u202Eword|| after", "secret", maxLength: 80);

        Assert.Equal("before [spoiler] after", snippet);
    }

    [Fact]
    public void Around_falls_back_to_start_when_term_differs_by_diacritics_and_keeps_emoji_intact()
    {
        var text = new string('x', 39) + "😀" + " Café tail " + new string('y', 80);

        var snippet = NotificationPreview.Around(text, "cafe", maxLength: 40);

        Assert.StartsWith(new string('x', 39), snippet);
        Assert.EndsWith("...", snippet);
        Assert.DoesNotContain("\uFFFD", snippet);
    }
}