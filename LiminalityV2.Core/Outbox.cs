namespace LiminalityV2.Core;

public sealed class Outbox
{
    private readonly IOutboxStore _store;
    private readonly IMessageTransport _transport;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Outbox(IOutboxStore store, IMessageTransport transport)
    {
        _store = store;
        _transport = transport;
    }
    
    public async Task<int> FlushAsync(string senderId, string recipientId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var delivered = 0;
            foreach (var message in _store.GetUnacknowledged(senderId, recipientId))
            {
                ct.ThrowIfCancellationRequested();
                _store.SetStatus(message.Id, DeliveryStatus.Sent);

                bool acknowledged;
                try
                {
                    acknowledged = await _transport.SendAsync(message, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    acknowledged = false;
                }

                if (!acknowledged) break;

                _store.SetStatus(message.Id, DeliveryStatus.Delivered);
                delivered++;
            }
            
            return delivered;
        }
        finally { _gate.Release(); }
    }
}