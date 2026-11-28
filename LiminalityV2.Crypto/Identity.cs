using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace LiminalityV2.Crypto;

public sealed class Identity
{
    private readonly Ed25519PrivateKeyParameters _privateKey;
    public byte[] PublicKey { get; }
    public string UserId => Convert.ToHexString(PublicKey).ToLowerInvariant();

    private Identity(Ed25519PrivateKeyParameters privateKey)
    {
        _privateKey = privateKey;
        PublicKey = privateKey.GeneratePublicKey().GetEncoded();
    }
    
    public static Identity Create() => new(new Ed25519PrivateKeyParameters(new SecureRandom()));

    public static Identity FromPrivateKey(byte[] privateKey) => new(new Ed25519PrivateKeyParameters(privateKey, 0));

    public byte[] ExportPrivateKey() => _privateKey.GetEncoded();

    public byte[] Sign(byte[] data)
    {
        var signer = new Ed25519Signer();
        signer.Init(true, _privateKey);
        signer.BlockUpdate(data, 0, data.Length);
        return signer.GenerateSignature();
    }

    public static bool Verify(byte[] publicKey, byte[] data, byte[] signature)
    {
        var signer = new Ed25519Signer();
        signer.Init(false, new Ed25519PublicKeyParameters(publicKey, 0));
        signer.BlockUpdate(data, 0, data.Length);
        return signer.VerifySignature(signature);
    }
}