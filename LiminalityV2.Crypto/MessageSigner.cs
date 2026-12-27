using LiminalityV2.Core;

namespace LiminalityV2.Crypto;

public static class MessageSigner
{
    public static Message Create(Identity sender, string recipientId, long sequence, string text)
    {
        var unsigned = new Message(
            Guid.NewGuid(),
            sender.UserId,
            recipientId,
            sequence,
            DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
            text,
            Array.Empty<byte>());

        return unsigned with { Signature = sender.Sign(unsigned.GetSignableBytes()) };
    }
    
    public static Message Resign(Identity sender, Message original, long newSequence)
    {
        var updated = original with { Sequence = newSequence, Signature = Array.Empty<byte>() };
        return updated with { Signature = sender.Sign(updated.GetSignableBytes()) };
    }

    public static bool Verify(Message message)
    {
        byte[] publicKey;
        
        try { publicKey = Convert.FromHexString(message.SenderId); }
        catch (FormatException) { return false; }

        if (publicKey.Length != 32) return false;

        return Identity.Verify(publicKey, message.GetSignableBytes(), message.Signature);
    }
}