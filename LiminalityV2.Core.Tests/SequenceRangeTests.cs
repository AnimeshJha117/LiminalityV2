using LiminalityV2.Core;

namespace LiminalityV2.Core.Tests;

public class SequenceRangesTests
{
    private static SequenceRange R(long from, long to) => new(from, to);

    [Fact]
    public void Compress_merges_neighbours_and_keeps_gaps()
    {
        var result = SequenceRanges.Compress(new long[] { 4, 1, 2, 2, 7, 8, 9 });

        Assert.Equal(new[] { R(1, 2), R(4, 4), R(7, 9) }, result);
    }

    [Fact]
    public void Compress_of_nothing_is_empty()
    {
        Assert.Empty(SequenceRanges.Compress(Array.Empty<long>()));
    }

    [Fact]
    public void Subtract_returns_what_the_peer_has_and_I_lack()
    {
        var peerHas = new[] { R(1, 10) };
        var iHave = new[] { R(3, 4), R(7, 7) };

        var result = SequenceRanges.Subtract(peerHas, iHave);

        Assert.Equal(new[] { R(1, 2), R(5, 6), R(8, 10) }, result);
    }

    [Fact]
    public void Subtract_of_identical_sets_is_empty()
    {
        var same = new[] { R(1, 5), R(8, 9) };

        Assert.Empty(SequenceRanges.Subtract(same, same));
    }

    [Fact]
    public void Subtract_when_I_have_nothing_returns_everything()
    {
        var peerHas = new[] { R(1, 3), R(6, 6) };

        Assert.Equal(peerHas, SequenceRanges.Subtract(peerHas, Array.Empty<SequenceRange>()));
    }

    [Fact]
    public void Subtract_ignores_extra_messages_that_only_I_have()
    {
        Assert.Empty(SequenceRanges.Subtract(new[] { R(1, 3) }, new[] { R(1, 9) }));
    }

    [Fact]
    public void Lost_messages_are_found_by_comparing_two_copies()
    {
        // Alice sent 1..5. Bob only holds 1, 2 and 4.
        var alice = SequenceRanges.Compress(new long[] { 1, 2, 3, 4, 5 });
        var bob = SequenceRanges.Compress(new long[] { 1, 2, 4 });

        Assert.Equal(new[] { R(3, 3), R(5, 5) }, SequenceRanges.Subtract(alice, bob));
    }

    [Fact]
    public void Valid_ranges_are_accepted()
    {
        Assert.True(SequenceRanges.IsValid(new[] { R(1, 2), R(4, 4), R(10, 20) }));
        Assert.True(SequenceRanges.IsValid(Array.Empty<SequenceRange>()));
    }

    [Theory]
    [InlineData(0, 3)]   // sequence numbers start at 1
    [InlineData(-5, 2)]
    [InlineData(5, 4)]   // reversed
    public void Bad_single_ranges_are_rejected(long from, long to)
    {
        Assert.False(SequenceRanges.IsValid(new[] { R(from, to) }));
    }

    [Fact]
    public void Overlapping_unsorted_or_excessive_lists_are_rejected()
    {
        Assert.False(SequenceRanges.IsValid(new[] { R(1, 5), R(5, 8) }));  // overlap
        Assert.False(SequenceRanges.IsValid(new[] { R(6, 8), R(1, 2) }));  // out of order
        Assert.False(SequenceRanges.IsValid(new[] { R(1, 1), R(3, 3) }, maxRanges: 1));
    }
}