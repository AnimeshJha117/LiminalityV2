using LiminalityV2.Crypto;
using System.Security.Cryptography;
using System.Text;

namespace LiminalityV2.Crypto.Tests;

public class PassphraseTests
{
    private static readonly byte[] Sample = Convert.FromHexString("00010203040506070809");
    private const string SampleWords = "abeyant amplitude linda amplitude gatling ahegao cadmus cerberus";

    [Fact]
    public void Word_list_has_2048_distinct_words()
    {
        Assert.Equal(2048, WordList.Words.Count);
        Assert.Equal(2048, WordList.Words.Distinct().Count());
    }
    
    [Fact]
    public void Word_list_is_frozen_and_lowercase_ascii_only()
    {
        Assert.All(WordList.Words, word => Assert.True(word.Length > 0 && word.All(c => c is >= 'a' and <= 'z')));

        var joined = string.Join('\n', WordList.Words);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(joined))).ToLowerInvariant();
        Assert.Equal("571c813f15d566129f6f0c84c95eef88cfe849ccabd0056c7cffedf0459c46d1", hash);
    }

    [Fact]
    public void Known_entropy_gives_the_expected_words()
    {
        Assert.Equal(SampleWords, string.Join(' ', Passphrase.Encode(Sample)));

        var allOnes = Convert.FromHexString("ffffffffffffffffffff");
        Assert.Equal("zurich zurich zurich zurich zurich zurich zurich top", string.Join(' ', Passphrase.Encode(allOnes)));
    }

    [Fact]
    public void Words_decode_back_to_the_same_entropy()
    {
        Assert.True(Passphrase.TryParse(SampleWords, out var entropy));
        Assert.Equal(Sample, entropy);
    }

    [Fact]
    public void Spacing_commas_and_capitals_do_not_matter()
    {
        Assert.True(Passphrase.TryParse("  Abeyant, AMPLITUDE linda\n amplitude-gatling   ahegao cadmus cerberus ", out var entropy));
        Assert.Equal(Sample, entropy);
    }

    [Fact]
    public void Generated_passphrases_round_trip_and_are_different_each_time()
    {
        var seen = new HashSet<string>();
        for (var i = 0; i < 25; i++)
        {
            var entropy = Passphrase.NewEntropy();
            var words = Passphrase.Encode(entropy);

            Assert.True(Passphrase.TryDecode(words, out var decoded));
            Assert.Equal(entropy, decoded);
            seen.Add(string.Join(' ', words));
        }
        Assert.Equal(25, seen.Count);
    }

    [Theory]
    [InlineData("abeyant amplitude zurich amplitude gatling ahegao cadmus cerberus")]   // one word changed
    [InlineData("amplitude abeyant linda amplitude gatling ahegao cadmus cerberus")]   // two words swapped
    [InlineData("abeyant amplitude linda amplitude gatling ahegao cadmus zurich")]     // last word changed
    [InlineData("abeyant amplitude linda amplitude gatling ahegao cadmus notaword")]   // not in the list
    [InlineData("abeyant amplitude linda amplitude gatling ahegao cadmus")]            // too few words
    [InlineData("")]
    
    public void Mistyped_passphrases_are_rejected(string text)
    {
        Assert.False(Passphrase.TryParse(text, out _));
    }

    [Fact]
    public void Seed_and_id_match_independently_computed_values()
    {
        Assert.Equal("a61fb65abebbbe00b25ae3b34d2e3982c9b7796e7ff13e618fc922cf8b24002a", Convert.ToHexString(IdentityDerivation.DeriveSeed(Sample)).ToLowerInvariant());
        Assert.Equal("d461977dfc00aadf479a7171ba966a955357f7823fd0edc5026d800c755bb59e", IdentityDerivation.CreateIdentity(Sample).UserId);
    }

    [Fact]
    public void Same_words_always_give_the_same_identity_and_different_words_do_not()
    {
        Assert.True(Passphrase.TryParse(SampleWords, out var entropy));

        var first = IdentityDerivation.CreateIdentity(entropy);
        var second = IdentityDerivation.CreateIdentity(entropy);
        var other = IdentityDerivation.CreateIdentity(Passphrase.NewEntropy());

        Assert.Equal(first.UserId, second.UserId);
        Assert.NotEqual(first.UserId, other.UserId);

        // And the identity can actually sign and verify.
        var signature = first.Sign(new byte[] { 1, 2, 3 });
        Assert.True(Identity.Verify(first.PublicKey, new byte[] { 1, 2, 3 }, signature));
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(6)]
    public void Rerolling_a_word_only_touches_that_words_bits(int wordIndex)
    {
        var rerolled = Passphrase.RerollWord(Sample, wordIndex);

        static bool Bit(byte[] data, int position) => ((data[position / 8] >> (7 - position % 8)) & 1) == 1;
        var start = wordIndex * 11;
        for (var position = 0; position < 80; position++)
            if (position < start || position >= start + 11)
                Assert.Equal(Bit(Sample, position), Bit(rerolled, position));

        Assert.True(Passphrase.TryDecode(Passphrase.Encode(rerolled), out _));
    }

    [Fact]
    public void The_last_word_cannot_be_rerolled_on_its_own()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Passphrase.RerollWord(Sample, 7));
    }
}