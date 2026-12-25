using System.Security.Cryptography;
using LiminalityV2.Crypto;

namespace LiminalityV2.App;

public sealed class IdentitySetup
{
    private readonly IdentityStore _store;
    private byte[] _entropy = Passphrase.NewEntropy();

    public IdentitySetup(IdentityStore store)
    {
        _store = store;
        ConfirmPositions = PickPositions();
    }

    public IReadOnlyList<string> Words => Passphrase.Encode(_entropy);

    // words (0-based) the user must type back to show they wrote them down.
    public IReadOnlyList<int> ConfirmPositions { get; private set; }

    // The fingerprint of the identity that exists now, if any (shown as a warning).
    public string? ExistingFingerprint
    {
        get
        {
            try
            {
                var existing = _store.Load();
                return existing is null ? null : IdentityFingerprint.Of(existing.UserId);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    public void RollAll()
    {
        _entropy = Passphrase.NewEntropy();
        ConfirmPositions = PickPositions();
    }

    public void RerollWord(int index) => _entropy = Passphrase.RerollWord(_entropy, index);

    public bool ConfirmationMatches(string typed)
    {
        var typedWords = typed.Split(new[] { ' ', ',', '-', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.ToLowerInvariant())
            .ToArray();
        var words = Words;

        return typedWords.Length == ConfirmPositions.Count && ConfirmPositions.Select((position, i) => typedWords[i] == words[position]).All(ok => ok);
    }

    // Derives the identity from the words on screen (about a second) and saves it.
    public async Task<Identity> CreateAsync()
    {
        var entropy = _entropy;
        var identity = await Task.Run(() => IdentityDerivation.CreateIdentity(entropy));
        Commit(identity);
        return identity;
    }

    // Null when the words aren't valid.
    public static Task<Identity?> RestoreAsync(string words) => Task.Run<Identity?>(() => Passphrase.TryParse(words, out var entropy) ? IdentityDerivation.CreateIdentity(entropy) : null);

    // Saves the identity. Any existing one is moved aside first, never deleted.
    public void Commit(Identity identity)
    {
        _store.ArchiveCurrent();
        _store.Save(identity);
    }

    private static int[] PickPositions() => Enumerable.Range(0, Passphrase.WordCount).OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue))
            .Take(3)
            .OrderBy(position => position)
            .ToArray();
}