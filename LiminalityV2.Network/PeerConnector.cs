using System.Net.Sockets;

namespace LiminalityV2.Network;

// Opens a raw connection to a peer, directly or through the relay.
// Returns null when they can't be reached. The caller disposes the result.
public static class PeerConnector
{
    public static async Task<TcpClient?> OpenDirectAsync(
        string host, int port, TimeSpan timeout, CancellationToken ct)
    {
        using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
        window.CancelAfter(timeout);

        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(host, port, window.Token);
            return client;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException)
        {
            // unreachable or too slow
        }

        client.Dispose();
        ct.ThrowIfCancellationRequested(); // the caller cancelled: let it through
        return null;
    }

    public static async Task<TcpClient?> OpenViaRelayAsync(
        RelayEndpoint relay, string peerId, TimeSpan timeout, CancellationToken ct)
    {
        using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
        window.CancelAfter(timeout);

        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(relay.Host, relay.Port, window.Token);
            if (await RelayProtocol.ConnectToAsync(client.GetStream(), Convert.FromHexString(peerId), window.Token))
                return client; // the relay has joined us to the peer
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException or InvalidDataException)
        {
            // relay unreachable, or the peer didn't answer
        }

        client.Dispose();
        ct.ThrowIfCancellationRequested();
        return null;
    }
}