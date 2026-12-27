using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Storage.Tests;

public sealed class ReceiverTests : IDisposable
{
    private sealed class LoopbackTransport : IMessageTransport
    {
        private readonly MessageReceiver _receiver;
        public LoopbackTransport(MessageReceiver receiver) => _receiver = receiver;

        public Task<SendResult> SendAsync(Message message, CancellationToken ct = default) => Task.FromResult(_receiver.Receive(message) switch
            {
                ReceiveResult.SequenceConflict => SendResult.Conflict(_receiver.GetLastSequence(message.SenderId)),
                ReceiveResult.Rejected => SendResult.RetryLater,
                _ => SendResult.Delivered
            });
    }

    private readonly string _aliceDb = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    private readonly string _bobDb = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    private readonly MessageStore _aliceStore;
    private readonly MessageStore _bobStore;
    private readonly MessageReceiver _bobReceiver;
    private readonly Identity _alice = Identity.Create();
    private readonly Identity _bob = Identity.Create();

    public ReceiverTests()
    {
        _aliceStore = new MessageStore(_aliceDb);
        _aliceStore.Initialize();
        _bobStore = new MessageStore(_bobDb);
        _bobStore.Initialize();
        _bobReceiver = new MessageReceiver(_bob.UserId, new MessageSignatureVerifier(), _bobStore);
    }

    [Fact]
    public void Valid_message_is_accepted_and_stored()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hi");

        Assert.Equal(ReceiveResult.Accepted, _bobReceiver.Receive(message));
        Assert.Single(_bobStore.GetConversation(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public void Retried_message_is_acknowledged_but_stored_once()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hi");

        Assert.Equal(ReceiveResult.Accepted, _bobReceiver.Receive(message));
        Assert.Equal(ReceiveResult.Duplicate, _bobReceiver.Receive(message));
        Assert.Single(_bobStore.GetConversation(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public void Tampered_message_is_rejected_and_not_stored()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hi");

        Assert.Equal(ReceiveResult.Rejected, _bobReceiver.Receive(message with { Text = "hacked" }));
        Assert.Empty(_bobStore.GetConversation(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public void Message_for_someone_else_is_rejected()
    {
        var carol = Identity.Create();
        var message = MessageSigner.Create(_alice, carol.UserId, 1, "hi carol");

        Assert.Equal(ReceiveResult.Rejected, _bobReceiver.Receive(message));
    }

    [Fact]
    public void Different_message_with_used_sequence_is_rejected()
    {
        var first = MessageSigner.Create(_alice, _bob.UserId, 1, "first");
        var clash = MessageSigner.Create(_alice, _bob.UserId, 1, "clash");

        _bobReceiver.Receive(first);

        Assert.Equal(ReceiveResult.SequenceConflict, _bobReceiver.Receive(clash));
        Assert.Equal("first", _bobStore.GetConversation(_alice.UserId, _bob.UserId).Single().Text);
    }

    [Fact]
    public async Task Alice_to_Bob_end_to_end_through_outbox()
    {
        for (var i = 1; i <= 3; i++)
        {
            _aliceStore.Add(MessageSigner.Create(_alice, _bob.UserId, i, $"msg {i}"), DeliveryStatus.Pending);
        }

        var outbox = new Outbox(_aliceStore, new LoopbackTransport(_bobReceiver));

        var delivered = await outbox.FlushAsync(_alice.UserId, _bob.UserId);

        Assert.Equal(3, delivered);
        Assert.Empty(_aliceStore.GetUnacknowledged(_alice.UserId, _bob.UserId));
        var received = _bobStore.GetConversation(_alice.UserId, _bob.UserId);
        Assert.Equal(new long[] { 1, 2, 3 }, received.Select(m => m.Sequence));
        Assert.All(received, m => Assert.True(MessageSigner.Verify(m)));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _aliceDb, _bobDb })
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var file = path + suffix;
                if (File.Exists(file)) File.Delete(file);
            }
    }
}