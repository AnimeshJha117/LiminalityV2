using LiminalityV2.Core;
using Microsoft.Data.Sqlite;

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
                                  UNIQUE (SenderId, RecipientId, Sequence)
                              );
                              """;
        command.ExecuteNonQuery();
    }

    // Returns false if the message was already stored.
    public bool Add(Message message, DeliveryStatus status)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              INSERT OR IGNORE INTO Messages
                                  (Id, SenderId, RecipientId, Sequence, SentAt, Text, Signature, DeliveryStatus)
                              VALUES
                                  ($id, $sender, $recipient, $sequence, $sentAt, $text, $signature, $status);
                              """;
        command.Parameters.AddWithValue("$id", message.Id.ToString());
        command.Parameters.AddWithValue("$sender", message.SenderId);
        command.Parameters.AddWithValue("$recipient", message.RecipientId);
        command.Parameters.AddWithValue("$sequence", message.Sequence);
        command.Parameters.AddWithValue("$sentAt", message.SentAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$text", message.Text);
        command.Parameters.AddWithValue("$signature", message.Signature);
        command.Parameters.AddWithValue("$status", (int)status);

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
    
    public List<Message> GetMessagesPage(string userA, string userB, Message? before, int limit = 100) 
    {
        if (limit is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(limit));

        using var connection = Open();
        using var command = connection.CreateCommand();

        command.CommandText = """
            SELECT Id, SenderId, RecipientId, Sequence, SentAt, Text, Signature
            FROM Messages
            WHERE ((SenderId = $a AND RecipientId = $b)
                OR (SenderId = $b AND RecipientId = $a))
              AND (
                  $beforeSentAt IS NULL
                  OR SentAt < $beforeSentAt
                  OR (SentAt = $beforeSentAt AND SenderId < $beforeSender)
                  OR (SentAt = $beforeSentAt AND SenderId = $beforeSender
                      AND Sequence < $beforeSequence)
              )
            ORDER BY SentAt DESC, SenderId DESC, Sequence DESC
            LIMIT $limit;
            """;

        command.Parameters.AddWithValue("$a", userA);
        command.Parameters.AddWithValue("$b", userB);
        command.Parameters.AddWithValue("$beforeSentAt", before is null ? DBNull.Value : before.SentAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$beforeSender", (object?)before?.SenderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$beforeSequence", (object?)before?.Sequence ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", limit);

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

        // Query newest-first for the limit, then present that page chronologically.
        messages.Reverse();
        return messages;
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