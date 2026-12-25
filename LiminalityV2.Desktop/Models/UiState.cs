using CommunityToolkit.Mvvm.ComponentModel;

namespace LiminalityV2.Desktop.Models;

public sealed partial class UiState : ObservableObject
{
    [ObservableProperty] private string _displayName = "You";
    [ObservableProperty] private string _avatarPath = "";
    [ObservableProperty] private string _statusText = "Online";
    [ObservableProperty] private bool _isLeftPanelCollapsed;
    [ObservableProperty] private bool _isRightPanelOpen = true;

    public static UiState CreateDefault() => new();

    public void Normalize()
    {
        DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? "You" : DisplayName;
        AvatarPath ??= "";
        StatusText = string.IsNullOrWhiteSpace(StatusText) ? "Online" : StatusText;
    }
}