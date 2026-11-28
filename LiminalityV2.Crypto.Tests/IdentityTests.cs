using System.Text;
using LiminalityV2.Crypto;

namespace LiminalityV2.Crypto.Tests;

public class IdentityTests
{
    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void Signed_message_verifies()
    {
        var alice = Identity.Create();
        var message = Bytes("hello");

        var signature = alice.Sign(message);

        Assert.True(Identity.Verify(alice.PublicKey, message, signature));
    }

    [Fact]
    public void Tampered_message_is_rejected()
    {
        var alice = Identity.Create();
        var signature = alice.Sign(Bytes("hello"));

        Assert.False(Identity.Verify(alice.PublicKey, Bytes("hellO"), signature));
    }

    [Fact]
    public void Signature_from_another_user_is_rejected()
    {
        var alice = Identity.Create();
        var mallory = Identity.Create();
        var message = Bytes("hello");

        var forged = mallory.Sign(message);

        Assert.False(Identity.Verify(alice.PublicKey, message, forged));
    }

    [Fact]
    public void Reloaded_identity_keeps_same_user_id()
    {
        var original = Identity.Create();

        var reloaded = Identity.FromPrivateKey(original.ExportPrivateKey());

        Assert.Equal(original.UserId, reloaded.UserId);
    }
}