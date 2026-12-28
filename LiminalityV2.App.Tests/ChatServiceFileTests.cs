using System.Security.Cryptography;
using LiminalityV2.App;
using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.App.Tests;

public class ChatServiceFileTests
{
    private sealed class Node : IAsyncDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), $"chatfiles-{Guid.NewGuid():N}");
        public Identity Identity { get; } = Identity.Create();
        public FileStore Files { get; }
        public ChatService Chat { get; }
        public string Id => Identity.UserId;

        public Node()
        {
            Directory.CreateDirectory(Dir);
            var messages = new MessageStore(Path.Combine(Dir, "messages.db"));
            messages.Initialize();
            var contacts = new ContactStore(Path.Combine(Dir, "contacts.db"));
            contacts.Initialize();
            Files = new FileStore(Path.Combine(Dir, "files"));
            Chat = new ChatService(Identity, messages, contacts, 0,
                retryInterval: TimeSpan.FromMilliseconds(200), autoSync: false, files: Files);
        }

        public string[] StoredObjects() =>
            Directory.GetFiles(Path.Combine(Dir, "files", "objects"), "*", SearchOption.AllDirectories);

        public async ValueTask DisposeAsync()
        {
            await Chat.DisposeAsync();
            for (var attempt = 0; attempt < 20; attempt++)
            {
                SqliteConnection.ClearAllPools();
                try
                {
                    if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(100);
                }
            }
        }
    }

    // Two running instances that know each other by direct address.
    private static (Node Alice, Node Bob) ConnectedPair()
    {
        var alice = new Node();
        var bob = new Node();
        alice.Chat.Start();
        bob.Chat.Start();
        alice.Chat.AddContact(bob.Id, "Bob", "127.0.0.1", bob.Chat.ListenPort);
        bob.Chat.AddContact(alice.Id, "Alice", "127.0.0.1", alice.Chat.ListenPort);
        return (alice, bob);
    }

    private static async Task<byte[]> MakeFileAsync(Node node, string name, int size)
    {
        var data = RandomNumberGenerator.GetBytes(size);
        await File.WriteAllBytesAsync(Path.Combine(node.Dir, name), data);
        return data;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int seconds = 15)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(50);
        }
    }

    private static async Task<byte[]> ReadAll(Stream stream)
    {
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }

    [Fact]
    public async Task A_small_file_is_downloaded_automatically_by_the_contact()
    {
        var pair = ConnectedPair();
        await using var alice = pair.Alice;
        await using var bob = pair.Bob;
        var data = await MakeFileAsync(alice, "holiday photo.jpg", 2_000_000);

        var message = await alice.Chat.SendFileAsync(bob.Id, Path.Combine(alice.Dir, "holiday photo.jpg"));

        Assert.True(FileAttachment.TryParse(message.Text, out var file));
        Assert.Equal("holiday photo.jpg", file!.Name);
        await WaitUntilAsync(() => bob.Chat.IsFileAvailable(file.Sha256));
        await using var read = bob.Files.OpenRead(file.Sha256);
        Assert.Equal(data, await ReadAll(read));
    }

    [Fact]
    public async Task A_big_file_waits_for_the_user_and_reports_progress()
    {
        var pair = ConnectedPair();
        await using var alice = pair.Alice;
        await using var bob = pair.Bob;
        bob.Chat.AutoDownloadLimit = 1_000; // anything bigger is manual
        var statuses = new List<FileTransferStatus>();
        bob.Chat.FileTransferChanged += s => { lock (statuses) statuses.Add(s); };

        var data = await MakeFileAsync(alice, "clip.mp4", 3_000_000);
        await alice.Chat.SendFileAsync(bob.Id, Path.Combine(alice.Dir, "clip.mp4"));
        await WaitUntilAsync(() => bob.Chat.GetConversation(alice.Id).Count == 1);
        var message = bob.Chat.GetConversation(alice.Id).Single();
        Assert.True(FileAttachment.TryParse(message.Text, out var file));

        await Task.Delay(600); // give an automatic download the chance to (wrongly) start
        Assert.False(bob.Chat.IsFileAvailable(file!.Sha256));

        var status = await bob.Chat.DownloadFileAsync(message);

        Assert.Equal(FileTransferState.Completed, status.State);
        Assert.True(bob.Chat.IsFileAvailable(file.Sha256));
        lock (statuses)
        {
            Assert.Equal(FileTransferState.Downloading, statuses.First().State);
            Assert.Equal(FileTransferState.Completed, statuses.Last().State);
        }
        await using var read = bob.Files.OpenRead(file.Sha256);
        Assert.Equal(data, await ReadAll(read));
    }

    [Fact]
    public async Task A_downloaded_file_can_be_saved_under_a_chosen_name()
    {
        var pair = ConnectedPair();
        await using var alice = pair.Alice;
        await using var bob = pair.Bob;
        var data = await MakeFileAsync(alice, "notes.txt", 50_000);
        var message = await alice.Chat.SendFileAsync(bob.Id, Path.Combine(alice.Dir, "notes.txt"));
        Assert.True(FileAttachment.TryParse(message.Text, out var file));
        await WaitUntilAsync(() => bob.Chat.IsFileAvailable(file!.Sha256));

        var target = Path.Combine(bob.Dir, "out", "copy.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await bob.Chat.ExportFileAsync(file!.Sha256, target);

        Assert.Equal(data, await File.ReadAllBytesAsync(target));
    }

    [Fact]
    public async Task A_file_that_disappears_from_disk_is_fetched_again()
    {
        var pair = ConnectedPair();
        await using var alice = pair.Alice;
        await using var bob = pair.Bob;
        await MakeFileAsync(alice, "photo.png", 100_000);
        var message = await alice.Chat.SendFileAsync(bob.Id, Path.Combine(alice.Dir, "photo.png"));
        Assert.True(FileAttachment.TryParse(message.Text, out var file));
        await WaitUntilAsync(() => bob.Chat.IsFileAvailable(file!.Sha256));

        File.Delete(bob.StoredObjects().Single()); // the accident

        await WaitUntilAsync(() => bob.Chat.IsFileAvailable(file!.Sha256)); // the retry scan brings it back
    }

    [Fact]
    public async Task Two_requests_for_the_same_file_share_one_transfer()
    {
        var pair = ConnectedPair();
        await using var alice = pair.Alice;
        await using var bob = pair.Bob;
        bob.Chat.AutoDownloadLimit = 0;
        await MakeFileAsync(alice, "doc.pdf", 1_500_000);
        await alice.Chat.SendFileAsync(bob.Id, Path.Combine(alice.Dir, "doc.pdf"));
        await WaitUntilAsync(() => bob.Chat.GetConversation(alice.Id).Count == 1);
        var message = bob.Chat.GetConversation(alice.Id).Single();

        var results = await Task.WhenAll(bob.Chat.DownloadFileAsync(message), bob.Chat.DownloadFileAsync(message));

        Assert.All(results, r => Assert.Equal(FileTransferState.Completed, r.State));
    }

    [Fact]
    public async Task A_file_the_sender_has_lost_fails_cleanly()
    {
        var pair = ConnectedPair();
        await using var alice = pair.Alice;
        await using var bob = pair.Bob;
        bob.Chat.AutoDownloadLimit = 0;
        await MakeFileAsync(alice, "gone.bin", 10_000);
        await alice.Chat.SendFileAsync(bob.Id, Path.Combine(alice.Dir, "gone.bin"));
        await WaitUntilAsync(() => bob.Chat.GetConversation(alice.Id).Count == 1);
        File.Delete(alice.StoredObjects().Single()); // Alice loses her copy
        var message = bob.Chat.GetConversation(alice.Id).Single();

        var status = await bob.Chat.DownloadFileAsync(message);

        Assert.Equal(FileTransferState.Failed, status.State);
        Assert.Contains("no longer", status.Error);
    }

    [Fact]
    public async Task Oversized_empty_and_missing_files_are_refused_before_anything_is_stored()
    {
        await using var alice = new Node();
        var bobId = Identity.Create().UserId;
        alice.Chat.AddContact(bobId, "Bob");

        var big = Path.Combine(alice.Dir, "big.bin");
        await using (var stream = new FileStream(big, FileMode.Create))
            stream.SetLength(FileAttachment.MaxSize + 1);
        var empty = Path.Combine(alice.Dir, "empty.txt");
        await File.WriteAllBytesAsync(empty, Array.Empty<byte>());

        await Assert.ThrowsAsync<ArgumentException>(() => alice.Chat.SendFileAsync(bobId, big));
        await Assert.ThrowsAsync<ArgumentException>(() => alice.Chat.SendFileAsync(bobId, empty));
        await Assert.ThrowsAsync<FileNotFoundException>(
            () => alice.Chat.SendFileAsync(bobId, Path.Combine(alice.Dir, "nope.txt")));
        Assert.Empty(alice.StoredObjects());
        Assert.Empty(alice.Chat.GetConversation(bobId));
    }

    [Fact]
    public async Task Sending_the_same_file_twice_stores_it_once()
    {
        await using var alice = new Node();
        var bobId = Identity.Create().UserId;
        alice.Chat.AddContact(bobId, "Bob");
        await MakeFileAsync(alice, "same.jpg", 40_000);
        var path = Path.Combine(alice.Dir, "same.jpg");

        await alice.Chat.SendFileAsync(bobId, path);
        await alice.Chat.SendFileAsync(bobId, path);

        Assert.Single(alice.StoredObjects());
        Assert.Equal(2, alice.Chat.GetConversation(bobId).Count);
    }
}