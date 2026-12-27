using System.Net.Sockets;
using System.Security.Cryptography;
using LiminalityV2.Core;
using LiminalityV2.Crypto;

namespace LiminalityV2.Network;

public sealed class RelayMessageTransport : IMessageTransport
{
    private readonly Identity _identity;
    private readonly string _peerId;
    private readonly RelayEndpoint _relay;
    private readonly TimeSpan _timeout;

    public RelayMessageTransport(Identity identity, string peerId, string relayHost, int relayPort, TimeSpan? timeout = null)
    {
        _identity = identity;
        _peerId = peerId;
        _relay = new RelayEndpoint(relayHost, relayPort);
        _timeout = timeout ?? TimeSpan.FromSeconds(20); // includes the relay waiting for the peer
    }

    public async Task<SendResult> SendAsync(Message message, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(_relay.Host, _relay.Port, timeout.Token);
            var stream = client.GetStream();

            // False means the peer isn't registered with the relay (offline).
            if (!await RelayProtocol.ConnectToAsync(stream, Convert.FromHexString(_peerId), timeout.Token))
                return SendResult.RetryLater;

            return await MessageExchange.SendAsync(stream, _identity, _peerId, message, timeout.Token);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or InvalidDataException or CryptographicException)
        {
            ct.ThrowIfCancellationRequested();
            return SendResult.RetryLater;
        }
    }
}