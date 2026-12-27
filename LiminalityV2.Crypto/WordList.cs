namespace LiminalityV2.Crypto;

public static class WordList
{
    private static readonly Lazy<string[]> Loaded = new(Load);
    private static readonly Lazy<Dictionary<string, int>> Lookup = new(() => Loaded.Value.Select((word, index) => (word, index)).ToDictionary(x => x.word, x => x.index));
    public static IReadOnlyList<string> Words => Loaded.Value;

    // -1 when the word isn't in the list.
    public static int IndexOf(string word) => Lookup.Value.TryGetValue(word, out var i) ? i : -1;

    private static string[] Load()
    {
        var assembly = typeof(WordList).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith("english.txt"));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);

        var words = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length != 2048 || words.Distinct().Count() != 2048)
            throw new InvalidDataException("The word list must contain 2048 distinct words.");
        
        if (!words.All(w => w.Length > 0 && w.All(c => c is >= 'a' and <= 'z')))
            throw new InvalidDataException("Every word in the word list must contain only lowercase a-z letters.");
        
        return words;
    }
}