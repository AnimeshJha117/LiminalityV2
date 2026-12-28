using System.Net;
using System.Net.Sockets;
using LiminalityV2.Crypto;
using LiminalityV2.Network;

namespace LiminalityV2.Network.Tests;

internal static class TestChannels
{
    // Two authenticated channels joined by a real loopback socket.
    public static async Task<(SecureChannel Initiator, SecureChannel Responder)> ConnectAsync(
        Identity initiator, Identity responder, CancellationToken ct)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var client = new TcpClient();
        var accepting = listener.AcceptTcpClientAsync(ct).AsTask();
        await client.ConnectAsync(IPAddress.Loopback, port, ct);
        var server = await accepting;
        listener.Stop();

        var responding = SecureChannel.AcceptAsync(server.GetStream(), responder, ct);
        var initiating = await SecureChannel.ConnectAsync(client.GetStream(), initiator, responder.UserId, ct);
        return (initiating, await responding);
    }
}