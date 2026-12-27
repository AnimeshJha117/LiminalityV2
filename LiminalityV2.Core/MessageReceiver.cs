namespace LiminalityV2.Core;

public sealed class MessageReceiver
{
    private readonly string _myUserId;
    private readonly IMessageVerifier _verifier;
    private readonly IMessageInbox _inbox;

    public MessageReceiver(string myUserId, IMessageVerifier verifier, IMessageInbox inbox)
    {
        _myUserId = myUserId;
        _verifier = verifier;
        _inbox = inbox;
    }

    public ReceiveResult Receive(Message message)
    {
        if (message.RecipientId != _myUserId) return ReceiveResult.Rejected;
        if (!_verifier.Verify(message)) return ReceiveResult.Rejected;
        if (_inbox.Contains(message.Id)) return ReceiveResult.Duplicate;

        if (_inbox.Add(message, DeliveryStatus.Delivered))
            return ReceiveResult.Accepted;

        // Re-check in case the exact same message arrived concurrently.
        return _inbox.Contains(message.Id) ? ReceiveResult.Duplicate : ReceiveResult.SequenceConflict;
    }

    public long GetLastSequence(string senderId) => _inbox.GetLastSequence(senderId, _myUserId);
}