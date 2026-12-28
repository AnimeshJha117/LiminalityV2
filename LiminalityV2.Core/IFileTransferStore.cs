namespace LiminalityV2.Core;

public interface IPartialFile : IDisposable
{
    long Length { get; }
    ValueTask AppendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default);
    Task<bool> CompleteAsync(CancellationToken ct = default);
}

public interface IFileTransferStore
{
    long? GetSize(string sha256);
    Stream OpenRead(string sha256);
    Task<IPartialFile> OpenPartialAsync(string sha256, long expectedSize, CancellationToken ct = default);
}