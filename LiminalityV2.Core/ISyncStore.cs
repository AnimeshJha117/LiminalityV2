namespace LiminalityV2.Core;

public interface ISyncStore : IMessageInbox
{
    List<SequenceRange> GetSequenceRanges(string senderId, string recipientId);

    List<Message> GetMessagesInRanges(string senderId, string recipientId, IReadOnlyList<SequenceRange> ranges, int limit);
}