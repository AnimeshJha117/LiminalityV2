using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Storage;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Storage.Tests;

public sealed class MessageStoreTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    private readonly MessageStore _store;
    private readonly Identity _alice = Identity.Create();
    private readonly Identity _bob = Identity.Create();

    public MessageStoreTests()
    {
        _store = new MessageStore(_dbPath);
        _store.Initialize();
    }

    [Fact]
    public void Saved_message_is_read_back_unchanged()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");

        _store.Add(message, DeliveryStatus.Pending);
        var loaded = _store.GetConversation(_alice.UserId, _bob.UserId);

        var single = Assert.Single(loaded);
        Assert.Equal(message.Id, single.Id);
        Assert.Equal(message.Text, single.Text);
        Assert.Equal(message.Sequence, single.Sequence);
        Assert.Equal(message.SentAt, single.SentAt);
    }

    [Fact]
    public void Loaded_message_still_has_a_valid_signature()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");

        _store.Add(message, DeliveryStatus.Sent);
        var loaded = _store.GetConversation(_alice.UserId, _bob.UserId).Single();

        Assert.True(MessageSigner.Verify(loaded));
    }

    [Fact]
    public void Same_message_added_twice_is_stored_once()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");

        Assert.True(_store.Add(message, DeliveryStatus.Pending));
        Assert.False(_store.Add(message, DeliveryStatus.Pending));
        Assert.Single(_store.GetConversation(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public void Second_message_with_same_sequence_is_rejected()
    {
        var first = MessageSigner.Create(_alice, _bob.UserId, 1, "first");
        var clash = MessageSigner.Create(_alice, _bob.UserId, 1, "clash");

        Assert.True(_store.Add(first, DeliveryStatus.Pending));
        Assert.False(_store.Add(clash, DeliveryStatus.Pending));
    }

    [Fact]
    public void Sql_injection_text_is_stored_as_plain_text()
    {
        const string attack = "'); DROP TABLE Messages;--";
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, attack);

        _store.Add(message, DeliveryStatus.Pending);
        var loaded = _store.GetConversation(_alice.UserId, _bob.UserId).Single();

        Assert.Equal(attack, loaded.Text);
        Assert.True(MessageSigner.Verify(loaded));
    }
    
    [Fact]
    public void Unacknowledged_returns_pending_and_sent_but_not_delivered()
    {
        var delivered = MessageSigner.Create(_alice, _bob.UserId, 1, "one");
        var sent = MessageSigner.Create(_alice, _bob.UserId, 2, "two");
        var pending = MessageSigner.Create(_alice, _bob.UserId, 3, "three");
        var fromBob = MessageSigner.Create(_bob, _alice.UserId, 1, "reply");

        _store.Add(delivered, DeliveryStatus.Delivered);
        _store.Add(sent, DeliveryStatus.Sent);
        _store.Add(pending, DeliveryStatus.Pending);
        _store.Add(fromBob, DeliveryStatus.Pending);

        var result = _store.GetUnacknowledged(_alice.UserId, _bob.UserId);

        Assert.Equal(new[] { sent.Id, pending.Id }, result.Select(m => m.Id));
    }

    [Fact]
    public void Status_moves_forward()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");
        _store.Add(message, DeliveryStatus.Pending);

        Assert.True(_store.SetStatus(message.Id, DeliveryStatus.Delivered));
        Assert.Empty(_store.GetUnacknowledged(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public void Status_never_moves_backward()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");
        _store.Add(message, DeliveryStatus.Delivered);

        Assert.False(_store.SetStatus(message.Id, DeliveryStatus.Sent));
        Assert.Empty(_store.GetUnacknowledged(_alice.UserId, _bob.UserId));
    }

    [Fact]
    public void Ranges_describe_what_we_hold_separately_for_each_direction()
    {
        foreach (var sequence in new long[] { 1, 2, 4 })
            _store.Add(MessageSigner.Create(_alice, _bob.UserId, sequence, $"a{sequence}"), DeliveryStatus.Delivered);
        
        _store.Add(MessageSigner.Create(_bob, _alice.UserId, 1, "b1"), DeliveryStatus.Delivered);

        Assert.Equal(new[] { new SequenceRange(1, 2), new SequenceRange(4, 4) }, _store.GetSequenceRanges(_alice.UserId, _bob.UserId));
        Assert.Equal(new[] { new SequenceRange(1, 1) }, _store.GetSequenceRanges(_bob.UserId, _alice.UserId));
        Assert.Empty(_store.GetSequenceRanges(_alice.UserId, Identity.Create().UserId));
    }

    [Fact]
    public void Requested_messages_come_back_in_order_with_a_limit_and_still_verify()
    {
        for (long sequence = 1; sequence <= 6; sequence++)
            _store.Add(MessageSigner.Create(_alice, _bob.UserId, sequence, $"m{sequence}"), DeliveryStatus.Delivered);

        var fetched = _store.GetMessagesInRanges(_alice.UserId, _bob.UserId, new[] { new SequenceRange(2, 3), new SequenceRange(5, 6) }, limit: 3);

        Assert.Equal(new long[] { 2, 3, 5 }, fetched.Select(m => m.Sequence));
        Assert.All(fetched, m => Assert.True(MessageSigner.Verify(m)));
    }
    
    [Fact]
    public void A_file_is_shared_when_its_manifest_is_in_the_conversation()
    {
        var attachment = FileAttachment.Create("photo.jpg", 1234, new string('a', 64), "image/jpeg");
        _store.Add(MessageSigner.Create(_alice, _bob.UserId, 1, attachment.ToText()), DeliveryStatus.Pending);

        Assert.True(_store.IsSharedWith(_alice.UserId, _bob.UserId, attachment.Sha256, attachment.Size));
        Assert.True(_store.IsSharedWith(_bob.UserId, _alice.UserId, attachment.Sha256, attachment.Size)); // either side
        Assert.False(_store.IsSharedWith(_alice.UserId, Identity.Create().UserId, attachment.Sha256, attachment.Size));
        Assert.False(_store.IsSharedWith(_alice.UserId, _bob.UserId, attachment.Sha256, attachment.Size + 1));
        Assert.False(_store.IsSharedWith(_alice.UserId, _bob.UserId, new string('b', 64), attachment.Size));
    }

    [Fact]
    public void Mentioning_a_hash_in_ordinary_text_does_not_share_a_file()
    {
        var hash = new string('c', 64);
        _store.Add(MessageSigner.Create(_alice, _bob.UserId, 1, $"my hash is {hash}"), DeliveryStatus.Pending);

        Assert.False(_store.IsSharedWith(_alice.UserId, _bob.UserId, hash, 10));
    }
    
    [Fact]
    public void Only_the_file_messages_of_that_conversation_are_listed()
    {
        var file = FileAttachment.Create("a.jpg", 100, new string('a', 64));
        var other = Identity.Create();
        _store.Add(MessageSigner.Create(_alice, _bob.UserId, 1, "hello"), DeliveryStatus.Pending);
        _store.Add(MessageSigner.Create(_alice, _bob.UserId, 2, file.ToText()), DeliveryStatus.Pending);
        _store.Add(MessageSigner.Create(_bob, _alice.UserId, 1, file.ToText()), DeliveryStatus.Delivered);
        _store.Add(MessageSigner.Create(_alice, other.UserId, 1, file.ToText()), DeliveryStatus.Pending); // another chat

        var found = _store.GetFileMessages(_alice.UserId, _bob.UserId);

        Assert.Equal(2, found.Count);
        Assert.All(found, m => Assert.StartsWith(FileAttachment.Marker, m.Text));
        Assert.DoesNotContain(found, m => m.RecipientId == other.UserId);
    }
    
    [Fact]
    public void Message_pages_are_chronological_and_older_pages_do_not_repeat_messages()
    {
        for (var sequence = 1; sequence <= 5; sequence++)
        {
            var message = MessageSigner.Create(_alice, _bob.UserId, sequence, $"message {sequence}");

            Assert.True(_store.Add(message, DeliveryStatus.Delivered));
        }

        var newest = _store.GetMessagesPage(_alice.UserId, _bob.UserId, before: null, limit: 2);
        Assert.Equal(new long[] { 4, 5 }, newest.Select(m => m.Sequence));
        var older = _store.GetMessagesPage(_alice.UserId, _bob.UserId, before: newest[0], limit: 2);
        Assert.Equal(new long[] { 2, 3 }, older.Select(m => m.Sequence));
    }
    
        [Fact]
    public void Add_populates_search_text_and_kind_for_text_without_changing_signed_message()
    {
        const string text = "  Café\t||Secret||  ";
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, text);

        Assert.True(_store.Add(message, DeliveryStatus.Pending));

        var (searchText, kind) = ReadSearchColumns(message.Id);
        Assert.Equal("cafe ||secret||", searchText);
        Assert.Equal((int)MessageKind.Text, kind);

        var loaded = _store.GetConversation(_alice.UserId, _bob.UserId).Single();
        Assert.Equal(text, loaded.Text);
        Assert.True(MessageSigner.Verify(loaded));
    }

    [Fact]
    public void Add_indexes_only_sanitized_filename_for_file_messages()
    {
        var hash = new string('a', 64);
        var attachment = FileAttachment.Create("folder/Réport_100%.pdf", 2048, hash, "application/pdf");
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, attachment.ToText());

        Assert.True(_store.Add(message, DeliveryStatus.Delivered));

        var (searchText, kind) = ReadSearchColumns(message.Id);
        Assert.Equal("report_100%.pdf", searchText);
        Assert.Equal((int)MessageKind.File, kind);
        Assert.DoesNotContain(hash, searchText);
        Assert.DoesNotContain("application/pdf", searchText);
        Assert.DoesNotContain("sha256", searchText);

        var loaded = _store.GetConversation(_alice.UserId, _bob.UserId).Single();
        Assert.True(MessageSigner.Verify(loaded));
    }

    [Fact]
    public void Initialize_sets_user_version_to_one_and_rejects_old_schema()
    {
        using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString()))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA user_version;";
            Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
        }

        var legacyPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
        try
        {
            using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = legacyPath }.ToString()))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                                  CREATE TABLE Messages (
                                      Id TEXT PRIMARY KEY, SenderId TEXT NOT NULL, RecipientId TEXT NOT NULL,
                                      Sequence INTEGER NOT NULL, SentAt INTEGER NOT NULL, Text TEXT NOT NULL,
                                      Signature BLOB NOT NULL, DeliveryStatus INTEGER NOT NULL
                                  );
                                  """;
                cmd.ExecuteNonQuery();
            }

            var legacyStore = new MessageStore(legacyPath);
            Assert.Throws<InvalidOperationException>(() => legacyStore.Initialize());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var file = legacyPath + suffix;
                if (File.Exists(file)) File.Delete(file);
            }
        }
    }

    private (string SearchText, int Kind) ReadSearchColumns(Guid id)
    {
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT SearchText, Kind FROM Messages WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        return (reader.GetString(0), reader.GetInt32(1));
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