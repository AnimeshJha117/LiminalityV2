using LiminalityV2.Core;

namespace LiminalityV2.Crypto;

public sealed class MessageSignatureVerifier : IMessageVerifier
{
    public bool Verify(Message message) => MessageSigner.Verify(message);
}