using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using LiminalityV2.App;
using LiminalityV2.Desktop.Views;

namespace LiminalityV2.Desktop.Services;

// Shows the popups. Must be used from the UI thread (MainViewModel does).
public sealed class ToastNotifier : INotifier, IDisposable
{
    private const int MaxToasts = 3;
    private const double EdgeMargin = 12;
    private const double Gap = 6;
    private static readonly TimeSpan SoundGap = TimeSpan.FromSeconds(2);

    private readonly ISoundPlayer _sound;
    private readonly Action<string> _onClick;
    private readonly List<ToastWindow> _toasts = new(); // oldest first
    private DateTime _lastSound = DateTime.MinValue;

    public ToastNotifier(ISoundPlayer sound, Action<string> onClick)
    {
        _sound = sound;
        _onClick = onClick;
    }

    public void Notify(NotificationInfo info)
    {
        var existing = _toasts.FirstOrDefault(t => t.ContactId == info.ContactId);
        if (existing is not null)
        {
            existing.Update(info); // same person again: update, don't stack
        }
        else
        {
            if (_toasts.Count >= MaxToasts) _toasts[0].Dismiss(); // make room: drop the oldest

            var toast = new ToastWindow(info);
            toast.Clicked += id => _onClick(id);
            toast.Closed += (_, _) =>
            {
                _toasts.Remove(toast);
                Layout();
            };
            _toasts.Add(toast);
            Layout();       // position it before it appears...
            toast.Show();
            Layout();       // ...and again in case the screen wasn't known yet
        }

        // A burst of messages should ding once, not ten times.
        if (DateTime.UtcNow - _lastSound >= SoundGap)
        {
            _lastSound = DateTime.UtcNow;
            _sound.PlayNotification();
        }
    }

    // Newest at the bottom right (above the taskbar), older ones stacked above it.
    private void Layout()
    {
        var screen = _toasts.FirstOrDefault()?.Screens.Primary;
        if (screen is null) return;

        var area = screen.WorkingArea; // the screen minus the taskbar
        var scale = screen.Scaling;
        var margin = (int)(EdgeMargin * scale);
        var gap = (int)(Gap * scale);
        var y = area.Bottom - margin;

        for (var i = _toasts.Count - 1; i >= 0; i--)
        {
            var toast = _toasts[i];
            var width = (int)(toast.Width * scale);
            var height = (int)(toast.Height * scale);

            y -= height;
            toast.Position = new PixelPoint(area.Right - width - margin, y);
            y -= gap;
        }
    }

    public void Dispose()
    {
        foreach (var toast in _toasts.ToArray()) toast.Dismiss();
    }
}