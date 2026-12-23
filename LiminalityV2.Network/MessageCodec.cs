using System.Text;
using LiminalityV2.Core;

namespace LiminalityV2.Network;

public static class MessageCodec
{
    public static byte[] Encode(Message message)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);

        writer.Write(message.Id.ToByteArray());
        writer.Write(message.SenderId);
        writer.Write(message.RecipientId);
        writer.Write(message.Sequence);
        writer.Write(message.SentAt.ToUnixTimeMilliseconds());
        writer.Write(message.Text);
        writer.Write(message.Signature.Length);
        writer.Write(message.Signature);
        writer.Flush();

        return stream.ToArray();
    }
    
    public static Message Decode(byte[] data)
    {
        using var stream = new MemoryStream(data);
        using var reader = new BinaryReader(stream, Encoding.UTF8);

        var id = new Guid(reader.ReadBytes(16));
        var senderId = reader.ReadString();
        var recipientId = reader.ReadString();
        var sequence = reader.ReadInt64();
        var sentAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.ReadInt64());
        var text = reader.ReadString();

        var signatureLength = reader.ReadInt32();
        if (signatureLength < 0 || signatureLength > 128)
            throw new InvalidDataException("Bad signature length.");
        var signature = reader.ReadBytes(signatureLength);

        return new Message(id, senderId, recipientId, sequence, sentAt, text, signature);
    }
}