using LiminalityV2.Core;

namespace LiminalityV2.Core.Tests;

public sealed class SearchTextTests
{
    [Fact]
    public void Lowercases_and_removes_diacritics()
    {
        Assert.Equal("cafe naive resume", SearchText.Normalize("Café naïve RÉSUMÉ"));
    }

    [Fact]
    public void Collapses_newlines_tabs_and_extra_spaces()
    {
        Assert.Equal("hello world", SearchText.Normalize("  hello\t\r\n   world  "));
    }

    [Fact]
    public void Strips_control_and_direction_characters_without_double_spaces()
    {
        Assert.Equal("a bc", SearchText.Normalize("a \u200E\u202E b\u0007c"));
    }

    [Fact]
    public void Preserves_non_latin_text_and_wildcard_characters()
    {
        Assert.Equal("こんにちは 世界", SearchText.Normalize("こんにちは  世界"));
        Assert.Equal("привет мир", SearchText.Normalize("Привет Мир"));
        Assert.Equal(@"100% a_b c\d", SearchText.Normalize(@"100% a_b c\d"));
    }

    [Fact]
    public void Keeps_spoiler_text_searchable()
    {
        Assert.Equal("hi ||secret||", SearchText.Normalize("hi ||SECRET||"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t\n  ")]
    [InlineData("\u200E\u202E\u0007")]
    public void Returns_empty_for_blank_or_control_only_input(string? input)
    {
        Assert.Equal("", SearchText.Normalize(input));
    }
    
    [Fact]
    public void SplitTerms_validates_normalized_length_deduplicates_and_caps_count()
    {
        Assert.Empty(SearchText.SplitTerms("a"));
        Assert.Empty(SearchText.SplitTerms("   a   "));
        Assert.Empty(SearchText.SplitTerms(new string('x', 101)));

        Assert.Equal(new[] { "hello", "world" }, SearchText.SplitTerms("  HELLO  hello  World "));
        Assert.Equal(SearchText.MaxTerms, SearchText.SplitTerms("t1 t2 t3 t4 t5 t6 t7 t8 t9 t10 t11 t12").Length);
    }

    [Fact]
    public void EscapeLike_escapes_backslash_percent_and_underscore()
    {
        Assert.Equal(@"100\% a\_b c\\d", SearchText.EscapeLike(@"100% a_b c\d"));
    }
}