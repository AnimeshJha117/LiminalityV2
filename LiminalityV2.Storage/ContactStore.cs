using LiminalityV2.Core;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Storage;

public sealed class ContactStore : IContactDirectory
{
    private const int MaxNameLength = 64;
    private readonly string _connectionString;

    public ContactStore(string databasePath)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath
        }.ToString();
    }

    public void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS Contacts (
                UserId TEXT PRIMARY KEY,
                DisplayName TEXT NOT NULL,
                Host TEXT,
                Port INTEGER,
                AddedAt INTEGER NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    // Returns false if this person is already a contact.
    public bool Add(Contact contact)
    {
        var id = contact.UserId.ToLowerInvariant();
        if (!Contact.IsValidUserId(id))
            throw new ArgumentException("Invalid user id.", nameof(contact));

        var name = NormalizeName(contact.DisplayName, nameof(contact));

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO Contacts (UserId, DisplayName, Host, Port, AddedAt)
            VALUES ($id, $name, $host, $port, $addedAt);
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$host", (object?)contact.Host ?? DBNull.Value);
        command.Parameters.AddWithValue("$port", (object?)contact.Port ?? DBNull.Value);
        command.Parameters.AddWithValue("$addedAt", contact.AddedAt.ToUnixTimeMilliseconds());

        return command.ExecuteNonQuery() == 1;
    }

    public bool IsKnown(string userId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM Contacts WHERE UserId = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", userId.ToLowerInvariant());

        return command.ExecuteScalar() is not null;
    }

    public Contact? Get(string userId) => Query("WHERE UserId = $id", ("$id", userId.ToLowerInvariant())).FirstOrDefault();

    public List<Contact> GetAll() => Query("ORDER BY DisplayName COLLATE NOCASE");

    public bool UpdateAddress(string userId, string? host, int? port)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Contacts SET Host = $host, Port = $port WHERE UserId = $id;";
        command.Parameters.AddWithValue("$id", userId.ToLowerInvariant());
        command.Parameters.AddWithValue("$host", (object?)host ?? DBNull.Value);
        command.Parameters.AddWithValue("$port", (object?)port ?? DBNull.Value);

        return command.ExecuteNonQuery() == 1;
    }

    // False if there is no such contact. Throws if the name is empty or longer than 64 characters.
    public bool UpdateName(string userId, string displayName)
    {
        var name = NormalizeName(displayName, nameof(displayName));

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Contacts SET DisplayName = $name WHERE UserId = $id;";
        command.Parameters.AddWithValue("$id", userId.ToLowerInvariant());
        command.Parameters.AddWithValue("$name", name);

        return command.ExecuteNonQuery() == 1;
    }
    
    public bool UpdateDetails(string userId, string displayName, string? host, int? port)
    {
        var name = NormalizeName(displayName, nameof(displayName));

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              UPDATE Contacts
                              SET DisplayName = $name, Host = $host, Port = $port
                              WHERE UserId = $id;
                              """;

        command.Parameters.AddWithValue("$id", userId.ToLowerInvariant());
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$host", (object?)host ?? DBNull.Value);
        command.Parameters.AddWithValue("$port", (object?)port ?? DBNull.Value);

        return command.ExecuteNonQuery() == 1;
    }

    private static string NormalizeName(string name, string parameterName)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxNameLength)
            throw new ArgumentException("Display name must be 1-64 characters.", parameterName);
        
        return trimmed;
    }
    
    private List<Contact> Query(string clause, params (string name, object value)[] args)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT UserId, DisplayName, Host, Port, AddedAt FROM Contacts {clause};";
        foreach (var (name, value) in args)
            command.Parameters.AddWithValue(name, value);

        var contacts = new List<Contact>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            contacts.Add(new Contact(
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt32(3),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4))));
        }
        return contacts;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}