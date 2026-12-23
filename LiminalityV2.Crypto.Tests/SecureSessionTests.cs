using System.Security.Cryptography;
using System.Text;
using LiminalityV2.Crypto;

namespace LiminalityV2.Crypto.Tests;

public class SecureSessionTests
{
    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
    
    private static (SecureSession initiator, SecureSession responder) CreatePair()
    {
        var a = new EphemeralKey();
        var b = new EphemeralKey();
        var transcript = new byte[32];

        return (SecureSession.Create(a.DeriveSharedSecret(b.PublicKey), transcript, isInitiator: true),
            SecureSession.Create(b.DeriveSharedSecret(a.PublicKey), transcript, isInitiator: false));
    }

    [Fact]
    public void Messages_round_trip_in_both_directions()
    {
        var (alice, bob) = CreatePair();

        Assert.Equal("hello bob", Encoding.UTF8.GetString(bob.Decrypt(alice.Encrypt(Bytes("hello bob")))));
        Assert.Equal("hello alice", Encoding.UTF8.GetString(alice.Decrypt(bob.Encrypt(Bytes("hello alice")))));
        Assert.Equal("again", Encoding.UTF8.GetString(bob.Decrypt(alice.Encrypt(Bytes("again")))));
    }

    [Fact]
    public void Ciphertext_does_not_contain_the_plaintext()
    {
        var (alice, _) = CreatePair();
        var plaintext = Bytes("a very secret message");

        var frame = alice.Encrypt(plaintext);

        Assert.True(frame.AsSpan().IndexOf(plaintext.AsSpan()) < 0);
    }

    [Fact]
    public void Tampered_frame_is_rejected()
    {
        var (alice, bob) = CreatePair();
        var frame = alice.Encrypt(Bytes("hello"));

        frame[0] ^= 1;

        Assert.ThrowsAny<CryptographicException>(() => bob.Decrypt(frame));
    }

    [Fact]
    public void Replayed_frame_is_rejected()
    {
        var (alice, bob) = CreatePair();
        var frame = alice.Encrypt(Bytes("pay 10"));

        bob.Decrypt(frame);

        Assert.ThrowsAny<CryptographicException>(() => bob.Decrypt(frame));
    }

    [Fact]
    public void Reordered_frame_is_rejected()
    {
        var (alice, bob) = CreatePair();
        alice.Encrypt(Bytes("one"));
        var second = alice.Encrypt(Bytes("two"));

        Assert.ThrowsAny<CryptographicException>(() => bob.Decrypt(second));
    }

    [Fact]
    public void Different_session_cannot_decrypt()
    {
        var (alice, _) = CreatePair();
        var (_, eve) = CreatePair();
        var frame = alice.Encrypt(Bytes("private"));

        Assert.ThrowsAny<CryptographicException>(() => eve.Decrypt(frame));
    }

    [Fact]
    public void Own_frame_cannot_be_played_back_to_the_sender()
    {
        var (alice, _) = CreatePair();
        var frame = alice.Encrypt(Bytes("hello"));

        Assert.ThrowsAny<CryptographicException>(() => alice.Decrypt(frame));
    }

    [Fact]
    public void Weak_public_key_is_rejected()
    {
        var key = new EphemeralKey();
        Assert.ThrowsAny<Exception>(() => key.DeriveSharedSecret(new byte[32]));
    }
}