using LiminalityV2.App;

namespace LiminalityV2.Desktop.Services;

public sealed class NoSoundPlayer : ISoundPlayer
{
    public float Volume { get; set; } = 0.8f;

    public void PlayNotification()
    {
    }

    public void Dispose()
    {
    }
}