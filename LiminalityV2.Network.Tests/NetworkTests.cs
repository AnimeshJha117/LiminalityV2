using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Network;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Network.Tests;

public sealed class NetworkTests : IDisposable
{
    private readonly List<string> _paths = new();
    private readonly Identity _alice = Identity.Create();
    private readonly Identity _bob = Identity.Create();

    private MessageStore NewStore()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
        _paths.Add(path);
        var store = new MessageStore(path);
        store.Initialize();
        return store;
    }

    private TcpMessageListener StartBob(MessageStore bobStore)
    {
        var receiver = new MessageReceiver(_bob.UserId, new MessageSignatureVerifier(), bobStore);
        var listener = new TcpMessageListener(receiver, 0);
        listener.Start();
        return listener;
    }

    [Fact]
    public void Message_survives_encoding_and_still_verifies()
    {
        var original = MessageSigner.Create(_alice, _bob.UserId, 7, "héllo 👋");

        var decoded = MessageCodec.Decode(MessageCodec.Encode(original));

        Assert.Equal(original.Id, decoded.Id);
        Assert.Equal(original.Sequence, decoded.Sequence);
        Assert.Equal(original.SentAt, decoded.SentAt);
        Assert.Equal(original.Text, decoded.Text);
        Assert.True(MessageSigner.Verify(decoded));
    }

    [Fact]
    public void Garbage_bytes_are_rejected_by_decoder()
    {
        Assert.ThrowsAny<Exception>(() => MessageCodec.Decode(new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public async Task Messages_travel_from_Alice_to_Bob_over_TCP()
    {
        var aliceStore = NewStore();
        var bobStore = NewStore();
        await using var listener = StartBob(bobStore);

        for (var i = 1; i <= 3; i++)
            aliceStore.Add(MessageSigner.Create(_alice, _bob.UserId, i, $"msg {i}"),
                DeliveryStatus.Pending);
        var outbox = new Outbox(aliceStore, new TcpMessageTransport("127.0.0.1", listener.Port));

        var delivered = await outbox.FlushAsync(_alice.UserId, _bob.UserId);

        Assert.Equal(3, delivered);
        Assert.Empty(aliceStore.GetUnacknowledged(_alice.UserId, _bob.UserId));
        var received = bobStore.GetConversation(_alice.UserId, _bob.UserId);
        Assert.Equal(new long[] { 1, 2, 3 }, received.Select(m => m.Sequence));
    }

    [Fact]
    public async Task Offline_peer_keeps_message_queued()
    {
        var aliceStore = NewStore();
        var bobStore = NewStore();

        int port;
        await using (var listener = StartBob(bobStore))
        {
            port = listener.Port;
        } // Bob's app is now closed

        aliceStore.Add(MessageSigner.Create(_alice, _bob.UserId, 1, "hello?"),
            DeliveryStatus.Pending);
        var outbox = new Outbox(aliceStore, new TcpMessageTransport("127.0.0.1", port));

        var delivered = await outbox.FlushAsync(_alice.UserId, _bob.UserId);

        Assert.Equal(0, delivered);
        Assert.Single(aliceStore.GetUnacknowledged(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public async Task Tampered_message_is_not_acknowledged_over_TCP()
    {
        var bobStore = NewStore();
        await using var listener = StartBob(bobStore);
        var transport = new TcpMessageTransport("127.0.0.1", listener.Port);
        var good = MessageSigner.Create(_alice, _bob.UserId, 1, "hi");

        Assert.False(await transport.SendAsync(good with { Text = "hacked" }));
        Assert.Empty(bobStore.GetConversation(_alice.UserId, _bob.UserId));

        Assert.True(await transport.SendAsync(good));
        Assert.Single(bobStore.GetConversation(_alice.UserId, _bob.UserId));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var path in _paths)
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var file = path + suffix;
                if (File.Exists(file)) File.Delete(file);
            }
        }
    }
}