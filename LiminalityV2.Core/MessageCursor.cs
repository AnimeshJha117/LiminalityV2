namespace LiminalityV2.Core;

public sealed record MessageCursor(DateTimeOffset SentAt, string SenderId, long Sequence)
{
    public long SentAtUnixMs => SentAt.ToUnixTimeMilliseconds();
    public static MessageCursor FromMessage(Message message) => new(message.SentAt, message.SenderId, message.Sequence);
}

public sealed record MessageSearchHit(
    Guid Id,
    MessageCursor Cursor,
    string SenderId,
    MessageKind Kind,
    string Text);

public sealed record MessageSearchResult(IReadOnlyList<MessageSearchHit> Hits, bool HasMore);

public enum PageDirection
{
    Older,
    Newer
}

public sealed record MessageWindowResult(
    IReadOnlyList<Message> Messages,
    bool HasOlder,
    bool HasNewer,
    bool TargetFound);