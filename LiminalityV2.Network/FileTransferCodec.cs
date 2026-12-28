using System.Buffers.Binary;
using System.Text.RegularExpressions;
using LiminalityV2.Core;

namespace LiminalityV2.Network;

public sealed record FileRequest(string Sha256, long Size, long Offset);

public static class FileTransferCodec
{
    public const int ChunkSize = 256 * 1024;

    private static readonly Regex HashPattern = new("^[0-9a-f]{64}\\z", RegexOptions.Compiled);

    // Request: kind, 64 ASCII hash bytes, size (Int64 BE), offset (Int64 BE)
    public static byte[] EncodeRequest(FileRequest request)
    {
        ValidateRequest(request);

        var payload = new byte[1 + 64 + 8 + 8];
        payload[0] = WireKind.FileRequest;
        System.Text.Encoding.ASCII.GetBytes(request.Sha256, payload.AsSpan(1, 64));
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(65, 8), request.Size);
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(73, 8), request.Offset);
        return payload;
    }

    public static FileRequest DecodeRequest(byte[] payload)
    {
        if (payload.Length != 81 || payload[0] != WireKind.FileRequest)
            throw new InvalidDataException("Bad file request.");

        var hash = System.Text.Encoding.ASCII.GetString(payload, 1, 64);
        var request = new FileRequest(hash, BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(65, 8)),
            BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(73, 8)));

        ValidateRequest(request);
        return request;
    }

    // Accepted: kind, announced size (Int64 BE)
    public static byte[] EncodeAccepted(long size)
    {
        var payload = new byte[9];
        payload[0] = WireKind.FileAccepted;
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(1), size);
        return payload;
    }

    public static long DecodeAccepted(byte[] payload)
    {
        if (payload.Length != 9 || payload[0] != WireKind.FileAccepted)
            throw new InvalidDataException("Bad file acceptance.");

        return BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(1));
    }

    public static byte[] EncodeRejected() => [WireKind.FileRejected];

    public static bool IsRejected(byte[] payload) => payload.Length == 1 && payload[0] == WireKind.FileRejected;

    // Chunk: kind, offset (Int64 BE), byte count (Int32 BE), bytes
    public static byte[] EncodeChunk(long offset, ReadOnlySpan<byte> data)
    {
        if (offset < 0 || data.Length is < 1 or > ChunkSize)
            throw new ArgumentOutOfRangeException(nameof(data));

        var payload = new byte[13 + data.Length];
        payload[0] = WireKind.FileChunk;
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(1, 8), offset);
        BinaryPrimitives.WriteInt32BigEndian(payload.AsSpan(9, 4), data.Length);
        data.CopyTo(payload.AsSpan(13));
        return payload;
    }

    public static (long Offset, byte[] Data) DecodeChunk(byte[] payload)
    {
        if (payload.Length < 14 || payload[0] != WireKind.FileChunk)
            throw new InvalidDataException("Bad file chunk.");

        var offset = BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(1, 8));
        var count = BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(9, 4));

        if (offset < 0 || count is < 1 or > ChunkSize || payload.Length != 13 + count)
            throw new InvalidDataException("Bad file chunk size.");

        return (offset, payload[13..]);
    }

    public static byte[] EncodeComplete() => [WireKind.FileComplete];
    public static bool IsComplete(byte[] payload) => payload.Length == 1 && payload[0] == WireKind.FileComplete;

    private static void ValidateRequest(FileRequest request)
    {
        if (!HashPattern.IsMatch(request.Sha256))
            throw new InvalidDataException("Bad file hash.");

        if (request.Size < 1 || request.Size > FileAttachment.MaxSize)
            throw new InvalidDataException("Bad file size.");

        if (request.Offset < 0 || request.Offset > request.Size)
            throw new InvalidDataException("Bad file offset.");
    }
}