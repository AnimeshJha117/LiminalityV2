using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Storage.Tests;

public sealed class OutboxTests : IDisposable
{
    private sealed class FakeTransport : IMessageTransport
    {
        // 0 = peer offline. Raise it to let that many sends succeed.
        public int AllowedSends { get; set; }
        public List<Message> Received { get; } = new();

        public Task<SendResult> SendAsync(Message message, CancellationToken ct = default)
        {
            if (Received.Count >= AllowedSends)
                return Task.FromResult(SendResult.RetryLater);

            Received.Add(message);

            return Task.FromResult(SendResult.Delivered);
        }
    }

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    private readonly MessageStore _store;
    private readonly FakeTransport _transport = new();
    private readonly Outbox _outbox;
    private readonly Identity _alice = Identity.Create();
    private readonly Identity _bob = Identity.Create();

    public OutboxTests()
    {
        _store = new MessageStore(_dbPath);
        _store.Initialize();
        _outbox = new Outbox(_store, _transport);
    }

    private void Queue(int count)
    {
        for (var i = 1; i <= count; i++)
            _store.Add(MessageSigner.Create(_alice, _bob.UserId, i, $"msg {i}"),
                DeliveryStatus.Pending);
    }

    [Fact]
    public async Task Offline_peer_delivers_nothing_and_keeps_messages()
    {
        Queue(3);

        var delivered = await _outbox.FlushAsync(_alice.UserId, _bob.UserId);

        Assert.Equal(0, delivered);
        Assert.Equal(3, _store.GetUnacknowledged(_alice.UserId, _bob.UserId).Count);
    }

    [Fact]
    public async Task Peer_coming_online_receives_all_messages_in_order()
    {
        Queue(3);
        await _outbox.FlushAsync(_alice.UserId, _bob.UserId); // offline attempt
        _transport.AllowedSends = int.MaxValue;               // peer comes online

        var delivered = await _outbox.FlushAsync(_alice.UserId, _bob.UserId);

        Assert.Equal(3, delivered);
        Assert.Equal(new long[] { 1, 2, 3 }, _transport.Received.Select(m => m.Sequence));
        Assert.Empty(_store.GetUnacknowledged(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public async Task Flushing_again_does_not_resend_delivered_messages()
    {
        Queue(3);
        _transport.AllowedSends = int.MaxValue;

        await _outbox.FlushAsync(_alice.UserId, _bob.UserId);
        await _outbox.FlushAsync(_alice.UserId, _bob.UserId);

        Assert.Equal(3, _transport.Received.Count);
    }

    [Fact]
    public async Task Connection_dropping_midway_keeps_the_rest_in_order()
    {
        Queue(3);
        _transport.AllowedSends = 1;

        var delivered = await _outbox.FlushAsync(_alice.UserId, _bob.UserId);

        Assert.Equal(1, delivered);
        var remaining = _store.GetUnacknowledged(_alice.UserId, _bob.UserId);
        Assert.Equal(new long[] { 2, 3 }, remaining.Select(m => m.Sequence));
    }
    
    [Fact]
    public async Task Sequence_conflict_renumbers_resigns_and_delivers_all_pending_messages()
    {
        Queue(3); // seq 1, 2, 3
        _transport.AllowedSends = int.MaxValue;

        var conflictedOnce = false;
        var conflictTransport = new ConflictOnceTransport(msg =>
        {
            if (!conflictedOnce)
            {
                conflictedOnce = true;
                return SendResult.Conflict(5); // peer already has 1..5
            }
            return SendResult.Delivered;
        });

        var outbox = new Outbox(_store, conflictTransport, (sender, recipient, peerLast) =>
        {
            var pending = _store.GetUnacknowledged(sender, recipient);
            var next = Math.Max(_store.GetLastSequence(sender, recipient), peerLast) + 1;
            _store.ReplaceSequences(pending.Select(m => MessageSigner.Resign(_alice, m, next++)).ToList());
        });

        var delivered = await outbox.FlushAsync(_alice.UserId, _bob.UserId);

        Assert.Equal(3, delivered);
        Assert.Equal(new long[] { 6, 7, 8 }, conflictTransport.Delivered.Select(m => m.Sequence));
        Assert.All(conflictTransport.Delivered, m => Assert.True(MessageSigner.Verify(m)));
        Assert.Empty(_store.GetUnacknowledged(_alice.UserId, _bob.UserId));
    }

    private sealed class ConflictOnceTransport : IMessageTransport
    {
        private readonly Func<Message, SendResult> _handler;
        public List<Message> Delivered { get; } = new();
        public ConflictOnceTransport(Func<Message, SendResult> handler) => _handler = handler;

        public Task<SendResult> SendAsync(Message message, CancellationToken ct = default)
        {
            var result = _handler(message);
            if (result.Status == SendStatus.Delivered) Delivered.Add(message);
            return Task.FromResult(result);
        }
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