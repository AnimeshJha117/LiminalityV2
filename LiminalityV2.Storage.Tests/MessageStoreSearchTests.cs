using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Storage.Tests;

public sealed class MessageStoreSearchTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    private readonly MessageStore _store;
    private readonly Identity _alice = Identity.Create();
    private readonly Identity _bob = Identity.Create();
    private readonly Identity _carol = Identity.Create();

    public MessageStoreSearchTests()
    {
        _store = new MessageStore(_dbPath);
        _store.Initialize();
    }

    private Message AddText(Identity sender, string recipientId, long sequence, string text, DateTimeOffset? sentAt = null)
    {
        var msg = MessageSigner.Create(sender, recipientId, sequence, text);
        if (sentAt is { } ts)
        {
            var rounded = DateTimeOffset.FromUnixTimeMilliseconds(ts.ToUnixTimeMilliseconds());
            var unsigned = msg with { SentAt = rounded, Signature = Array.Empty<byte>() };
            msg = unsigned with { Signature = sender.Sign(unsigned.GetSignableBytes()) };
        }

        Assert.True(_store.Add(msg, DeliveryStatus.Delivered));
        return msg;
    }

    private Message AddFile(Identity sender, string recipientId, long sequence, string name, string hash, string? mime = null)
    {
        var attachment = FileAttachment.Create(name, 1024, hash, mime);
        var msg = MessageSigner.Create(sender, recipientId, sequence, attachment.ToText());
        Assert.True(_store.Add(msg, DeliveryStatus.Delivered));
        return msg;
    }

    [Fact]
    public void Search_is_case_and_diacritic_insensitive_and_supports_non_latin()
    {
        var m1 = AddText(_alice, _bob.UserId, 1, "Meeting at the Café tomorrow");
        var m2 = AddText(_bob, _alice.UserId, 1, "Привет Мир!");
        var m3 = AddText(_alice, _bob.UserId, 2, "日本語のテスト");

        Assert.Equal(new[] { m1.Id }, _store.Search(_alice.UserId, _bob.UserId, "CAFE").Hits.Select(h => h.Id));
        Assert.Equal(new[] { m2.Id }, _store.Search(_alice.UserId, _bob.UserId, "привет").Hits.Select(h => h.Id));
        Assert.Equal(new[] { m3.Id }, _store.Search(_alice.UserId, _bob.UserId, "日本語").Hits.Select(h => h.Id));
    }

    [Fact]
    public void Search_treats_like_wildcards_literally()
    {
        var pct = AddText(_alice, _bob.UserId, 1, "discount is 100% today");
        AddText(_alice, _bob.UserId, 2, "discount is 1000 today");

        var under = AddText(_alice, _bob.UserId, 3, "use a_b variable");
        AddText(_alice, _bob.UserId, 4, "use axb variable");

        var slash = AddText(_alice, _bob.UserId, 5, @"path is c:\new");
        AddText(_alice, _bob.UserId, 6, "path is c:xnew");

        Assert.Equal(new[] { pct.Id }, _store.Search(_alice.UserId, _bob.UserId, "100%").Hits.Select(h => h.Id));
        Assert.Equal(new[] { under.Id }, _store.Search(_alice.UserId, _bob.UserId, "a_b").Hits.Select(h => h.Id));
        Assert.Equal(new[] { slash.Id }, _store.Search(_alice.UserId, _bob.UserId, @"c:\new").Hits.Select(h => h.Id));
    }

    [Fact]
    public void Search_uses_and_logic_for_multiple_words_and_keeps_spoilers_searchable()
    {
        var match = AddText(_alice, _bob.UserId, 1, "alpha ||secret|| gamma");
        AddText(_alice, _bob.UserId, 2, "alpha only");

        var result = _store.Search(_alice.UserId, _bob.UserId, "gamma secret");
        Assert.Equal(new[] { match.Id }, result.Hits.Select(h => h.Id));
    }

    [Fact]
    public void Search_enforces_query_length_limits_and_handles_sql_injection()
    {
        AddText(_alice, _bob.UserId, 1, "hello world");

        Assert.Empty(_store.Search(_alice.UserId, _bob.UserId, "h").Hits);
        Assert.Empty(_store.Search(_alice.UserId, _bob.UserId, "   h   ").Hits);
        Assert.Empty(_store.Search(_alice.UserId, _bob.UserId, new string('x', 101)).Hits);
        Assert.Empty(_store.Search(_alice.UserId, _bob.UserId, "'; DROP TABLE Messages;--").Hits);
        Assert.Single(_store.GetConversation(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public void File_search_matches_name_and_extension_only_not_hash_mime_or_json_keys()
    {
        var hash = new string('d', 64);
        var file = AddFile(_alice, _bob.UserId, 1, "dir/Quarterly_Report.pdf", hash, "application/pdf");
        AddText(_alice, _bob.UserId, 2, "quarterly text note");

        Assert.Equal(new[] { file.Id }, _store.Search(_alice.UserId, _bob.UserId, "report").Hits.Select(h => h.Id));
        Assert.Equal(new[] { file.Id }, _store.Search(_alice.UserId, _bob.UserId, ".pdf").Hits.Select(h => h.Id));
        Assert.Equal(new[] { file.Id }, _store.Search(_alice.UserId, _bob.UserId, "quarterly", MessageKind.File).Hits.Select(h => h.Id));

        Assert.Empty(_store.Search(_alice.UserId, _bob.UserId, hash[..12]).Hits);
        Assert.Empty(_store.Search(_alice.UserId, _bob.UserId, "application").Hits);
        Assert.Empty(_store.Search(_alice.UserId, _bob.UserId, "sha256").Hits);
        Assert.Empty(_store.Search(_alice.UserId, _bob.UserId, "liminality-file").Hits);
    }

    [Fact]
    public void Search_is_isolated_to_the_selected_conversation()
    {
        var fromAlice = AddText(_alice, _bob.UserId, 1, "needle from alice");
        var fromBob = AddText(_bob, _alice.UserId, 1, "needle from bob");
        AddText(_alice, _carol.UserId, 1, "needle with carol");
        AddText(_carol, _alice.UserId, 1, "needle from carol");

        var ids = _store.Search(_alice.UserId, _bob.UserId, "needle").Hits.Select(h => h.Id).ToHashSet();
        Assert.Equal(new HashSet<Guid> { fromAlice.Id, fromBob.Id }, ids);
    }

    [Fact]
    public void Search_finds_old_message_in_2000_message_history()
    {
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-3000);
        Message? target = null;
        for (var i = 1; i <= 2000; i++)
        {
            var text = i == 3 ? "rare treasure token" : $"regular chat line {i}";
            var msg = AddText(_alice, _bob.UserId, i, text, t0.AddMinutes(i));
            if (i == 3) target = msg;
        }

        var result = _store.Search(_alice.UserId, _bob.UserId, "treasure");
        Assert.False(result.HasMore);
        Assert.Equal(target!.Id, Assert.Single(result.Hits).Id);
    }

    [Fact]
    public void Search_paginates_stably_newest_first_even_with_identical_timestamps()
    {
        var sameTime = DateTimeOffset.UtcNow;
        var a1 = AddText(_alice, _bob.UserId, 1, "match item", sameTime);
        var a2 = AddText(_alice, _bob.UserId, 2, "match item", sameTime);
        var b1 = AddText(_bob, _alice.UserId, 1, "match item", sameTime);
        var a3 = AddText(_alice, _bob.UserId, 3, "match item", sameTime);
        var b2 = AddText(_bob, _alice.UserId, 2, "match item", sameTime);

        var expectedOrder = new[] { a1, a2, b1, a3, b2 }
            .OrderByDescending(m => m.SentAt.ToUnixTimeMilliseconds())
            .ThenByDescending(m => m.SenderId, StringComparer.Ordinal)
            .ThenByDescending(m => m.Sequence)
            .Select(m => m.Id)
            .ToArray();

        var page1 = _store.Search(_alice.UserId, _bob.UserId, "match", limit: 2);
        Assert.True(page1.HasMore);
        Assert.Equal(expectedOrder[..2], page1.Hits.Select(h => h.Id));

        var page2 = _store.Search(_alice.UserId, _bob.UserId, "match", before: page1.Hits[^1].Cursor, limit: 2);
        Assert.True(page2.HasMore);
        Assert.Equal(expectedOrder[2..4], page2.Hits.Select(h => h.Id));

        var page3 = _store.Search(_alice.UserId, _bob.UserId, "match", before: page2.Hits[^1].Cursor, limit: 2);
        Assert.False(page3.HasMore);
        Assert.Equal(expectedOrder[4..], page3.Hits.Select(h => h.Id));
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