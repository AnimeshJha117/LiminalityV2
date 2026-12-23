using System.Net;
using System.Net.Sockets;
using LiminalityV2.App;
using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.App.Tests;

public class ChatServiceTests
{
    private sealed class Node : IAsyncDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

        public Identity Identity { get; } = Identity.Create();
        public MessageStore Messages { get; }
        public ChatService Chat { get; }
        public string Id => Identity.UserId;

        public Node(int port = 0)
        {
            Directory.CreateDirectory(_dir);
            Messages = new MessageStore(Path.Combine(_dir, "messages.db"));
            Messages.Initialize();
            var contacts = new ContactStore(Path.Combine(_dir, "contacts.db"));
            contacts.Initialize();
            Chat = new ChatService(Identity, Messages, contacts, port,
                retryInterval: TimeSpan.FromMilliseconds(200));
        }

        public async ValueTask DisposeAsync()
        {
            await Chat.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int seconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(50);
        }
    }

    [Fact]
    public async Task Sent_message_is_delivered_and_raises_event()
    {
        await using var alice = new Node();
        await using var bob = new Node();
        alice.Chat.Start();
        bob.Chat.Start();
        alice.Chat.AddContact(bob.Id, "Bob", "127.0.0.1", bob.Chat.ListenPort);
        bob.Chat.AddContact(alice.Id, "Alice");

        var received = new TaskCompletionSource<Message>();
        bob.Chat.MessageReceived += m => received.TrySetResult(m);

        var sent = alice.Chat.Send(bob.Id, "hello bob");

        var got = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(sent.Id, got.Id);
        Assert.Equal("hello bob", got.Text);
        await WaitUntilAsync(() => alice.Messages.GetUnacknowledged(alice.Id, bob.Id).Count == 0);
    }

    [Fact]
    public async Task Messages_sent_while_peer_is_offline_arrive_in_order_once_it_starts()
    {
        var bobPort = FreePort();
        await using var alice = new Node();
        await using var bob = new Node(bobPort);
        alice.Chat.Start(); // Bob is NOT running yet
        alice.Chat.AddContact(bob.Id, "Bob", "127.0.0.1", bobPort);
        bob.Chat.AddContact(alice.Id, "Alice");

        alice.Chat.Send(bob.Id, "one");
        alice.Chat.Send(bob.Id, "two");
        alice.Chat.Send(bob.Id, "three");
        await Task.Delay(500); // a few failed attempts happen here

        Assert.Empty(bob.Chat.GetConversation(alice.Id));
        Assert.Equal(3, alice.Messages.GetUnacknowledged(alice.Id, bob.Id).Count);

        bob.Chat.Start(); // Bob comes online

        await WaitUntilAsync(() => bob.Chat.GetConversation(alice.Id).Count == 3);
        Assert.Equal(new long[] { 1, 2, 3 }, bob.Chat.GetConversation(alice.Id).Select(m => m.Sequence));
        await WaitUntilAsync(() => alice.Messages.GetUnacknowledged(alice.Id, bob.Id).Count == 0);
    }

    [Fact]
    public async Task Sequence_numbers_count_up_separately_for_each_contact()
    {
        await using var alice = new Node();
        var bobId = Identity.Create().UserId;
        var carolId = Identity.Create().UserId;
        alice.Chat.AddContact(bobId, "Bob");     // no address: stays queued
        alice.Chat.AddContact(carolId, "Carol");

        Assert.Equal(1, alice.Chat.Send(bobId, "a").Sequence);
        Assert.Equal(2, alice.Chat.Send(bobId, "b").Sequence);
        Assert.Equal(1, alice.Chat.Send(carolId, "c").Sequence);
    }

    [Fact]
    public async Task Invalid_sends_are_refused_and_nothing_is_queued()
    {
        await using var alice = new Node();
        var bobId = Identity.Create().UserId;
        alice.Chat.AddContact(bobId, "Bob");

        Assert.Throws<InvalidOperationException>(() => alice.Chat.Send(Identity.Create().UserId, "hi"));
        Assert.Throws<ArgumentException>(() => alice.Chat.Send(bobId, "   "));
        Assert.Throws<ArgumentException>(() => alice.Chat.Send(bobId, new string('x', ChatService.MaxTextLength + 1)));
        Assert.Empty(alice.Chat.GetConversation(bobId));
    }
}