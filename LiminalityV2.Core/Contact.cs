namespace LiminalityV2.Core;

public sealed record Contact(string UserId, string DisplayName, string? Host, int? Port, DateTimeOffset AddedAt)
{
    public static bool IsValidUserId(string id) => id.Length == 64 && id.All(Uri.IsHexDigit);
}