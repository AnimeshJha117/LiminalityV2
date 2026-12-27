namespace LiminalityV2.Core;

public interface IMessageInbox
{
    bool Contains(Guid id);
    bool Add(Message message, DeliveryStatus status);
    long GetLastSequence(string senderId, string recipientId);
}