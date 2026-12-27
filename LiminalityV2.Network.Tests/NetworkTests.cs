using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Network;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Network.Tests;

public sealed class NetworkTests : IDisposable
{
    private sealed class AllowList : IContactDirectory
    {
        private readonly HashSet<string> _ids;
        public AllowList(params string[] ids) => _ids = new(ids);
        public bool IsKnown(string userId) => _ids.Contains(userId);
    }
    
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
        var listener = new TcpMessageListener(_bob, receiver, new AllowList(_alice.UserId), 0);
        listener.Start();
        return listener;
    }

    [Fact]
    public void Message_survives_encoding_and_still_verifies()
    {
        var original = MessageSigner.Create(_alice, _bob.UserId, 7, "héllo");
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
            aliceStore.Add(MessageSigner.Create(_alice, _bob.UserId, i, $"msg {i}"), DeliveryStatus.Pending);
        var outbox = new Outbox(aliceStore, new TcpMessageTransport(_alice, _bob.UserId, "127.0.0.1", listener.Port));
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
        }

        aliceStore.Add(MessageSigner.Create(_alice, _bob.UserId, 1, "hello?"),
            DeliveryStatus.Pending);
        var outbox = new Outbox(aliceStore, new TcpMessageTransport(_alice, _bob.UserId, "127.0.0.1", port));

        var delivered = await outbox.FlushAsync(_alice.UserId, _bob.UserId);

        Assert.Equal(0, delivered);
        Assert.Single(aliceStore.GetUnacknowledged(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public async Task Tampered_message_is_not_acknowledged_over_TCP()
    {
        var bobStore = NewStore();
        await using var listener = StartBob(bobStore);
        var transport = new TcpMessageTransport(_alice, _bob.UserId,"127.0.0.1", listener.Port);
        var good = MessageSigner.Create(_alice, _bob.UserId, 1, "hi");

        Assert.Equal(SendStatus.RetryLater, (await transport.SendAsync(good with { Text = "hacked" })).Status);
        Assert.Empty(bobStore.GetConversation(_alice.UserId, _bob.UserId));

        Assert.Equal(SendStatus.Delivered, (await transport.SendAsync(good)).Status);
        Assert.Single(bobStore.GetConversation(_alice.UserId, _bob.UserId));
    }
    
    [Fact]
    public async Task Connecting_to_the_wrong_person_fails()
    {
        var mallory = Identity.Create();
        var malloryStore = NewStore();
        var receiver = new MessageReceiver(mallory.UserId, new MessageSignatureVerifier(), malloryStore);
        await using var listener = new TcpMessageListener(mallory, receiver, new AllowList(_alice.UserId), 0);
        listener.Start();

        // Alice dials Bob's ID, but Mallory is the one listening on that port.
        var transport = new TcpMessageTransport(_alice, _bob.UserId, "127.0.0.1", listener.Port);
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "for bob only");

        Assert.Equal(SendStatus.RetryLater, (await transport.SendAsync(message)).Status);
        Assert.Empty(malloryStore.GetConversation(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public async Task Message_from_someone_other_than_the_connected_peer_is_rejected()
    {
        var carol = Identity.Create();
        var bobStore = NewStore();
        await using var listener = StartBob(bobStore);
        var transport = new TcpMessageTransport(_alice, _bob.UserId, "127.0.0.1", listener.Port);

        // Alice is connected, but the message was signed by Carol.
        var fromCarol = MessageSigner.Create(carol, _bob.UserId, 1, "not from alice");

        Assert.Equal(SendStatus.RetryLater, (await transport.SendAsync(fromCarol)).Status);
        Assert.Empty(bobStore.GetConversation(carol.UserId, _bob.UserId));
    }
    
    [Fact]
    public async Task Stranger_who_is_not_a_contact_gets_no_acknowledgment()
    {
        var bobStore = NewStore();
        var receiver = new MessageReceiver(_bob.UserId, new MessageSignatureVerifier(), bobStore);
        var carol = Identity.Create();
        await using var listener = new TcpMessageListener(_bob, receiver, new AllowList(carol.UserId), 0);
        listener.Start();

        // Alice's message is perfectly valid, but she isn't one of Bob's contacts.
        var transport = new TcpMessageTransport(_alice, _bob.UserId, "127.0.0.1", listener.Port);
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");

        Assert.Equal(SendStatus.RetryLater, (await transport.SendAsync(message)).Status);
        Assert.Empty(bobStore.GetConversation(_alice.UserId, _bob.UserId));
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