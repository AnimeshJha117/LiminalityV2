using LiminalityV2.Core;

namespace LiminalityV2.Network;

public sealed class SyncService
{
    public event Action<string>? Started;                 // peerId
    public event Action<string, int, bool>? Finished;     // peerId, recovered, succeeded
    private const int MaxBatchMessages = 200;
    private const int MaxBatchBytes = 512 * 1024; // stays well under the 1 MB frame limit

    private readonly string _myId;
    private readonly ISyncStore _store;
    private readonly IMessageVerifier _verifier;

    public SyncService(string myId, ISyncStore store, IMessageVerifier verifier)
    {
        _myId = myId;
        _store = store;
        _verifier = verifier;
    }

    // Returns how many messages we recovered.
    public Task<int> RunAsInitiatorAsync(SecureChannel channel, CancellationToken ct)
    {
        var session = new Session(this, channel, isInitiator: true);
        return TrackAsync(channel.PeerId, session, () => session.RunAsInitiatorAsync(ct));
    }

    // The peer opened the connection. `hello` is the first payload already read by the listener
    public Task<int> RunAsResponderAsync(SecureChannel channel, byte[] hello, CancellationToken ct)
    {
        var session = new Session(this, channel, isInitiator: false);
        return TrackAsync(channel.PeerId, session, () => session.RunAsResponderAsync(hello, ct));
    }

    // Announces the start and the end even when the sync fails halfway
    // Messages recovered before a failure are kept, and are reported too
    private async Task<int> TrackAsync(string peerId, Session session, Func<Task<int>> run)
    {
        Started?.Invoke(peerId);
        var succeeded = false;
        try
        {
            var recovered = await run();
            succeeded = true;
            return recovered;
        }
        finally
        {
            Finished?.Invoke(peerId, session.Recovered, succeeded);
        }
    }

    // One sync conversation
    private sealed class Session
    {
        private readonly SyncService _owner;
        private readonly SecureChannel _channel;
        private readonly string _initiatorId;
        private readonly string _responderId;
        private int _recovered;
        public int Recovered => _recovered;

        public Session(SyncService owner, SecureChannel channel, bool isInitiator)
        {
            _owner = owner;
            _channel = channel;
            _initiatorId = isInitiator ? owner._myId : channel.PeerId;
            _responderId = isInitiator ? channel.PeerId : owner._myId;
        }

        public async Task<int> RunAsInitiatorAsync(CancellationToken ct)
        {
            await _channel.SendAsync(SyncCodec.EncodeView(WireKind.SyncHello, ReadView()), ct);
            var peerView = SyncCodec.DecodeView(await _channel.ReceiveAsync(ct), WireKind.SyncState);

            await PullAsync(peerView, ct);                          // we pull first
            await _channel.SendAsync(new[] { WireKind.Done }, ct);
            await ServeAsync(ct);
            return _recovered;
        }

        public async Task<int> RunAsResponderAsync(byte[] hello, CancellationToken ct)
        {
            var peerView = SyncCodec.DecodeView(hello, WireKind.SyncHello);
            await _channel.SendAsync(SyncCodec.EncodeView(WireKind.SyncState, ReadView()), ct);

            await ServeAsync(ct);                                   // they pull first
            await PullAsync(peerView, ct); 
            await _channel.SendAsync(new[] { WireKind.Done }, ct);
            return _recovered;
        }

        private SyncView ReadView() => new(_owner._store.GetSequenceRanges(_initiatorId, _responderId), _owner._store.GetSequenceRanges(_responderId, _initiatorId));

        // Ask for what the peer holds and we don't, until nothing is missing.
        private async Task PullAsync(SyncView peerHas, CancellationToken ct)
        {
            while (true)
            {
                var mine = ReadView();
                var wantedFromInitiator = SequenceRanges.Subtract(peerHas.SentByInitiator, mine.SentByInitiator);
                var wantedFromResponder = SequenceRanges.Subtract(peerHas.SentByResponder, mine.SentByResponder);
                if (wantedFromInitiator.Count == 0 && wantedFromResponder.Count == 0) return;

                await _channel.SendAsync(SyncCodec.EncodeView(WireKind.Fetch,
                    new SyncView(wantedFromInitiator, wantedFromResponder)), ct);

                var batch = SyncCodec.DecodeBatch(await _channel.ReceiveAsync(ct));

                var stored = 0;
                foreach (var message in batch)
                    if (TryStore(message, wantedFromInitiator, wantedFromResponder)) stored++;

                if (stored == 0) return; // no progress
                _recovered += stored;
            }
        }

        // Only a valid, signed message from this conversation, in a range we asked for.
        private bool TryStore(Message message, IReadOnlyList<SequenceRange> wantedFromInitiator, IReadOnlyList<SequenceRange> wantedFromResponder)
        {
            IReadOnlyList<SequenceRange> wanted;
            if (message.SenderId == _initiatorId && message.RecipientId == _responderId)
                wanted = wantedFromInitiator;
            else if (message.SenderId == _responderId && message.RecipientId == _initiatorId)
                wanted = wantedFromResponder;
            else
                return false; // not part of this conversation

            if (!wanted.Any(r => message.Sequence >= r.From && message.Sequence <= r.To)) return false;
            if (!_owner._verifier.Verify(message)) return false;

            return _owner._store.Add(message, DeliveryStatus.Delivered);
        }

        // Answer the peer's fetch requests until it says Done.
        private async Task ServeAsync(CancellationToken ct)
        {
            while (true)
            {
                var payload = await _channel.ReceiveAsync(ct);
                if (payload.Length == 1 && payload[0] == WireKind.Done) return;

                var wanted = SyncCodec.DecodeView(payload, WireKind.Fetch);
                await _channel.SendAsync(SyncCodec.EncodeBatch(BuildBatch(wanted)), ct);
            }
        }

        private List<byte[]> BuildBatch(SyncView wanted)
        {
            var encoded = new List<byte[]>();
            var totalBytes = 0;
            var directions = new[]
            {
                (Sender: _initiatorId, Recipient: _responderId, Ranges: wanted.SentByInitiator),
                (Sender: _responderId, Recipient: _initiatorId, Ranges: wanted.SentByResponder)
            };

            foreach (var direction in directions)
            {
                var found = _owner._store.GetMessagesInRanges(direction.Sender, direction.Recipient, direction.Ranges, MaxBatchMessages - encoded.Count);

                foreach (var message in found)
                {
                    var data = MessageCodec.Encode(message);
                    if (encoded.Count > 0 && totalBytes + data.Length > MaxBatchBytes) return encoded;
                    encoded.Add(data);
                    totalBytes += data.Length;
                }
            }
            return encoded;
        }
    }
}