namespace LiminalityV2.Core;

public interface IOutboxStore
{
    List<Message> GetUnacknowledged(string senderId, string recipientId);
    bool SetStatus(Guid id, DeliveryStatus status);
}