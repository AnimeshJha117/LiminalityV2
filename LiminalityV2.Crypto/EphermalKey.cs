using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

namespace LiminalityV2.Crypto;

public sealed class EphemeralKey
{
    private readonly X25519PrivateKeyParameters _privateKey;

    public byte[] PublicKey { get; }

    public EphemeralKey()
    {
        _privateKey = new X25519PrivateKeyParameters(new SecureRandom());
        PublicKey = _privateKey.GeneratePublicKey().GetEncoded();
    }

    public byte[] DeriveSharedSecret(byte[] peerPublicKey)
    {
        var agreement = new X25519Agreement();
        agreement.Init(_privateKey);

        var secret = new byte[agreement.AgreementSize];
        agreement.CalculateAgreement(new X25519PublicKeyParameters(peerPublicKey, 0), secret, 0);
        
        if (CryptographicOperations.FixedTimeEquals(secret, new byte[secret.Length]))
            throw new CryptographicException("Rejected weak public key.");

        return secret;
    }
}