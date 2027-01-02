using System.Security.Cryptography;
using LiminalityV2.Core;
using Microsoft.Data.Sqlite;

namespace LiminalityV2.Storage;

public sealed class AvatarStore
{
    private readonly string _connectionString;
    private readonly string _avatarsDir;

    public AvatarStore(string contactsDatabasePath, string avatarsDirectory)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = contactsDatabasePath }.ToString();
        _avatarsDir = avatarsDirectory;
    }

    public void Initialize()
    {
        Directory.CreateDirectory(_avatarsDir);

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS Avatars (
                UserId TEXT PRIMARY KEY,
                Sha256 TEXT NOT NULL,
                UpdatedAt INTEGER NOT NULL,
                Signature BLOB NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    public AvatarInfo? Get(string userId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT UserId, Sha256, UpdatedAt, Signature
            FROM Avatars
            WHERE UserId = $id
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$id", userId.ToLowerInvariant());

        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;

        return new AvatarInfo(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt64(2),
            (byte[])reader.GetValue(3));
    }

    public string? GetImagePath(string userId)
    {
        var info = Get(userId);
        if (info is null || info.IsCleared) return null;

        var path = PathForHash(info.Sha256);
        return File.Exists(path) ? path : null;
    }

    public byte[]? ReadBytes(string sha256)
    {
        if (string.IsNullOrEmpty(sha256) || !AvatarInfo.IsValidHash(sha256)) return null;
        var path = PathForHash(sha256);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    // Returns true only when the stored avatar actually changed (newer UpdatedAt, or different hash at same time).
    public bool TrySave(AvatarInfo info, byte[]? webpBytes)
    {
        var ownerId = info.OwnerId.ToLowerInvariant();
        if (!Contact.IsValidUserId(ownerId) || !AvatarInfo.IsValidHash(info.Sha256) || info.UpdatedAtMs < 0)
            return false;

        var existing = Get(ownerId);
        if (existing is not null)
        {
            if (existing.UpdatedAtMs > info.UpdatedAtMs) return false;
            if (existing.UpdatedAtMs == info.UpdatedAtMs && existing.Sha256 == info.Sha256) return false;
        }

        if (!info.IsCleared)
        {
            if (webpBytes is null || webpBytes.Length < 1 || webpBytes.Length > AvatarInfo.MaxBytes)
                return false;

            var actualHash = Convert.ToHexString(SHA256.HashData(webpBytes)).ToLowerInvariant();
            if (actualHash != info.Sha256) return false;

            Directory.CreateDirectory(_avatarsDir);
            var targetPath = PathForHash(info.Sha256);
            if (!File.Exists(targetPath))
            {
                var tempPath = targetPath + ".tmp";
                File.WriteAllBytes(tempPath, webpBytes);
                File.Move(tempPath, targetPath, overwrite: true);
            }
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Avatars (UserId, Sha256, UpdatedAt, Signature)
            VALUES ($id, $sha, $updated, $sig)
            ON CONFLICT(UserId) DO UPDATE SET
                Sha256 = excluded.Sha256,
                UpdatedAt = excluded.UpdatedAt,
                Signature = excluded.Signature;
            """;
        command.Parameters.AddWithValue("$id", ownerId);
        command.Parameters.AddWithValue("$sha", info.Sha256);
        command.Parameters.AddWithValue("$updated", info.UpdatedAtMs);
        command.Parameters.AddWithValue("$sig", info.Signature);
        command.ExecuteNonQuery();

        return true;
    }

    private string PathForHash(string sha256) => Path.Combine(_avatarsDir, sha256 + ".webp");

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}