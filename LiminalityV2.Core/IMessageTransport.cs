namespace LiminalityV2.Core;

public interface IMessageTransport
{
    // Returns true only if the peer acknowledged receipt.
    Task<bool> SendAsync(Message message, CancellationToken ct = default);
}