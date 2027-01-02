using System.Net;
using System.Net.Sockets;
using LiminalityV2.Core;
using LiminalityV2.Crypto;
using System.Buffers.Binary;

namespace LiminalityV2.Network;

public sealed class TcpMessageListener : IAsyncDisposable
{
    private readonly MessageReceiver _receiver;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private Task? _acceptLoop;
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    private readonly Identity _identity;
    private readonly IContactDirectory _contacts;
    // Raised when an authenticated contact connects.
    public event Action<string>? PeerAuthenticated;
    private static readonly TimeSpan SyncTimeout = TimeSpan.FromMinutes(2);
    // Set by the app for sync reqwests
    public SyncService? Sync { get; set; }
    public FileTransferService? FileTransfers { get; set; }
    public Func<SecureChannel, byte[], CancellationToken, Task>? OnAvatarOffer { get; set; }
    
    public TcpMessageListener(Identity identity, MessageReceiver receiver, IContactDirectory contacts, int port, IPAddress? bindAddress = null)
    {
        _identity = identity;
        _receiver = receiver;
        _contacts = contacts;
        _listener = new TcpListener(bindAddress ?? IPAddress.Loopback, port);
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
        using (client) await HandleStreamAsync(client.GetStream(), ct);
    }

    // One incoming conversation on any stream: a direct connection or a relay pipe.
    public async Task HandleStreamAsync(Stream stream, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));

            using var channel = await SecureChannel.AcceptAsync(stream, _identity, timeout.Token);

            // Authenticated, but not necessarily welcome. Strangers get no reply.
            if (!_contacts.IsKnown(channel.PeerId)) return;

            PeerAuthenticated?.Invoke(channel.PeerId);

            var payload = await channel.ReceiveAsync(timeout.Token);
            if (payload.Length == 0) return;

            if (payload[0] == WireKind.SyncHello)
            {
                if (Sync is null) return;

                // A sync can take much longer than receiving one message.
                using var syncTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                syncTimeout.CancelAfter(SyncTimeout);
                await Sync.RunAsResponderAsync(channel, payload, syncTimeout.Token);
                return;
            }
            
            if (payload[0] == WireKind.FileRequest)
            {
                if (FileTransfers is null) return;

                // No fixed overall limit: the service ends the transfer when data stops flowing.
                await FileTransfers.ServeRequestAsync(channel, payload, channel.PeerId, ct);
                return;
            }

            if (payload[0] == WireKind.AvatarOffer)
            {
                if (OnAvatarOffer is null) return;
                await OnAvatarOffer(channel, payload[1..], timeout.Token);
                return;
            }
            
            if (payload[0] != WireKind.Message) return;
            var message = MessageCodec.Decode(payload[1..]);

            // For now a peer may only send its own messages.
            var result = message.SenderId == channel.PeerId ? _receiver.Receive(message) : ReceiveResult.Rejected;
            byte[] ack;
            if (result == ReceiveResult.SequenceConflict)
            {
                ack = new byte[9];
                ack[0] = 2;
                BinaryPrimitives.WriteInt64BigEndian(ack.AsSpan(1), _receiver.GetLastSequence(message.SenderId));
            }
            else
            {
                ack = [result == ReceiveResult.Rejected ? (byte)0 : (byte)1];
            }
            await channel.SendAsync(ack, timeout.Token);
        }
        catch (Exception)
        {
            // Malformed data, a dropped connection, or a timeout.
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