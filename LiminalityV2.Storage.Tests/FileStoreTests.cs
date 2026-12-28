using System.Security.Cryptography;
using LiminalityV2.Storage;

namespace LiminalityV2.Storage.Tests;

public sealed class FileStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"filestore-{Guid.NewGuid():N}");
    private readonly FileStore _store;

    public FileStoreTests() => _store = new FileStore(_root);

    private static byte[] RandomBytes(int length) => RandomNumberGenerator.GetBytes(length);
    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private int ObjectCount() =>
        Directory.GetFiles(Path.Combine(_root, "objects"), "*", SearchOption.AllDirectories).Length;

    private int PartialCount() => Directory.GetFiles(Path.Combine(_root, "partial")).Length;

    private static async Task<byte[]> ReadAll(Stream stream)
    {
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }

    [Fact]
    public async Task Import_stores_the_bytes_under_their_hash()
    {
        var data = RandomBytes(3_500_000); // larger than the internal buffer

        var stored = await _store.ImportAsync(new MemoryStream(data));

        Assert.Equal(Sha(data), stored.Sha256);
        Assert.Equal(data.Length, stored.Size);
        Assert.True(_store.Contains(stored.Sha256));
        Assert.Equal(data.Length, _store.GetSize(stored.Sha256));
        await using var read = _store.OpenRead(stored.Sha256);
        Assert.Equal(data, await ReadAll(read));
        Assert.Equal(0, PartialCount()); // no temp files left behind
    }

    [Fact]
    public async Task The_same_content_is_stored_once_whatever_it_was_called()
    {
        var data = RandomBytes(50_000);

        var first = await _store.ImportAsync(new MemoryStream(data));
        var second = await _store.ImportAsync(new MemoryStream(data));

        Assert.Equal(first, second);
        Assert.Equal(1, ObjectCount());
        Assert.Equal(0, PartialCount());
    }

    [Fact]
    public async Task Different_content_gets_different_hashes()
    {
        var a = await _store.ImportAsync(new MemoryStream(RandomBytes(1000)));
        var b = await _store.ImportAsync(new MemoryStream(RandomBytes(1000)));

        Assert.NotEqual(a.Sha256, b.Sha256);
        Assert.Equal(2, ObjectCount());
    }

    [Fact]
    public async Task A_file_on_disk_can_be_imported_by_path()
    {
        var data = RandomBytes(20_000);
        var path = Path.Combine(_root, "source.bin");
        await File.WriteAllBytesAsync(path, data);

        var stored = await _store.ImportFileAsync(path);

        Assert.Equal(Sha(data), stored.Sha256);
    }

    [Theory]
    [InlineData("")]
    [InlineData("../../evil")]
    [InlineData("..\\..\\evil")]
    [InlineData("abc")]
    public void Anything_that_is_not_a_hash_is_refused_before_touching_the_disk(string hash)
    {
        Assert.Throws<ArgumentException>(() => _store.Contains(hash));
        Assert.Throws<ArgumentException>(() => _store.OpenRead(hash));
    }

    [Fact]
    public void Upper_case_and_non_hex_hashes_are_refused()
    {
        Assert.Throws<ArgumentException>(() => _store.Contains(new string('A', 64)));
        Assert.Throws<ArgumentException>(() => _store.Contains(new string('g', 64)));
    }

    [Fact]
    public void A_missing_file_is_reported_as_missing()
    {
        var hash = Sha(new byte[] { 1, 2, 3 });

        Assert.False(_store.Contains(hash));
        Assert.Null(_store.GetSize(hash));
        Assert.Throws<FileNotFoundException>(() => _store.OpenRead(hash));
    }

    [Fact]
    public async Task A_download_in_pieces_completes_into_the_store()
    {
        var data = RandomBytes(2_000_000);
        var hash = Sha(data);

        using (var partial = await _store.OpenPartialAsync(hash, data.Length))
        {
            Assert.Equal(0, partial.Length);
            for (var offset = 0; offset < data.Length; offset += 300_000)
                await partial.AppendAsync(data.AsMemory(offset, Math.Min(300_000, data.Length - offset)));

            Assert.True(await partial.CompleteAsync());
        }

        Assert.True(_store.Contains(hash));
        Assert.Equal(0, PartialCount());
        await using var read = _store.OpenRead(hash);
        Assert.Equal(data, await ReadAll(read));
    }

    [Fact]
    public async Task An_interrupted_download_resumes_where_it_stopped()
    {
        var data = RandomBytes(1_000_000);
        var hash = Sha(data);

        using (var first = await _store.OpenPartialAsync(hash, data.Length))
            await first.AppendAsync(data.AsMemory(0, 400_000));

        Assert.Equal(400_000, _store.PartialLength(hash));

        using var second = await _store.OpenPartialAsync(hash, data.Length);
        Assert.Equal(400_000, second.Length);
        await second.AppendAsync(data.AsMemory(400_000));
        Assert.True(await second.CompleteAsync());
        Assert.True(_store.Contains(hash));
    }

    [Fact]
    public async Task A_corrupted_download_is_rejected_and_thrown_away()
    {
        var data = RandomBytes(100_000);
        var hash = Sha(data);
        var corrupted = (byte[])data.Clone();
        corrupted[5] ^= 0xFF;

        using var partial = await _store.OpenPartialAsync(hash, data.Length);
        await partial.AppendAsync(corrupted);

        Assert.False(await partial.CompleteAsync());
        Assert.False(_store.Contains(hash));
        Assert.Equal(0, _store.PartialLength(hash));
        Assert.Equal(0, PartialCount());
    }

    [Fact]
    public async Task More_data_than_announced_is_refused()
    {
        using var partial = await _store.OpenPartialAsync(Sha(new byte[] { 1 }), 10);

        await Assert.ThrowsAsync<InvalidDataException>(async () => await partial.AppendAsync(new byte[11]));
    }

    [Fact]
    public async Task Completing_before_everything_arrived_is_a_programming_error()
    {
        using var partial = await _store.OpenPartialAsync(Sha(new byte[] { 1 }), 10);
        await partial.AppendAsync(new byte[5]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => partial.CompleteAsync());
    }

    [Fact]
    public async Task A_leftover_longer_than_the_file_is_discarded()
    {
        var hash = Sha(new byte[] { 9 });
        using (var first = await _store.OpenPartialAsync(hash, 100))
            await first.AppendAsync(new byte[50]);

        using var second = await _store.OpenPartialAsync(hash, 20); // cannot be the same file

        Assert.Equal(0, second.Length);
    }

    [Fact]
    public async Task Finishing_a_download_of_content_we_already_have_keeps_one_copy()
    {
        var data = RandomBytes(10_000);
        var stored = await _store.ImportAsync(new MemoryStream(data));

        using (var partial = await _store.OpenPartialAsync(stored.Sha256, data.Length))
        {
            await partial.AppendAsync(data);
            Assert.True(await partial.CompleteAsync());
        }

        Assert.Equal(1, ObjectCount());
        Assert.Equal(0, PartialCount());
    }

    [Fact]
    public async Task Verify_detects_a_damaged_stored_file()
    {
        var stored = await _store.ImportAsync(new MemoryStream(RandomBytes(10_000)));
        Assert.True(await _store.VerifyAsync(stored.Sha256));

        var path = Directory.GetFiles(Path.Combine(_root, "objects"), "*", SearchOption.AllDirectories).Single();
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[0] ^= 0xFF;
        await File.WriteAllBytesAsync(path, bytes);

        Assert.False(await _store.VerifyAsync(stored.Sha256));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}