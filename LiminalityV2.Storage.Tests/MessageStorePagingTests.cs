using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Storage.Tests;

public sealed class MessageStorePagingTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    private readonly MessageStore _store;
    private readonly Identity _alice = Identity.Create();
    private readonly Identity _bob = Identity.Create();
    private readonly Identity _carol = Identity.Create();

    public MessageStorePagingTests()
    {
        _store = new MessageStore(_dbPath);
        _store.Initialize();
    }

    private Message AddText(Identity sender, string recipientId, long sequence, string text, DateTimeOffset sentAt)
    {
        var rounded = DateTimeOffset.FromUnixTimeMilliseconds(sentAt.ToUnixTimeMilliseconds());
        var unsigned = MessageSigner.Create(sender, recipientId, sequence, text) with
        {
            SentAt = rounded,
            Signature = Array.Empty<byte>()
        };
        var signed = unsigned with { Signature = sender.Sign(unsigned.GetSignableBytes()) };
        Assert.True(_store.Add(signed, DeliveryStatus.Delivered));
        return signed;
    }

    private List<Message> SeedConversation(int count)
    {
        var start = DateTimeOffset.UtcNow.AddMinutes(-count - 10);
        var list = new List<Message>(count);
        for (var i = 1; i <= count; i++)
            list.Add(AddText(_alice, _bob.UserId, i, $"msg {i}", start.AddMinutes(i)));
        return list;
    }

    [Fact]
    public void GetPage_pages_older_and_newer_without_repeats_and_isolates_conversation()
    {
        var all = SeedConversation(6);
        AddText(_alice, _carol.UserId, 1, "carol msg", all[2].SentAt); // must never appear

        var newest = _store.GetPage(_alice.UserId, _bob.UserId, null, PageDirection.Older, limit: 2);
        Assert.Equal(new long[] { 5, 6 }, newest.Select(m => m.Sequence));

        var older = _store.GetPage(_alice.UserId, _bob.UserId, MessageCursor.FromMessage(newest[0]), PageDirection.Older, limit: 2);
        Assert.Equal(new long[] { 3, 4 }, older.Select(m => m.Sequence));

        var newer = _store.GetPage(_alice.UserId, _bob.UserId, MessageCursor.FromMessage(older[^1]), PageDirection.Newer, limit: 2);
        Assert.Equal(new long[] { 5, 6 }, newer.Select(m => m.Sequence));

        var oldest = _store.GetPage(_alice.UserId, _bob.UserId, null, PageDirection.Newer, limit: 2);
        Assert.Equal(new long[] { 1, 2 }, oldest.Select(m => m.Sequence));
    }

    [Fact]
    public void GetAround_middle_returns_50_before_target_and_50_after()
    {
        var all = SeedConversation(150);
        var target = all[74]; // seq 75

        var window = _store.GetAround(_alice.UserId, _bob.UserId, MessageCursor.FromMessage(target), before: 50, after: 50);

        Assert.True(window.TargetFound);
        Assert.True(window.HasOlder);
        Assert.True(window.HasNewer);
        Assert.Equal(101, window.Messages.Count);
        Assert.Equal(25, window.Messages[0].Sequence);
        Assert.Equal(75, window.Messages[50].Sequence);
        Assert.Equal(125, window.Messages[^1].Sequence);
    }

    [Fact]
    public void GetAround_first_and_last_messages_respect_boundaries_without_padding()
    {
        var all = SeedConversation(120);

        var atFirst = _store.GetAround(_alice.UserId, _bob.UserId, MessageCursor.FromMessage(all[0]), before: 50, after: 50);
        Assert.True(atFirst.TargetFound);
        Assert.False(atFirst.HasOlder);
        Assert.True(atFirst.HasNewer);
        Assert.Equal(51, atFirst.Messages.Count);
        Assert.Equal(1, atFirst.Messages[0].Sequence);
        Assert.Equal(51, atFirst.Messages[^1].Sequence);

        var atLast = _store.GetAround(_alice.UserId, _bob.UserId, MessageCursor.FromMessage(all[^1]), before: 50, after: 50);
        Assert.True(atLast.TargetFound);
        Assert.True(atLast.HasOlder);
        Assert.False(atLast.HasNewer);
        Assert.Equal(51, atLast.Messages.Count);
        Assert.Equal(70, atLast.Messages[0].Sequence);
        Assert.Equal(120, atLast.Messages[^1].Sequence);
    }

    [Fact]
    public void GetAround_tiny_conversation_and_missing_target()
    {
        var all = SeedConversation(5);

        var tiny = _store.GetAround(_alice.UserId, _bob.UserId, MessageCursor.FromMessage(all[2]), before: 50, after: 50);
        Assert.True(tiny.TargetFound);
        Assert.False(tiny.HasOlder);
        Assert.False(tiny.HasNewer);
        Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, tiny.Messages.Select(m => m.Sequence));

        var missing = _store.GetAround(_alice.UserId, _bob.UserId, new MessageCursor(DateTimeOffset.UtcNow, _alice.UserId, 999), before: 50, after: 50);
        Assert.False(missing.TargetFound);
        Assert.Empty(missing.Messages);
    }

    [Fact]
    public void Identical_timestamps_keep_stable_cursor_order_across_senders_and_sequences()
    {
        var same = DateTimeOffset.UtcNow;
        var a1 = AddText(_alice, _bob.UserId, 1, "a1", same);
        var a2 = AddText(_alice, _bob.UserId, 2, "a2", same);
        var b1 = AddText(_bob, _alice.UserId, 1, "b1", same);
        var a3 = AddText(_alice, _bob.UserId, 3, "a3", same);
        var b2 = AddText(_bob, _alice.UserId, 2, "b2", same);

        var expected = new[] { a1, a2, b1, a3, b2 }
            .OrderBy(m => m.SentAt.ToUnixTimeMilliseconds())
            .ThenBy(m => m.SenderId, StringComparer.Ordinal)
            .ThenBy(m => m.Sequence)
            .Select(m => m.Id)
            .ToArray();

        var forward = _store.GetPage(_alice.UserId, _bob.UserId, null, PageDirection.Newer, limit: 10);
        Assert.Equal(expected, forward.Select(m => m.Id));

        var backward = _store.GetPage(_alice.UserId, _bob.UserId, null, PageDirection.Older, limit: 10);
        Assert.Equal(expected, backward.Select(m => m.Id));

        var around = _store.GetAround(_alice.UserId, _bob.UserId, MessageCursor.FromMessage(forward[2]), before: 1, after: 1);
        Assert.True(around.TargetFound);
        Assert.True(around.HasOlder);
        Assert.True(around.HasNewer);
        Assert.Equal(expected[1..4], around.Messages.Select(m => m.Id));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var file = _dbPath + suffix;
            if (File.Exists(file)) File.Delete(file);
        }
    }
}