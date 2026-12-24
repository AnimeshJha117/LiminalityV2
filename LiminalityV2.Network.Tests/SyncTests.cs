using System.Net;
using System.Net.Sockets;
using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Network;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Network.Tests;

public sealed class SyncTests : IDisposable
{
    private sealed class Node
    {
        public Identity Identity { get; } = Identity.Create();
        public MessageStore Store { get; }
        public SyncService Sync { get; }
        public string Id => Identity.UserId;

        public Node(string dbPath)
        {
            Store = new MessageStore(dbPath);
            Store.Initialize();
            Sync = new SyncService(Identity.UserId, Store, new MessageSignatureVerifier());
        }
    }

    private sealed class AllowList : IContactDirectory
    {
        private readonly HashSet<string> _ids;
        public AllowList(params string[] ids) => _ids = new(ids);
        public bool IsKnown(string userId) => _ids.Contains(userId);
    }

    private readonly List<string> _paths = new();
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(20));
    private CancellationToken Ct => _cts.Token;

    private Node NewNode()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
        _paths.Add(path);
        return new Node(path);
    }

    private static List<Message> Conversation(Identity from, Identity to, int count, string prefix) => Enumerable.Range(1, count)
            .Select(i => MessageSigner.Create(from, to.UserId, i, $"{prefix}{i}"))
            .ToList();

    // Gives a node copies of messages (all of them, or only the listed sequence numbers).
    private static void Give(Node node, IEnumerable<Message> messages, params long[] onlySequences)
    {
        foreach (var message in messages.Where(m => onlySequences.Length == 0 || onlySequences.Contains(m.Sequence)))
            node.Store.Add(message, DeliveryStatus.Delivered);
    }

    private async Task<(SecureChannel initiator, SecureChannel responder)> ChannelsAsync(Identity initiator, Identity responder)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var client = new TcpClient();
        var accepting = listener.AcceptTcpClientAsync();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var server = await accepting;
        listener.Stop();

        var responding = SecureChannel.AcceptAsync(server.GetStream(), responder, Ct);
        var initiating = await SecureChannel.ConnectAsync(client.GetStream(), initiator, responder.UserId, Ct);
        return (initiating, await responding);
    }

    private async Task<(int aliceRecovered, int bobRecovered)> SyncAsync(Node alice, Node bob)
    {
        var (aliceChannel, bobChannel) = await ChannelsAsync(alice.Identity, bob.Identity);
        using (aliceChannel)
        using (bobChannel)
        {
            var aliceTask = alice.Sync.RunAsInitiatorAsync(aliceChannel, Ct);
            var bobTask = Task.Run(async () =>
            {
                var hello = await bobChannel.ReceiveAsync(Ct);
                return await bob.Sync.RunAsResponderAsync(bobChannel, hello, Ct);
            }, Ct);
            return (await aliceTask, await bobTask);
        }
    }

    [Fact]
    public async Task Missing_messages_are_restored_from_the_peers_copy()
    {
        var alice = NewNode();
        var bob = NewNode();
        var aToB = Conversation(alice.Identity, bob.Identity, 5, "a");
        Give(alice, aToB);
        Give(bob, aToB, 1, 2, 4); // Bob lost #3 and #5

        var (aliceRecovered, bobRecovered) = await SyncAsync(alice, bob);

        Assert.Equal(0, aliceRecovered);
        Assert.Equal(2, bobRecovered);
        var restored = bob.Store.GetConversation(alice.Id, bob.Id);
        Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, restored.Select(m => m.Sequence));
        Assert.All(restored, m => Assert.True(MessageSigner.Verify(m)));
    }

    [Fact]
    public async Task Someone_who_lost_their_whole_history_gets_both_directions_back()
    {
        var alice = NewNode(); // Alice's database is empty
        var bob = NewNode();
        Give(bob, Conversation(alice.Identity, bob.Identity, 3, "a"));
        Give(bob, Conversation(bob.Identity, alice.Identity, 2, "b"));

        var (aliceRecovered, bobRecovered) = await SyncAsync(alice, bob);

        Assert.Equal(5, aliceRecovered);
        Assert.Equal(0, bobRecovered);
        Assert.Equal(new[] { new SequenceRange(1, 3) }, alice.Store.GetSequenceRanges(alice.Id, bob.Id));
        Assert.Equal(new[] { new SequenceRange(1, 2) }, alice.Store.GetSequenceRanges(bob.Id, alice.Id));
        Assert.All(alice.Store.GetConversation(alice.Id, bob.Id), m => Assert.True(MessageSigner.Verify(m)));
    }

    [Fact]
    public async Task Both_sides_recover_different_gaps_in_one_sync()
    {
        var alice = NewNode();
        var bob = NewNode();
        var aToB = Conversation(alice.Identity, bob.Identity, 4, "a");
        var bToA = Conversation(bob.Identity, alice.Identity, 4, "b");
        Give(alice, aToB);
        Give(alice, bToA, 1, 3, 4); // Alice lacks b2
        Give(bob, bToA);
        Give(bob, aToB, 1, 2, 4);   // Bob lacks a3

        var (aliceRecovered, bobRecovered) = await SyncAsync(alice, bob);

        Assert.Equal(1, aliceRecovered);
        Assert.Equal(1, bobRecovered);
        foreach (var node in new[] { alice, bob })
        {
            Assert.Equal(new[] { new SequenceRange(1, 4) }, node.Store.GetSequenceRanges(alice.Id, bob.Id));
            Assert.Equal(new[] { new SequenceRange(1, 4) }, node.Store.GetSequenceRanges(bob.Id, alice.Id));
        }
    }

    [Fact]
    public async Task Tampered_messages_from_a_peer_are_not_stored()
    {
        var alice = NewNode();
        var bobIdentity = Identity.Create();
        var real = MessageSigner.Create(alice.Identity, bobIdentity.UserId, 1, "real");
        var tampered = real with { Text = "tampered" };

        var (aliceChannel, bobChannel) = await ChannelsAsync(alice.Identity, bobIdentity);
        using (aliceChannel)
        using (bobChannel)
        {
            // A dishonest Bob: claims to hold message 1, then hands back an altered copy.
            var dishonestBob = Task.Run(async () =>
            {
                await bobChannel.ReceiveAsync(Ct); // hello
                await bobChannel.SendAsync(SyncCodec.EncodeView(WireKind.SyncState, new SyncView(new[] { new SequenceRange(1, 1) }, Array.Empty<SequenceRange>())), Ct);
                await bobChannel.ReceiveAsync(Ct); // fetch
                await bobChannel.SendAsync(SyncCodec.EncodeBatch(new[] { MessageCodec.Encode(tampered) }), Ct);
                await bobChannel.ReceiveAsync(Ct); // done
                await bobChannel.SendAsync(new[] { WireKind.Done }, Ct);
            }, Ct);

            var recovered = await alice.Sync.RunAsInitiatorAsync(aliceChannel, Ct);
            await dishonestBob;

            Assert.Equal(0, recovered);
            Assert.Empty(alice.Store.GetConversation(alice.Id, bobIdentity.UserId));
        }
    }

    [Fact]
    public void Overlapping_ranges_from_a_peer_are_refused()
    {
        var bad = new SyncView(new[] { new SequenceRange(1, 5), new SequenceRange(3, 8) }, Array.Empty<SequenceRange>());
        var payload = SyncCodec.EncodeView(WireKind.SyncHello, bad);

        Assert.Throws<InvalidDataException>(() => SyncCodec.DecodeView(payload, WireKind.SyncHello));
    }

    [Fact]
    public async Task A_contact_can_sync_through_the_listener_but_a_stranger_cannot()
    {
        var alice = NewNode();
        var bob = NewNode();
        var stranger = NewNode();
        Give(alice, Conversation(alice.Identity, bob.Identity, 3, "a")); // Bob has nothing yet

        var receiver = new MessageReceiver(bob.Id, new MessageSignatureVerifier(), bob.Store);
        await using var listener = new TcpMessageListener(bob.Identity, receiver, new AllowList(alice.Id), 0) { Sync = bob.Sync };
        listener.Start();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, listener.Port, Ct);
            using var channel = await SecureChannel.ConnectAsync(client.GetStream(), alice.Identity, bob.Id, Ct);
            await alice.Sync.RunAsInitiatorAsync(channel, Ct);
        }
        Assert.Equal(3, bob.Store.GetConversation(alice.Id, bob.Id).Count);

        // A stranger completes the handshake but the listener drops them.
        using var strangerClient = new TcpClient();
        await strangerClient.ConnectAsync(IPAddress.Loopback, listener.Port, Ct);
        using var strangerChannel = await SecureChannel.ConnectAsync(strangerClient.GetStream(), stranger.Identity, bob.Id, Ct);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => stranger.Sync.RunAsInitiatorAsync(strangerChannel, Ct));
        Assert.False(ex is OperationCanceledException);
    }

    public void Dispose()
    {
        _cts.Dispose();
        SqliteConnection.ClearAllPools();
        foreach (var path in _paths)
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var file = path + suffix;
                if (File.Exists(file)) File.Delete(file);
            }
    }
}