namespace LiminalityV2.Core;

public enum SendStatus
{
    Delivered,        // accepted or duplicate on peer
    RetryLater,       // offline, timeout, dropped, or generic rejection
    SequenceConflict  // valid message, but peer already has another message at this sequence
}

public readonly record struct SendResult(SendStatus Status, long PeerLastSequence = 0)
{
    public static readonly SendResult Delivered = new(SendStatus.Delivered);
    public static readonly SendResult RetryLater = new(SendStatus.RetryLater);
    public static SendResult Conflict(long peerLastSequence) => new(SendStatus.SequenceConflict, peerLastSequence);
}