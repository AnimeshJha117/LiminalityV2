using System.Security.Cryptography;
using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Network;
using LiminalityV2.Storage;

namespace LiminalityV2.Network.Tests;

public sealed class FileTransferTests : IDisposable
{
    private sealed class FakeCatalog : ISharedFileCatalog
    {
        private readonly HashSet<(string Peer, string Hash, long Size)> _shared = new();
        public void Share(string peer, string hash, long size) => _shared.Add((peer, hash, size));
        public bool IsSharedWith(string localUserId, string peerId, string sha256, long size) => _shared.Contains((peerId, sha256, size));
    }

    private sealed class Recorder : IProgress<long>
    {
        public List<long> Values { get; } = new();
        public void Report(long value) => Values.Add(value);
    }

    private sealed class Node
    {
        public Identity Identity { get; } = Identity.Create();
        public string Root { get; }
        public FileStore Store { get; }
        public FakeCatalog Catalog { get; } = new();
        public FileTransferService Service { get; }
        public string Id => Identity.UserId;

        public Node(string root, TimeSpan? idleTimeout)
        {
            Root = root;
            Store = new FileStore(root);
            Service = new FileTransferService(Identity.UserId, Store, Catalog, idleTimeout);
        }
    }

    private readonly List<string> _roots = new();
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(30));
    private CancellationToken Ct => _cts.Token;

    private Node NewNode(TimeSpan? idleTimeout = null)
    {
        var root = Path.Combine(Path.GetTempPath(), $"transfer-{Guid.NewGuid():N}");
        _roots.Add(root);
        return new Node(root, idleTimeout);
    }

    private static byte[] RandomBytes(int length) => RandomNumberGenerator.GetBytes(length);
    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static async Task<byte[]> ReadAll(Stream stream)
    {
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }

    // The sender imports a file and shares it with the receiver.
    private async Task<StoredFile> ShareAsync(Node sender, Node receiver, byte[] data)
    {
        var stored = await sender.Store.ImportAsync(new MemoryStream(data), Ct);
        sender.Catalog.Share(receiver.Id, stored.Sha256, stored.Size);
        return stored;
    }

    // One download, wired together the way the listener does it.
    private async Task<FileTransferResult> DownloadAsync(Node receiver, Node sender, string hash, long size,
        IProgress<long>? progress = null)
    {
        var (receiverChannel, senderChannel) = await TestChannels.ConnectAsync(receiver.Identity, sender.Identity, Ct);
        using (receiverChannel)
        using (senderChannel)
        {
            var serving = Task.Run(async () =>
            {
                var request = await senderChannel.ReceiveAsync(Ct);
                await sender.Service.ServeRequestAsync(senderChannel, request, senderChannel.PeerId, Ct);
            }, Ct);

            var result = await receiver.Service.DownloadAsync(receiverChannel, hash, size, progress, Ct);
            await serving;
            return result;
        }
    }

    // A sender that follows a script, for testing how the downloader copes with a dishonest one.
    private async Task<Exception?> DownloadFromScriptAsync(Node receiver, string hash, long size,
        Func<SecureChannel, CancellationToken, Task> script)
    {
        var fake = Identity.Create();
        var (receiverChannel, fakeChannel) = await TestChannels.ConnectAsync(receiver.Identity, fake, Ct);
        using var scriptCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using (receiverChannel)
        using (fakeChannel)
        {
            var scripted = Task.Run(async () =>
            {
                await fakeChannel.ReceiveAsync(scriptCts.Token); // the request
                await script(fakeChannel, scriptCts.Token);
            }, Ct);

            try
            {
                await receiver.Service.DownloadAsync(receiverChannel, hash, size, null, Ct);
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
            finally
            {
                scriptCts.Cancel();
                try { await scripted; } catch (Exception) { /* the script may fail once the client hangs up */ }
            }
        }
    }

    [Fact]
    public async Task A_shared_file_arrives_intact_and_progress_is_reported()
    {
        var alice = NewNode();
        var bob = NewNode();
        var data = RandomBytes(3_000_000); // many chunks
        var stored = await ShareAsync(alice, bob, data);
        var progress = new Recorder();

        var result = await DownloadAsync(bob, alice, stored.Sha256, stored.Size, progress);

        Assert.Equal(FileTransferResult.Completed, result);
        Assert.True(bob.Store.Contains(stored.Sha256));
        await using var read = bob.Store.OpenRead(stored.Sha256);
        Assert.Equal(data, await ReadAll(read));

        Assert.Equal(0, progress.Values.First());
        Assert.Equal(data.Length, progress.Values.Last());
        Assert.Equal(progress.Values.OrderBy(v => v), progress.Values); // never goes backwards
    }

    [Fact]
    public async Task An_interrupted_download_continues_from_what_is_already_on_disk()
    {
        var alice = NewNode();
        var bob = NewNode();
        var data = RandomBytes(2_000_000);
        var stored = await ShareAsync(alice, bob, data);

        using (var partial = await bob.Store.OpenPartialAsync(stored.Sha256, stored.Size, Ct))
            await partial.AppendAsync(data.AsMemory(0, 900_000), Ct);

        var progress = new Recorder();
        var result = await DownloadAsync(bob, alice, stored.Sha256, stored.Size, progress);

        Assert.Equal(FileTransferResult.Completed, result);
        Assert.Equal(900_000, progress.Values.First()); // it started where it stopped, not at zero
        await using var read = bob.Store.OpenRead(stored.Sha256);
        Assert.Equal(data, await ReadAll(read));
    }

    [Fact]
    public async Task A_file_that_was_never_shared_with_the_requester_is_refused()
    {
        var alice = NewNode();
        var bob = NewNode();
        var stored = await alice.Store.ImportAsync(new MemoryStream(RandomBytes(10_000)), Ct); // stored, not shared

        var result = await DownloadAsync(bob, alice, stored.Sha256, stored.Size);

        Assert.Equal(FileTransferResult.Rejected, result);
        Assert.False(bob.Store.Contains(stored.Sha256));
    }

    [Fact]
    public async Task A_request_with_the_wrong_size_is_refused()
    {
        var alice = NewNode();
        var bob = NewNode();
        var stored = await ShareAsync(alice, bob, RandomBytes(10_000));

        var result = await DownloadAsync(bob, alice, stored.Sha256, stored.Size + 1);

        Assert.Equal(FileTransferResult.Rejected, result);
    }

    [Fact]
    public async Task A_shared_file_the_sender_no_longer_has_is_refused()
    {
        var alice = NewNode();
        var bob = NewNode();
        var hash = Sha(RandomBytes(10));
        alice.Catalog.Share(bob.Id, hash, 1000); // the manifest exists, but the file doesn't

        var result = await DownloadAsync(bob, alice, hash, 1000);

        Assert.Equal(FileTransferResult.Rejected, result);
    }

    [Fact]
    public async Task A_damaged_source_file_is_detected_and_discarded()
    {
        var alice = NewNode();
        var bob = NewNode();
        var stored = await ShareAsync(alice, bob, RandomBytes(500_000));

        var path = Directory.GetFiles(Path.Combine(alice.Root, "objects"), "*", SearchOption.AllDirectories).Single();
        var bytes = await File.ReadAllBytesAsync(path, Ct);
        bytes[100] ^= 0xFF;
        await File.WriteAllBytesAsync(path, bytes, Ct);

        var result = await DownloadAsync(bob, alice, stored.Sha256, stored.Size);

        Assert.Equal(FileTransferResult.Corrupted, result);
        Assert.False(bob.Store.Contains(stored.Sha256));
        Assert.Equal(0, bob.Store.PartialLength(stored.Sha256)); // next attempt starts clean
    }

    [Fact]
    public async Task A_sender_sending_more_than_it_announced_is_refused()
    {
        var bob = NewNode();
        var hash = Sha(RandomBytes(10));

        var error = await DownloadFromScriptAsync(bob, hash, 100, async (channel, ct) =>
        {
            await channel.SendAsync(FileTransferCodec.EncodeAccepted(100), ct);
            await channel.SendAsync(FileTransferCodec.EncodeChunk(0, new byte[200]), ct);
        });

        Assert.IsType<InvalidDataException>(error);
        Assert.False(bob.Store.Contains(hash));
    }

    [Fact]
    public async Task A_sender_announcing_a_different_size_is_refused()
    {
        var bob = NewNode();

        var error = await DownloadFromScriptAsync(bob, Sha(RandomBytes(10)), 100, async (channel, ct) =>
            await channel.SendAsync(FileTransferCodec.EncodeAccepted(99), ct));

        Assert.IsType<InvalidDataException>(error);
    }

    [Fact]
    public async Task A_sender_that_ends_early_is_refused()
    {
        var bob = NewNode();

        var error = await DownloadFromScriptAsync(bob, Sha(RandomBytes(10)), 100, async (channel, ct) =>
        {
            await channel.SendAsync(FileTransferCodec.EncodeAccepted(100), ct);
            await channel.SendAsync(FileTransferCodec.EncodeComplete(), ct);
        });

        Assert.IsType<InvalidDataException>(error);
    }

    [Fact]
    public async Task A_chunk_at_the_wrong_offset_is_refused()
    {
        var bob = NewNode();

        var error = await DownloadFromScriptAsync(bob, Sha(RandomBytes(10)), 100, async (channel, ct) =>
        {
            await channel.SendAsync(FileTransferCodec.EncodeAccepted(100), ct);
            await channel.SendAsync(FileTransferCodec.EncodeChunk(10, new byte[10]), ct); // should start at 0
        });

        Assert.IsType<InvalidDataException>(error);
    }

    [Fact]
    public async Task A_sender_that_goes_silent_ends_the_download_instead_of_hanging()
    {
        var bob = NewNode(idleTimeout: TimeSpan.FromMilliseconds(400));

        var error = await DownloadFromScriptAsync(bob, Sha(RandomBytes(10)), 100, async (channel, ct) =>
        {
            await channel.SendAsync(FileTransferCodec.EncodeAccepted(100), ct);
            await Task.Delay(Timeout.Infinite, ct); // never sends anything else
        });

        Assert.IsType<TimeoutException>(error);
    }

    public void Dispose()
    {
        _cts.Dispose();
        foreach (var root in _roots)
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}