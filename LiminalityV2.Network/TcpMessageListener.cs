using System.Net;
using System.Net.Sockets;
using LiminalityV2.Core;

namespace LiminalityV2.Network;

public sealed class TcpMessageListener : IAsyncDisposable
{
    private readonly MessageReceiver _receiver;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private Task? _acceptLoop;

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public TcpMessageListener(MessageReceiver receiver, int port)
    {
        _receiver = receiver;
        _listener = new TcpListener(IPAddress.Loopback, port);
    }

    public void Start()
    {
        _listener.Start();
        _acceptLoop = AcceptLoopAsync(_cts.Token);
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            { break; }

            _ = HandleAsync(client, ct);
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var stream = client.GetStream();

                var payload = await Framing.ReadAsync(stream, timeout.Token);
                var message = MessageCodec.Decode(payload);
                var result = _receiver.Receive(message);

                var ack = new byte[] { result == ReceiveResult.Rejected ? (byte)0 : (byte)1 };
                await Framing.WriteAsync(stream, ack, timeout.Token);
            }
            catch (Exception)
            {
                // Malformed data, a dropped connection, or a timeout. Terminate COnnection.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        if (_acceptLoop is not null) await _acceptLoop;
        _cts.Dispose();
    }
}