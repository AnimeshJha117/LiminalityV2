using System.Net;
using System.Net.Sockets;
using System.Text;
using LiminalityV2.Crypto;
using LiminalityV2.Network;

namespace LiminalityV2.Network.Tests;

public class RelayTests
{
    private static async Task<NetworkStream> OpenAsync(int port, CancellationToken ct)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, ct);
        return client.GetStream();
    }

    [Fact]
    public async Task Two_users_chat_end_to_end_through_the_relay()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = cts.Token;
        var alice = Identity.Create();
        var bob = Identity.Create();
        await using var relay = new RelayServer(IPAddress.Loopback, 0);
        relay.Start();

        // Bob registers, then waits for a call.
        var bobControl = await OpenAsync(relay.Port, ct);
        await RelayProtocol.RegisterAsync(bobControl, bob, ct);
        var bobSide = Task.Run(async () =>
        {
            var sessionId = await RelayProtocol.ReadIncomingAsync(bobControl, ct);
            var data = await OpenAsync(relay.Port, ct);
            await RelayProtocol.AcceptSessionAsync(data, sessionId, ct);

            using var channel = await SecureChannel.AcceptAsync(data, bob, ct);
            var text = Encoding.UTF8.GetString(await channel.ReceiveAsync(ct));
            await channel.SendAsync(Encoding.UTF8.GetBytes("got: " + text), ct);
            return (text, channel.PeerId);
        }, ct);

        // Alice calls Bob through the relay.
        var aliceStream = await OpenAsync(relay.Port, ct);
        Assert.True(await RelayProtocol.ConnectToAsync(aliceStream, bob.PublicKey, ct));
        using var aliceChannel = await SecureChannel.ConnectAsync(aliceStream, alice, bob.UserId, ct);
        await aliceChannel.SendAsync(Encoding.UTF8.GetBytes("hello"), ct);
        var reply = Encoding.UTF8.GetString(await aliceChannel.ReceiveAsync(ct));

        var (received, peerId) = await bobSide;
        Assert.Equal("hello", received);
        Assert.Equal(alice.UserId, peerId);   // Bob learned Alice's identity end to end
        Assert.Equal("got: hello", reply);
    }

    [Fact]
    public async Task Calling_someone_who_is_not_registered_fails_cleanly()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var relay = new RelayServer(IPAddress.Loopback, 0);
        relay.Start();

        var stream = await OpenAsync(relay.Port, cts.Token);

        Assert.False(await RelayProtocol.ConnectToAsync(stream, Identity.Create().PublicKey, cts.Token));
    }

    [Fact]
    public async Task Nobody_can_register_as_someone_else()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = cts.Token;
        var bob = Identity.Create();
        var mallory = Identity.Create();
        await using var relay = new RelayServer(IPAddress.Loopback, 0);
        relay.Start();

        // Mallory claims Bob's key but can only sign as Mallory.
        var stream = await OpenAsync(relay.Port, ct);
        await Framing.WriteAsync(stream, RelayProtocol.FirstFrame(RelayProtocol.Register, bob.PublicKey), ct);
        var challenge = await Framing.ReadAsync(stream, ct);
        await Framing.WriteAsync(stream, RelayProtocol.Frame(RelayProtocol.Proof, mallory.Sign(RelayProtocol.ProofData(challenge[1..]))), ct);

        // The relay hangs up instead of confirming.
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => Framing.ReadAsync(stream, ct));
        Assert.False(ex is OperationCanceledException);

        // And Bob is still not reachable through Mallory's attempt.
        var caller = await OpenAsync(relay.Port, ct);
        Assert.False(await RelayProtocol.ConnectToAsync(caller, bob.PublicKey, ct));
    }

    [Fact]
    public async Task Target_that_never_answers_makes_the_call_fail_instead_of_hanging()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = cts.Token;
        var bob = Identity.Create();
        await using var relay = new RelayServer(IPAddress.Loopback, 0, acceptTimeout: TimeSpan.FromMilliseconds(300));
        relay.Start();

        var bobControl = await OpenAsync(relay.Port, ct);
        await RelayProtocol.RegisterAsync(bobControl, bob, ct); // registered, but never accepts

        var caller = await OpenAsync(relay.Port, ct);

        Assert.False(await RelayProtocol.ConnectToAsync(caller, bob.PublicKey, ct));
    }
    
    [Fact]
    public async Task Unknown_protocol_version_gets_a_clear_refusal()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = cts.Token;
        await using var relay = new RelayServer(IPAddress.Loopback, 0);
        relay.Start();
        var stream = await OpenAsync(relay.Port, ct);

        // A "version 99" client, calling someone.
        var body = new byte[] { 99 }.Concat(Identity.Create().PublicKey).ToArray();
        await Framing.WriteAsync(stream, RelayProtocol.Frame(RelayProtocol.Connect, body), ct);

        var reply = await Framing.ReadAsync(stream, ct);

        Assert.Equal(RelayProtocol.UnsupportedVersion, reply[0]);
    }
}