namespace LiminalityV2.Core;

public interface IContactDirectory
{
    bool IsKnown(string userId);
}