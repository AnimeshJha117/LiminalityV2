using System.Buffers.Binary;
using LiminalityV2.Core;
using LiminalityV2.Network;

namespace LiminalityV2.Network.Tests;

public class FileTransferCodecTests
{
    private static readonly string Hash = new('a', 64);

    private static byte[] ValidRequest(long size = 1000, long offset = 0) =>
        FileTransferCodec.EncodeRequest(new FileRequest(Hash, size, offset));

    [Fact]
    public void A_request_survives_a_round_trip()
    {
        var decoded = FileTransferCodec.DecodeRequest(ValidRequest(1000, 400));

        Assert.Equal(new FileRequest(Hash, 1000, 400), decoded);
    }

    [Fact]
    public void A_request_may_resume_at_the_very_end()
    {
        Assert.Equal(1000, FileTransferCodec.DecodeRequest(ValidRequest(1000, 1000)).Offset);
    }

    [Fact]
    public void Bad_requests_are_refused_when_encoding()
    {
        Assert.Throws<InvalidDataException>(() => FileTransferCodec.EncodeRequest(new FileRequest(Hash, 0, 0)));
        Assert.Throws<InvalidDataException>(() => FileTransferCodec.EncodeRequest(new FileRequest(Hash, 10, 11)));
        Assert.Throws<InvalidDataException>(() => FileTransferCodec.EncodeRequest(new FileRequest(Hash, 10, -1)));
        Assert.Throws<InvalidDataException>(() =>
            FileTransferCodec.EncodeRequest(new FileRequest(Hash, FileAttachment.MaxSize + 1, 0)));
        Assert.Throws<InvalidDataException>(() =>
            FileTransferCodec.EncodeRequest(new FileRequest(new string('A', 64), 10, 0)));
    }

    [Fact]
    public void Tampered_requests_are_refused_when_decoding()
    {
        var upperCase = ValidRequest();
        upperCase[1] = (byte)'A';
        Assert.Throws<InvalidDataException>(() => FileTransferCodec.DecodeRequest(upperCase));

        var zeroSize = ValidRequest();
        BinaryPrimitives.WriteInt64BigEndian(zeroSize.AsSpan(65, 8), 0);
        Assert.Throws<InvalidDataException>(() => FileTransferCodec.DecodeRequest(zeroSize));

        var offsetPastEnd = ValidRequest();
        BinaryPrimitives.WriteInt64BigEndian(offsetPastEnd.AsSpan(73, 8), 5000);
        Assert.Throws<InvalidDataException>(() => FileTransferCodec.DecodeRequest(offsetPastEnd));

        var wrongKind = ValidRequest();
        wrongKind[0] = WireKind.Message;
        Assert.Throws<InvalidDataException>(() => FileTransferCodec.DecodeRequest(wrongKind));

        Assert.Throws<InvalidDataException>(() => FileTransferCodec.DecodeRequest(ValidRequest()[..80]));
    }

    [Fact]
    public void A_chunk_survives_a_round_trip_up_to_the_maximum_size()
    {
        var data = new byte[FileTransferCodec.ChunkSize];
        new Random(1).NextBytes(data);

        var (offset, decoded) = FileTransferCodec.DecodeChunk(FileTransferCodec.EncodeChunk(12345, data));

        Assert.Equal(12345, offset);
        Assert.Equal(data, decoded);
    }

    [Fact]
    public void Chunks_outside_the_size_limits_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FileTransferCodec.EncodeChunk(0, ReadOnlySpan<byte>.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => FileTransferCodec.EncodeChunk(0, new byte[FileTransferCodec.ChunkSize + 1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => FileTransferCodec.EncodeChunk(-1, new byte[10]));

        var lying = FileTransferCodec.EncodeChunk(0, new byte[10]);
        BinaryPrimitives.WriteInt32BigEndian(lying.AsSpan(9, 4), 11); // says 11 bytes, carries 10
        Assert.Throws<InvalidDataException>(() => FileTransferCodec.DecodeChunk(lying));

        var huge = FileTransferCodec.EncodeChunk(0, new byte[10]);
        BinaryPrimitives.WriteInt32BigEndian(huge.AsSpan(9, 4), FileTransferCodec.ChunkSize + 1);
        Assert.Throws<InvalidDataException>(() => FileTransferCodec.DecodeChunk(huge));
    }

    [Fact]
    public void Accepted_and_the_markers_round_trip()
    {
        Assert.Equal(4242, FileTransferCodec.DecodeAccepted(FileTransferCodec.EncodeAccepted(4242)));
        Assert.True(FileTransferCodec.IsRejected(FileTransferCodec.EncodeRejected()));
        Assert.True(FileTransferCodec.IsComplete(FileTransferCodec.EncodeComplete()));
        Assert.False(FileTransferCodec.IsComplete(FileTransferCodec.EncodeRejected()));
        Assert.Throws<InvalidDataException>(() => FileTransferCodec.DecodeAccepted(new byte[] { WireKind.FileAccepted, 1 }));
    }
}