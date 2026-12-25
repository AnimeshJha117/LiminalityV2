using System.Security.Cryptography;

namespace LiminalityV2.Crypto;

// 8 words = 88 bits = 80 bits of randomness + an 8-bit checksum.
// The checksum catches typos and swapped words when someone restores from the words.
public static class Passphrase
{
    public const int WordCount = 8;
    public const int EntropyBytes = 10;
    private const int BitsPerWord = 11;

    public static byte[] NewEntropy() => RandomNumberGenerator.GetBytes(EntropyBytes);

    public static string[] Encode(byte[] entropy)
    {
        if (entropy.Length != EntropyBytes)
            throw new ArgumentException($"Entropy must be {EntropyBytes} bytes.", nameof(entropy));

        var data = new byte[EntropyBytes + 1];
        entropy.CopyTo(data, 0);
        data[EntropyBytes] = SHA256.HashData(entropy)[0];

        var words = new string[WordCount];
        for (var i = 0; i < WordCount; i++)
        {
            var index = 0;
            for (var bit = 0; bit < BitsPerWord; bit++)
            {
                var position = i * BitsPerWord + bit;
                index = (index << 1) | ((data[position / 8] >> (7 - position % 8)) & 1);
            }
            words[i] = WordList.Words[index];
        }
        return words;
    }
    
    // Replaces one word with a fresh random one. The last word can't be re-rolled on its own, because it carries the checksum, so it updates itself when any other word changes.
    public static byte[] RerollWord(byte[] entropy, int wordIndex)
    {
        if (wordIndex < 0 || wordIndex >= WordCount - 1)
            throw new ArgumentOutOfRangeException(nameof(wordIndex), "Only words 1-7 can be re-rolled.");

        var result = (byte[])entropy.Clone();
        var random = RandomNumberGenerator.GetBytes(2);

        for (var bit = 0; bit < BitsPerWord; bit++)
        {
            var position = wordIndex * BitsPerWord + bit;
            var mask = (byte)(1 << (7 - position % 8));
            if (((random[bit / 8] >> (bit % 8)) & 1) == 1) result[position / 8] |= mask;
            else result[position / 8] &= (byte)~mask;
        }
        return result;
    }

    // Accepts passphrase, with any mix of spaces, commas, dashes, new lines and capitals.
    public static bool TryParse(string text, out byte[] entropy) => TryDecode(text.Split(new[] { ' ', ',', '-', '\n', '\r', '\t' },
            StringSplitOptions.RemoveEmptyEntries), out entropy);

    public static bool TryDecode(IEnumerable<string> input, out byte[] entropy)
    {
        entropy = Array.Empty<byte>();

        var words = input.Select(w => w.Trim().ToLowerInvariant()).ToArray();
        if (words.Length != WordCount) return false;

        var data = new byte[EntropyBytes + 1];
        for (var i = 0; i < WordCount; i++)
        {
            var index = WordList.IndexOf(words[i]);
            if (index < 0) return false;

            for (var bit = 0; bit < BitsPerWord; bit++)
            {
                var position = i * BitsPerWord + bit;
                if (((index >> (BitsPerWord - 1 - bit)) & 1) == 1)
                    data[position / 8] |= (byte)(1 << (7 - position % 8));
            }
        }

        var candidate = data[..EntropyBytes];
        if (data[EntropyBytes] != SHA256.HashData(candidate)[0]) return false;

        entropy = candidate;
        return true;
    }
}