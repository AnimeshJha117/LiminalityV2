using System.Text;

namespace LiminalityV2.Core;

public enum DeliveryStatus
{
    Pending,
    Sent,
    Delivered
}

public sealed record Message(
    Guid Id,
    string SenderId,
    string RecipientId,
    long Sequence,
    DateTimeOffset SentAt,
    string Text,
    byte[] Signature)
{
    // The exact bytes that get signed. Signature is excluded on purpose.
    public byte[] GetSignableBytes()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);

        writer.Write(Id.ToByteArray());
        writer.Write(SenderId);
        writer.Write(RecipientId);
        writer.Write(Sequence);
        writer.Write(SentAt.ToUnixTimeMilliseconds());
        writer.Write(Text);
        writer.Flush();

        return stream.ToArray();
    }
}