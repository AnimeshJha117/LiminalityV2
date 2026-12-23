namespace LiminalityV2.Core;

public interface IMessageVerifier
{
    bool Verify(Message message);
}