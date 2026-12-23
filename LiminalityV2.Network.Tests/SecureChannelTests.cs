using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using LiminalityV2.Crypto;
using LiminalityV2.Network;

namespace LiminalityV2.Network.Tests;

public class SecureChannelTests
{
    private readonly Identity _alice = Identity.Create();
    private readonly Identity _bob = Identity.Create();

    private static async Task<(Stream client, Stream server)> ConnectedPairAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var client = new TcpClient();
        var accepting = listener.AcceptTcpClientAsync();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var server = await accepting;
        listener.Stop();

        return (client.GetStream(), server.GetStream());
    }

    [Fact]
    public async Task Both_sides_learn_each_others_identity_and_can_talk()
    {
        var (c, s) = await ConnectedPairAsync();

        var accepting = SecureChannel.AcceptAsync(s, _bob, CancellationToken.None);
        using var alice = await SecureChannel.ConnectAsync(c, _alice, _bob.UserId, CancellationToken.None);
        using var bob = await accepting;

        Assert.Equal(_bob.UserId, alice.PeerId);
        Assert.Equal(_alice.UserId, bob.PeerId);

        await alice.SendAsync(Encoding.UTF8.GetBytes("hi bob"), CancellationToken.None);
        Assert.Equal("hi bob", Encoding.UTF8.GetString(await bob.ReceiveAsync(CancellationToken.None)));

        await bob.SendAsync(Encoding.UTF8.GetBytes("hi alice"), CancellationToken.None);
        Assert.Equal("hi alice", Encoding.UTF8.GetString(await alice.ReceiveAsync(CancellationToken.None)));
    }

    [Fact]
    public async Task Impostor_claiming_to_be_Bob_is_detected()
    {
        var (c, s) = await ConnectedPairAsync();
        var mallory = Identity.Create();

        var fakeBob = Task.Run(async () =>
        {
            await Framing.ReadAsync(s, CancellationToken.None);   // Alice's hello
            var reply = new byte[128];
            _bob.PublicKey.CopyTo(reply, 0);                      // claims to be Bob
            new EphemeralKey().PublicKey.CopyTo(reply, 32);
            mallory.Sign(new byte[32]).CopyTo(reply, 64);         // but can only sign as Mallory
            await Framing.WriteAsync(s, reply, CancellationToken.None);
        });

        await Assert.ThrowsAsync<CryptographicException>(() => SecureChannel.ConnectAsync(c, _alice, _bob.UserId, CancellationToken.None));
        await fakeBob;
    }
}