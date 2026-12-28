using LiminalityV2.Core;

namespace LiminalityV2.Network;

public enum FileTransferResult
{
    Completed,  // the whole file arrived and its hash matched: it is in the store
    Rejected,   // the sender doesn't have it, or never shared it with us
    Corrupted   // everything arrived but the hash didn't match: the partial copy was deleted
}

public sealed class FileTransferService
{
    // No data for this long means the connection is dead or the other side stopped.
    // The clock restarts after every chunk, so a slow but steady transfer is never cut off.
    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(60);

    private readonly string _localUserId;
    private readonly IFileTransferStore _files;
    private readonly ISharedFileCatalog _shares;
    private readonly TimeSpan _idleTimeout;

    public FileTransferService(string localUserId, IFileTransferStore files, ISharedFileCatalog shares, TimeSpan? idleTimeout = null)
    {
        _localUserId = localUserId;
        _files = files;
        _shares = shares;
        _idleTimeout = idleTimeout ?? DefaultIdleTimeout;
    }

    // Called by the downloader on a channel it has already connected and authenticated.
    // False means the sender rejected the request or the final hash did not match.
    // Called by the downloader on a channel it has already connected and authenticated.
    // `progress` receives the number of bytes held so far (starting at the resume point).
    public async Task<FileTransferResult> DownloadAsync(SecureChannel channel, string sha256, long size, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        try
        {
            return await DownloadCoreAsync(channel, sha256, size, progress, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The other side stopped sending data.");
        }
    }

    private async Task<FileTransferResult> DownloadCoreAsync(SecureChannel channel, string sha256, long size, IProgress<long>? progress, CancellationToken ct)
    {
        using var partial = await _files.OpenPartialAsync(sha256, size, ct);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(_idleTimeout);

        progress?.Report(partial.Length); // a resumed download starts part-way

        await channel.SendAsync(FileTransferCodec.EncodeRequest(new FileRequest(sha256, size, partial.Length)), idle.Token);

        var response = await channel.ReceiveAsync(idle.Token);
        if (FileTransferCodec.IsRejected(response))
            return FileTransferResult.Rejected;

        if (FileTransferCodec.DecodeAccepted(response) != size)
            throw new InvalidDataException("Sender announced a different file size.");

        while (true)
        {
            var payload = await channel.ReceiveAsync(idle.Token);
            idle.CancelAfter(_idleTimeout); // data is flowing: restart the clock

            if (FileTransferCodec.IsComplete(payload))
            {
                if (partial.Length != size)
                    throw new InvalidDataException("File ended before its announced size.");

                var matched = await partial.CompleteAsync(ct);
                if (matched) progress?.Report(size);
                return matched ? FileTransferResult.Completed : FileTransferResult.Corrupted;
            }

            var (offset, data) = FileTransferCodec.DecodeChunk(payload);
            if (offset != partial.Length || data.LongLength > size - partial.Length)
                throw new InvalidDataException("Unexpected file chunk offset or size.");

            await partial.AppendAsync(data, ct);
            progress?.Report(partial.Length);
        }
    }

    // Called by the listener after authentication and contact allow-list checks.
    // Called by the listener after authentication and contact allow-list checks.
    public async Task ServeRequestAsync(SecureChannel channel, byte[] payload, string peerId, CancellationToken ct = default)
    {
        var request = FileTransferCodec.DecodeRequest(payload);

        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(_idleTimeout);

        if (!_shares.IsSharedWith(_localUserId, peerId, request.Sha256, request.Size) ||
            _files.GetSize(request.Sha256) != request.Size)
        {
            await channel.SendAsync(FileTransferCodec.EncodeRejected(), idle.Token);
            return;
        }

        await channel.SendAsync(FileTransferCodec.EncodeAccepted(request.Size), idle.Token);

        await using var source = _files.OpenRead(request.Sha256);
        if (!source.CanSeek)
            throw new InvalidDataException("Stored file stream cannot seek.");

        source.Seek(request.Offset, SeekOrigin.Begin);

        var offset = request.Offset;
        var buffer = new byte[FileTransferCodec.ChunkSize];

        while (offset < request.Size)
        {
            var count = (int)Math.Min(buffer.Length, request.Size - offset);
            await source.ReadExactlyAsync(buffer.AsMemory(0, count), ct);

            // If the receiver stops reading, this send blocks and the idle clock ends the transfer.
            await channel.SendAsync(FileTransferCodec.EncodeChunk(offset, buffer.AsSpan(0, count)), idle.Token);
            idle.CancelAfter(_idleTimeout);

            offset += count;
        }

        await channel.SendAsync(FileTransferCodec.EncodeComplete(), idle.Token);
    }
}