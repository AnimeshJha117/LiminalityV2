using System.Net.Sockets;
using LiminalityV2.Core;
using System.Security.Cryptography;
using LiminalityV2.Crypto;

namespace LiminalityV2.Network;

public sealed class TcpMessageTransport : IMessageTransport
{
    private readonly Identity _identity;
    private readonly string _peerId;
    private readonly string _host;
    private readonly int _port;
    private readonly TimeSpan _timeout;

    public TcpMessageTransport(Identity identity, string peerId, string host, int port,
        TimeSpan? timeout = null)
    {
        _identity = identity;
        _peerId = peerId;
        _host = host;
        _port = port;
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
    }

    public async Task<SendResult> SendAsync(Message message, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(_host, _port, timeout.Token);
            return await MessageExchange.SendAsync(client.GetStream(), _identity, _peerId, message, timeout.Token);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or InvalidDataException or CryptographicException)
        {
            ct.ThrowIfCancellationRequested();
            return SendResult.RetryLater; // offline, timed out, or dropped: retry later
        }
    }
}