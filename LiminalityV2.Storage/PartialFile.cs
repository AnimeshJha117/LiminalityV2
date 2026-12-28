using System.Security.Cryptography;
using LiminalityV2.Core;

namespace LiminalityV2.Storage;

// An unfinished download. Data is appended as it arrives, and the whole file is only accepted into the store once its SHA-256 matches.
public sealed class PartialFile : IPartialFile
{
    private readonly FileStore _store;
    private readonly string _path;
    private readonly FileStream _stream;
    private readonly IncrementalHash _hasher;
    private bool _disposed;

    public string Sha256 { get; }
    public long ExpectedSize { get; }
    public long Length { get; private set; } // bytes held so far: where the next piece starts

    private PartialFile(FileStore store, string sha256, long expectedSize, string path,
        FileStream stream, IncrementalHash hasher, long length)
    {
        _store = store;
        Sha256 = sha256;
        ExpectedSize = expectedSize;
        _path = path;
        _stream = stream;
        _hasher = hasher;
        Length = length;
    }

    internal static async Task<PartialFile> OpenAsync(FileStore store, string sha256, long expectedSize,
        string path, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(expectedSize, 1L);

        // A leftover longer than the whole file cannot belong to it.
        var existing = new FileInfo(path);
        if (existing.Exists && existing.Length > expectedSize) existing.Delete();

        var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, FileStore.BufferSize, FileOptions.Asynchronous);
        var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            // Resuming: feed what is already on disk into the hash, so the final check covers all of it.
            var buffer = new byte[FileStore.BufferSize];
            long length = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                hasher.AppendData(buffer, 0, read);
                length += read;
            }
            return new PartialFile(store, sha256, expectedSize, path, stream, hasher, length);
        }
        catch
        {
            stream.Dispose();
            hasher.Dispose();
            throw;
        }
    }

    public async ValueTask AppendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        if (Length + data.Length > ExpectedSize)
            throw new InvalidDataException("More data than announced.");

        _hasher.AppendData(data.Span);
        await _stream.WriteAsync(data, ct);
        Length += data.Length;
    }

    // True when the whole file arrived and its hash matches: it is then in the store.
    // On a mismatch the partial file is deleted, so the next attempt starts clean.
    public async Task<bool> CompleteAsync(CancellationToken ct = default)
    {
        if (Length != ExpectedSize)
            throw new InvalidOperationException("The file is not complete yet.");

        await _stream.FlushAsync(ct);
        var matches = Convert.ToHexString(_hasher.GetHashAndReset()).ToLowerInvariant() == Sha256;

        Dispose(); // release the file before moving or deleting it
        if (matches) _store.Place(_path, Sha256);
        if (File.Exists(_path)) File.Delete(_path); // gone after a move, left over after a duplicate or a mismatch
        return matches;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stream.Dispose();
        _hasher.Dispose();
    }
}