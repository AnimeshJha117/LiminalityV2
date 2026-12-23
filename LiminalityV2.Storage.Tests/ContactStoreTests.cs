using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Storage.Tests;

public sealed class ContactStoreTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    private readonly ContactStore _store;
    private readonly string _bobId = Identity.Create().UserId;

    public ContactStoreTests()
    {
        _store = new ContactStore(_dbPath);
        _store.Initialize();
    }

    private static Contact NewContact(string id, string name = "Bob") =>
        new(id, name, null, null, DateTimeOffset.UtcNow);

    [Fact]
    public void Added_contact_is_known_and_can_be_read_back()
    {
        Assert.True(_store.Add(NewContact(_bobId)));

        Assert.True(_store.IsKnown(_bobId));
        Assert.Equal("Bob", _store.Get(_bobId)!.DisplayName);
    }

    [Fact]
    public void Uppercase_id_is_stored_in_lowercase()
    {
        _store.Add(NewContact(_bobId.ToUpperInvariant()));

        Assert.True(_store.IsKnown(_bobId));
        Assert.Equal(_bobId, Assert.Single(_store.GetAll()).UserId);
    }

    [Fact]
    public void Invalid_ids_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => _store.Add(NewContact("not-hex")));
        Assert.Throws<ArgumentException>(() => _store.Add(NewContact("abcd")));
        Assert.Empty(_store.GetAll());
    }

    [Fact]
    public void Adding_the_same_person_again_keeps_the_original()
    {
        Assert.True(_store.Add(NewContact(_bobId, "Bob")));
        Assert.False(_store.Add(NewContact(_bobId, "Imposter")));

        Assert.Equal("Bob", _store.Get(_bobId)!.DisplayName);
    }

    [Fact]
    public void Strangers_and_garbage_are_not_known()
    {
        Assert.False(_store.IsKnown(Identity.Create().UserId));
        Assert.False(_store.IsKnown("garbage"));
    }

    [Fact]
    public void Address_can_be_updated()
    {
        _store.Add(NewContact(_bobId));

        Assert.True(_store.UpdateAddress(_bobId, "192.168.1.5", 5000));

        var loaded = _store.Get(_bobId)!;
        Assert.Equal("192.168.1.5", loaded.Host);
        Assert.Equal(5000, loaded.Port);
        Assert.False(_store.UpdateAddress(Identity.Create().UserId, "10.0.0.1", 1));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var file = _dbPath + suffix;
            if (File.Exists(file)) File.Delete(file);
        }
    }
}