using System.Net.Sockets;
using LiminalityV2.Crypto;

namespace LiminalityV2.Network;

// Keeps this app registered with the relay and answers calls that come through it.
public sealed class RelayClient : IAsyncDisposable
{
    private static readonly TimeSpan SetupTimeout = TimeSpan.FromSeconds(10);

    private readonly Identity _identity;
    private readonly RelayEndpoint _relay;
    private readonly Func<Stream, CancellationToken, Task> _onSession;
    private readonly CancellationTokenSource _cts = new();
    private volatile bool _connected;
    private Task? _loop;

    public bool IsConnected => _connected;

    public RelayClient(Identity identity, RelayEndpoint relay, Func<Stream, CancellationToken, Task> onSession)
    {
        _identity = identity;
        _relay = relay;
        _onSession = onSession;
    }

    public void Start() => _loop ??= RunAsync(_cts.Token);

    private async Task RunAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var client = new TcpClient();
                using (var setup = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    setup.CancelAfter(SetupTimeout);
                    await client.ConnectAsync(_relay.Host, _relay.Port, setup.Token);
                    SocketTuning.EnableKeepAlive(client);
                    await RelayProtocol.RegisterAsync(client.GetStream(), _identity, setup.Token);
                }

                var stream = client.GetStream();
                _connected = true;
                delay = TimeSpan.FromSeconds(1);

                while (true)
                {
                    var sessionId = await RelayProtocol.ReadIncomingAsync(stream, ct);
                    _ = AnswerAsync(sessionId, ct);
                }
            }
            catch (Exception)
            {
                // Relay unreachable or connection lost: wait, then try again.
            }
            finally
            {
                _connected = false;
            }

            try { await Task.Delay(delay, ct); }
            catch (OperationCanceledException) { break; }
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
        }
    }

    // Someone is calling: open a second connection for them and hand it to the app.
    private async Task AnswerAsync(byte[] sessionId, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using (var setup = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                setup.CancelAfter(SetupTimeout);
                await client.ConnectAsync(_relay.Host, _relay.Port, setup.Token);
                await RelayProtocol.AcceptSessionAsync(client.GetStream(), sessionId, setup.Token);
            }

            await _onSession(client.GetStream(), ct);
        }
        catch (Exception)
        {
            // A failed call must never affect the app.
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_loop is not null) await _loop;
        _cts.Dispose();
    }
}