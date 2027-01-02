using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiminalityV2.Desktop.Models;
using System.Text.Json;
using System.Linq;
using Avalonia.Media;
using LiminalityV2.Network;
using LiminalityV2.App;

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
    
    private ThemeSettings _originalTheme = ThemeSettings.CreateDefault();
    private UiState _originalUiState = UiState.CreateDefault();
    private NetworkSettings _originalNetworkSettings = new();
    private string _displayNameAtEditStart = "";

    [ObservableProperty] private string _avatarPathDraft = "";
    private bool _avatarDraftChanged;
    
    [ObservableProperty]
    private string _saveMessage = "";

    private static T Clone<T>(T value) where T : class => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))
                                                          ?? throw new InvalidOperationException($"Couldn't copy {typeof(T).Name}.");
    
    [RelayCommand]
    private void BeginEditDisplayName()
    {
        _displayNameAtEditStart = Main.UiState.DisplayName;
        IsEditingDisplayName = true;
    }

    [RelayCommand]
    private void CancelDisplayNameEdit()
    {
        Main.UiState.DisplayName = _displayNameAtEditStart;
        IsEditingDisplayName = false;
    }

    public bool IsMyIdHidden => !IsMyIdRevealed;
    public string MyIdRevealTooltip => IsMyIdRevealed ? "Hide ID" : "Show ID";
    public string DisplayedMyId => IsMyIdRevealed ? Main.MyId : MaskedIdText;
    public string ThemeName => string.IsNullOrWhiteSpace(Main.Theme.Name) ? "theme" : Main.Theme.Name;
    
    public BackgroundFitMode[] FitModes { get; } = Enum.GetValues<BackgroundFitMode>();
    public BubbleAlignment[] AlignmentModes { get; } = Enum.GetValues<BubbleAlignment>();
    public ImageSendMode[] ImageSendModes { get; } = Enum.GetValues<ImageSendMode>();
    public string[] AvailableFontFamilies { get; } = FontManager.Current.SystemFonts
        .Select(font => font.Name)
        .Append("Inter")
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
        .ToArray();
    
    public ProfileSettingsViewModel(MainViewModel main)
    {
        Main = main;
        AvatarPathDraft = Main.UiState.AvatarPath;
        _originalTheme = Clone(Main.Theme);
        _originalUiState = Clone(Main.UiState);
        _originalNetworkSettings = Clone(Main.NetworkSettings);
    }

    [RelayCommand]
    private void ToggleMyIdReveal() => IsMyIdRevealed = !IsMyIdRevealed;
    
    public void SetAvatarPath(string path)
    {
        try
        {
            AvatarPathDraft = path ?? "";
            _avatarDraftChanged = true;
            ProfileMessage = string.IsNullOrWhiteSpace(AvatarPathDraft)
                ? "Profile picture will be cleared when you save."
                : "Profile picture will update when you save.";
        }
        catch (Exception ex)
        {
            ProfileMessage = $"Couldn't update profile picture: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ClearAvatar() => SetAvatarPath("");

    public void SetBackgroundImagePath(string path) => Main.Theme.Background.ImagePath = path;

    [RelayCommand]
    private void ClearBackgroundImage() => SetBackgroundImagePath("");
    
    [RelayCommand]
    private void ResetThemeToDefault()
    {
        Main.Theme = ThemeSettings.CreateDefault();

        if (Main.ThemeService is not null)
            Main.Theme.Background.ImagePath = Main.ThemeService.DefaultBackgroundPath;

        ThemeMessage = "Default theme previewed. Press Save to keep it.";
    }

    public void ImportTheme(string path)
    {
        if (Main.ThemeService is null) return;

        try
        {
            var loaded = Main.ThemeService.Import(path);
            loaded.Normalize();
            Main.Theme = loaded;
            ThemeMessage = $"Imported \"{loaded.Name}\". Press Save to keep it.";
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
    
    [RelayCommand]
    private void SaveAll()
    {
        var name = Main.UiState.DisplayName.Trim();
        if (name.Length is 0 or > 64)
        {
            SaveMessage = "Enter a display name (1–64 characters)";
            return;
        }

        try
        {
            Main.NetworkSettings.Normalize();

            // Validate first, before persisting any of the drafts.
            
            
            if (!Main.RelayCommandLineOverride && !string.IsNullOrWhiteSpace(Main.NetworkSettings.Relay) && !RelayEndpoint.TryParse(Main.NetworkSettings.Relay, out _))
            {
                SaveMessage = "Relay must be empty or use host:port format.";
                return;
            }
            
            if (_avatarDraftChanged)
            {
                if (string.IsNullOrWhiteSpace(AvatarPathDraft))
                    Main.ClearMyAvatar();
                else
                    Main.SetMyAvatar(AvatarPathDraft);

                _avatarDraftChanged = false;
            }

            var backgroundPath = Main.Theme.Background.ImagePath;
            if (!string.IsNullOrWhiteSpace(backgroundPath) && Main.ThemeService is not null)
                Main.Theme.Background.ImagePath = Main.ThemeService.StoreBackgroundImage(backgroundPath);
            
            Main.UiState.DisplayName = name;
            Main.Theme.Normalize();
            Main.UiState.Normalize();

            AvatarPathDraft = Main.UiState.AvatarPath;
            Main.ThemeService?.Save(Main.Theme);
            Main.UiStateService?.Save(Main.UiState);
            Main.NetworkSettingsService?.Save(Main.NetworkSettings);

            // Refresh cancel snapshots only after validation and saves succeeded.
            _originalTheme = Clone(Main.Theme);
            _originalUiState = Clone(Main.UiState);
            _originalNetworkSettings = Clone(Main.NetworkSettings);
            AvatarPathDraft = _originalUiState.AvatarPath;
            _avatarDraftChanged = false;

            IsEditingDisplayName = false;
            SaveMessage = "Changes saved.";
        }
        catch (Exception ex)
        {
            SaveMessage = $"Couldn't save changes: {ex.Message}";
        }
    }
    
    public void CancelChanges()
    {
        Main.Theme = Clone(_originalTheme);

        Main.UiState.DisplayName = _originalUiState.DisplayName;
        Main.UiState.AvatarPath = _originalUiState.AvatarPath;
        Main.UiState.StatusText = _originalUiState.StatusText;
        Main.UiState.IsLeftPanelCollapsed = _originalUiState.IsLeftPanelCollapsed;
        Main.UiState.IsRightPanelOpen = _originalUiState.IsRightPanelOpen;
        Main.UiState.NotificationVolumePercent = _originalUiState.NotificationVolumePercent;
        Main.UiState.ImageSendMode = _originalUiState.ImageSendMode;
        Main.UiState.MaxImageEdge = _originalUiState.MaxImageEdge;
        Main.UiState.WebpQuality = _originalUiState.WebpQuality;
        Main.NetworkSettings = Clone(_originalNetworkSettings);

        IsEditingDisplayName = false;
        SaveMessage = "";
    }
}