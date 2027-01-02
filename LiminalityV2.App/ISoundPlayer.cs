using System;

namespace LiminalityV2.App;

public interface ISoundPlayer : IDisposable
{
    float Volume { get; set; }
    void PlayNotification();
}