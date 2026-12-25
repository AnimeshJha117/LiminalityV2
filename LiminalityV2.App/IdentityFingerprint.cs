namespace LiminalityV2.App;

public static class IdentityFingerprint
{
    // enough to recognise an ID at a glance.
    public static string Of(string userId) => string.Join(' ', Enumerable.Range(0, 4).Select(i => userId.Substring(i * 4, 4)));
}