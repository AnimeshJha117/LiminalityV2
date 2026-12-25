using System.Runtime.Versioning;
using System.Security.Cryptography;
using LiminalityV2.Crypto;

namespace LiminalityV2.Crypto.Tests;

public sealed class IdentityStoreTests : IDisposable
{
    private sealed class XorProtector : IKeyProtector
    {
        public byte[] Protect(byte[] data) => data.Select(b => (byte)(b ^ 0x5A)).ToArray();
        public byte[] Unprotect(byte[] data) => Protect(data);
    }

    private sealed class BrokenProtector : IKeyProtector
    {
        public byte[] Protect(byte[] data) => data;
        public byte[] Unprotect(byte[] data) => throw new CryptographicException("cannot decrypt");
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

    [Fact]
    public void Second_launch_loads_the_same_identity()
    {
        var path = Path.Combine(_dir, "identity.key");
        var first = new IdentityStore(path, new XorProtector()).LoadOrCreate();
        var second = new IdentityStore(path, new XorProtector()).LoadOrCreate();

        Assert.Equal(first.UserId, second.UserId);
    }

    [Fact]
    public void Missing_folders_are_created()
    {
        var path = Path.Combine(_dir, "a", "b", "identity.key");
        new IdentityStore(path, new XorProtector()).LoadOrCreate();

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Unreadable_key_file_throws_and_is_never_overwritten()
    {
        var path = Path.Combine(_dir, "identity.key");
        new IdentityStore(path, new XorProtector()).LoadOrCreate();
        var before = File.ReadAllBytes(path);

        Assert.Throws<CryptographicException>(() => new IdentityStore(path, new BrokenProtector()).LoadOrCreate());
        Assert.Equal(before, File.ReadAllBytes(path));
    }

        [Fact]
    public void Nothing_is_created_when_loading_without_an_identity()
    {
        var path = Path.Combine(_dir, "identity.key");

        Assert.Null(new IdentityStore(path, new XorProtector()).Load());
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Saving_creates_a_read_only_main_file_and_a_second_copy()
    {
        var path = Path.Combine(_dir, "identity.key");

        new IdentityStore(path, new XorProtector()).LoadOrCreate();

        Assert.True(File.Exists(path + ".bak"));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
        Assert.True(File.GetAttributes(path + ".bak").HasFlag(FileAttributes.ReadOnly));
        Assert.Throws<UnauthorizedAccessException>(() => File.Delete(path)); // Windows behaviour
    }

    [Fact]
    public void Saving_refuses_to_overwrite_an_existing_identity()
    {
        var path = Path.Combine(_dir, "identity.key");
        var store = new IdentityStore(path, new XorProtector());
        var original = store.LoadOrCreate();

        Assert.Throws<InvalidOperationException>(() => store.Save(Identity.Create()));
        Assert.Equal(original.UserId, store.Load()!.UserId);
    }

    [Fact]
    public void Deleted_main_file_is_restored_from_the_second_copy()
    {
        var path = Path.Combine(_dir, "identity.key");
        var store = new IdentityStore(path, new XorProtector());
        var original = store.LoadOrCreate();

        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path); // the accident

        Assert.Equal(original.UserId, store.Load()!.UserId);
        Assert.True(File.Exists(path)); // and the main file is back
    }

    [Fact]
    public void Archiving_keeps_the_old_identity_and_allows_a_new_one()
    {
        var path = Path.Combine(_dir, "identity.key");
        var store = new IdentityStore(path, new XorProtector());
        var old = store.LoadOrCreate();

        var archived = store.ArchiveCurrent();

        Assert.NotNull(archived);
        Assert.False(store.Exists);

        var replacement = Identity.Create();
        store.Save(replacement);

        Assert.Equal(replacement.UserId, store.Load()!.UserId);
        // The old identity is still there, readable from its new location.
        Assert.Equal(old.UserId, new IdentityStore(archived!, new XorProtector()).Load()!.UserId);
    }

    [Fact]
    public void Archiving_with_nothing_to_archive_does_nothing()
    {
        var path = Path.Combine(_dir, "identity.key");

        Assert.Null(new IdentityStore(path, new XorProtector()).ArchiveCurrent());
    }
    
    [Fact]
    public void An_identity_saved_by_an_older_version_is_upgraded_on_load()
    {
        var path = Path.Combine(_dir, "identity.key");
        var store = new IdentityStore(path, new XorProtector());
        var original = store.LoadOrCreate();

        // Make it look like the old version saved it: no second copy, not read-only.
        File.SetAttributes(path, FileAttributes.Normal);
        File.SetAttributes(path + ".bak", FileAttributes.Normal);
        File.Delete(path + ".bak");

        Assert.Equal(original.UserId, store.Load()!.UserId);

        Assert.True(File.Exists(path + ".bak"));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
        Assert.True(File.GetAttributes(path + ".bak").HasFlag(FileAttributes.ReadOnly));
    }
    
    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }
}

[SupportedOSPlatform("windows")]
public sealed class DpapiKeyProtectorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

    [Fact]
    public void Protected_data_round_trips()
    {
        var protector = new DpapiKeyProtector();
        var secret = new byte[] { 1, 2, 3, 4, 5 };

        Assert.Equal(secret, protector.Unprotect(protector.Protect(secret)));
    }

    [Fact]
    public void Tampered_data_is_refused()
    {
        var protector = new DpapiKeyProtector();
        var blob = protector.Protect(new byte[] { 1, 2, 3, 4, 5 });
        blob[^1] ^= 1;

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(blob));
    }

    [Fact]
    public void Identity_file_does_not_contain_the_private_key_and_reloads()
    {
        var path = Path.Combine(_dir, "identity.key");
        var store = new IdentityStore(path, new DpapiKeyProtector());
        var identity = store.LoadOrCreate();
        var onDisk = File.ReadAllBytes(path);

        Assert.True(onDisk.AsSpan().IndexOf(identity.ExportPrivateKey().AsSpan()) < 0);
        Assert.Equal(identity.UserId, store.LoadOrCreate().UserId);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }
}

internal static class TestFiles
{
    public static void DeleteDirectory(string directory)
    {
        if (!Directory.Exists(directory)) return;

        foreach (var file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        
        Directory.Delete(directory, recursive: true);
    }
}