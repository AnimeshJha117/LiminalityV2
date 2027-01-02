using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Platform;
using LiminalityV2.App;
using NAudio.Wave;
using System.Runtime.Versioning;

namespace LiminalityV2.Desktop.Services;

[SupportedOSPlatform("windows")]
public sealed class NAudioSoundPlayer : ISoundPlayer, IDisposable
{
    private readonly object _gate = new();
    private byte[]? _defaultSound;
    private WaveOut? _output;
    private WaveFileReader? _reader;
    private float _volume = 0.8f;

    public float Volume
    {
        get
        { lock (_gate) return _volume; }
        set
        {
            lock (_gate)
            {
                _volume = Math.Clamp(value, 0f, 1f);
                if (_output is not null)
                    _output.Volume = _volume;
            }
        }
    }

    public void PlayNotification()
    {
        try
        {
            lock (_gate)
            {
                _defaultSound ??= LoadDefaultSound();

                StopCurrent(); // a new sound replaces one that is still playing
                _reader = new WaveFileReader(new MemoryStream(_defaultSound));
                _output = new WaveOut { Volume = _volume };
                _output.Init(_reader);
                _output.Play();
            }
        }
        catch (Exception ex)
        {
            // No sound device, or the file is missing: a notification must never crash the app.
            Debug.WriteLine($"Notification sound failed: {ex.Message}");
        }
    }

    private static byte[] LoadDefaultSound()
    {
        using var asset = AssetLoader.Open(new Uri("avares://LiminalityV2.Desktop/Assets/notify.wav"));
        using var copy = new MemoryStream();
        asset.CopyTo(copy);
        return copy.ToArray();
    }

    private void StopCurrent()
    {
        _output?.Dispose();
        _reader?.Dispose();
        _output = null;
        _reader = null;
    }

    public void Dispose()
    {
        lock (_gate) StopCurrent();
    }
}