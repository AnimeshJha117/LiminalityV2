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
    
    public Identity LoadOrCreate()
    {
        if (File.Exists(_path))
        {
            var key = _protector.Unprotect(File.ReadAllBytes(_path));
            try
            { return Identity.FromPrivateKey(key); }
            finally
            { CryptographicOperations.ZeroMemory(key); }
        }

        var identity = Identity.Create();
        Save(identity);
        return identity;
    }

    private void Save(Identity identity)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);

        var key = identity.ExportPrivateKey();
        try
        {
            var temp = _path + ".tmp";
            File.WriteAllBytes(temp, _protector.Protect(key));
            File.Move(temp, _path);
        }
        finally
        { CryptographicOperations.ZeroMemory(key); }
    }
}