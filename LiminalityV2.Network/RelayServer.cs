using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using LiminalityV2.Crypto;

namespace LiminalityV2.Network;

public sealed class RelayServer : IAsyncDisposable
{
    private const int MaxConnections = 1000;
    private const int MaxPendingPerTarget = 8;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

    private readonly TimeSpan _acceptTimeout;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, Registration> _registered = new();
    private readonly ConcurrentDictionary<string, PendingSession> _pending = new();
    private Task? _acceptLoop;
    private int _connections;

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public RelayServer(IPAddress bindAddress, int port, TimeSpan? acceptTimeout = null)
    {
        _listener = new TcpListener(bindAddress, port);
        _acceptTimeout = acceptTimeout ?? TimeSpan.FromSeconds(10);
    }

    public void Start()
    {
        _listener.Start();
        _acceptLoop = AcceptLoopAsync();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                break;
            }

            if (Interlocked.Increment(ref _connections) > MaxConnections)
            {
                Interlocked.Decrement(ref _connections);
                client.Dispose();
                continue;
            }
            
            SocketTuning.EnableKeepAlive(client);
            _ = HandleClientAsync(client);
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        var handedOff = false;
        try
        {
            var stream = client.GetStream();

            byte[] first;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token))
            {
                timeout.CancelAfter(HandshakeTimeout);
                first = await Framing.ReadAsync(stream, timeout.Token);
            }
            
            if (first.Length < 2) return;

            // An unknown version gets a clear answer, so a newer app or relay can tell the user to update instead of failing in a confusing way.
            if (first[1] != RelayProtocol.Version)
            {
                await Framing.WriteAsync(stream, RelayProtocol.Frame(RelayProtocol.UnsupportedVersion, new[] { RelayProtocol.Version }), _cts.Token);
                return;
            }

            var body = first[2..];
            switch (first[0])
            {
                case RelayProtocol.Register:
                    await HandleRegisterAsync(stream, body);
                    break;
                case RelayProtocol.Connect:
                    await HandleConnectAsync(stream, body);
                    break;
                case RelayProtocol.Accept:
                    handedOff = HandleAccept(client, body);
                    break;
            }
        }
        catch (Exception)
        {
            // One bad or dropped connection must never take the relay down.
        }
        finally
        {
            if (!handedOff) client.Dispose();
            Interlocked.Decrement(ref _connections);
        }
    }

    private async Task HandleRegisterAsync(NetworkStream stream, byte[] publicKey)
    {
        if (publicKey.Length != RelayProtocol.KeySize) return;

        var challenge = RandomNumberGenerator.GetBytes(RelayProtocol.ChallengeSize);
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token))
        {
            timeout.CancelAfter(HandshakeTimeout);

            await Framing.WriteAsync(stream, RelayProtocol.Frame(RelayProtocol.Challenge, challenge), timeout.Token);

            var proof = await Framing.ReadAsync(stream, timeout.Token);
            if (proof.Length != 1 + RelayProtocol.SignatureSize || proof[0] != RelayProtocol.Proof)
                return;
            if (!Identity.Verify(publicKey, RelayProtocol.ProofData(challenge), proof[1..]))
                return; // wrong key: hang up without a reply

            await Framing.WriteAsync(stream, RelayProtocol.Frame(RelayProtocol.Registered), timeout.Token);
        }

        var id = Convert.ToHexString(publicKey).ToLowerInvariant();
        var registration = new Registration(stream);
        _registered[id] = registration; // a fresh connection replaces a stale one

        try
        {
            // Clients send nothing more on this connection. We stay here until it closes.
            var buffer = new byte[1];
            while (await stream.ReadAsync(buffer, _cts.Token) > 0) { }
        }
        finally
        {
            _registered.TryRemove(new KeyValuePair<string, Registration>(id, registration));
        }
    }

    private async Task HandleConnectAsync(NetworkStream callerStream, byte[] targetKey)
    {
        if (targetKey.Length != RelayProtocol.KeySize) return;
        var targetId = Convert.ToHexString(targetKey).ToLowerInvariant();

        if (!_registered.TryGetValue(targetId, out var target) || !target.TryReservePending())
        {
            await Framing.WriteAsync(callerStream, RelayProtocol.Frame(RelayProtocol.TargetOffline), _cts.Token);
            return;
        }

        var sessionId = RandomNumberGenerator.GetBytes(RelayProtocol.SessionIdSize);
        var key = Convert.ToHexString(sessionId);
        var pending = new PendingSession();
        _pending[key] = pending;

        TcpClient? callee = null;
        try
        {
            using var window = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            window.CancelAfter(_acceptTimeout);

            await target.NotifyAsync(RelayProtocol.Frame(RelayProtocol.Incoming, sessionId), window.Token);
            callee = await pending.Accepted.Task.WaitAsync(window.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException or SocketException)
        {
            // The target did not answer in time, or its connection broke.
        }
        finally
        {
            _pending.TryRemove(key, out _);
            target.ReleasePending();
            if (callee is null && pending.Accepted.Task.IsCompletedSuccessfully)
                pending.Accepted.Task.Result.Dispose(); // answered at the last moment
        }

        if (callee is null)
        {
            await Framing.WriteAsync(callerStream, RelayProtocol.Frame(RelayProtocol.TargetOffline), _cts.Token);
            return;
        }

        using (callee)
        {
            await Framing.WriteAsync(callerStream, RelayProtocol.Frame(RelayProtocol.Connected), _cts.Token);
            await PipeAsync(callerStream, callee.GetStream(), _cts.Token);
        }
    }

    // The answering connection is handed to the waiting caller's handler.
    private bool HandleAccept(TcpClient client, byte[] sessionId)
    {
        if (sessionId.Length != RelayProtocol.SessionIdSize) return false;

        return _pending.TryGetValue(Convert.ToHexString(sessionId), out var pending) && pending.Accepted.TrySetResult(client);
    }

    // Copies bytes both ways. When either side closes, the other is closed too.
    private static async Task PipeAsync(Stream a, Stream b, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var aToB = a.CopyToAsync(b, linked.Token);
        var bToA = b.CopyToAsync(a, linked.Token);

        await Task.WhenAny(aToB, bToA);
        linked.Cancel();

        try { await Task.WhenAll(aToB, bToA); }
        catch (Exception) { /* expected: one side closed or was cancelled */ }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        if (_acceptLoop is not null) await _acceptLoop;
        _cts.Dispose();
    }

    private sealed class PendingSession
    {
        public TaskCompletionSource<TcpClient> Accepted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Registration
    {
        private readonly Stream _stream;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private int _pending;

        public Registration(Stream stream) => _stream = stream;

        // Caps how many calls can be waiting for one person at once.
        public bool TryReservePending()
        {
            if (Interlocked.Increment(ref _pending) > MaxPendingPerTarget)
            {
                Interlocked.Decrement(ref _pending);
                return false;
            }
            return true;
        }

        public void ReleasePending() => Interlocked.Decrement(ref _pending);

        // Several callers may notify the same person at once, so writes take turns.
        public async Task NotifyAsync(byte[] frame, CancellationToken ct)
        {
            await _writeLock.WaitAsync(ct);
            try { await Framing.WriteAsync(_stream, frame, ct); }
            finally { _writeLock.Release(); }
        }
    }
}