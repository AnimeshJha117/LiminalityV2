using LiminalityV2.Core;
using Microsoft.Data.Sqlite;
using System.Text;

namespace LiminalityV2.Storage;

public sealed class MessageStore : IOutboxStore, ISyncStore, ISharedFileCatalog
{
    private readonly string _connectionString;

    public MessageStore(string databasePath)
    {
        _connectionString = new SqliteConnectionStringBuilder
            { DataSource = databasePath }.ToString();
    }

    public void Initialize()
    {
        using var connection = Open();
        EnsureSupportedSchema(connection);

        using var command = connection.CreateCommand();
        command.CommandText = """
                              PRAGMA journal_mode = WAL;
                              CREATE TABLE IF NOT EXISTS Messages (
                                  Id TEXT PRIMARY KEY,
                                  SenderId TEXT NOT NULL,
                                  RecipientId TEXT NOT NULL,
                                  Sequence INTEGER NOT NULL,
                                  SentAt INTEGER NOT NULL,
                                  Text TEXT NOT NULL,
                                  Signature BLOB NOT NULL,
                                  DeliveryStatus INTEGER NOT NULL,
                                  SearchText TEXT NOT NULL DEFAULT '',
                                  Kind INTEGER NOT NULL DEFAULT 0,
                                  UNIQUE (SenderId, RecipientId, Sequence)
                              );
                              CREATE INDEX IF NOT EXISTS IX_Messages_Pair_Order
                                  ON Messages (SenderId, RecipientId, SentAt, Sequence);
                              PRAGMA user_version = 1;
                              """;
        command.ExecuteNonQuery();
    }

    private static void EnsureSupportedSchema(SqliteConnection connection)
    {
        using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA table_info(Messages);";

        var hasTable = false;
        var hasSearchText = false;
        using var reader = check.ExecuteReader();
        while (reader.Read())
        {
            hasTable = true;
            if (string.Equals(reader.GetString(1), "SearchText", StringComparison.OrdinalIgnoreCase))
                hasSearchText = true;
        }

        if (hasTable && !hasSearchText)
            throw new InvalidOperationException(
                "Existing messages.db uses an older schema without SearchText/Kind. Back it up and delete it so it can be recreated.");
    }

    // Returns false if the message was already stored.
    public bool Add(Message message, DeliveryStatus status)
    {
        var isFile = FileAttachment.TryParse(message.Text, out var attachment);
        var kind = isFile ? MessageKind.File : MessageKind.Text;
        var searchText = isFile
            ? SearchText.Normalize(FileNames.Sanitize(attachment!.Name)) : SearchText.Normalize(message.Text);

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              INSERT OR IGNORE INTO Messages
                                  (Id, SenderId, RecipientId, Sequence, SentAt, Text, Signature, DeliveryStatus, SearchText, Kind)
                              VALUES
                                  ($id, $sender, $recipient, $sequence, $sentAt, $text, $signature, $status, $searchText, $kind);
                              """;
        command.Parameters.AddWithValue("$id", message.Id.ToString());
        command.Parameters.AddWithValue("$sender", message.SenderId);
        command.Parameters.AddWithValue("$recipient", message.RecipientId);
        command.Parameters.AddWithValue("$sequence", message.Sequence);
        command.Parameters.AddWithValue("$sentAt", message.SentAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$text", message.Text);
        command.Parameters.AddWithValue("$signature", message.Signature);
        command.Parameters.AddWithValue("$status", (int)status);
        command.Parameters.AddWithValue("$searchText", searchText);
        command.Parameters.AddWithValue("$kind", (int)kind);

        return command.ExecuteNonQuery() == 1;
    }

    public List<Message> GetConversation(string userA, string userB)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT Id, SenderId, RecipientId, Sequence, SentAt, Text, Signature
                              FROM Messages
                              WHERE (SenderId = $a AND RecipientId = $b)
                                 OR (SenderId = $b AND RecipientId = $a)
                              ORDER BY SentAt, Sequence;
                              """;
        command.Parameters.AddWithValue("$a", userA);
        command.Parameters.AddWithValue("$b", userB);

        var messages = new List<Message>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            messages.Add(new Message(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt64(3),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)),
                reader.GetString(5),
                (byte[])reader.GetValue(6)));
        }

        return messages;
    }
    
        public List<Message> GetMessagesPage(string userA, string userB, Message? before, int limit = 100) =>
        GetPage(userA, userB, before is null ? null : MessageCursor.FromMessage(before), PageDirection.Older, limit);

    public List<Message> GetPage(
        string userA,
        string userB,
        MessageCursor? cursor,
        PageDirection direction,
        int limit = 100)
    {
        if (limit is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(limit));

        using var connection = Open();
        return ReadPage(connection, userA, userB, cursor, direction, limit);
    }

    public MessageWindowResult GetAround(
        string userA,
        string userB,
        MessageCursor targetCursor,
        int before = 50,
        int after = 50)
    {
        if (before is < 0 or > 200)
            throw new ArgumentOutOfRangeException(nameof(before));
        if (after is < 0 or > 200)
            throw new ArgumentOutOfRangeException(nameof(after));

        using var connection = Open();
        var target = ReadTarget(connection, userA, userB, targetCursor);
        if (target is null)
            return new MessageWindowResult(Array.Empty<Message>(), false, false, TargetFound: false);

        var older = before > 0
            ? ReadPage(connection, userA, userB, targetCursor, PageDirection.Older, before + 1)
            : new List<Message>();
        var hasOlder = older.Count > before;
        if (hasOlder) older.RemoveAt(0); // older is chronological, so index 0 is the oldest extra row

        var newer = after > 0
            ? ReadPage(connection, userA, userB, targetCursor, PageDirection.Newer, after + 1)
            : new List<Message>();
        var hasNewer = newer.Count > after;
        if (hasNewer) newer.RemoveAt(newer.Count - 1);

        var combined = new List<Message>(older.Count + 1 + newer.Count);
        combined.AddRange(older);
        combined.Add(target);
        combined.AddRange(newer);

        return new MessageWindowResult(combined, hasOlder, hasNewer, TargetFound: true);
    }

    private static List<Message> ReadPage(
        SqliteConnection connection,
        string userA,
        string userB,
        MessageCursor? cursor,
        PageDirection direction,
        int limit)
    {
        using var command = connection.CreateCommand();
        var isOlder = direction == PageDirection.Older;
        var op = isOlder ? "<" : ">";
        var sort = isOlder ? "DESC" : "ASC";

        command.CommandText = $"""
            SELECT Id, SenderId, RecipientId, Sequence, SentAt, Text, Signature
            FROM Messages
            WHERE ((SenderId = $a AND RecipientId = $b)
                OR (SenderId = $b AND RecipientId = $a))
              AND (
                  $cursorSentAt IS NULL
                  OR SentAt {op} $cursorSentAt
                  OR (SentAt = $cursorSentAt AND SenderId {op} $cursorSender)
                  OR (SentAt = $cursorSentAt AND SenderId = $cursorSender AND Sequence {op} $cursorSequence)
              )
            ORDER BY SentAt {sort}, SenderId {sort}, Sequence {sort}
            LIMIT $limit;
            """;

        command.Parameters.AddWithValue("$a", userA);
        command.Parameters.AddWithValue("$b", userB);
        command.Parameters.AddWithValue("$cursorSentAt", cursor is null ? DBNull.Value : cursor.SentAtUnixMs);
        command.Parameters.AddWithValue("$cursorSender", (object?)cursor?.SenderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$cursorSequence", (object?)cursor?.Sequence ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", limit);

        var messages = new List<Message>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) messages.Add(ReadMessage(reader));

        if (isOlder) messages.Reverse();
        return messages;
    }

    private static Message? ReadTarget(
        SqliteConnection connection,
        string userA,
        string userB,
        MessageCursor cursor)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, SenderId, RecipientId, Sequence, SentAt, Text, Signature
            FROM Messages
            WHERE ((SenderId = $a AND RecipientId = $b)
                OR (SenderId = $b AND RecipientId = $a))
              AND SentAt = $sentAt
              AND SenderId = $sender
              AND Sequence = $sequence
            LIMIT 1;
            """;

        command.Parameters.AddWithValue("$a", userA);
        command.Parameters.AddWithValue("$b", userB);
        command.Parameters.AddWithValue("$sentAt", cursor.SentAtUnixMs);
        command.Parameters.AddWithValue("$sender", cursor.SenderId);
        command.Parameters.AddWithValue("$sequence", cursor.Sequence);

        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadMessage(reader) : null;
    }

    private static Message ReadMessage(SqliteDataReader reader) => new(
        Guid.Parse(reader.GetString(0)),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetInt64(3),
        DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)),
        reader.GetString(5),
        (byte[])reader.GetValue(6));
    
    public MessageSearchResult Search(
        string userA, 
        string userB, 
        string query, 
        MessageKind? kindFilter = null, 
        MessageCursor? before = null, 
        int limit = 50)
    {
        if (limit is < 1 or > 50)
            throw new ArgumentOutOfRangeException(nameof(limit));

        var terms = SearchText.SplitTerms(query);
        if (terms.Length == 0)
            return new MessageSearchResult(Array.Empty<MessageSearchHit>(), false);

        using var connection = Open();
        using var command = connection.CreateCommand();

        var sql = new StringBuilder("""
            SELECT Id, SentAt, SenderId, Sequence, Kind, Text
            FROM Messages
            WHERE ((SenderId = $a AND RecipientId = $b)
                OR (SenderId = $b AND RecipientId = $a))
            """);

        command.Parameters.AddWithValue("$a", userA);
        command.Parameters.AddWithValue("$b", userB);

        if (kindFilter is { } kind)
        {
            sql.Append("\n  AND Kind = $kind");
            command.Parameters.AddWithValue("$kind", (int)kind);
        }

        if (before is not null)
        {
            sql.Append("""

                  AND (
                      SentAt < $beforeSentAt
                      OR (SentAt = $beforeSentAt AND SenderId < $beforeSender)
                      OR (SentAt = $beforeSentAt AND SenderId = $beforeSender AND Sequence < $beforeSequence)
                  )
                """);
            command.Parameters.AddWithValue("$beforeSentAt", before.SentAtUnixMs);
            command.Parameters.AddWithValue("$beforeSender", before.SenderId);
            command.Parameters.AddWithValue("$beforeSequence", before.Sequence);
        }

        for (var i = 0; i < terms.Length; i++)
        {
            var paramName = $"$term{i}";
            sql.Append($"\n  AND SearchText LIKE {paramName} ESCAPE '\\'");
            command.Parameters.AddWithValue(paramName, $"%{SearchText.EscapeLike(terms[i])}%");
        }

        sql.Append("\nORDER BY SentAt DESC, SenderId DESC, Sequence DESC\nLIMIT $limit;");
        command.Parameters.AddWithValue("$limit", limit + 1);
        command.CommandText = sql.ToString();

        var hits = new List<MessageSearchHit>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var id = Guid.Parse(reader.GetString(0));
            var sentAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1));
            var senderId = reader.GetString(2);
            var sequence = reader.GetInt64(3);
            var kindValue = (MessageKind)reader.GetInt32(4);
            var text = reader.GetString(5);

            hits.Add(new MessageSearchHit(
                id,
                new MessageCursor(sentAt, senderId, sequence),
                senderId,
                kindValue,
                text));
        }

        var hasMore = hits.Count > limit;
        if (hasMore) hits.RemoveAt(limit);

        return new MessageSearchResult(hits, hasMore);
    }

    // Messages we sent that the peer has not acknowledged yet.
    public List<Message> GetUnacknowledged(string senderId, string recipientId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT Id, SenderId, RecipientId, Sequence, SentAt, Text, Signature
                              FROM Messages
                              WHERE SenderId = $sender
                                AND RecipientId = $recipient
                                AND DeliveryStatus < $delivered
                              ORDER BY Sequence;
                              """;
        command.Parameters.AddWithValue("$sender", senderId);
        command.Parameters.AddWithValue("$recipient", recipientId);
        command.Parameters.AddWithValue("$delivered", (int)DeliveryStatus.Delivered);

        var messages = new List<Message>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            messages.Add(new Message(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt64(3),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)),
                reader.GetString(5),
                (byte[])reader.GetValue(6)));
        }

        return messages;
    }

    public bool SetStatus(Guid id, DeliveryStatus status)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              UPDATE Messages
                              SET DeliveryStatus = $status
                              WHERE Id = $id AND DeliveryStatus < $status;
                              """;
        command.Parameters.AddWithValue("$id", id.ToString());
        command.Parameters.AddWithValue("$status", (int)status);

        return command.ExecuteNonQuery() == 1;
    }

    public bool Contains(Guid id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM Messages WHERE Id = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", id.ToString());

        return command.ExecuteScalar() is not null;
    }

    public long GetLastSequence(string senderId, string recipientId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT COALESCE(MAX(Sequence), 0) FROM Messages
                              WHERE SenderId = $sender AND RecipientId = $recipient;
                              """;
        command.Parameters.AddWithValue("$sender", senderId);
        command.Parameters.AddWithValue("$recipient", recipientId);

        return (long)command.ExecuteScalar()!;
    }

    // Atomically renumbers unacknowledged messages (descending so UNIQUE never collides).
    public void ReplaceSequences(IReadOnlyList<Message> updated)
    {
        if (updated.Count == 0) return;

        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        foreach (var message in updated.OrderByDescending(m => m.Sequence))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                                  UPDATE Messages
                                  SET Sequence = $sequence, Signature = $signature
                                  WHERE Id = $id AND DeliveryStatus < $delivered;
                                  """;
            command.Parameters.AddWithValue("$sequence", message.Sequence);
            command.Parameters.AddWithValue("$signature", message.Signature);
            command.Parameters.AddWithValue("$id", message.Id.ToString());
            command.Parameters.AddWithValue("$delivered", (int)DeliveryStatus.Delivered);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    // Which sequence numbers we hold for one direction of a conversation.
    public List<SequenceRange> GetSequenceRanges(string senderId, string recipientId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT Sequence FROM Messages
                              WHERE SenderId = $sender AND RecipientId = $recipient
                              ORDER BY Sequence;
                              """;
        command.Parameters.AddWithValue("$sender", senderId);
        command.Parameters.AddWithValue("$recipient", recipientId);

        var sequences = new List<long>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) sequences.Add(reader.GetInt64(0));

        return SequenceRanges.Compress(sequences);
    }

    // The messages a peer asked for
    public List<Message> GetMessagesInRanges(string senderId, string recipientId, IReadOnlyList<SequenceRange> ranges,
        int limit)
    {
        var messages = new List<Message>();
        using var connection = Open();

        foreach (var range in ranges)
        {
            if (messages.Count >= limit) break;

            using var command = connection.CreateCommand();
            command.CommandText = """
                                  SELECT Id, SenderId, RecipientId, Sequence, SentAt, Text, Signature
                                  FROM Messages
                                  WHERE SenderId = $sender AND RecipientId = $recipient AND Sequence BETWEEN $from AND $to
                                  ORDER BY Sequence
                                  LIMIT $limit;
                                  """;
            command.Parameters.AddWithValue("$sender", senderId);
            command.Parameters.AddWithValue("$recipient", recipientId);
            command.Parameters.AddWithValue("$from", range.From);
            command.Parameters.AddWithValue("$to", range.To);
            command.Parameters.AddWithValue("$limit", limit - messages.Count);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                messages.Add(new Message(Guid.Parse(reader.GetString(0)),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt64(3),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)),
                    reader.GetString(5),
                    (byte[])reader.GetValue(6)));
            }
        }

        return messages;
    }

    // Was a file with this exact hash and size shared in this conversation? Only messages that
    // are file manifests and contain the hash are loaded, so a long history costs one query.
    public bool IsSharedWith(string localUserId, string peerId, string sha256, long size)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT Text FROM Messages
                              WHERE ((SenderId = $a AND RecipientId = $b) OR (SenderId = $b AND RecipientId = $a))
                                AND substr(Text, 1, $markerLength) = $marker
                                AND instr(Text, $hash) > 0;
                              """;
        command.Parameters.AddWithValue("$a", localUserId);
        command.Parameters.AddWithValue("$b", peerId);
        command.Parameters.AddWithValue("$marker", FileAttachment.Marker);
        command.Parameters.AddWithValue("$markerLength", FileAttachment.Marker.Length);
        command.Parameters.AddWithValue("$hash", sha256);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            // The query only narrows things down: the exact hash and size are still checked here.
            if (FileAttachment.TryParse(reader.GetString(0), out var attachment) && attachment.Sha256 == sha256 &&
                attachment.Size == size)
                return true;
        }

        return false;
    }

    // Only the file messages of one conversation (messages whose text is a file manifest),
    // so scanning for missing files doesn't load the whole chat history.
    public List<Message> GetFileMessages(string userA, string userB)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT Id, SenderId, RecipientId, Sequence, SentAt, Text, Signature
                              FROM Messages
                              WHERE ((SenderId = $a AND RecipientId = $b) OR (SenderId = $b AND RecipientId = $a))
                                AND substr(Text, 1, $markerLength) = $marker
                              ORDER BY SentAt, Sequence;
                              """;
        command.Parameters.AddWithValue("$a", userA);
        command.Parameters.AddWithValue("$b", userB);
        command.Parameters.AddWithValue("$marker", FileAttachment.Marker);
        command.Parameters.AddWithValue("$markerLength", FileAttachment.Marker.Length);

        var messages = new List<Message>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            messages.Add(new Message(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt64(3),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)),
                reader.GetString(5),
                (byte[])reader.GetValue(6)));
        }

        return messages;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}