using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace LiminalityV2.Crypto;

// Encrypts and decrypts frames for one connection.
// Not thread-safe: use one session per connection, one frame at a time.
// After any decrypt failure, close the connection and discard the session.
public sealed class SecureSession : IDisposable
{
    private const int TagSize = 16;
    private const int NonceSize = 12;

    private readonly AesGcm _sendCipher;
    private readonly AesGcm _receiveCipher;
    private ulong _sendCounter;
    private ulong _receiveCounter;

    private SecureSession(byte[] sendKey, byte[] receiveKey)
    {
        _sendCipher = new AesGcm(sendKey, TagSize);
        _receiveCipher = new AesGcm(receiveKey, TagSize);
    }

    public static SecureSession Create(byte[] sharedSecret, byte[] transcriptHash, bool isInitiator)
    {
        var keys = HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedSecret, 64, salt: transcriptHash, info: Encoding.UTF8.GetBytes("LiminalityV2 session keys v1"));
        var initiatorToResponder = keys[..32];
        var responderToInitiator = keys[32..];

        return isInitiator
            ? new SecureSession(initiatorToResponder, responderToInitiator) : new SecureSession(responderToInitiator, initiatorToResponder);
    }

    public byte[] Encrypt(byte[] plaintext)
    {
        var output = new byte[plaintext.Length + TagSize];
        _sendCipher.Encrypt(MakeNonce(_sendCounter), plaintext, output.AsSpan(0, plaintext.Length), output.AsSpan(plaintext.Length, TagSize));
        _sendCounter++;
        return output;
    }

    public byte[] Decrypt(byte[] frame)
    {
        if (frame.Length < TagSize)
            throw new CryptographicException("Frame too short.");

        var cipherLength = frame.Length - TagSize;
        var plaintext = new byte[cipherLength];
        _receiveCipher.Decrypt(
            MakeNonce(_receiveCounter),
            frame.AsSpan(0, cipherLength),
            frame.AsSpan(cipherLength, TagSize),
            plaintext);

        _receiveCounter++;
        return plaintext;
    }

    private static byte[] MakeNonce(ulong counter)
    {
        var nonce = new byte[NonceSize];
        BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), counter);
        return nonce;
    }

    public void Dispose()
    {
        _sendCipher.Dispose();
        _receiveCipher.Dispose();
    }
}