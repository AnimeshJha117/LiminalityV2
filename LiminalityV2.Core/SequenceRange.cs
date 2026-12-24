namespace LiminalityV2.Core;

// An inclusive run of sequence numbers
public readonly record struct SequenceRange(long From, long To);

public static class SequenceRanges
{
    // [1, 2, 4, 7, 8] -> [1-2], [4-4], [7-8]
    public static List<SequenceRange> Compress(IEnumerable<long> sequences)
    {
        var result = new List<SequenceRange>();
        foreach (var sequence in sequences.Distinct().OrderBy(s => s))
        {
            if (result.Count > 0 && result[^1].To == sequence - 1)
                result[^1] = result[^1] with { To = sequence };
            else
                result.Add(new SequenceRange(sequence, sequence));
        }
        return result;
    }
    
    // Required = A - B
    public static List<SequenceRange> Subtract(IReadOnlyList<SequenceRange> from, IReadOnlyList<SequenceRange> remove)
    {
        var result = new List<SequenceRange>();
        foreach (var range in from)
        {
            var start = range.From;
            foreach (var cut in remove)
            {
                if (cut.To < start) continue;
                if (cut.From > range.To) break;

                if (cut.From > start) result.Add(new SequenceRange(start, cut.From - 1));
                start = cut.To + 1;
                if (start > range.To) break;
            }
            if (start <= range.To) result.Add(new SequenceRange(start, range.To));
        }
        return result;
    }

    // Ranges are untrusted input.
    // This also guarantees the sorted, non-overlapping shape that Subtract relies on.
    public static bool IsValid(IReadOnlyList<SequenceRange> ranges, int maxRanges = 10_000)
    {
        if (ranges.Count > maxRanges) return false;

        long previousEnd = 0;
        foreach (var range in ranges)
        {
            if (range.From < 1 || range.To < range.From) return false;
            if (range.From <= previousEnd) return false; // overlapping or out of order
            previousEnd = range.To;
        }
        return true;
    }
}