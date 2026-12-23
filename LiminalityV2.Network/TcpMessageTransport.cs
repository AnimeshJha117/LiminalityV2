using System.Net.Sockets;
using LiminalityV2.Core;

namespace LiminalityV2.Network;

public sealed class TcpMessageTransport : IMessageTransport
{
    private readonly string _host;
    private readonly int _port;
    private readonly TimeSpan _timeout;

    public TcpMessageTransport(string host, int port, TimeSpan? timeout = null)
    {
        _host = host;
        _port = port;
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
    }

    public async Task<bool> SendAsync(Message message, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(_host, _port, timeout.Token);
            var stream = client.GetStream();

            await Framing.WriteAsync(stream, MessageCodec.Encode(message), timeout.Token);
            var reply = await Framing.ReadAsync(stream, timeout.Token);

            return reply.Length == 1 && reply[0] == 1;
        }
        catch (Exception ex) when (ex is IOException or SocketException
                                       or OperationCanceledException or InvalidDataException)
        {
            ct.ThrowIfCancellationRequested();
            return false;                      // offline, timed out, or dropped: retry later
        }
    }
}