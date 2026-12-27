namespace LiminalityV2.Desktop.Services;

public sealed record NotificationInfo(string ContactId, string DisplayName, string Text);

public interface INotifier
{
    void Notify(NotificationInfo info);
}