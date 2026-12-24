using System.Text;
using LiminalityV2.Core;

namespace LiminalityV2.Network;

// Which sequence numbers exist in each direction of conversation.
// "Initiator" is whoever opened the connection, so both sides read it the same way.
public sealed record SyncView(IReadOnlyList<SequenceRange> SentByInitiator, IReadOnlyList<SequenceRange> SentByResponder);

public static class SyncCodec
{
    private const int MaxBatchMessages = 1000;

    // Used for Hello, State and Fetch
    public static byte[] EncodeView(byte kind, SyncView view)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(kind);
        WriteRanges(writer, view.SentByInitiator);
        WriteRanges(writer, view.SentByResponder);
        writer.Flush();
        return stream.ToArray();
    }

    // Throws on malformed or invalid input. The caller treats that as a bad peer.
    public static SyncView DecodeView(byte[] payload, byte expectedKind)
    {
        using var stream = new MemoryStream(payload);
        using var reader = new BinaryReader(stream, Encoding.UTF8);
        if (reader.ReadByte() != expectedKind)
            throw new InvalidDataException("Unexpected frame.");

        var view = new SyncView(ReadRanges(reader), ReadRanges(reader));
        if (stream.Position != stream.Length)
            throw new InvalidDataException("Unexpected extra bytes.");
        
        return view;
    }

    public static byte[] EncodeBatch(IReadOnlyList<byte[]> encodedMessages)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(WireKind.Batch);
        writer.Write(encodedMessages.Count);
        foreach (var bytes in encodedMessages)
        {
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }
        writer.Flush();
        return stream.ToArray();
    }

    public static List<Message> DecodeBatch(byte[] payload)
    {
        using var stream = new MemoryStream(payload);
        using var reader = new BinaryReader(stream, Encoding.UTF8);
        if (reader.ReadByte() != WireKind.Batch)
            throw new InvalidDataException("Unexpected frame.");

        var count = reader.ReadInt32();
        if (count < 0 || count > MaxBatchMessages)
            throw new InvalidDataException("Bad batch size.");

        var messages = new List<Message>(count);
        for (var i = 0; i < count; i++)
        {
            var length = reader.ReadInt32();
            if (length <= 0 || length > Framing.MaxFrameSize)
                throw new InvalidDataException("Bad message size.");

            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new InvalidDataException("Truncated message.");
            messages.Add(MessageCodec.Decode(bytes));
        }
        return messages;
    }

    private static void WriteRanges(BinaryWriter writer, IReadOnlyList<SequenceRange> ranges)
    {
        writer.Write(ranges.Count);
        foreach (var range in ranges)
        {
            writer.Write(range.From);
            writer.Write(range.To);
        }
    }

    private static List<SequenceRange> ReadRanges(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        if (count < 0 || count > 10_000) throw new InvalidDataException("Bad range count.");

        var ranges = new List<SequenceRange>(count);
        for (var i = 0; i < count; i++)
            ranges.Add(new SequenceRange(reader.ReadInt64(), reader.ReadInt64()));
        
        if (!SequenceRanges.IsValid(ranges)) throw new InvalidDataException("Invalid ranges.");
        return ranges;
    }
}