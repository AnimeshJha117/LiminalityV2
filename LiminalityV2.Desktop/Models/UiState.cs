using CommunityToolkit.Mvvm.ComponentModel;
using System;
using LiminalityV2.App;

namespace LiminalityV2.Desktop.Models;

public sealed partial class UiState : ObservableObject
{
    [ObservableProperty] private string _displayName = "You";
    [ObservableProperty] private string _avatarPath = "";
    [ObservableProperty] private string _statusText = "Online";
    [ObservableProperty] private bool _isLeftPanelCollapsed;
    [ObservableProperty] private bool _isRightPanelOpen = true;
    [ObservableProperty] private int _notificationVolumePercent = 80;
    [ObservableProperty] private ImageSendMode _imageSendMode = ImageSendMode.Optimized;
    [ObservableProperty] private int _maxImageEdge = 2048;
    [ObservableProperty] private int _webpQuality = 80;

    public static UiState CreateDefault() => new();

    public void Normalize()
    {
        DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? "You" : DisplayName;
        AvatarPath ??= "";
        StatusText = string.IsNullOrWhiteSpace(StatusText) ? "Online" : StatusText;
        NotificationVolumePercent = Math.Clamp(NotificationVolumePercent, 0, 100);
        MaxImageEdge = Math.Clamp(MaxImageEdge, 256, 8192);
        WebpQuality = Math.Clamp(WebpQuality, 1, 100);
    }
}