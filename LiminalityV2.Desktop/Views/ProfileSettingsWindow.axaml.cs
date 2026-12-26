using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LiminalityV2.Desktop.ViewModels;

namespace LiminalityV2.Desktop.Views;

public partial class ProfileSettingsWindow : Window
{
    public ProfileSettingsWindow()
    {
        InitializeComponent();
    }

    private async void CopyMyId_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProfileSettingsViewModel vm && Clipboard is { } clipboard)
            await clipboard.SetTextAsync(vm.Main.MyId);
    }

    private async void ChooseAvatar_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ProfileSettingsViewModel vm) return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose profile picture",
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.ImageAll]
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            vm.SetAvatarPath(path);
    }
    
    private async void ChooseBackground_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ProfileSettingsViewModel vm) return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose chat background",
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.ImageAll]
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            vm.SetBackgroundImagePath(path);
    }

    private async void ImportTheme_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ProfileSettingsViewModel vm) return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import theme preset",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("JSON theme") { Patterns = ["*.json"] }]
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            vm.ImportTheme(path);
    }

    private async void ExportTheme_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ProfileSettingsViewModel vm) return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export theme preset",
            SuggestedFileName = $"{vm.ThemeName}.json",
            DefaultExtension = "json",
            FileTypeChoices = [new FilePickerFileType("JSON theme") { Patterns = ["*.json"] }]
        });

        if (file?.TryGetLocalPath() is { } path)
            vm.ExportTheme(path);
    }
}