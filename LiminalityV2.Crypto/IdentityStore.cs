using System.Security.Cryptography;

namespace LiminalityV2.Crypto;

public sealed class IdentityStore
{
    private readonly string _path;
    private readonly IKeyProtector _protector;

    public IdentityStore(string path, IKeyProtector protector)
    {
        _path = path;
        _protector = protector;
    }
    
    private string BackupPath => _path + ".bak";

    public bool Exists => File.Exists(_path) || File.Exists(BackupPath);

    // Null when no identity exists yet. If files exist but can't be read, this throws:
    // it never silently replaces anything.
    public Identity? Load()
    {
        var candidates = new[] { _path, BackupPath }.Where(File.Exists).ToList();
        if (candidates.Count == 0) return null;

        CryptographicException? firstFailure = null;
        foreach (var path in candidates)
        {
            try
            {
                var key = _protector.Unprotect(File.ReadAllBytes(path));
                try
                {
                    var identity = Identity.FromPrivateKey(key);

                    // The main file went missing but the second copy is fine: put it back.
                    if (path == BackupPath && !File.Exists(_path))
                    {
                        File.Copy(BackupPath, _path);
                        File.SetAttributes(_path, FileAttributes.ReadOnly);
                    }

                    // The main file read fine: make sure it has a second copy and the read-only flag, which files from older versions don't have.
                    if (path == _path) EnsureProtected();

                    return identity;
                }
                finally
                { CryptographicOperations.ZeroMemory(key); }
            }
            catch (CryptographicException ex)
            { firstFailure ??= ex; }
        }
        throw firstFailure!;
    }

    // First run: creates and saves a new identity. Later runs: loads the saved one.
    public Identity LoadOrCreate()
    {
        var existing = Load();
        if (existing is not null) return existing;

        var identity = Identity.Create();
        Save(identity);
        return identity;
    }

    // Saves a brand-new identity. Refuses to overwrite an existing one:call ArchiveCurrent() first if replacing it.
    public void Save(Identity identity)
    {
        if (Exists) throw new InvalidOperationException("An identity already exists.");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);

        var key = identity.ExportPrivateKey();
        try
        {
            var protectedKey = _protector.Protect(key);

            // Write to a temp file first, so a crash never leaves a half-written key.
            var temp = _path + ".tmp";
            File.WriteAllBytes(temp, protectedKey);
            File.Move(temp, _path);
            File.WriteAllBytes(BackupPath, protectedKey); // second copy

            File.SetAttributes(_path, FileAttributes.ReadOnly);
            File.SetAttributes(BackupPath, FileAttributes.ReadOnly);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    // Moves the current identity files aside. Never deletes them.
    // Returns the new location, or null if there was nothing to move.
    public string? ArchiveCurrent()
    {
        if (!Exists) return null;

        var directory = Path.GetDirectoryName(Path.GetFullPath(_path))!;
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        var archived = Path.Combine(directory, $"identity.legacy-{stamp}.key");

        MoveAside(_path, archived);
        MoveAside(BackupPath, archived + ".bak");
        return archived;
    }

    private static void MoveAside(string from, string to)
    {
        if (!File.Exists(from)) return;

        File.SetAttributes(from, FileAttributes.Normal);
        File.Move(from, to);
        File.SetAttributes(to, FileAttributes.ReadOnly);
    }
    
    private void EnsureProtected()
    {
        try
        {
            if (!File.Exists(BackupPath)) File.Copy(_path, BackupPath);

            foreach (var file in new[] { _path, BackupPath })
            {
                var attributes = File.GetAttributes(file);
                if (!attributes.HasFlag(FileAttributes.ReadOnly))
                    File.SetAttributes(file, attributes | FileAttributes.ReadOnly);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It must never stop the app from starting.
        }
    }
}