namespace LiminalityV2.App;

public static class NotificationPolicy
{
    // A message is only silent when the window is the active one AND that contact's conversation is the one that is open.
    public static bool ShouldNotify(bool windowIsActive, string? selectedContactId, string senderId) => !windowIsActive || !string.Equals(selectedContactId, senderId, StringComparison.OrdinalIgnoreCase);
}