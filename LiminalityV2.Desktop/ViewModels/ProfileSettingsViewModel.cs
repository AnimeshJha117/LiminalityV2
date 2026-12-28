using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiminalityV2.Desktop.Models;

namespace LiminalityV2.Desktop.ViewModels;

public sealed partial class ProfileSettingsViewModel : ViewModelBase
{
    private const string MaskedIdText = "••••••••••••••••••••••••••••••••";

    public MainViewModel Main { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedMyId))]
    [NotifyPropertyChangedFor(nameof(IsMyIdHidden))]
    [NotifyPropertyChangedFor(nameof(MyIdRevealTooltip))]
    private bool _isMyIdRevealed;

    [ObservableProperty] private string _profileMessage = "";
    [ObservableProperty] private string _themeMessage = "";
    
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDisplayNameReadOnly))]
    private bool _isEditingDisplayName;

    [ObservableProperty]
    private string _displayNameDraft = "";

    public bool IsDisplayNameReadOnly => !IsEditingDisplayName;
    [RelayCommand]
    private void BeginEditDisplayName()
    {
        DisplayNameDraft = Main.UiState.DisplayName;
        IsEditingDisplayName = true;
    }

    [RelayCommand]
    private void CancelDisplayNameEdit()
    {
        IsEditingDisplayName = false;
    }

    public bool IsMyIdHidden => !IsMyIdRevealed;
    public string MyIdRevealTooltip => IsMyIdRevealed ? "Hide ID" : "Show ID";
    public string DisplayedMyId => IsMyIdRevealed ? Main.MyId : MaskedIdText;
    public string ThemeName => string.IsNullOrWhiteSpace(Main.Theme.Name) ? "theme" : Main.Theme.Name;
    public BackgroundFitMode[] FitModes { get; } = Enum.GetValues<BackgroundFitMode>();
    public BubbleAlignment[] AlignmentModes { get; } = Enum.GetValues<BubbleAlignment>();

    public ProfileSettingsViewModel(MainViewModel main)
    {
        Main = main;
        DisplayNameDraft = Main.UiState.DisplayName;
    }

    [RelayCommand]
    private void ToggleMyIdReveal() => IsMyIdRevealed = !IsMyIdRevealed;

    [RelayCommand]
    private void SaveProfile()
    {
        if (IsEditingDisplayName)
        {
            Main.UiState.DisplayName = DisplayNameDraft;
            IsEditingDisplayName = false;
        }
        
        Main.UiState.Normalize();
        Main.UiStateService?.Save(Main.UiState);
        ProfileMessage = "Profile saved.";
    }

    public void SetAvatarPath(string path)
    {
        Main.UiState.AvatarPath = path;
        Main.UiStateService?.Save(Main.UiState);
        ProfileMessage = string.IsNullOrEmpty(path) ? "Profile picture cleared." : "Profile picture updated.";
    }

    [RelayCommand]
    private void ClearAvatar() => SetAvatarPath("");
    public void SetBackgroundImagePath(string path)
    {
        Main.Theme.Background.ImagePath = path;
        Main.ThemeService?.Save(Main.Theme);
        ThemeMessage = string.IsNullOrEmpty(path) ? "Background image cleared." : "Background image updated.";
    }

    [RelayCommand]
    private void ClearBackgroundImage() => SetBackgroundImagePath("");

    [RelayCommand]
    private void SaveTheme()
    {
        Main.Theme.Normalize();
        Main.ThemeService?.Save(Main.Theme);
        ThemeMessage = "Theme saved.";
    }

    [RelayCommand]
    private void ApplyDefaultPreset() => ApplyTheme(ThemeSettings.CreateDefault(), "Applied Default preset.");

    [RelayCommand]
    private void ApplyMidnightGlowPreset()
    {
        var theme = ThemeSettings.CreateDefault();
        theme.Name = "Midnight Glow";
        theme.Background.ScrimColor = "#0A0E1A";
        theme.Background.ScrimOpacity = 0.55;
        theme.SenderBubble.BackgroundColor = "#CC2B3A67";
        theme.SenderBubble.CornerRadius = 12;
        theme.SenderBubble.BorderColor = "#665865F2";
        theme.SenderBubble.BorderThickness = 1;
        theme.SenderBubble.ShadowEnabled = true;
        theme.ReceiverBubble.BackgroundColor = "#CC1B1F2E";
        theme.ReceiverBubble.CornerRadius = 12;
        theme.ReceiverBubble.BorderColor = "#44FFFFFF";
        theme.ReceiverBubble.BorderThickness = 1;
        theme.SenderUsername.Color = "#8EA1E1";
        theme.SenderUsername.Glow.IsEnabled = true;
        theme.SenderUsername.Glow.Color = "#5865F2";
        theme.SenderUsername.Glow.BlurRadius = 8;
        theme.ReceiverUsername.Color = "#7CE8FF";
        theme.ReceiverUsername.Glow.IsEnabled = true;
        theme.ReceiverUsername.Glow.Color = "#2CCCE4";
        theme.ReceiverUsername.Glow.BlurRadius = 8;
        theme.SenderMessage.Color = "#F2F4F8";
        theme.ReceiverMessage.Color = "#EAECEF";
        ApplyTheme(theme, "Applied Midnight Glow preset.");
    }

    public void ImportTheme(string path)
    {
        if (Main.ThemeService is null) return;
        try
        {
            var loaded = Main.ThemeService.Import(path);
            ApplyTheme(loaded, $"Imported \"{loaded.Name}\".");
        }
        catch (Exception ex)
        {
            ThemeMessage = $"Couldn't import theme: {ex.Message}";
        }
    }

    public void ExportTheme(string path)
    {
        if (Main.ThemeService is null) return;
        try
        {
            Main.ThemeService.Export(path, Main.Theme);
            ThemeMessage = $"Exported to {System.IO.Path.GetFileName(path)}.";
        }
        catch (Exception ex)
        {
            ThemeMessage = $"Couldn't export theme: {ex.Message}";
        }
    }

    private void ApplyTheme(ThemeSettings theme, string message)
    {
        theme.Normalize();
        Main.Theme = theme;
        Main.ThemeService?.Save(theme);
        OnPropertyChanged(nameof(ThemeName));
        ThemeMessage = message;
    }
}