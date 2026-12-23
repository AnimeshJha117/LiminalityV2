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

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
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
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }
}