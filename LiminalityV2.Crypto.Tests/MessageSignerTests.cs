using LiminalityV2.Crypto;

namespace LiminalityV2.Crypto.Tests;

public class MessageSignerTests
{
    private readonly Identity _alice = Identity.Create();
    private readonly Identity _bob = Identity.Create();
    private readonly Identity _mallory = Identity.Create();

    [Fact]
    public void Created_message_verifies()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");

        Assert.True(MessageSigner.Verify(message));
    }

    [Fact]
    public void Edited_text_is_rejected()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");

        Assert.False(MessageSigner.Verify(message with { Text = "hacked" }));
    }

    [Fact]
    public void Changed_sequence_is_rejected()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");

        Assert.False(MessageSigner.Verify(message with { Sequence = 2 }));
    }

    [Fact]
    public void Spoofed_sender_is_rejected()
    {
        var forged = MessageSigner.Create(_mallory, _bob.UserId, 1, "hi")
            with { SenderId = _alice.UserId };

        Assert.False(MessageSigner.Verify(forged));
    }

    [Fact]
    public void Malformed_sender_id_returns_false()
    {
        var message = MessageSigner.Create(_alice, _bob.UserId, 1, "hello");

        Assert.False(MessageSigner.Verify(message with { SenderId = "not-hex" }));
    }
}