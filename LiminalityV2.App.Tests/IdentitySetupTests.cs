using LiminalityV2.App;
using LiminalityV2.Crypto;

namespace LiminalityV2.App.Tests;

public sealed class IdentitySetupTests : IDisposable
{
    private sealed class XorProtector : IKeyProtector
    {
        public byte[] Protect(byte[] data) => data.Select(b => (byte)(b ^ 0x5A)).ToArray();
        public byte[] Unprotect(byte[] data) => Protect(data);
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

    private IdentityStore NewStore() => new(Path.Combine(_dir, "identity.key"), new XorProtector());

    [Fact]
    public void Rerolling_one_word_keeps_the_others_and_stays_valid()
    {
        var setup = new IdentitySetup(NewStore());
        var before = setup.Words.ToArray();

        setup.RerollWord(2);
        var after = setup.Words.ToArray();

        for (var i = 0; i < 7; i++)
            if (i != 2) Assert.Equal(before[i], after[i]);
        
        Assert.True(Passphrase.TryDecode(after, out _));
    }

    [Fact]
    public void The_last_word_cannot_be_rerolled()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new IdentitySetup(NewStore()).RerollWord(7));
    }

    [Fact]
    public void Confirmation_needs_the_right_words_in_the_asked_positions()
    {
        var setup = new IdentitySetup(NewStore());
        var words = setup.Words;

        Assert.Equal(3, setup.ConfirmPositions.Distinct().Count());
        var right = string.Join(' ', setup.ConfirmPositions.Select(p => words[p]));

        Assert.True(setup.ConfirmationMatches("  " + right.ToUpperInvariant() + " "));
        Assert.False(setup.ConfirmationMatches("zoo zoo zoo"));
        Assert.False(setup.ConfirmationMatches(string.Join(' ', right.Split(' ').Take(2))));
        Assert.False(setup.ConfirmationMatches(""));
    }

    [Fact]
    public async Task The_identity_comes_from_the_words_on_screen()
    {
        var setup = new IdentitySetup(NewStore());
        var words = string.Join(' ', setup.Words);

        var created = await setup.CreateAsync();
        var restored = await IdentitySetup.RestoreAsync(words);

        Assert.Equal(created.UserId, restored!.UserId);
    }

    [Fact]
    public async Task Creating_a_new_identity_retires_the_old_one_without_deleting_it()
    {
        var store = NewStore();
        var old = store.LoadOrCreate(); // stands in for your current, random identity

        var created = await new IdentitySetup(store).CreateAsync();

        Assert.NotEqual(old.UserId, created.UserId);
        Assert.Equal(created.UserId, store.Load()!.UserId);

        var archived = Directory.GetFiles(_dir, "identity.legacy-*.key").Single();
        Assert.Equal(old.UserId, new IdentityStore(archived, new XorProtector()).Load()!.UserId);
    }

    [Fact]
    public async Task Invalid_words_do_not_restore_anything()
    {
        Assert.Null(await IdentitySetup.RestoreAsync("abeyant amplitude linda amplitude gatling ahegao cadmus zurich"));
        Assert.Null(await IdentitySetup.RestoreAsync("hello world"));
    }

    [Fact]
    public void Fingerprint_is_the_start_of_the_id_in_groups_of_four()
    {
        Assert.Equal("d461 977d fc00 aadf", IdentityFingerprint.Of("d461977dfc00aadf479a7171ba966a955357f7823fd0edc5026d800c755bb59e"));
    }

    public void Dispose()
    {
        if (!Directory.Exists(_dir)) return;
        foreach (var file in Directory.GetFiles(_dir, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        
        Directory.Delete(_dir, recursive: true);
    }
}