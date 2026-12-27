namespace LiminalityV2.Core;

public interface IMessageTransport
{
    Task<SendResult> SendAsync(Message message, CancellationToken ct = default);
}