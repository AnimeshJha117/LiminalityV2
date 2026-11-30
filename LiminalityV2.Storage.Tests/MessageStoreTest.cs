using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Storage.Tests;

public sealed class MessageStoreTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    private readonly MessageStore _store;
    private readonly Identity _alice = Identity.Create();
    private readonly Identity _bob = Identity.Create();

    public MessageStoreTests()
    {
        _store = new MessageStore(_dbPath);
        _store.Initialize();
    }

    [Fact]
    public void Saved_message_is_read_back_unchanged()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");

        _store.Add(message, DeliveryStatus.Pending);
        var loaded = _store.GetConversation(_alice.UserId, _bob.UserId);

        var single = Assert.Single(loaded);
        Assert.Equal(message.Id, single.Id);
        Assert.Equal(message.Text, single.Text);
        Assert.Equal(message.Sequence, single.Sequence);
        Assert.Equal(message.SentAt, single.SentAt);
    }

    [Fact]
    public void Loaded_message_still_has_a_valid_signature()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");

        _store.Add(message, DeliveryStatus.Sent);
        var loaded = _store.GetConversation(_alice.UserId, _bob.UserId).Single();

        Assert.True(MessageSigner.Verify(loaded));
    }

    [Fact]
    public void Same_message_added_twice_is_stored_once()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");

        Assert.True(_store.Add(message, DeliveryStatus.Pending));
        Assert.False(_store.Add(message, DeliveryStatus.Pending));
        Assert.Single(_store.GetConversation(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public void Second_message_with_same_sequence_is_rejected()
    {
        var first = MessageSigner.Create(_alice, _bob.UserId, 1, "first");
        var clash = MessageSigner.Create(_alice, _bob.UserId, 1, "clash");

        Assert.True(_store.Add(first, DeliveryStatus.Pending));
        Assert.False(_store.Add(clash, DeliveryStatus.Pending));
    }

    [Fact]
    public void Sql_injection_text_is_stored_as_plain_text()
    {
        const string attack = "'); DROP TABLE Messages;--";
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, attack);

        _store.Add(message, DeliveryStatus.Pending);
        var loaded = _store.GetConversation(_alice.UserId, _bob.UserId).Single();

        Assert.Equal(attack, loaded.Text);
        Assert.True(MessageSigner.Verify(loaded));
    }
    
    [Fact]
    public void Unacknowledged_returns_pending_and_sent_but_not_delivered()
    {
        var delivered = MessageSigner.Create(_alice, _bob.UserId, 1, "one");
        var sent = MessageSigner.Create(_alice, _bob.UserId, 2, "two");
        var pending = MessageSigner.Create(_alice, _bob.UserId, 3, "three");
        var fromBob = MessageSigner.Create(_bob, _alice.UserId, 1, "reply");

        _store.Add(delivered, DeliveryStatus.Delivered);
        _store.Add(sent, DeliveryStatus.Sent);
        _store.Add(pending, DeliveryStatus.Pending);
        _store.Add(fromBob, DeliveryStatus.Pending);

        var result = _store.GetUnacknowledged(_alice.UserId, _bob.UserId);

        Assert.Equal(new[] { sent.Id, pending.Id }, result.Select(m => m.Id));
    }

    [Fact]
    public void Status_moves_forward()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");
        _store.Add(message, DeliveryStatus.Pending);

        Assert.True(_store.SetStatus(message.Id, DeliveryStatus.Delivered));
        Assert.Empty(_store.GetUnacknowledged(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public void Status_never_moves_backward()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");
        _store.Add(message, DeliveryStatus.Delivered);

        Assert.False(_store.SetStatus(message.Id, DeliveryStatus.Sent));
        Assert.Empty(_store.GetUnacknowledged(_alice.UserId, _bob.UserId));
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