using System.Security.Cryptography;
using System.Text.RegularExpressions;
using LiminalityV2.Core;

namespace LiminalityV2.Storage;

public sealed record StoredFile(string Sha256, long Size);

// Files are stored under their SHA-256 hash: identical content is stored once and a file only counts as present when its hash has been verified
public sealed class FileStore : IFileTransferStore
{
    internal const int BufferSize = 1024 * 1024;
    private static readonly Regex HashPattern = new("^[0-9a-f]{64}\\z", RegexOptions.Compiled);
    private readonly string _objects;
    private readonly string _partial;
    
    Stream IFileTransferStore.OpenRead(string sha256) => OpenRead(sha256);

    async Task<IPartialFile> IFileTransferStore.OpenPartialAsync(string sha256, long expectedSize, CancellationToken ct) => await OpenPartialAsync(sha256, expectedSize, ct);

    public FileStore(string rootDirectory)
    {
        _objects = Path.Combine(rootDirectory, "objects");
        _partial = Path.Combine(rootDirectory, "partial");
        Directory.CreateDirectory(_objects);
        Directory.CreateDirectory(_partial);
    }

    public bool Contains(string sha256) => File.Exists(PathFor(sha256));

    public string? GetStoredPath(string sha256)
    {
        var path = PathFor(sha256);
        return File.Exists(path) ? path : null;
    }
    
    public long? GetSize(string sha256)
    {
        var info = new FileInfo(PathFor(sha256));
        return info.Exists ? info.Length : null;
    }

    public FileStream OpenRead(string sha256)
    {
        var path = PathFor(sha256);

        if (!File.Exists(path))
            throw new FileNotFoundException("Stored file was not found.", path);

        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
    }
    
    // Copies a stream into the store while hashing it. If the same content is already stored, the new copy is dropped.
    public async Task<StoredFile> ImportAsync(Stream source, CancellationToken ct = default)
    {
        var temp = Path.Combine(_partial, $"import-{Guid.NewGuid():N}.tmp");
        try
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long size = 0;

            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    hasher.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    size += read;
                }
            }

            var hash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            Place(temp, hash);
            return new StoredFile(hash, size);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp); // moved on success, still here on failure or duplicate
        }
    }

    public async Task<StoredFile> ImportFileAsync(string path, CancellationToken ct = default)
    {
        await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
            BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await ImportAsync(source, ct);
    }

    // Re-reads a stored file and checks it still matches its name (detects a damaged copy).
    public async Task<bool> VerifyAsync(string sha256, CancellationToken ct = default)
    {
        if (!Contains(sha256)) return false;

        await using var stream = OpenRead(sha256);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash).ToLowerInvariant() == sha256;
    }

    public long PartialLength(string sha256)
    {
        var info = new FileInfo(PartialPathFor(sha256));
        return info.Exists ? info.Length : 0;
    }

    public void DiscardPartial(string sha256)
    {
        var path = PartialPathFor(sha256);
        if (File.Exists(path)) File.Delete(path);
    }

    // Opens (or continues) a download. `expectedSize` and `sha256` come from the manifest.
    public Task<PartialFile> OpenPartialAsync(string sha256, long expectedSize, CancellationToken ct = default) => PartialFile.OpenAsync(this, sha256, expectedSize, PartialPathFor(sha256), ct);

    // Moves a finished temp file into the store, unless identical content is already there.
    internal void Place(string temp, string sha256)
    {
        var target = PathFor(sha256);
        if (File.Exists(target)) return;

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        try
        {
            File.Move(temp, target);
        }
        catch (IOException) when (File.Exists(target))
        {
            // nothing to do
        }
    }

    // The hash is the only thing that ever becomes part of a path, and it is checked first, so a hostile name or hash can never point outside the store.
    private string PathFor(string sha256)
    {
        RequireHash(sha256);
        return Path.Combine(_objects, sha256[..2], sha256);
    }

    private string PartialPathFor(string sha256)
    {
        RequireHash(sha256);
        return Path.Combine(_partial, sha256 + ".part");
    }

    private static void RequireHash(string sha256)
    {
        if (sha256 is null || !HashPattern.IsMatch(sha256))
            throw new ArgumentException("Not a lower-case SHA-256 hash.", nameof(sha256));
    }
}