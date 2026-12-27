namespace LiminalityV2.Core;

public sealed class Outbox
{
    private const int MaxConflictRecoveries = 3;

    private readonly IOutboxStore _store;
    private readonly IMessageTransport _transport;
    private readonly Action<string, string, long>? _renumber;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Outbox(IOutboxStore store, IMessageTransport transport, Action<string, string, long>? renumber = null)
    {
        _store = store;
        _transport = transport;
        _renumber = renumber;
    }

    public async Task<int> FlushAsync(string senderId, string recipientId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var delivered = 0;
            var conflicts = 0;

            while (true)
            {
                var conflictHit = false;
                foreach (var message in _store.GetUnacknowledged(senderId, recipientId))
                {
                    ct.ThrowIfCancellationRequested();
                    _store.SetStatus(message.Id, DeliveryStatus.Sent);

                    SendResult result;
                    try
                    {
                        result = await _transport.SendAsync(message, ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        result = SendResult.RetryLater;
                    }

                    if (result.Status == SendStatus.Delivered)
                    {
                        _store.SetStatus(message.Id, DeliveryStatus.Delivered);
                        delivered++;
                        continue;
                    }

                    if (result.Status == SendStatus.SequenceConflict && _renumber is not null && conflicts < MaxConflictRecoveries)
                    {
                        conflicts++;
                        _renumber(senderId, recipientId, result.PeerLastSequence);
                        conflictHit = true;
                        break;
                    }

                    return delivered;
                }

                if (!conflictHit) return delivered;
            }
        }
        
        finally { _gate.Release(); }
    }
}