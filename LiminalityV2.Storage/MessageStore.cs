using LiminalityV2.Core;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Storage;

public sealed class MessageStore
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

    // Returns false if the message was already stored (duplicate).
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

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}